using System.Net;
using CalendarPadding.Calendars.Google;
using CalendarPadding.Planning;
using Microsoft.Extensions.Logging.Abstractions;
using NodaTime;

namespace CalendarPadding.Tests;

public sealed class GoogleCalendarReaderTests
{
    private static readonly DateTimeZone Zone = DateTimeZoneProviders.Tzdb["America/Chicago"];
    private static readonly Interval Window = new(Instant.FromUtc(2026, 12, 7, 0, 0), Instant.FromUtc(2026, 12, 14, 0, 0));

    private readonly GoogleSetup _setup = new();

    public GoogleCalendarReaderTests() => _setup.SaveFresh();

    private GoogleCalendarReader Create(FakeHttpHandler handler) =>
        new("gcal", _setup.Client(handler), "sample@example.com", Zone, NullLogger<GoogleCalendarReader>.Instance);

    private static string Fixture() =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "google-events.json"));

    private static string Timed(string id, string start, string end, string extra = "") =>
        $$"""{"id":"{{id}}","status":"confirmed","start":{"dateTime":"{{start}}"},"end":{"dateTime":"{{end}}"}{{extra}}}""";

    [Fact]
    public async Task Read_MapsTimedAllDayTransparentAndCancelled()
    {
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(Fixture()));

        var events = (await Create(handler).ReadAsync(Window, CancellationToken.None)).Events;

        Assert.Equal(["g-timed", "g-allday", "g-free"], events.Select(e => e.Id));
        Assert.All(events, e => Assert.Equal("gcal", e.CalendarKey));
        Assert.All(events, e => Assert.Empty(e.Categories));

        var timed = events[0];
        Assert.Equal(Instant.FromUtc(2026, 12, 9, 15, 0), timed.Start);
        Assert.Equal(Instant.FromUtc(2026, 12, 9, 16, 0), timed.End);
        Assert.False(timed.IsAllDay);
        Assert.Equal(ShowAs.Busy, timed.ShowAs);
        Assert.Equal("Sample dentist", timed.Title);
        Assert.Equal("Sample Clinic", timed.Location);

        var allDay = events[1];
        Assert.True(allDay.IsAllDay);
        Assert.Equal(Instant.FromUtc(2026, 12, 10, 6, 0), allDay.Start);
        Assert.Equal(Instant.FromUtc(2026, 12, 11, 6, 0), allDay.End);

        Assert.Equal(ShowAs.Free, events[2].ShowAs);
    }

    [Fact]
    public async Task Read_SendsWindowSingleEventsAndFields()
    {
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(Fixture()));

        await Create(handler).ReadAsync(Window, CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        var query = request.Url.Query;
        Assert.Contains("singleEvents=true", query);
        Assert.Contains("timeMin=2026-12-07T00%3A00%3A00Z", query);
        Assert.Contains("timeMax=2026-12-14T00%3A00%3A00Z", query);
        Assert.Contains("fields=", query);
        Assert.Contains("attendees(self,responseStatus,resource)", Uri.UnescapeDataString(query));
        Assert.Contains("organizer(self)", Uri.UnescapeDataString(query));
        Assert.Contains("sample%40example.com", request.Url.AbsolutePath + query, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("orderBy=startTime", query);
        Assert.Contains("maxResults=2500", query);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("https://www.googleapis.com/calendar/v3/calendars/sample%40example.com/events", request.Url.GetLeftPart(UriPartial.Path));
        Assert.Equal(["Bearer sample-access"], request.Headers["Authorization"]);
    }

    [Fact]
    public async Task Read_EventOwnerDeclined_IsFree()
    {
        const string page = """
            {"items":[
              {"id":"declined","status":"confirmed","start":{"dateTime":"2026-12-09T09:00:00Z"},"end":{"dateTime":"2026-12-09T10:00:00Z"},
               "attendees":[{"responseStatus":"accepted"},{"self":true,"responseStatus":"declined"}]},
              {"id":"accepted","status":"confirmed","start":{"dateTime":"2026-12-09T11:00:00Z"},"end":{"dateTime":"2026-12-09T12:00:00Z"},
               "attendees":[{"responseStatus":"declined"},{"self":true,"responseStatus":"accepted"}]}
            ]}
            """;
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(page));

        var events = (await Create(handler).ReadAsync(Window, CancellationToken.None)).Events;

        Assert.Equal(ShowAs.Free, events.Single(e => e.Id == "declined").ShowAs);
        Assert.Equal(ShowAs.Busy, events.Single(e => e.Id == "accepted").ShowAs);
    }

    [Fact]
    public async Task Read_SetsIsMeetingFromAttendees()
    {
        const string page = """
            {"items":[
              {"id":"with-guest","status":"confirmed","start":{"dateTime":"2026-12-09T09:00:00Z"},"end":{"dateTime":"2026-12-09T10:00:00Z"},
               "attendees":[{"self":true,"responseStatus":"accepted"},{"responseStatus":"needsAction"}]},
              {"id":"room-only","status":"confirmed","start":{"dateTime":"2026-12-09T11:00:00Z"},"end":{"dateTime":"2026-12-09T12:00:00Z"},
               "attendees":[{"self":true,"responseStatus":"accepted"},{"resource":true,"responseStatus":"accepted"}]},
              {"id":"invited","status":"confirmed","start":{"dateTime":"2026-12-09T13:00:00Z"},"end":{"dateTime":"2026-12-09T14:00:00Z"},
               "attendees":[{"responseStatus":"accepted"},{"self":true,"responseStatus":"tentative"}]},
              {"id":"alone","status":"confirmed","start":{"dateTime":"2026-12-09T15:00:00Z"},"end":{"dateTime":"2026-12-09T16:00:00Z"}},
              {"id":"own","status":"confirmed","start":{"dateTime":"2026-12-09T17:00:00Z"},"end":{"dateTime":"2026-12-09T18:00:00Z"},
               "organizer":{"email":"owner@example.com","self":true}},
              {"id":"hidden-guests","status":"confirmed","start":{"dateTime":"2026-12-09T19:00:00Z"},"end":{"dateTime":"2026-12-09T20:00:00Z"},
               "organizer":{"email":"host@example.com"}}
            ]}
            """;
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(page));

        var events = (await Create(handler).ReadAsync(Window, CancellationToken.None)).Events;

        Assert.False(events.Single(e => e.Id == "own").IsMeeting);
        Assert.True(events.Single(e => e.Id == "hidden-guests").IsMeeting);
        Assert.DoesNotContain("host@example.com", events.Single(e => e.Id == "hidden-guests").ToString());
        Assert.True(events.Single(e => e.Id == "with-guest").IsMeeting);
        Assert.False(events.Single(e => e.Id == "room-only").IsMeeting);
        Assert.True(events.Single(e => e.Id == "invited").IsMeeting);
        Assert.False(events.Single(e => e.Id == "alone").IsMeeting);
    }

    [Fact]
    public async Task Read_ReportsIncompleteForUnreadableEvents()
    {
        const string page = """{"items":[{"id":"a","status":"confirmed","start":{"dateTime":"2026-12-09T09:00:00Z"},"end":{"dateTime":"2026-12-09T10:00:00Z"}},{"id":"b","status":"confirmed","end":{"dateTime":"2026-12-09T12:00:00Z"}}]}""";
        var fixture = new FakeHttpHandler((_, _) => FakeResponse.Ok(Fixture()));
        var broken = new FakeHttpHandler((_, _) => FakeResponse.Ok(page));

        Assert.True((await Create(fixture).ReadAsync(Window, CancellationToken.None)).Complete);
        Assert.False((await Create(broken).ReadAsync(Window, CancellationToken.None)).Complete);
    }

    [Fact]
    public async Task Read_ValuesOfTheWrongKind_AreSkippedAsUnreadable()
    {
        var page = "{\"items\":[" + Timed("a", "2026-12-09T09:00:00Z", "2026-12-09T10:00:00Z") + ","
            + """{"id":"b","status":"confirmed","start":"2026-12-09T11:00:00Z","end":{"dateTime":"2026-12-09T12:00:00Z"}},"""
            + """{"id":7,"status":"confirmed","start":{"dateTime":"2026-12-09T13:00:00Z"},"end":{"dateTime":"2026-12-09T14:00:00Z"}},"""
            + "\"text\","
            + Timed("c", "2026-12-09T15:00:00Z", "2026-12-09T16:00:00Z", ""","attendees":"none","organizer":5,"transparency":true""")
            + "]}";
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(page));

        var read = await Create(handler).ReadAsync(Window, CancellationToken.None);

        Assert.Equal(["a", "c"], read.Events.Select(e => e.Id));
        Assert.Equal(ShowAs.Busy, read.Events[1].ShowAs);
        Assert.False(read.Events[1].IsMeeting);
        Assert.False(read.Complete);
    }

    [Fact]
    public async Task Read_TimeWithoutOffset_IsReadInTheEventZoneOrTheSettingsZone()
    {
        var page = "{\"items\":["
            + """{"id":"tokyo","status":"confirmed","start":{"dateTime":"2026-12-09T09:00:00","timeZone":"Asia/Tokyo"},"end":{"dateTime":"2026-12-09T10:00:00","timeZone":"Asia/Tokyo"}},"""
            + """{"id":"plain","status":"confirmed","start":{"dateTime":"2026-12-09T09:00:00"},"end":{"dateTime":"2026-12-09T10:00:00","timeZone":"Not/AZone"}},"""
            + """{"id":"offset","status":"confirmed","start":{"dateTime":"2026-12-09T09:00:00+01:00","timeZone":"Asia/Tokyo"},"end":{"dateTime":"2026-12-09T10:30:00.500+01:00"}}"""
            + "]}";
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(page));

        var events = (await Create(handler).ReadAsync(Window, CancellationToken.None)).Events;

        Assert.Equal(Instant.FromUtc(2026, 12, 9, 0, 0), events.Single(e => e.Id == "tokyo").Start);
        Assert.Equal(Instant.FromUtc(2026, 12, 9, 15, 0), events.Single(e => e.Id == "plain").Start);
        Assert.Equal(Instant.FromUtc(2026, 12, 9, 16, 0), events.Single(e => e.Id == "plain").End);
        Assert.Equal(Instant.FromUtc(2026, 12, 9, 8, 0), events.Single(e => e.Id == "offset").Start);
        Assert.Equal(Instant.FromUtc(2026, 12, 9, 9, 30).PlusNanoseconds(500_000_000), events.Single(e => e.Id == "offset").End);
    }

    [Fact]
    public async Task Read_FollowsPageToken()
    {
        const string page1 = """{"nextPageToken":"tok2","items":[{"id":"a","status":"confirmed","start":{"dateTime":"2026-12-09T09:00:00Z"},"end":{"dateTime":"2026-12-09T10:00:00Z"}}]}""";
        const string page2 = """{"items":[{"id":"b","status":"confirmed","start":{"dateTime":"2026-12-09T11:00:00Z"},"end":{"dateTime":"2026-12-09T12:00:00Z"}}]}""";
        var handler = new FakeHttpHandler((request, _) =>
            FakeResponse.Ok(request.RequestUri!.Query.Contains("pageToken=tok2") ? page2 : page1));

        var events = (await Create(handler).ReadAsync(Window, CancellationToken.None)).Events;

        Assert.Equal(["a", "b"], events.Select(e => e.Id));
        Assert.Equal(2, handler.Requests.Count);
        Assert.DoesNotContain("pageToken", handler.Requests[0].Url.Query);
    }

    [Fact]
    public async Task Read_PageTokenIsEscaped()
    {
        const string page1 = """{"nextPageToken":"a+b/c=","items":[]}""";
        var handler = new FakeHttpHandler((request, _) =>
            FakeResponse.Ok(request.RequestUri!.Query.Contains("pageToken=") ? "{}" : page1));

        await Create(handler).ReadAsync(Window, CancellationToken.None);

        Assert.Contains("pageToken=a%2Bb%2Fc%3D", handler.Requests[1].Url.Query);
    }

    [Fact]
    public async Task Read_MoreEventsThanTheLimit_Throws()
    {
        var items = Enumerable.Range(0, Constants.MaxOccurrencesPerRead + 1)
            .Select(i => Timed("e" + i, "2026-12-09T09:00:00Z", "2026-12-09T10:00:00Z"));
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok("{\"items\":[" + string.Join(",", items) + "]}"));

        var ex = await Assert.ThrowsAsync<PaddingConfigurationException>(() => Create(handler).ReadAsync(Window, CancellationToken.None));

        Assert.Contains("more than", ex.Message);
    }

    [Fact]
    public async Task Read_ServerError_Throws()
    {
        var handler = new FakeHttpHandler((_, _) => new FakeResponse(HttpStatusCode.InternalServerError, "{}"));

        var ex = await Assert.ThrowsAsync<GoogleApiError>(() => Create(handler).ReadAsync(Window, CancellationToken.None));

        Assert.Equal(500, ex.ResponseStatusCode);
    }

    [Fact]
    public async Task Read_ErrorBody_GivesTheReasonOnly()
    {
        const string body = """{"error":{"code":404,"message":"Sample Dentist not found","errors":[{"domain":"global","reason":"notFound","message":"Sample Dentist"}],"status":"NOT_FOUND"}}""";
        var handler = new FakeHttpHandler((_, _) => new FakeResponse(HttpStatusCode.NotFound, body));

        var ex = await Assert.ThrowsAsync<GoogleApiError>(() => Create(handler).ReadAsync(Window, CancellationToken.None));

        Assert.Equal("GoogleApiError 404 notFound", ErrorText.Describe(ex));
        Assert.DoesNotContain("Dentist", ex.Message);
    }

    [Fact]
    public async Task Read_Unavailable_IsRetriedAfterRetryAfter()
    {
        var count = 0;
        var handler = new FakeHttpHandler((_, _) => ++count == 1
            ? new FakeResponse(HttpStatusCode.ServiceUnavailable, "{}", "7")
            : FakeResponse.Ok(Fixture()));

        var read = await Create(handler).ReadAsync(Window, CancellationToken.None);

        Assert.Equal(3, read.Events.Count);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal([TimeSpan.FromSeconds(7)], _setup.Delays);
    }

    private static string ForbiddenBody(string reason) =>
        $$$"""{"error":{"code":403,"message":"Sample text","errors":[{"domain":"usageLimits","reason":"{{{reason}}}","message":"Sample text"}],"status":"PERMISSION_DENIED"}}""";

    [Theory]
    [InlineData("rateLimitExceeded")]
    [InlineData("userRateLimitExceeded")]
    public async Task Read_RateLimitForbidden_IsRetried(string reason)
    {
        var count = 0;
        var handler = new FakeHttpHandler((_, _) => ++count == 1
            ? new FakeResponse(HttpStatusCode.Forbidden, ForbiddenBody(reason))
            : FakeResponse.Ok(Fixture()));

        var read = await Create(handler).ReadAsync(Window, CancellationToken.None);

        Assert.Equal(3, read.Events.Count);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal([TimeSpan.FromSeconds(Constants.GraphRetryDelaySeconds)], _setup.Delays);
    }

    [Fact]
    public async Task Read_OtherForbidden_IsNotRetried()
    {
        var handler = new FakeHttpHandler((_, _) => new FakeResponse(HttpStatusCode.Forbidden, ForbiddenBody("forbidden")));

        var ex = await Assert.ThrowsAsync<GoogleApiError>(() => Create(handler).ReadAsync(Window, CancellationToken.None));

        Assert.Equal("forbidden", ex.Reason);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Read_FreshToken_IsUsedWithoutARefresh()
    {
        _setup.Time.Now = GoogleSetup.Now.AddMinutes(54);
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(Fixture()));

        await Create(handler).ReadAsync(Window, CancellationToken.None);

        Assert.Empty(_setup.TokenHandler.Requests);
        Assert.Equal(["Bearer sample-access"], Assert.Single(handler.Requests).Headers["Authorization"]);
    }

    [Fact]
    public async Task Read_TokenWithinFiveMinutesOfExpiry_IsRefreshedAndSaved()
    {
        _setup.Time.Now = GoogleSetup.Now.AddMinutes(55).AddSeconds(1);
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(Fixture()));

        await Create(handler).ReadAsync(Window, CancellationToken.None);

        var refresh = Assert.Single(_setup.TokenHandler.Requests);
        Assert.Equal(HttpMethod.Post, refresh.Method);
        Assert.Equal("https://oauth2.googleapis.com/token", refresh.Url.AbsoluteUri);
        Assert.Equal(
            "refresh_token=sample-refresh&grant_type=refresh_token&client_id=sample-id&client_secret=sample-secret",
            refresh.Body);
        Assert.Equal(["Bearer sample-new-access"], Assert.Single(handler.Requests).Headers["Authorization"]);
        var saved = _setup.Store.Load(GoogleSetup.CalendarKey)!;
        Assert.Equal("sample-new-access", saved.AccessToken);
        Assert.Equal("sample-refresh", saved.RefreshToken);
        Assert.Equal(3599, saved.ExpiresInSeconds);
        Assert.Equal(_setup.Time.Now.UtcDateTime, saved.IssuedAtUtc());
    }

    [Fact]
    public async Task Read_SignInSavedDuringTheRefresh_KeepsTheSignInAndDropsTheRefresh()
    {
        _setup.Time.Now = GoogleSetup.Now.AddMinutes(55).AddSeconds(1);
        _setup.TokenHandler = new FakeHttpHandler((_, _) =>
        {
            _setup.Save(new GoogleToken
            {
                AccessToken = "sample-signed-in-during",
                RefreshToken = "sample-new-refresh",
                ExpiresInSeconds = 3599,
                IssuedUtc = _setup.Time.Now.UtcDateTime
            });
            return FakeResponse.Ok("""{"access_token":"sample-new-access","expires_in":3599,"token_type":"Bearer"}""");
        });
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(Fixture()));

        await Create(handler).ReadAsync(Window, CancellationToken.None);

        var saved = _setup.Store.Load(GoogleSetup.CalendarKey)!;
        Assert.Equal("sample-signed-in-during", saved.AccessToken);
        Assert.Equal("sample-new-refresh", saved.RefreshToken);
        Assert.Equal(["Bearer sample-signed-in-during"], Assert.Single(handler.Requests).Headers["Authorization"]);
    }

    [Fact]
    public async Task Read_RefreshGivesANewRefreshToken_SavesIt()
    {
        _setup.Time.Now = GoogleSetup.Now.AddHours(2);
        _setup.TokenHandler = new FakeHttpHandler((_, _) => FakeResponse.Ok(
            """{"access_token":"sample-new-access","expires_in":3599,"refresh_token":"sample-new-refresh","token_type":"Bearer"}"""));

        await Create(new FakeHttpHandler((_, _) => FakeResponse.Ok(Fixture()))).ReadAsync(Window, CancellationToken.None);

        Assert.Equal("sample-new-refresh", _setup.Store.Load(GoogleSetup.CalendarKey)!.RefreshToken);
    }

    [Fact]
    public async Task Read_Unauthorized_RefreshesOnceAndSendsAgain()
    {
        var count = 0;
        var handler = new FakeHttpHandler((_, _) => ++count == 1
            ? new FakeResponse(HttpStatusCode.Unauthorized, "{}")
            : FakeResponse.Ok(Fixture()));
        var reader = Create(handler);

        var read = await reader.ReadAsync(Window, CancellationToken.None);
        await reader.ReadAsync(Window, CancellationToken.None);

        Assert.Equal(3, read.Events.Count);
        Assert.Single(_setup.TokenHandler.Requests);
        Assert.Equal(["Bearer sample-access"], handler.Requests[0].Headers["Authorization"]);
        Assert.Equal(["Bearer sample-new-access"], handler.Requests[1].Headers["Authorization"]);
        Assert.Equal(["Bearer sample-new-access"], handler.Requests[2].Headers["Authorization"]);
        Assert.Equal("sample-new-access", _setup.Store.Load(GoogleSetup.CalendarKey)!.AccessToken);
    }

    [Fact]
    public async Task Read_UnauthorizedAfterTheRefresh_Throws()
    {
        var handler = new FakeHttpHandler((_, _) => new FakeResponse(HttpStatusCode.Unauthorized, "{}"));

        var ex = await Assert.ThrowsAsync<GoogleApiError>(() => Create(handler).ReadAsync(Window, CancellationToken.None));

        Assert.Equal(401, ex.ResponseStatusCode);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Single(_setup.TokenHandler.Requests);
    }

    [Fact]
    public async Task Read_NoStoredToken_ThrowsAskingForSignIn()
    {
        _setup.Store.Delete(GoogleSetup.CalendarKey);
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(Fixture()));

        var ex = await Assert.ThrowsAsync<PaddingConfigurationException>(() => Create(handler).ReadAsync(Window, CancellationToken.None));

        Assert.Contains("sign-in gcal", ex.Message);
        Assert.Equal("No cached sign-in for 'gcal'. Run: sign-in gcal", ex.Message);
        Assert.Equal(SignInFailure.Missing, ex.SignIn);
        Assert.Equal("gcal", ex.Calendar);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Read_RefreshTokenRejected_ThrowsAskingForSignIn()
    {
        _setup.Save(new GoogleToken
        {
            AccessToken = "sample-old-access",
            RefreshToken = "sample-refresh",
            ExpiresInSeconds = 3600,
            IssuedUtc = GoogleSetup.Now.UtcDateTime.AddHours(-2)
        });
        _setup.TokenHandler = new FakeHttpHandler((_, _) => new FakeResponse(
            HttpStatusCode.BadRequest,
            """{"error":"invalid_grant","error_description":"Token has been expired or revoked."}"""));
        var calendarHandler = new FakeHttpHandler((_, _) => FakeResponse.Ok(Fixture()));

        var ex = await Assert.ThrowsAsync<PaddingConfigurationException>(() => Create(calendarHandler).ReadAsync(Window, CancellationToken.None));

        Assert.Contains("sign-in gcal", ex.Message);
        Assert.Equal(string.Format(Constants.GoogleSignInRejectedFormat, "gcal"), ex.Message);
        Assert.Equal(SignInFailure.Expired, ex.SignIn);
        Assert.Equal("gcal", ex.Calendar);
        Assert.Single(_setup.TokenHandler.Requests);
        Assert.Empty(calendarHandler.Requests);
        Assert.Equal("sample-old-access", _setup.Store.Load(GoogleSetup.CalendarKey)!.AccessToken);
    }

    [Fact]
    public async Task Read_ExpiredTokenWithoutRefreshToken_ThrowsAskingForSignIn()
    {
        _setup.Save(new GoogleToken { AccessToken = "sample-old-access", ExpiresInSeconds = 3600, IssuedUtc = GoogleSetup.Now.UtcDateTime.AddHours(-2) });
        var calendarHandler = new FakeHttpHandler((_, _) => FakeResponse.Ok(Fixture()));

        var ex = await Assert.ThrowsAsync<PaddingConfigurationException>(() => Create(calendarHandler).ReadAsync(Window, CancellationToken.None));

        Assert.Equal(SignInFailure.Expired, ex.SignIn);
        Assert.Empty(_setup.TokenHandler.Requests);
        Assert.Empty(calendarHandler.Requests);
    }

    [Fact]
    public async Task Read_RefreshFailsForAnotherReason_GivesTheTokenError()
    {
        _setup.Time.Now = GoogleSetup.Now.AddHours(2);
        _setup.TokenHandler = new FakeHttpHandler((_, _) => new FakeResponse(
            HttpStatusCode.Unauthorized, """{"error":"invalid_client","error_description":"Sample client text."}"""));

        var ex = await Assert.ThrowsAsync<GoogleTokenException>(() =>
            Create(new FakeHttpHandler((_, _) => FakeResponse.Ok(Fixture()))).ReadAsync(Window, CancellationToken.None));

        Assert.Equal("invalid_client", ex.Error);
        Assert.Equal("GoogleTokenException 401 invalid_client", ErrorText.Describe(ex));
    }

    [Fact]
    public async Task AuthHandler_SendsTheTokenOnlyToTheCalendarHostOverHttps()
    {
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok("{}"));
        using var http = _setup.Client(handler);

        await http.GetAsync("https://example.com/calendar/v3/x");
        await http.GetAsync("http://www.googleapis.com/calendar/v3/x");
        await http.GetAsync("https://www.googleapis.com/calendar/v3/x");

        Assert.False(handler.Requests[0].Headers.ContainsKey("Authorization"));
        Assert.False(handler.Requests[1].Headers.ContainsKey("Authorization"));
        Assert.True(handler.Requests[2].Headers.ContainsKey("Authorization"));
    }

    [Fact]
    public async Task Read_RefreshTokenRejected_ThenANewSignInIsSaved_NextReadUsesItWithoutARestart()
    {
        _setup.Time.Now = GoogleSetup.Now.AddHours(2);
        _setup.TokenHandler = new FakeHttpHandler((_, _) => new FakeResponse(
            HttpStatusCode.BadRequest, """{"error":"invalid_grant","error_description":"Token has been expired or revoked."}"""));
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(Fixture()));
        var reader = Create(handler);
        var first = await Assert.ThrowsAsync<PaddingConfigurationException>(() => reader.ReadAsync(Window, CancellationToken.None));
        Assert.Equal(SignInFailure.Expired, first.SignIn);

        _setup.Save(new GoogleToken
        {
            AccessToken = "sample-signed-in-again",
            RefreshToken = "sample-new-refresh",
            ExpiresInSeconds = 3599,
            IssuedUtc = _setup.Time.Now.UtcDateTime
        });
        var read = await reader.ReadAsync(Window, CancellationToken.None);

        Assert.Equal(3, read.Events.Count);
        Assert.Single(_setup.TokenHandler.Requests);
        Assert.Equal(["Bearer sample-signed-in-again"], Assert.Single(handler.Requests).Headers["Authorization"]);
    }

    [Fact]
    public async Task Read_RefreshTokenRejected_NoNewSignIn_EachReadTriesTheSavedSignInAgain()
    {
        _setup.Time.Now = GoogleSetup.Now.AddHours(2);
        _setup.TokenHandler = new FakeHttpHandler((_, _) => new FakeResponse(
            HttpStatusCode.BadRequest, """{"error":"invalid_grant"}"""));
        var reader = Create(new FakeHttpHandler((_, _) => FakeResponse.Ok(Fixture())));

        await Assert.ThrowsAsync<PaddingConfigurationException>(() => reader.ReadAsync(Window, CancellationToken.None));
        var again = await Assert.ThrowsAsync<PaddingConfigurationException>(() => reader.ReadAsync(Window, CancellationToken.None));

        Assert.Equal(SignInFailure.Expired, again.SignIn);
        Assert.Equal(2, _setup.TokenHandler.Requests.Count);
        Assert.Equal("sample-access", _setup.Store.Load(GoogleSetup.CalendarKey)!.AccessToken);
    }

    [Fact]
    public async Task Read_TokenNeedsRefresh_ANewerSavedToken_IsUsedInsteadOfARefresh()
    {
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(Fixture()));
        var reader = Create(handler);
        await reader.ReadAsync(Window, CancellationToken.None);
        _setup.Time.Now = GoogleSetup.Now.AddMinutes(30);
        _setup.Save(new GoogleToken
        {
            AccessToken = "sample-saved-elsewhere",
            RefreshToken = "sample-refresh",
            ExpiresInSeconds = 3599,
            IssuedUtc = _setup.Time.Now.UtcDateTime
        });
        _setup.Time.Now = GoogleSetup.Now.AddMinutes(58);

        await reader.ReadAsync(Window, CancellationToken.None);

        Assert.Empty(_setup.TokenHandler.Requests);
        Assert.Equal(["Bearer sample-saved-elsewhere"], handler.Requests[1].Headers["Authorization"]);
    }

    [Fact]
    public async Task Read_RepeatedPageToken_StopsAndMakesTheReadIncomplete()
    {
        var page = "{\"nextPageToken\":\"same\",\"items\":[" + Timed("a", "2026-12-09T09:00:00Z", "2026-12-09T10:00:00Z") + "]}";
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(page));

        var read = await Create(handler).ReadAsync(Window, CancellationToken.None);

        Assert.Equal(2, handler.Requests.Count);
        Assert.False(read.Complete);
    }

    [Fact]
    public async Task Read_MorePagesThanTheLimit_StopsAndMakesTheReadIncomplete()
    {
        var count = 0;
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok("{\"nextPageToken\":\"p" + ++count + "\",\"items\":[]}"));

        var read = await Create(handler).ReadAsync(Window, CancellationToken.None);

        Assert.Equal(Constants.MaxPagesPerRead, handler.Requests.Count);
        Assert.Equal(1000, handler.Requests.Count);
        Assert.False(read.Complete);
    }

    [Fact]
    public async Task Read_ManyShortAndEmptyPages_AreAllReadAndTheReadIsComplete()
    {
        var count = 0;
        var handler = new FakeHttpHandler((_, _) =>
        {
            var page = ++count;
            var items = page % 2 == 0 ? "" : Timed("e" + page, "2026-12-09T09:00:00Z", "2026-12-09T10:00:00Z");
            var next = page < 60 ? "\"nextPageToken\":\"p" + page + "\"," : "";
            return FakeResponse.Ok("{" + next + "\"items\":[" + items + "]}");
        });

        var read = await Create(handler).ReadAsync(Window, CancellationToken.None);

        Assert.Equal(60, handler.Requests.Count);
        Assert.Equal(30, read.Events.Count);
        Assert.True(read.Complete);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    public async Task Read_TemporaryError_IsRetried(HttpStatusCode status)
    {
        var count = 0;
        var handler = new FakeHttpHandler((_, _) => ++count == 1 ? new FakeResponse(status, "{}") : FakeResponse.Ok(Fixture()));

        var read = await Create(handler).ReadAsync(Window, CancellationToken.None);

        Assert.Equal(3, read.Events.Count);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal([TimeSpan.FromSeconds(Constants.GraphRetryDelaySeconds)], _setup.Delays);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task Read_OtherError_IsNotRetried(HttpStatusCode status)
    {
        var handler = new FakeHttpHandler((_, _) => new FakeResponse(status, "{}"));

        await Assert.ThrowsAsync<GoogleApiError>(() => Create(handler).ReadAsync(Window, CancellationToken.None));

        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Refresh_ServerError_IsNotRetriedForThePost()
    {
        _setup.Time.Now = GoogleSetup.Now.AddHours(2);
        _setup.TokenHandler = new FakeHttpHandler((_, _) => new FakeResponse(HttpStatusCode.InternalServerError, "{}"));

        await Assert.ThrowsAsync<GoogleTokenException>(() =>
            Create(new FakeHttpHandler((_, _) => FakeResponse.Ok(Fixture()))).ReadAsync(Window, CancellationToken.None));

        Assert.Single(_setup.TokenHandler.Requests);
    }
}
