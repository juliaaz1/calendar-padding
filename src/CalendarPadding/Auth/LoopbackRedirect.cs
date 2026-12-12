using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using CalendarPadding.Calendars.Google;

namespace CalendarPadding.Auth;

// The code or the error that the sign-in page sent back.
internal sealed record LoopbackAnswer(string? Code, string? Error);

// Listens on 127.0.0.1, on a port the system picks, for the browser's redirect back from a sign-in page. It answers the
// first request that carries the expected state and stops listening when disposed. It reads at most LoopbackMaxConnections
// connections at a time and closes any others at once.
internal sealed partial class LoopbackRedirect : IDisposable
{
    private readonly TcpListener _listener;
    private int _open;

    private LoopbackRedirect(TcpListener listener)
    {
        _listener = listener;
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        RedirectUri = new Uri(string.Format(CultureInfo.InvariantCulture, GoogleConstants.LoopbackRedirectFormat, port));
    }

    public Uri RedirectUri { get; }

    public static LoopbackRedirect Start()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return new LoopbackRedirect(listener);
    }

    // Reads each connection on its own. A request for another path gets 404, one with another state gets 400 and the wait
    // goes on, and the first with the expected state gets 200 and ends the wait.
    public async Task<LoopbackAnswer> WaitAsync(string state, CancellationToken ct)
    {
        var result = new TaskCompletionSource<LoopbackAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var connections = new List<Task>();
        var accepting = AcceptAsync(state, result, connections, stop.Token);
        try
        {
            return await result.Task.WaitAsync(ct);
        }
        finally
        {
            await stop.CancelAsync();
            _listener.Stop();
            await accepting;
            await Task.WhenAll(connections);
        }
    }

    public void Dispose() => _listener.Dispose();

    private async Task AcceptAsync(
        string state, TaskCompletionSource<LoopbackAnswer> result, List<Task> connections, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(ct);
                connections.RemoveAll(c => c.IsCompleted);
                if (Interlocked.Increment(ref _open) > GoogleConstants.LoopbackMaxConnections)
                {
                    Interlocked.Decrement(ref _open);
                    client.Dispose();
                    continue;
                }
                connections.Add(AnswerAsync(client, state, result, ct));
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            if (!ct.IsCancellationRequested)
            {
                result.TrySetException(ex);
            }
        }
    }

    private async Task AnswerAsync(
        TcpClient client, string state, TaskCompletionSource<LoopbackAnswer> result, CancellationToken ct)
    {
        using var _ = client;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(GoogleConstants.LoopbackReadSeconds));
        try
        {
            var stream = client.GetStream();
            var target = await ReadTargetAsync(stream, timeout.Token);
            if (target is null)
            {
                return;
            }
            var query = Query(target, out var path);
            if (path != GoogleConstants.LoopbackPath || !query.TryGetValue(GoogleConstants.StateParam, out var sentState))
            {
                await WriteAsync(stream, GoogleConstants.LoopbackNotFoundStatus, GoogleConstants.LoopbackNotFoundReason, GoogleConstants.NotFoundPage, timeout.Token);
                return;
            }
            if (!string.Equals(sentState, state, StringComparison.Ordinal))
            {
                await WriteAsync(stream, GoogleConstants.LoopbackBadRequestStatus, GoogleConstants.LoopbackBadRequestReason, GoogleConstants.WrongStatePage, timeout.Token);
                return;
            }
            var answer = query.TryGetValue(GoogleConstants.CodeParam, out var code) && !string.IsNullOrEmpty(code)
                ? new LoopbackAnswer(code, null)
                : new LoopbackAnswer(null, ErrorCode(query.GetValueOrDefault(GoogleConstants.ErrorParam)));
            try
            {
                var page = answer.Code is null ? GoogleConstants.SignInRefusedPage : GoogleConstants.SignedInPage;
                await WriteAsync(stream, GoogleConstants.LoopbackOkStatus, GoogleConstants.LoopbackOkReason, page, timeout.Token);
            }
            finally
            {
                result.TrySetResult(answer);
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
        }
        finally
        {
            Interlocked.Decrement(ref _open);
        }
    }

    // Reads the request up to the end of its headers and gives the target of its GET request line. Null when the request
    // is not a GET, ends early, or its headers are longer than LoopbackMaxRequestBytes.
    private static async Task<string?> ReadTargetAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[GoogleConstants.LoopbackMaxRequestBytes];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(length), ct);
            if (read == 0)
            {
                return null;
            }
            length += read;
            var text = Encoding.ASCII.GetString(buffer, 0, length);
            if (!text.Contains(GoogleConstants.LoopbackHeadersEnd, StringComparison.Ordinal))
            {
                continue;
            }
            var lineEnd = text.IndexOf(GoogleConstants.LoopbackLineEnd, StringComparison.Ordinal);
            var parts = text[..lineEnd].Split(GoogleConstants.LoopbackRequestLineSeparator);
            return parts.Length == GoogleConstants.LoopbackRequestLineParts && parts[0] == GoogleConstants.LoopbackMethod ? parts[1] : null;
        }
        return null;
    }

    // The query parameters of the target, the first of each name. A value that can't be decoded is kept as sent.
    private static Dictionary<string, string> Query(string target, out string path)
    {
        var queryStart = target.IndexOf(GoogleConstants.QueryStart);
        path = queryStart < 0 ? target : target[..queryStart];
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (queryStart < 0)
        {
            return values;
        }
        foreach (var pair in target[(queryStart + 1)..].Split(GoogleConstants.QuerySeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var assign = pair.IndexOf(GoogleConstants.QueryAssign);
            var name = Decode(assign < 0 ? pair : pair[..assign]);
            var value = assign < 0 ? string.Empty : Decode(pair[(assign + 1)..]);
            values.TryAdd(name, value);
        }
        return values;
    }

    private static string Decode(string value) =>
        Uri.UnescapeDataString(value.Replace(GoogleConstants.QuerySpace, GoogleConstants.DecodedSpace));

    // The error the sign-in page sent when it is an OAuth error code, UnknownError for any other value, and MissingCodeError
    // when there is none.
    internal static string ErrorCode(string? sent) =>
        sent is null ? GoogleConstants.MissingCodeError
        : OAuthError().IsMatch(sent) ? sent
        : GoogleConstants.UnknownError;

    [GeneratedRegex(GoogleConstants.OAuthErrorPattern)]
    private static partial Regex OAuthError();

    // Writes the response and then ends the sending side of the connection.
    private static async Task WriteAsync(NetworkStream stream, int status, string reason, string page, CancellationToken ct)
    {
        var body = Encoding.UTF8.GetBytes(page);
        var head = Encoding.ASCII.GetBytes(string.Format(
            CultureInfo.InvariantCulture, GoogleConstants.LoopbackResponseFormat, status, reason, body.Length));
        await stream.WriteAsync(head, ct);
        await stream.WriteAsync(body, ct);
        await stream.FlushAsync(ct);
        stream.Socket.Shutdown(SocketShutdown.Send);
    }
}
