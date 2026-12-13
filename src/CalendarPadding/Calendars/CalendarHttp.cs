using System.Globalization;
using System.Net;

namespace CalendarPadding.Calendars;

// Status is the final answer's status. Body is its text, read only when the status was the one wanted.
public sealed record CalendarAnswer(HttpStatusCode Status, string? Body);

// The HTTP client for ICS and CalDAV calendars, and a read that follows redirects itself.
public static class CalendarHttp
{
    private static readonly HashSet<HttpStatusCode> RedirectStatuses =
    [
        HttpStatusCode.MovedPermanently, HttpStatusCode.Found,
        HttpStatusCode.TemporaryRedirect, HttpStatusCode.PermanentRedirect
    ];

    public static HttpClient CreateClient() =>
        new(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(Constants.GraphConnectionLifetimeMinutes)
        })
        {
            MaxResponseContentBufferSize = Constants.MaxCalendarResponseBytes
        };

    // Sends the request that create builds for url and reads the answer's headers. A redirect to an https address that
    // mayFollow accepts is sent again, up to GraphMaxRedirects times; any other redirect throws HttpRequestException with
    // the redirect's status. The body is read, up to MaxCalendarResponseBytes, when wanted accepts the final status; a body
    // that can't be decoded throws InvalidDataException with CalendarAnswerUnreadableMessage. The client's Timeout covers
    // all of it.
    public static async Task<CalendarAnswer> ReadAsync(
        HttpClient http,
        Uri url,
        Func<Uri, HttpRequestMessage> create,
        Func<Uri, bool> mayFollow,
        Func<HttpStatusCode, bool> wanted,
        CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (http.Timeout != Timeout.InfiniteTimeSpan)
        {
            timeout.CancelAfter(http.Timeout);
        }
        try
        {
            using var sent = await SendAsync(http, url, create, mayFollow, timeout.Token);
            var status = sent.Response.StatusCode;
            var body = wanted(status) ? await ReadBodyAsync(sent.Response.Content, timeout.Token) : null;
            return new CalendarAnswer(status, body);
        }
        catch (OperationCanceledException ex) when (timeout.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            var message = string.Format(CultureInfo.InvariantCulture, Constants.CalendarReadTimedOutFormat, http.Timeout.TotalSeconds);
            throw new TaskCanceledException(message, new TimeoutException(message, ex));
        }
    }

    // True when both hosts are the same, or are DNS names that end in the same two labels.
    public static bool SameSite(Uri first, Uri second)
    {
        if (string.Equals(first.IdnHost, second.IdnHost, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (first.HostNameType != UriHostNameType.Dns || second.HostNameType != UriHostNameType.Dns)
        {
            return false;
        }
        var site = LastTwoLabels(first.IdnHost);
        return site is not null && string.Equals(site, LastTwoLabels(second.IdnHost), StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<string> ReadBodyAsync(HttpContent content, CancellationToken ct)
    {
        try
        {
            return await ReadLimits.ReadBodyAsync(content, Constants.MaxCalendarResponseBytes, ct);
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidDataException(Constants.CalendarAnswerUnreadableMessage, ex);
        }
    }

    // A request and the answer to it, disposed together.
    private sealed record SentRequest(HttpRequestMessage Request, HttpResponseMessage Response) : IDisposable
    {
        public void Dispose()
        {
            Response.Dispose();
            Request.Dispose();
        }
    }

    private static async Task<SentRequest> SendAsync(
        HttpClient http, Uri url, Func<Uri, HttpRequestMessage> create, Func<Uri, bool> mayFollow, CancellationToken ct)
    {
        var current = url;
        for (var redirects = 0; ; redirects++)
        {
            var request = create(current);
            HttpResponseMessage response;
            try
            {
                response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            }
            catch
            {
                request.Dispose();
                throw;
            }
            if (!RedirectStatuses.Contains(response.StatusCode))
            {
                return new SentRequest(request, response);
            }
            var status = response.StatusCode;
            var target = response.Headers.Location is { } location ? new Uri(current, location) : null;
            response.Dispose();
            request.Dispose();
            if (target is null
                || target.Scheme != Uri.UriSchemeHttps
                || redirects >= Constants.GraphMaxRedirects
                || !mayFollow(target))
            {
                throw new HttpRequestException(
                    string.Format(CultureInfo.InvariantCulture, Constants.RedirectNotFollowedFormat, (int)status), null, status);
            }
            current = target;
        }
    }

    private static string? LastTwoLabels(string host)
    {
        var labels = host.TrimEnd('.').Split('.');
        return labels.Length < 2 ? null : string.Join('.', labels[^2..]);
    }
}
