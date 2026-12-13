using System.Net;
using CalendarPadding.Calendars.Graph;

namespace CalendarPadding.Tests;

public sealed class GraphClientTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 17, 0, 0, TimeSpan.Zero);

    private const string EmptyPage = """{ "value": [] }""";
    private const string Unavailable = """{ "error": { "code": "ServiceUnavailable", "message": "Try later." } }""";
    private static readonly string[] ReadPreferences = ["outlook.timezone=\"UTC\"", "IdType=\"ImmutableId\""];
    private static readonly string[] WritePreferences = ["IdType=\"ImmutableId\""];

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FakeTokenProvider(Func<Uri, string>? token = null) : IAccessTokenProvider
    {
        public IReadOnlyCollection<string> AllowedHosts { get; } = ["graph.microsoft.com"];

        public Task<string> GetAuthorizationTokenAsync(Uri uri, bool forceRefresh = false, CancellationToken ct = default) =>
            Task.FromResult(token?.Invoke(uri) ?? "test-token");
    }

    private sealed record ClientUnderTest(GraphClient Client, FakeHttpHandler Handler, List<TimeSpan> Delays);

    private static ClientUnderTest Create(Func<int, FakeResponse> respond, IAccessTokenProvider? tokens = null)
    {
        var count = 0;
        var handler = new FakeHttpHandler((_, _) => respond(++count));
        var delays = new List<TimeSpan>();
        var http = GraphClient.CreateHttpClient(
            tokens ?? new FakeTokenProvider(),
            handler,
            new FixedTime(Now),
            (wait, _) =>
            {
                delays.Add(wait);
                return Task.CompletedTask;
            },
            TimeSpan.FromSeconds(Constants.GraphAttemptTimeoutSeconds));
        return new ClientUnderTest(new GraphClient(http), handler, delays);
    }

    private static Task<EventCollectionResponse?> ReadPage(GraphClient client, string url = "me/calendarView") =>
        client.GetAsync(url, ReadPreferences, GraphJsonContext.Default.EventCollectionResponse, CancellationToken.None);

    private static Task Write(GraphClient client, string method) => method switch
    {
        "POST" => client.PostAsync(
            "me/events", new NewBlockBody { Subject = "Travel" }, GraphJsonContext.Default.NewBlockBody, WritePreferences, CancellationToken.None),
        "PATCH" => client.PatchAsync(
            "me/events/blk-1", new BlockChangeBody { Subject = "Travel" }, GraphJsonContext.Default.BlockChangeBody, WritePreferences, CancellationToken.None),
        _ => client.DeleteAsync("me/events/blk-1", CancellationToken.None)
    };

    private static string Header(RecordedRequest request, string name) => string.Join(",", request.Headers[name]);

    [Fact]
    public async Task Get_SendsJsonAcceptNoCacheRequestIdPreferAndBearerToken()
    {
        var (client, handler, _) = Create(_ => FakeResponse.Ok(EmptyPage));

        await ReadPage(client);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(new Uri("https://graph.microsoft.com/v1.0/me/calendarView"), request.Url);
        Assert.Equal("application/json", Header(request, "Accept"));
        Assert.Contains("no-store", Header(request, "Cache-Control"));
        Assert.Contains("no-cache", Header(request, "Cache-Control"));
        Assert.True(Guid.TryParse(Header(request, "client-request-id"), out _));
        Assert.Equal("calendar-padding", Header(request, "User-Agent"));
        Assert.Equal("Bearer test-token", Header(request, "Authorization"));
        Assert.Equal(ReadPreferences, request.Headers["Prefer"]);
    }

    [Fact]
    public async Task Get_AbsoluteLink_IsUsedAsGiven()
    {
        var (client, handler, _) = Create(_ => FakeResponse.Ok(EmptyPage));

        await ReadPage(client, "https://graph.microsoft.com/v1.0/me/calendarView?$skiptoken=p2");

        Assert.Equal("https://graph.microsoft.com/v1.0/me/calendarView?$skiptoken=p2", Assert.Single(handler.Requests).Url.ToString());
    }

    [Fact]
    public async Task Get_EmptyToken_SendsNoAuthorizationHeader()
    {
        var (client, handler, _) = Create(_ => FakeResponse.Ok(EmptyPage), new FakeTokenProvider(_ => string.Empty));

        await ReadPage(client);

        Assert.False(Assert.Single(handler.Requests).Headers.ContainsKey("Authorization"));
    }

    [Fact]
    public async Task Get_TokenFails_ThrowsThatErrorAndSendsNothing()
    {
        var (client, handler, _) = Create(
            _ => FakeResponse.Ok(EmptyPage),
            new FakeTokenProvider(_ => throw new PaddingConfigurationException("Run: sign-in work")));

        var ex = await Assert.ThrowsAsync<PaddingConfigurationException>(() => ReadPage(client));

        Assert.Equal("Run: sign-in work", ex.Message);
        Assert.Empty(handler.Requests);
    }

    private sealed class RefreshingTokenProvider : IAccessTokenProvider
    {
        public int Refreshes { get; private set; }

        public IReadOnlyCollection<string> AllowedHosts { get; } = ["graph.microsoft.com"];

        public Task<string> GetAuthorizationTokenAsync(Uri uri, bool forceRefresh = false, CancellationToken ct = default)
        {
            if (forceRefresh)
            {
                Refreshes++;
            }
            return Task.FromResult(Refreshes == 0 ? "cached-token" : $"fresh-token-{Refreshes}");
        }
    }

    private static readonly FakeResponse Unauthorized =
        new(HttpStatusCode.Unauthorized, """{ "error": { "code": "InvalidAuthenticationToken", "message": "Token expired." } }""");

    [Theory]
    [InlineData("GET")]
    [InlineData("POST")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task Unauthorized_IsSentOnceMoreWithAFreshToken(string method)
    {
        var tokens = new RefreshingTokenProvider();
        var (client, handler, _) = Create(count => count == 1 ? Unauthorized : FakeResponse.Ok("{}"), tokens);

        if (method == "GET")
        {
            await ReadPage(client);
        }
        else
        {
            await Write(client, method);
        }

        Assert.Equal(1, tokens.Refreshes);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("Bearer cached-token", Header(handler.Requests[0], "Authorization"));
        Assert.Equal("Bearer fresh-token-1", Header(handler.Requests[1], "Authorization"));
        Assert.Equal(handler.Requests[0].Body, handler.Requests[1].Body);
    }

    [Fact]
    public async Task Unauthorized_AgainWithAFreshToken_Throws()
    {
        var tokens = new RefreshingTokenProvider();
        var (client, handler, _) = Create(_ => Unauthorized, tokens);

        var ex = await Assert.ThrowsAsync<ODataError>(() => ReadPage(client));

        Assert.Equal(401, ex.ResponseStatusCode);
        Assert.Equal(1, tokens.Refreshes);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task Unauthorized_WithoutAToken_IsNotSentAgain()
    {
        var (client, handler, _) = Create(_ => Unauthorized, new FakeTokenProvider(_ => string.Empty));

        await Assert.ThrowsAsync<ODataError>(() => ReadPage(client));

        Assert.Single(handler.Requests);
    }

    private sealed class FailingRefreshTokenProvider : IAccessTokenProvider
    {
        public IReadOnlyCollection<string> AllowedHosts { get; } = ["graph.microsoft.com"];

        public Task<string> GetAuthorizationTokenAsync(Uri uri, bool forceRefresh = false, CancellationToken ct = default) =>
            forceRefresh ? throw new PaddingConfigurationException("Run: sign-in work") : Task.FromResult("cached-token");
    }

    private sealed class TrackedContent() : StringContent("{}")
    {
        public bool Disposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }

    [Fact]
    public async Task Unauthorized_RefreshFails_DisposesTheAnswerAndThrowsTheRefreshError()
    {
        var content = new TrackedContent();
        var client = new GraphClient(GraphClient.CreateHttpClient(
            new FailingRefreshTokenProvider(),
            new SlowHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = content })),
            new FixedTime(Now),
            (_, _) => Task.CompletedTask,
            AttemptTimeout));

        var ex = await Assert.ThrowsAsync<PaddingConfigurationException>(() => ReadPage(client));

        Assert.Equal("Run: sign-in work", ex.Message);
        Assert.True(content.Disposed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("5")]
    public async Task Get_EmptyOrNonObjectBody_ReturnsNoValue(string? body)
    {
        var (client, _, _) = Create(_ => new FakeResponse(HttpStatusCode.OK, body));

        Assert.Null(await ReadPage(client));
    }

    [Fact]
    public async Task Get_MalformedBody_Throws()
    {
        var (client, _, _) = Create(_ => FakeResponse.Ok("not json"));

        await Assert.ThrowsAnyAsync<System.Text.Json.JsonException>(() => ReadPage(client));
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    public async Task Get_RetryableStatus_WaitsRetryAfterSecondsThenSendsAgain(HttpStatusCode status)
    {
        var (client, handler, delays) = Create(n => n == 1
            ? new FakeResponse(status, Unavailable, "2")
            : FakeResponse.Ok(EmptyPage));

        var page = await ReadPage(client);

        Assert.NotNull(page);
        Assert.Equal([TimeSpan.FromSeconds(2)], delays);
        Assert.Equal(2, handler.Requests.Count);
        Assert.False(handler.Requests[0].Headers.ContainsKey("Retry-Attempt"));
        Assert.Equal("1", Header(handler.Requests[1], "Retry-Attempt"));
        Assert.Equal(Header(handler.Requests[0], "client-request-id"), Header(handler.Requests[1], "client-request-id"));
        Assert.Equal(handler.Requests[0].Url, handler.Requests[1].Url);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    public async Task Get_StillUnavailableWithoutRetryAfter_RetriesThreeTimesWithDoublingWaitsThenThrows(HttpStatusCode status)
    {
        var (client, handler, delays) = Create(_ => new FakeResponse(status, Unavailable));

        var ex = await Assert.ThrowsAsync<ODataError>(() => ReadPage(client));

        Assert.Equal((int)status, ex.ResponseStatusCode);
        Assert.Equal("ServiceUnavailable", ex.Error?.Code);
        Assert.Equal([TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(12)], delays);
        Assert.Equal(4, handler.Requests.Count);
        Assert.Equal(["1", "2", "3"], handler.Requests.Skip(1).Select(r => Header(r, "Retry-Attempt")));
    }

    [Theory]
    [InlineData("Mon, 07 Dec 2026 17:00:30 GMT", 30)]
    [InlineData("Mon, 07 Dec 2026 16:59:00 GMT", 0)]
    [InlineData("1000", 180)]
    [InlineData("0", 0)]
    [InlineData("soon", 3)]
    public async Task Get_RetryAfterDateOrLargeOrUnreadable_WaitsWithinLimits(string retryAfter, int seconds)
    {
        var (client, _, delays) = Create(n => n == 1
            ? new FakeResponse(HttpStatusCode.TooManyRequests, Unavailable, retryAfter)
            : FakeResponse.Ok(EmptyPage));

        await ReadPage(client);

        Assert.Equal([TimeSpan.FromSeconds(seconds)], delays);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task Get_OtherErrorStatus_IsNotRetried(HttpStatusCode status)
    {
        var (client, handler, delays) = Create(_ => new FakeResponse(status, Unavailable, "1"));

        var ex = await Assert.ThrowsAsync<ODataError>(() => ReadPage(client));

        Assert.Equal((int)status, ex.ResponseStatusCode);
        Assert.Single(handler.Requests);
        Assert.Empty(delays);
    }

    [Theory]
    [InlineData("POST", null)]
    [InlineData("POST", "0")]
    [InlineData("PATCH", null)]
    [InlineData("DELETE", null)]
    public async Task Write_TooManyRequests_SendsTheSameRequestAgain(string method, string? retryAfter)
    {
        var (client, handler, _) = Create(n => n == 1
            ? new FakeResponse(HttpStatusCode.TooManyRequests, Unavailable, retryAfter)
            : new FakeResponse(HttpStatusCode.Created, "{}"));

        await Write(client, method);

        Assert.Equal(2, handler.Requests.Count);
        Assert.All(handler.Requests, r => Assert.Equal(method, r.Method.Method));
        Assert.Equal(handler.Requests[0].Body, handler.Requests[1].Body);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task Write_ServiceUnavailableWithRetryAfter_SendsAgain(string method)
    {
        var (client, handler, delays) = Create(n => n == 1
            ? new FakeResponse(HttpStatusCode.ServiceUnavailable, Unavailable, "4")
            : new FakeResponse(HttpStatusCode.Created, "{}"));

        await Write(client, method);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal([TimeSpan.FromSeconds(4)], delays);
    }

    [Theory]
    [InlineData("POST", HttpStatusCode.ServiceUnavailable, null)]
    [InlineData("POST", HttpStatusCode.GatewayTimeout, null)]
    [InlineData("POST", HttpStatusCode.GatewayTimeout, "1")]
    [InlineData("PATCH", HttpStatusCode.ServiceUnavailable, null)]
    [InlineData("PATCH", HttpStatusCode.GatewayTimeout, "1")]
    [InlineData("DELETE", HttpStatusCode.ServiceUnavailable, null)]
    [InlineData("DELETE", HttpStatusCode.GatewayTimeout, "1")]
    public async Task Write_GatewayTimeoutOrUnavailableWithoutRetryAfter_IsSentOnceAndThrows(
        string method, HttpStatusCode status, string? retryAfter)
    {
        var (client, handler, delays) = Create(n => n == 1
            ? new FakeResponse(status, Unavailable, retryAfter)
            : new FakeResponse(HttpStatusCode.Created, "{}"));

        var ex = await Assert.ThrowsAsync<ODataError>(() => Write(client, method));

        Assert.Equal((int)status, ex.ResponseStatusCode);
        Assert.Single(handler.Requests);
        Assert.Empty(delays);
    }

    [Fact]
    public async Task Post_WritesPlainJsonBody()
    {
        string? contentType = null;
        var handler = new FakeHttpHandler((request, _) =>
        {
            contentType = request.Content?.Headers.ContentType?.ToString();
            return new FakeResponse(HttpStatusCode.Created, "{}");
        });
        var client = new GraphClient(new HttpClient(handler));

        await Write(client, "POST");

        var request = Assert.Single(handler.Requests);
        Assert.Equal("https://graph.microsoft.com/v1.0/me/events", request.Url.ToString());
        Assert.Equal(
            """{"@odata.type":"#microsoft.graph.event","isReminderOn":false,"subject":"Travel"}""",
            request.Body);
        Assert.Equal("application/json", contentType);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PATCH")]
    public async Task Write_MalformedResponseBody_Throws(string method)
    {
        var (client, _, _) = Create(_ => FakeResponse.Ok("<html>"));

        await Assert.ThrowsAnyAsync<System.Text.Json.JsonException>(() => Write(client, method));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("<html>Bad gateway</html>")]
    [InlineData("{}")]
    [InlineData("""{ "error": "x" }""")]
    public async Task Get_ErrorWithoutReadableBody_ThrowsODataErrorWithStatusOnly(string? body)
    {
        var (client, _, _) = Create(_ => new FakeResponse(HttpStatusCode.InternalServerError, body));

        var ex = await Assert.ThrowsAsync<ODataError>(() => ReadPage(client));

        Assert.Equal(500, ex.ResponseStatusCode);
        Assert.Null(ex.Error?.Code);
        Assert.Equal("ODataError 500", ErrorText.Describe(ex));
    }

    [Fact]
    public async Task Get_ErrorBody_GivesCodeAndMessage()
    {
        var (client, _, _) = Create(_ => new FakeResponse(
            HttpStatusCode.NotFound, """{ "error": { "code": "ErrorItemNotFound", "message": "Not found." } }"""));

        var ex = await Assert.ThrowsAsync<ODataError>(() => ReadPage(client));

        Assert.Equal(404, ex.ResponseStatusCode);
        Assert.Equal("ErrorItemNotFound", ex.Error?.Code);
        Assert.Equal("Not found.", ex.Error?.Message);
        Assert.DoesNotContain("Not found.", ex.Message);
    }

    [Fact]
    public async Task Get_BodyStreamedPastTheLimit_StopsReadingNearTheLimit()
    {
        var body = new CountingBodyStream(3 * Constants.MaxCalendarResponseBytes);
        var client = new GraphClient(GraphClient.CreateHttpClient(
            new FakeTokenProvider(),
            new StreamingBodyHandler(HttpStatusCode.OK, body),
            new FixedTime(Now),
            (_, _) => Task.CompletedTask,
            TimeSpan.FromSeconds(Constants.GraphAttemptTimeoutSeconds)));

        var error = await Assert.ThrowsAsync<PaddingConfigurationException>(() => ReadPage(client));

        Assert.Contains("20 MB", error.Message);
        Assert.True(body.Produced <= Constants.MaxCalendarResponseBytes + Constants.BytesPerMegabyte, $"Read {body.Produced} bytes.");
    }

    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(Constants.GraphAttemptTimeoutSeconds);

    // A clock that moves only when Advance is called. Its timers fire when Advance passes their due time.
    private sealed class ManualTime(DateTimeOffset start) : TimeProvider
    {
        private readonly Lock _gate = new();
        private readonly List<ManualTimer> _timers = [];
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow()
        {
            lock (_gate)
            {
                return _now;
            }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, callback, state);
            timer.Change(dueTime, period);
            return timer;
        }

        public void Advance(TimeSpan by)
        {
            List<ManualTimer> due;
            lock (_gate)
            {
                _now += by;
                due = _timers.Where(t => t.Due <= _now).ToList();
                _timers.RemoveAll(due.Contains);
            }
            foreach (var timer in due)
            {
                timer.Fire();
            }
        }

        private void Schedule(ManualTimer timer, TimeSpan dueTime)
        {
            lock (_gate)
            {
                _timers.Remove(timer);
                if (dueTime != Timeout.InfiniteTimeSpan)
                {
                    timer.Due = _now + dueTime;
                    _timers.Add(timer);
                }
            }
        }

        private void Unschedule(ManualTimer timer)
        {
            lock (_gate)
            {
                _timers.Remove(timer);
            }
        }

        private sealed class ManualTimer(ManualTime time, TimerCallback callback, object? state) : ITimer
        {
            public DateTimeOffset Due { get; set; }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                time.Schedule(this, dueTime);
                return true;
            }

            public void Fire() => callback(state);

            public void Dispose() => time.Unschedule(this);

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    private sealed class SlowHandler(Func<int, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        private int _count;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            respond(++_count, ct);
    }

    // A body that calls onRead when it starts to be read and then waits until the read is cancelled.
    private sealed class HangingContent(Action onRead) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context) =>
            SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(
            Stream stream, System.Net.TransportContext? context, CancellationToken cancellationToken)
        {
            onRead();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private static GraphClient CreateSlow(
        ManualTime time,
        Func<int, CancellationToken, Task<HttpResponseMessage>> respond,
        Func<TimeSpan, CancellationToken, Task>? delay = null) =>
        new(GraphClient.CreateHttpClient(
            new FakeTokenProvider(),
            new SlowHandler(respond),
            time,
            delay ?? ((_, _) => Task.CompletedTask),
            AttemptTimeout));

    private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };

    [Fact]
    public void Client_HasNoOverallTimeout()
    {
        using var http = GraphClient.CreateHttpClient(new FakeTokenProvider());

        Assert.Equal(Timeout.InfiniteTimeSpan, http.Timeout);
        Assert.Equal(100, Constants.GraphAttemptTimeoutSeconds);
    }

    [Fact]
    public async Task Get_RetryWaitLongerThanTheAttemptTimeout_StillSendsAgain()
    {
        var time = new ManualTime(Now);
        var client = CreateSlow(
            time,
            (count, _) => Task.FromResult(count == 1
                ? new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                : Json(HttpStatusCode.OK, EmptyPage)),
            (_, _) =>
            {
                time.Advance(AttemptTimeout * 3);
                return Task.CompletedTask;
            });

        var page = await ReadPage(client);

        Assert.NotNull(page);
    }

    [Fact]
    public async Task Get_AttemptWithoutAnAnswer_TimesOut()
    {
        var time = new ManualTime(Now);
        var client = CreateSlow(time, async (_, ct) =>
        {
            time.Advance(AttemptTimeout);
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var ex = await Assert.ThrowsAsync<TaskCanceledException>(() => ReadPage(client));

        Assert.IsType<TimeoutException>(ex.InnerException);
    }

    [Fact]
    public async Task Get_AttemptJustUnderTheTimeout_IsAnswered()
    {
        var time = new ManualTime(Now);
        var client = CreateSlow(time, (_, _) =>
        {
            time.Advance(AttemptTimeout - TimeSpan.FromTicks(1));
            return Task.FromResult(Json(HttpStatusCode.OK, EmptyPage));
        });

        var page = await ReadPage(client);

        Assert.NotNull(page);
    }

    [Fact]
    public async Task Get_BodyThatNeverEnds_TimesOut()
    {
        var time = new ManualTime(Now);
        var client = CreateSlow(time, (_, _) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new HangingContent(() => time.Advance(AttemptTimeout)) }));

        var ex = await Assert.ThrowsAsync<TaskCanceledException>(() => ReadPage(client));

        Assert.IsType<TimeoutException>(ex.InnerException);
    }

    [Fact]
    public async Task Get_CallerCancelsDuringTheRetryWait_StopsWithoutATimeout()
    {
        using var cts = new CancellationTokenSource();
        var client = CreateSlow(
            new ManualTime(Now),
            (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)),
            async (_, ct) =>
            {
                await cts.CancelAsync();
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            });

        var ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.GetAsync("me/calendarView", ReadPreferences, GraphJsonContext.Default.EventCollectionResponse, cts.Token));

        Assert.Equal(cts.Token, ex.CancellationToken);
        Assert.IsNotType<TimeoutException>(ex.InnerException);
    }

    [Fact]
    public async Task Get_CallerCancelsDuringAnAttempt_StopsWithoutATimeout()
    {
        using var cts = new CancellationTokenSource();
        var client = CreateSlow(new ManualTime(Now), async (_, ct) =>
        {
            await cts.CancelAsync();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.GetAsync("me/calendarView", ReadPreferences, GraphJsonContext.Default.EventCollectionResponse, cts.Token));

        Assert.IsNotType<TimeoutException>(ex.InnerException);
    }
}
