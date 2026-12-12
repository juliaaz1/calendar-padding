using System.Buffers.Text;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using CalendarPadding.Auth;
using CalendarPadding.Calendars.Google;
using CalendarPadding.Security;
using Microsoft.Extensions.Logging;

namespace CalendarPadding.Tests;

public sealed class GoogleSignInTests
{
    private const string TokenAnswer =
        """{"access_token":"sample-access","expires_in":3599,"refresh_token":"sample-refresh","scope":"https://www.googleapis.com/auth/calendar.events.readonly","token_type":"Bearer"}""";

    private readonly Dictionary<string, string> _env = new()
    {
        [Constants.GoogleClientIdEnv] = "sample-id.apps.googleusercontent.com",
        [Constants.GoogleClientSecretEnv] = "sample-secret"
    };
    private readonly FakeTokenStores _stores = new();
    private readonly CapturingLogger<GoogleSignIn> _logger = new();
    private readonly SettableTime _time = new(GoogleSetup.Now);
    private FakeHttpHandler _tokenHandler = new((_, _) => FakeResponse.Ok(TokenAnswer));

    // The page the simulated browser was given, and the address it was asked to open.
    private readonly List<string> _pages = [];
    private Uri? _opened;

    private GoogleSignIn SignIn() => new(_logger, TestTokenStores.Create(_env.GetValueOrDefault, true, _stores));

    private GoogleTokenDataStore Store() =>
        GoogleSignIn.CreateDataStore(TestTokenStores.Create(_env.GetValueOrDefault, true, _stores), _logger);

    private Task RunAsync(Func<Uri, Task> browser, CancellationToken ct = default, TimeProvider? time = null)
    {
        Task? visit = null;
        var http = GoogleTokenClient.CreateHttpClient(_tokenHandler, _time, (_, _) => Task.CompletedTask, TimeSpan.FromSeconds(30));
        return RunWithBrowserAsync();

        async Task RunWithBrowserAsync()
        {
            try
            {
                await SignIn().SignInAsync(
                    "gcal",
                    _env.GetValueOrDefault,
                    url =>
                    {
                        _opened = url;
                        visit = browser(url);
                        return true;
                    },
                    http,
                    time ?? _time,
                    ct);
            }
            finally
            {
                if (visit is not null)
                {
                    await visit;
                }
                http.Dispose();
            }
        }
    }

    private static Dictionary<string, string> QueryOf(Uri url) =>
        url.Query.TrimStart('?').Split('&')
            .Select(p => p.Split('=', 2))
            .ToDictionary(p => Uri.UnescapeDataString(p[0]), p => Uri.UnescapeDataString(p[1]));

    private static Uri Redirect(Uri opened, string query) => new(QueryOf(opened)["redirect_uri"] + query);

    // A browser that follows the redirect with the given query, reading the page it gets back.
    private Func<Uri, Task> Browser(Func<Uri, string> query) => async opened =>
    {
        using var http = new HttpClient();
        var response = await http.GetAsync(Redirect(opened, query(opened)));
        _pages.Add((int)response.StatusCode + " " + await response.Content.ReadAsStringAsync());
    };

    private static string State(Uri opened) => QueryOf(opened)["state"];

    [Fact]
    public async Task SignIn_OpensTheGooglePageWithPkceStateOfflineAndConsent()
    {
        await RunAsync(Browser(o => "?state=" + Uri.EscapeDataString(State(o)) + "&code=sample-code&scope=x"));

        Assert.Equal("https://accounts.google.com/o/oauth2/v2/auth", _opened!.GetLeftPart(UriPartial.Path));
        var query = QueryOf(_opened);
        Assert.Equal("sample-id.apps.googleusercontent.com", query["client_id"]);
        Assert.Equal("code", query["response_type"]);
        Assert.Equal("https://www.googleapis.com/auth/calendar.events.readonly", query["scope"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.Equal("offline", query["access_type"]);
        Assert.Equal("consent", query["prompt"]);
        Assert.Matches("^http://127\\.0\\.0\\.1:[0-9]+/$", query["redirect_uri"]);
        Assert.Equal(43, query["state"].Length);
        Assert.Equal(43, query["code_challenge"].Length);
        Assert.DoesNotContain("sample-secret", _opened.AbsoluteUri);
        Assert.Equal(9, query.Count);
    }

    [Fact]
    public async Task SignIn_TradesTheCodeWithTheVerifierAndSavesTheToken()
    {
        await RunAsync(Browser(o => "?state=" + Uri.EscapeDataString(State(o)) + "&code=sample%2Fcode&scope=x"));

        Assert.Equal(["200 Signed in. You can close this tab."], _pages);
        var exchange = Assert.Single(_tokenHandler.Requests);
        Assert.Equal(HttpMethod.Post, exchange.Method);
        Assert.Equal("https://oauth2.googleapis.com/token", exchange.Url.AbsoluteUri);
        var form = exchange.Body!.Split('&').Select(p => p.Split('=', 2))
            .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1].Replace('+', ' ')));
        Assert.Equal("sample/code", form["code"]);
        Assert.Equal("authorization_code", form["grant_type"]);
        Assert.Equal(QueryOf(_opened!)["redirect_uri"], form["redirect_uri"]);
        Assert.Equal("sample-id.apps.googleusercontent.com", form["client_id"]);
        Assert.Equal("sample-secret", form["client_secret"]);
        Assert.Equal(43, form["code_verifier"].Length);
        Assert.Equal(
            QueryOf(_opened!)["code_challenge"],
            Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"]))));

        var saved = Store().Load("gcal")!;
        Assert.Equal("sample-access", saved.AccessToken);
        Assert.Equal("sample-refresh", saved.RefreshToken);
        Assert.Equal(GoogleSetup.Now.UtcDateTime, saved.IssuedAtUtc());
        Assert.Equal(GoogleSetup.Now.UtcDateTime, Store().IssuedUtc("gcal"));
    }

    [Fact]
    public async Task SignIn_LogsNoCodeVerifierOrToken()
    {
        await RunAsync(Browser(o => "?state=" + Uri.EscapeDataString(State(o)) + "&code=sample-code-text"));

        var form = Assert.Single(_tokenHandler.Requests).Body!;
        var verifier = form.Split('&').Single(p => p.StartsWith("code_verifier=")).Split('=')[1];
        var logged = string.Join("\n", _logger.Messages);
        Assert.Contains("gcal", logged);
        foreach (var secret in new[] { "sample-code-text", verifier, "sample-access", "sample-refresh", "sample-secret", State(_opened!) })
        {
            Assert.DoesNotContain(secret, logged);
        }
    }

    [Fact]
    public async Task SignIn_AfterwardsTheListenerIsClosed()
    {
        await RunAsync(Browser(o => "?state=" + Uri.EscapeDataString(State(o)) + "&code=c"));

        var port = new Uri(QueryOf(_opened!)["redirect_uri"]).Port;
        using var client = new TcpClient();
        await Assert.ThrowsAnyAsync<SocketException>(() => client.ConnectAsync(IPAddress.Loopback, port));
    }

    [Fact]
    public async Task SignIn_OtherPathsAndAnotherState_AreRefusedAndTheSignInWaitsForItsOwnAnswer()
    {
        await RunAsync(async opened =>
        {
            using var http = new HttpClient();
            var redirect = new Uri(QueryOf(opened)["redirect_uri"]);
            foreach (var url in new[]
            {
                new Uri(redirect, "/favicon.ico"),
                new Uri(redirect, "/?code=c"),
                new Uri(redirect, "/?state=other&code=wrong-code"),
                new Uri(redirect, "/?state=" + Uri.EscapeDataString(State(opened)) + "&code=right-code")
            })
            {
                var response = await http.GetAsync(url);
                _pages.Add((int)response.StatusCode + " " + await response.Content.ReadAsStringAsync());
            }
        });

        Assert.Equal(
            [
                "404 Not found.",
                "404 Not found.",
                "400 This answer does not belong to the sign-in in progress. You can close this tab.",
                "200 Signed in. You can close this tab."
            ],
            _pages);
        Assert.Contains("code=right-code", Assert.Single(_tokenHandler.Requests).Body);
    }

    [Fact]
    public async Task SignIn_AConnectionThatSendsNothing_DoesNotHoldUpTheAnswer()
    {
        using var idle = new TcpClient();
        var started = DateTime.UtcNow;

        await RunAsync(async opened =>
        {
            await idle.ConnectAsync(IPAddress.Loopback, new Uri(QueryOf(opened)["redirect_uri"]).Port);
            await Browser(o => "?state=" + Uri.EscapeDataString(State(o)) + "&code=c")(opened);
        });

        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(GoogleConstants.LoopbackReadSeconds));
        Assert.Equal(["200 Signed in. You can close this tab."], _pages);
    }

    [Fact]
    public async Task SignIn_Refused_ThrowsWithTheErrorAndSavesNothing()
    {
        var ex = await Assert.ThrowsAsync<GoogleTokenException>(() =>
            RunAsync(Browser(o => "?state=" + Uri.EscapeDataString(State(o)) + "&error=access_denied")));

        Assert.Equal("access_denied", ex.Error);
        Assert.Null(ex.StatusCode);
        Assert.Equal(["200 The sign-in did not finish. You can close this tab."], _pages);
        Assert.Empty(_tokenHandler.Requests);
        Assert.Null(Store().Load("gcal"));
    }

    [Fact]
    public async Task SignIn_TokenEndpointRefuses_ThrowsAndKeepsTheEarlierSignIn()
    {
        Store().Save("gcal", new GoogleToken { AccessToken = "earlier" });
        _tokenHandler = new FakeHttpHandler((_, _) => new FakeResponse(
            HttpStatusCode.BadRequest, """{"error":"invalid_grant","error_description":"Sample text."}"""));

        var ex = await Assert.ThrowsAsync<GoogleTokenException>(() =>
            RunAsync(Browser(o => "?state=" + Uri.EscapeDataString(State(o)) + "&code=c")));

        Assert.Equal("invalid_grant", ex.Error);
        Assert.Equal(400, ex.StatusCode);
        Assert.Equal("earlier", Store().Load("gcal")!.AccessToken);
    }

    [Fact]
    public async Task SignIn_TokenAnswerWithoutAnAccessToken_Throws()
    {
        _tokenHandler = new FakeHttpHandler((_, _) => FakeResponse.Ok("""{"token_type":"Bearer"}"""));

        await Assert.ThrowsAsync<GoogleTokenException>(() =>
            RunAsync(Browser(o => "?state=" + Uri.EscapeDataString(State(o)) + "&code=c")));

        Assert.Null(Store().Load("gcal"));
    }

    [Fact]
    public async Task SignIn_Cancelled_StopsListeningAndSavesNothing()
    {
        using var cts = new CancellationTokenSource();
        Uri? redirect = null;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunAsync(
            opened =>
            {
                redirect = new Uri(QueryOf(opened)["redirect_uri"]);
                cts.CancelAfter(100);
                return Task.CompletedTask;
            },
            cts.Token));

        Assert.Null(Store().Load("gcal"));
        using var client = new TcpClient();
        await Assert.ThrowsAnyAsync<SocketException>(() => client.ConnectAsync(IPAddress.Loopback, redirect!.Port));
    }

    [Fact]
    public async Task SignIn_NotFinishedInTime_SaysSoAndStopsListening()
    {
        Uri? redirect = null;

        var ex = await Assert.ThrowsAsync<PaddingConfigurationException>(() => RunAsync(
            opened =>
            {
                redirect = new Uri(QueryOf(opened)["redirect_uri"]);
                return Task.CompletedTask;
            },
            time: new HurriedTime()));

        Assert.Equal("The Google sign-in for 'gcal' was not finished within 10 minutes. Run: sign-in gcal", ex.Message);
        Assert.Null(Store().Load("gcal"));
        using var client = new TcpClient();
        await Assert.ThrowsAnyAsync<SocketException>(() => client.ConnectAsync(IPAddress.Loopback, redirect!.Port));
    }

    [Fact]
    public async Task SignIn_NoBrowser_Throws()
    {
        using var http = GoogleTokenClient.CreateHttpClient(_tokenHandler, _time, (_, _) => Task.CompletedTask, TimeSpan.FromSeconds(30));

        var ex = await Assert.ThrowsAsync<PaddingConfigurationException>(() =>
            SignIn().SignInAsync("gcal", _env.GetValueOrDefault, _ => false, http, _time, CancellationToken.None));

        Assert.Equal("Could not open a browser for the Google sign-in.", ex.Message);
    }

    [Theory]
    [InlineData(Constants.GoogleClientIdEnv)]
    [InlineData(Constants.GoogleClientSecretEnv)]
    public async Task SignIn_MissingAppValue_Throws(string name)
    {
        _env.Remove(name);
        var opened = false;
        using var http = GoogleTokenClient.CreateHttpClient(_tokenHandler, _time, (_, _) => Task.CompletedTask, TimeSpan.FromSeconds(30));

        var ex = await Assert.ThrowsAsync<PaddingConfigurationException>(() =>
            SignIn().SignInAsync("gcal", _env.GetValueOrDefault, _ => opened = true, http, _time, CancellationToken.None));

        Assert.Equal($"Environment variable {name} is not set.", ex.Message);
        Assert.False(opened);
    }

    [Theory]
    [InlineData("access_denied", "access_denied")]
    [InlineData("server_error", "server_error")]
    [InlineData("Access_Denied", "unknown")]
    [InlineData("<b>denied</b>", "unknown")]
    [InlineData("denied\r\nX: 1", "unknown")]
    [InlineData("access_denied\n", "unknown")]
    [InlineData("", "unknown")]
    public async Task SignIn_Refused_KeepsTheErrorOnlyWhenItIsAnOAuthErrorCode(string sent, string kept)
    {
        var ex = await Assert.ThrowsAsync<GoogleTokenException>(() =>
            RunAsync(Browser(o => "?state=" + Uri.EscapeDataString(State(o)) + "&error=" + Uri.EscapeDataString(sent))));

        Assert.Equal(kept, ex.Error);
    }

    [Fact]
    public void ErrorCode_LongOrMissing()
    {
        Assert.Equal(new string('a', 64), LoopbackRedirect.ErrorCode(new string('a', 64)));
        Assert.Equal("unknown", LoopbackRedirect.ErrorCode(new string('a', 65)));
        Assert.Equal("missing_code", LoopbackRedirect.ErrorCode(null));
    }

    [Fact]
    public async Task SignIn_NoCodeAndNoError_ThrowsMissingCode()
    {
        var ex = await Assert.ThrowsAsync<GoogleTokenException>(() =>
            RunAsync(Browser(o => "?state=" + Uri.EscapeDataString(State(o)))));

        Assert.Equal("missing_code", ex.Error);
    }

    [Fact]
    public async Task SignIn_HeadersSentInParts_TheBrowserGetsTheWholePage()
    {
        string? received = null;

        await RunAsync(async opened =>
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, new Uri(QueryOf(opened)["redirect_uri"]).Port);
            var stream = client.GetStream();
            var target = "/?state=" + Uri.EscapeDataString(State(opened)) + "&code=c";
            await stream.WriteAsync(Encoding.ASCII.GetBytes("GET " + target + " HTTP/1.1\r\nHost: 127.0.0.1\r\n"));
            await Task.Delay(100);
            await stream.WriteAsync(Encoding.ASCII.GetBytes("Accept: text/html\r\nUser-Agent: test\r\n\r\n"));
            using var reader = new StreamReader(stream, Encoding.UTF8);
            received = await reader.ReadToEndAsync();
        });

        Assert.NotNull(received);
        Assert.StartsWith("HTTP/1.1 200 OK\r\n", received);
        Assert.EndsWith("\r\n\r\nSigned in. You can close this tab.", received);
    }

    [Fact]
    public async Task SignIn_HeadersLongerThanTheLimit_AreNotAnsweredAndTheSignInWaits()
    {
        string? received = null;

        await RunAsync(async opened =>
        {
            using (var client = new TcpClient())
            {
                await client.ConnectAsync(IPAddress.Loopback, new Uri(QueryOf(opened)["redirect_uri"]).Port);
                var stream = client.GetStream();
                var target = "/?state=" + Uri.EscapeDataString(State(opened)) + "&code=early";
                try
                {
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(
                        "GET " + target + " HTTP/1.1\r\nX-Long: " + new string('a', GoogleConstants.LoopbackMaxRequestBytes) + "\r\n\r\n"));
                    using var reader = new StreamReader(stream, Encoding.UTF8);
                    received = await reader.ReadToEndAsync();
                }
                catch (IOException)
                {
                    received = string.Empty;
                }
            }
            await Browser(o => "?state=" + Uri.EscapeDataString(State(o)) + "&code=c")(opened);
        });

        Assert.Equal(string.Empty, received);
        Assert.Equal(["200 Signed in. You can close this tab."], _pages);
        Assert.Contains("code=c&", Assert.Single(_tokenHandler.Requests).Body);
    }

    [Fact]
    public async Task SignIn_MoreConnectionsThanTheLimit_ClosesTheExtraOnesAndStillTakesTheAnswer()
    {
        var idle = new List<TcpClient>();
        string? extraRead = null;

        try
        {
            await RunAsync(async opened =>
            {
                var port = new Uri(QueryOf(opened)["redirect_uri"]).Port;
                for (var i = 0; i < GoogleConstants.LoopbackMaxConnections; i++)
                {
                    var client = new TcpClient();
                    idle.Add(client);
                    await client.ConnectAsync(IPAddress.Loopback, port);
                }
                using (var extra = new TcpClient())
                {
                    await extra.ConnectAsync(IPAddress.Loopback, port);
                    using var read = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                    try
                    {
                        extraRead = await extra.GetStream().ReadAsync(new byte[16], read.Token) == 0 ? "closed" : "data";
                    }
                    catch (IOException)
                    {
                        extraRead = "closed";
                    }
                }
                foreach (var client in idle)
                {
                    client.Dispose();
                }
                for (var attempt = 0; ; attempt++)
                {
                    try
                    {
                        await Browser(o => "?state=" + Uri.EscapeDataString(State(o)) + "&code=c")(opened);
                        return;
                    }
                    catch (HttpRequestException) when (attempt < 100)
                    {
                        await Task.Delay(50);
                    }
                }
            });
        }
        finally
        {
            idle.ForEach(c => c.Dispose());
        }

        Assert.Equal("closed", extraRead);
        Assert.Equal(["200 Signed in. You can close this tab."], _pages);
        Assert.Single(_tokenHandler.Requests);
    }

    [Fact]
    public async Task SignIn_WithAddressOutput_PrintsTheAddressAndWaitsWhenNoBrowserOpens()
    {
        Task? visit = null;
        var output = new LineWriter(line =>
        {
            if (line.StartsWith("https://", StringComparison.Ordinal))
            {
                visit = Browser(o => "?state=" + Uri.EscapeDataString(State(o)) + "&code=c")(new Uri(line));
            }
        });
        using var http = GoogleTokenClient.CreateHttpClient(_tokenHandler, _time, (_, _) => Task.CompletedTask, TimeSpan.FromSeconds(30));

        await SignIn().SignInAsync("gcal", _env.GetValueOrDefault, _ => false, http, _time, CancellationToken.None, output);
        await visit!;

        var lines = output.ToString().Split(Environment.NewLine);
        Assert.Equal(
            "Opening your browser for the Google sign-in. If it doesn't open, open this address in a browser on this computer:",
            lines[0]);
        Assert.StartsWith("https://accounts.google.com/o/oauth2/v2/auth?", lines[1]);
        Assert.Equal("sample-id.apps.googleusercontent.com", QueryOf(new Uri(lines[1]))["client_id"]);
        Assert.DoesNotContain("sample-secret", output.ToString());
        Assert.DoesNotContain(_logger.Messages, m => m.Contains("accounts.google.com", StringComparison.Ordinal));
        Assert.Equal("sample-access", Store().Load("gcal")!.AccessToken);
    }

    // Calls onLine with each line written, after keeping it.
    private sealed class LineWriter(Action<string> onLine) : StringWriter
    {
        public override void WriteLine(string? value)
        {
            base.WriteLine(value);
            foreach (var line in (value ?? string.Empty).Split(Environment.NewLine))
            {
                onLine(line);
            }
        }
    }

    [Fact]
    public void AuthorizationUrl_EscapesEveryValue()
    {
        var url = GoogleSignIn.AuthorizationUrl("id&x=1", new Uri("http://127.0.0.1:5000/"), "challenge", "st ate");

        var query = QueryOf(url);
        Assert.Equal("id&x=1", query["client_id"]);
        Assert.Equal("st ate", query["state"]);
        Assert.Equal("http://127.0.0.1:5000/", query["redirect_uri"]);
    }
}
