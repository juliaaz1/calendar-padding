using System.Net;
using System.Text.Json;
using CalendarPadding.Calendars.Graph;
using CalendarPadding.Planning;
using CalendarPadding.Settings;
using Microsoft.Extensions.Logging.Abstractions;
using NodaTime;

namespace CalendarPadding.Tests;

public sealed class GraphCalendarTests
{
    private static readonly DateTimeZone Zone = DateTimeZoneProviders.Tzdb["America/Chicago"];
    private static readonly Interval Window = new(Instant.FromUtc(2026, 12, 7, 0, 0), Instant.FromUtc(2026, 12, 14, 0, 0));

    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private sealed record CalendarUnderTest(GraphCalendar Calendar, FakeHttpHandler Handler);

    private static CalendarUnderTest Create(
        string key = Constants.WorkCalendarKey,
        Func<HttpRequestMessage, string?, FakeResponse>? respond = null,
        string? calendarId = null)
    {
        var handler = new FakeHttpHandler(respond ?? ((request, _) =>
            request.Method == HttpMethod.Get
                ? FakeResponse.Ok(request.RequestUri!.Query.Contains("skiptoken")
                    ? Fixture("graph-calendarview-page2.json")
                    : Fixture("graph-calendarview-page1.json"))
                : request.Method == HttpMethod.Delete || request.Method == HttpMethod.Patch
                    ? FakeResponse.NoContent()
                    : FakeResponse.Ok("{}")));
        var client = new GraphClient(new HttpClient(handler));
        var settings = new PaddingSettings { Zone = Zone };
        return new CalendarUnderTest(new GraphCalendar(key, client, settings, NullLogger<GraphCalendar>.Instance, calendarId), handler);
    }

    private static PlannedBlock Block() => new(
        new BlockTag("work", "evt-1", BlockSide.Before),
        Instant.FromUtc(2026, 12, 8, 14, 30),
        Instant.FromUtc(2026, 12, 8, 15, 0),
        "Travel");

    [Fact]
    public async Task ReadAsync_FollowsNextLink_ReturnsBothPages()
    {
        var (calendar, handler) = Create();

        var events = (await calendar.ReadAsync(Window, CancellationToken.None)).Events;

        Assert.Equal(["evt-1", "blk-1", "evt-2"], events.Select(e => e.Id));
        Assert.Equal(2, handler.Requests.Count);
        Assert.Contains("skiptoken=page2", handler.Requests[1].Url.Query);
        Assert.Equal(new BlockTag("work", "evt-1", BlockSide.Before), events[1].Tag);
        Assert.Null(events[0].Tag);
    }

    [Fact]
    public async Task ReadAsync_ReportsIncompleteOnlyForUnreadableEvents()
    {
        const string page = """{"value":[{"id":"broken","subject":"x","start":{"dateTime":"not a date","timeZone":"UTC"},"end":{"dateTime":"2026-12-09T10:00:00","timeZone":"UTC"}}]}""";
        var (fixture, _) = Create();
        var (broken, _) = Create(respond: (_, _) => FakeResponse.Ok(page));

        Assert.True((await fixture.ReadAsync(Window, CancellationToken.None)).Complete);
        Assert.False((await broken.ReadAsync(Window, CancellationToken.None)).Complete);
    }

    [Fact]
    public async Task ReadAsync_WithCalendarId_ReadsThatCalendarsView()
    {
        var (calendar, handler) = Create("out", calendarId: "cal-1");

        await calendar.ReadAsync(Window, CancellationToken.None);

        Assert.Contains("/calendars/cal-1/calendarView", handler.Requests[0].Url.AbsolutePath);
    }

    [Fact]
    public async Task ReadAsync_SendsSelectExpandAndPreferHeaders()
    {
        var (calendar, handler) = Create();

        await calendar.ReadAsync(Window, CancellationToken.None);

        foreach (var request in handler.Requests)
        {
            var prefer = string.Join(",", request.Headers["Prefer"]);
            Assert.Contains("outlook.timezone=\"UTC\"", prefer);
            Assert.Contains("IdType=\"ImmutableId\"", prefer);
        }
        var first = handler.Requests[0];
        Assert.Equal("/v1.0/me/calendarView", first.Url.AbsolutePath);
        var query = Uri.UnescapeDataString(first.Url.Query);
        Assert.Contains("startDateTime=2026-12-07T00:00:00Z&", query);
        Assert.Contains("endDateTime=2026-12-14T00:00:00Z&", query);
        Assert.Contains("$select=id,subject,start,end,isAllDay,showAs,categories,location,isCancelled,isOrganizer,attendees", query);
        Assert.Contains("$expand=singleValueExtendedProperties($filter=id eq 'String {870f3d85-0131-4c7e-b771-007c768861ae} Name CalendarPaddingBlock' or id eq 'String {870f3d85-0131-4c7e-b771-007c768861ae} Name CalendarPaddingOwner')", query);
        Assert.Contains("$top=200", query);
    }

    [Fact]
    public async Task FindBlocksAsync_FiltersByTheTagProperty_AndGivesOnlyThatTagInTheWindow()
    {
        var (calendar, handler) = Create();
        var tag = new BlockTag("work", "evt-1", BlockSide.Before);

        var found = await calendar.FindBlocksAsync(tag, Window, CancellationToken.None);
        var outside = await calendar.FindBlocksAsync(tag, new Interval(Window.End, Window.End + Duration.FromDays(1)), CancellationToken.None);

        Assert.Equal(["blk-1"], found.Events.Select(e => e.Id));
        Assert.True(found.Complete);
        Assert.Empty(outside.Events);
        var first = handler.Requests[0];
        Assert.Equal(HttpMethod.Get, first.Method);
        Assert.Equal("/v1.0/me/events", first.Url.AbsolutePath);
        var query = Uri.UnescapeDataString(first.Url.Query);
        Assert.Contains(
            "$filter=singleValueExtendedProperties/Any(ep: ep/id eq 'String {870f3d85-0131-4c7e-b771-007c768861ae} Name CalendarPaddingBlock' and ep/value eq 'v1|before|work|evt-1')&",
            query);
        Assert.Contains("$expand=singleValueExtendedProperties($filter=id eq 'String {870f3d85-0131-4c7e-b771-007c768861ae} Name CalendarPaddingBlock' or id eq 'String {870f3d85-0131-4c7e-b771-007c768861ae} Name CalendarPaddingOwner')", query);
        Assert.Contains("$top=200", query);
        Assert.Contains("skiptoken=page2", handler.Requests[1].Url.Query);
    }

    [Fact]
    public async Task FindBlocksAsync_UnreadableItem_IsIncomplete()
    {
        const string page = """
            {"value":[
              {"id":"bad","start":5,"end":{"dateTime":"2026-12-08T16:00:00","timeZone":"UTC"}}
            ]}
            """;
        var (calendar, _) = Create(respond: (_, _) => FakeResponse.Ok(page));

        var read = await calendar.FindBlocksAsync(new BlockTag("work", "evt-1", BlockSide.Before), Window, CancellationToken.None);

        Assert.Empty(read.Events);
        Assert.False(read.Complete);
    }

    [Fact]
    public async Task CreateBlockAsync_SendsBusyPrivateNoReminderWithProperty()
    {
        var (calendar, handler) = Create();

        await calendar.CreateBlockAsync(Block(), CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("/v1.0/me/events", request.Url.AbsolutePath);
        using var json = JsonDocument.Parse(request.Body!);
        var root = json.RootElement;
        Assert.Equal("Travel", root.GetProperty("subject").GetString());
        Assert.Equal("busy", root.GetProperty("showAs").GetString());
        Assert.Equal("private", root.GetProperty("sensitivity").GetString());
        Assert.False(root.GetProperty("isReminderOn").GetBoolean());
        Assert.Equal("UTC", root.GetProperty("start").GetProperty("timeZone").GetString());
        Assert.StartsWith("2026-12-08T14:30:00", root.GetProperty("start").GetProperty("dateTime").GetString());
        Assert.StartsWith("2026-12-08T15:00:00", root.GetProperty("end").GetProperty("dateTime").GetString());
        Assert.Equal("Padding", Assert.Single(root.GetProperty("categories").EnumerateArray()).GetString());
        var property = Assert.Single(root.GetProperty("singleValueExtendedProperties").EnumerateArray());
        Assert.Equal(Constants.BlockPropertyId, property.GetProperty("id").GetString());
        Assert.Equal("v1|before|work|evt-1", property.GetProperty("value").GetString());
        Assert.False(root.TryGetProperty("attendees", out _));
    }

    private const string OwnerPropertyJson =
        """{"id":"String {870f3d85-0131-4c7e-b771-007c768861ae} Name CalendarPaddingOwner","value":"AAMk/new="}""";

    [Fact]
    public async Task CreateBlockAsync_StampsTheNewEventWithItsOwnId()
    {
        var (calendar, handler) = Create(respond: (request, _) =>
            request.Method == HttpMethod.Post ? FakeResponse.Ok("""{"id":"AAMk/new="}""") : FakeResponse.NoContent());

        await calendar.CreateBlockAsync(Block(), CancellationToken.None);

        Assert.Equal([HttpMethod.Post, HttpMethod.Patch], handler.Requests.Select(r => r.Method));
        var stamp = handler.Requests[1];
        Assert.Equal("https://graph.microsoft.com/v1.0/me/events/AAMk%2Fnew%3D", stamp.Url.AbsoluteUri);
        Assert.Equal("""{"singleValueExtendedProperties":[""" + OwnerPropertyJson + "]}", stamp.Body);
        Assert.All(handler.Requests, r => Assert.Contains("IdType=\"ImmutableId\"", string.Join(",", r.Headers["Prefer"])));
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.BadRequest)]
    public async Task CreateBlockAsync_StampFails_StillSucceeds(HttpStatusCode status)
    {
        var (calendar, handler) = Create(respond: (request, _) =>
            request.Method == HttpMethod.Post ? FakeResponse.Ok("""{"id":"new-1"}""") : new FakeResponse(status, "{}"));

        await calendar.CreateBlockAsync(Block(), CancellationToken.None);

        Assert.Equal([HttpMethod.Post, HttpMethod.Patch], handler.Requests.Select(r => r.Method));
    }

    [Fact]
    public async Task CreateBlockAsync_ReplyWithoutId_SendsNoStamp()
    {
        var (calendar, handler) = Create();

        await calendar.CreateBlockAsync(Block(), CancellationToken.None);

        Assert.Equal(HttpMethod.Post, Assert.Single(handler.Requests).Method);
    }

    [Fact]
    public async Task MarkOwnAsync_PatchesOnlyTheOwnerProperty()
    {
        var (calendar, handler) = Create();

        await calendar.MarkOwnAsync("AAMk/new=", CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Patch, request.Method);
        Assert.Equal("https://graph.microsoft.com/v1.0/me/events/AAMk%2Fnew%3D", request.Url.AbsoluteUri);
        Assert.Equal("""{"singleValueExtendedProperties":[""" + OwnerPropertyJson + "]}", request.Body);
        Assert.Contains("IdType=\"ImmutableId\"", string.Join(",", request.Headers["Prefer"]));
    }

    [Fact]
    public async Task MarkOwnAsync_AlreadyDeleted_Succeeds()
    {
        var (calendar, handler) = Create(respond: (_, _) => new FakeResponse(
            HttpStatusCode.NotFound,
            """{"error":{"code":"ErrorItemNotFound","message":"The specified object was not found in the store."}}"""));

        await calendar.MarkOwnAsync("blk-1", CancellationToken.None);

        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task UpdateBlockAsync_SendsImmutableIdPreference()
    {
        var (calendar, handler) = Create();

        await calendar.UpdateBlockAsync("blk-1", Block(), CancellationToken.None);

        Assert.Contains("IdType=\"ImmutableId\"", string.Join(",", Assert.Single(handler.Requests).Headers["Prefer"]));
    }

    [Fact]
    public async Task UpdateBlockAsync_PatchesOnlySubjectStartEndShowAs()
    {
        var (calendar, handler) = Create();

        await calendar.UpdateBlockAsync("blk-1", Block(), CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Patch, request.Method);
        Assert.Equal("/v1.0/me/events/blk-1", request.Url.AbsolutePath);
        using var json = JsonDocument.Parse(request.Body!);
        Assert.Equal(["end", "showAs", "start", "subject"], json.RootElement.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal("2026-12-08T14:30:00", json.RootElement.GetProperty("start").GetProperty("dateTime").GetString());
        Assert.Equal("UTC", json.RootElement.GetProperty("start").GetProperty("timeZone").GetString());
        Assert.Equal("busy", json.RootElement.GetProperty("showAs").GetString());
    }

    [Fact]
    public async Task UpdateBlockAsync_AlreadyDeleted_Succeeds()
    {
        var (calendar, handler) = Create(respond: (_, _) => new FakeResponse(
            HttpStatusCode.NotFound,
            """{"error":{"code":"ErrorItemNotFound","message":"The specified object was not found in the store."}}"""));

        await calendar.UpdateBlockAsync("blk-1", Block(), CancellationToken.None);

        Assert.Equal(HttpMethod.Patch, Assert.Single(handler.Requests).Method);
    }

    [Fact]
    public async Task UpdateBlockAsync_OtherError_Throws()
    {
        var (calendar, _) = Create(respond: (_, _) => new FakeResponse(
            HttpStatusCode.Forbidden,
            """{"error":{"code":"ErrorAccessDenied","message":"Access is denied."}}"""));

        await Assert.ThrowsAsync<ODataError>(() => calendar.UpdateBlockAsync("blk-1", Block(), CancellationToken.None));
    }

    [Fact]
    public async Task DeleteBlockAsync_AlreadyDeleted_Succeeds()
    {
        var (calendar, handler) = Create(respond: (_, _) => new FakeResponse(
            HttpStatusCode.NotFound,
            """{"error":{"code":"ErrorItemNotFound","message":"The specified object was not found in the store."}}"""));

        await calendar.DeleteBlockAsync("blk-1", CancellationToken.None);

        Assert.Equal(HttpMethod.Delete, Assert.Single(handler.Requests).Method);
    }

    [Fact]
    public async Task DeleteBlockAsync_OtherError_Throws()
    {
        var (calendar, _) = Create(respond: (_, _) => new FakeResponse(
            HttpStatusCode.Forbidden,
            """{"error":{"code":"ErrorAccessDenied","message":"Access is denied."}}"""));

        await Assert.ThrowsAsync<ODataError>(() => calendar.DeleteBlockAsync("blk-1", CancellationToken.None));
    }

    [Fact]
    public async Task DeleteBlockAsync_DeletesById()
    {
        var (calendar, handler) = Create();

        await calendar.DeleteBlockAsync("blk-1", CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Delete, request.Method);
        Assert.Equal("/v1.0/me/events/blk-1", request.Url.AbsolutePath);
    }

    [Fact]
    public async Task WriteOnOutlookExtra_Throws()
    {
        var (calendar, handler) = Create("personal");

        await Assert.ThrowsAsync<InvalidOperationException>(() => calendar.CreateBlockAsync(Block(), CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => calendar.UpdateBlockAsync("x", Block(), CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => calendar.DeleteBlockAsync("x", CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => calendar.MarkOwnAsync("x", CancellationToken.None));
        Assert.Empty(handler.Requests);
    }

    private const string BlockPropertyJson =
        """{"id":"String {870f3d85-0131-4c7e-b771-007c768861ae} Name CalendarPaddingBlock","value":"v1|before|work|evt-1"}""";

    [Fact]
    public async Task ReadAsync_FirstPageUrl_MatchesTheGraphSdk()
    {
        var (calendar, handler) = Create();

        await calendar.ReadAsync(Window, CancellationToken.None);

        Assert.Equal(
            "https://graph.microsoft.com/v1.0/me/calendarView?endDateTime=2026-12-14T00%3A00%3A00Z&startDateTime=2026-12-07T00%3A00%3A00Z"
            + "&$expand=singleValueExtendedProperties%28%24filter%3Did%20eq%20%27String%20%7B870f3d85-0131-4c7e-b771-007c768861ae%7D%20Name%20CalendarPaddingBlock%27%20or%20id%20eq%20%27String%20%7B870f3d85-0131-4c7e-b771-007c768861ae%7D%20Name%20CalendarPaddingOwner%27%29"
            + "&$select=id%2Csubject%2Cstart%2Cend%2CisAllDay%2CshowAs%2Ccategories%2Clocation%2CisCancelled%2CisOrganizer%2Cattendees&$top=200",
            handler.Requests[0].Url.AbsoluteUri);
        Assert.Equal(
            "https://graph.microsoft.com/v1.0/me/calendarView?startDateTime=2026-12-07T00:00:00&endDateTime=2026-12-14T00:00:00&$skiptoken=page2",
            handler.Requests[1].Url.AbsoluteUri);
    }

    [Fact]
    public async Task ReadAsync_WithCalendarId_EscapesTheIdLikeTheGraphSdk()
    {
        var (calendar, handler) = Create("out", calendarId: "AA==/x+y");

        await calendar.ReadAsync(Window, CancellationToken.None);

        Assert.StartsWith(
            "https://graph.microsoft.com/v1.0/me/calendars/AA%3D%3D%2Fx%2By/calendarView?endDateTime=",
            handler.Requests[0].Url.AbsoluteUri);
    }

    [Theory]
    [InlineData("http://graph.microsoft.com/v1.0/me/calendarView?$skiptoken=page2")]
    [InlineData("https://example.com/v1.0/me/calendarView?$skiptoken=page2")]
    [InlineData("https://graph.microsoft.com.example.com/v1.0/me/calendarView?$skiptoken=page2")]
    [InlineData("/v1.0/me/calendarView?$skiptoken=page2")]
    [InlineData("page2")]
    public async Task ReadAsync_NextLinkOffGraph_ThrowsWithoutFollowingIt(string nextLink)
    {
        var page = $$"""{"@odata.nextLink":"{{nextLink}}","value":[]}""";
        var (calendar, handler) = Create(respond: (_, _) => FakeResponse.Ok(page));

        await Assert.ThrowsAsync<InvalidDataException>(() => calendar.ReadAsync(Window, CancellationToken.None));

        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData("\"start\":5")]
    [InlineData("\"start\":\"2026-12-08T15:00:00\"")]
    [InlineData("\"start\":{\"dateTime\":5,\"timeZone\":\"UTC\"}")]
    public async Task ReadAsync_EventWithUnreadableStart_IsSkippedAndTheReadIsIncomplete(string start)
    {
        var page = $$$"""
            {"value":[
              {"id":"bad",{{{start}}},"end":{"dateTime":"2026-12-08T16:00:00","timeZone":"UTC"},"organizer":"x"},
              {"id":"good","start":{"dateTime":"2026-12-08T17:00:00","timeZone":"UTC"},"end":{"dateTime":"2026-12-08T18:00:00","timeZone":"UTC"}}
            ]}
            """;
        var (calendar, _) = Create(respond: (_, _) => FakeResponse.Ok(page));

        var read = await calendar.ReadAsync(Window, CancellationToken.None);

        Assert.Equal(["good"], read.Events.Select(e => e.Id));
        Assert.False(read.Complete);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("5")]
    [InlineData("\"x\"")]
    public async Task ReadAsync_ItemThatIsNotAnEvent_MakesTheReadIncomplete(string item)
    {
        var page = "{\"value\":[" + item + "," + """{"id":"good","start":{"dateTime":"2026-12-08T17:00:00","timeZone":"UTC"},"end":{"dateTime":"2026-12-08T18:00:00","timeZone":"UTC"}}""" + "]}";
        var (calendar, _) = Create(respond: (_, _) => FakeResponse.Ok(page));

        var read = await calendar.ReadAsync(Window, CancellationToken.None);

        Assert.Equal(["good"], read.Events.Select(e => e.Id));
        Assert.False(read.Complete);
    }

    [Theory]
    [InlineData("""{"value":null}""")]
    [InlineData("""{"value":"x"}""")]
    [InlineData("""{"value":{}}""")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("")]
    public async Task ReadAsync_PageWithoutAnEventList_MakesTheReadIncomplete(string page)
    {
        var (calendar, _) = Create(respond: (_, _) => FakeResponse.Ok(page));

        var read = await calendar.ReadAsync(Window, CancellationToken.None);

        Assert.Empty(read.Events);
        Assert.False(read.Complete);
    }

    [Theory]
    [InlineData("5")]
    [InlineData("true")]
    [InlineData("{}")]
    [InlineData("[]")]
    public async Task ReadAsync_NextLinkThatIsNotText_MakesTheReadIncomplete(string nextLink)
    {
        var page = $$$"""{"@odata.nextLink":{{{nextLink}}},"value":[{"id":"e1","subject":"Sync","start":{"dateTime":"2026-12-08T15:00:00","timeZone":"UTC"},"end":{"dateTime":"2026-12-08T16:00:00","timeZone":"UTC"}}]}""";
        var (calendar, handler) = Create(respond: (_, _) => FakeResponse.Ok(page));

        var read = await calendar.ReadAsync(Window, CancellationToken.None);

        Assert.Single(handler.Requests);
        Assert.Equal("e1", Assert.Single(read.Events).Id);
        Assert.False(read.Complete);
    }

    [Fact]
    public async Task ReadAsync_NullNextLink_EndsTheRead()
    {
        const string page = """{"@odata.nextLink":null,"value":[]}""";
        var (calendar, handler) = Create(respond: (_, _) => FakeResponse.Ok(page));

        var read = await calendar.ReadAsync(Window, CancellationToken.None);

        Assert.Single(handler.Requests);
        Assert.True(read.Complete);
    }

    [Fact]
    public async Task ReadAsync_RepeatedNextLink_StopsAndMakesTheReadIncomplete()
    {
        const string page = """{"@odata.nextLink":"https://graph.microsoft.com/v1.0/me/calendarView?$skiptoken=same","value":[{"id":"e1","subject":"Sync","start":{"dateTime":"2026-12-08T15:00:00","timeZone":"UTC"},"end":{"dateTime":"2026-12-08T16:00:00","timeZone":"UTC"}}]}""";
        var (calendar, handler) = Create(respond: (_, _) => FakeResponse.Ok(page));

        var read = await calendar.ReadAsync(Window, CancellationToken.None);

        Assert.Equal(2, handler.Requests.Count);
        Assert.False(read.Complete);
        Assert.Equal(2, read.Events.Count);
    }

    [Fact]
    public async Task ReadAsync_MorePagesThanTheLimit_StopsAndMakesTheReadIncomplete()
    {
        var count = 0;
        var (calendar, handler) = Create(respond: (_, _) => FakeResponse.Ok(
            $$"""{"@odata.nextLink":"https://graph.microsoft.com/v1.0/me/calendarView?$skiptoken=p{{++count}}","value":[]}"""));

        var read = await calendar.ReadAsync(Window, CancellationToken.None);

        Assert.Equal(Constants.MaxPagesPerRead, handler.Requests.Count);
        Assert.Equal(1000, handler.Requests.Count);
        Assert.False(read.Complete);
    }

    [Fact]
    public async Task ReadAsync_ThirtyFullPages_AreAllReadAndTheReadIsComplete()
    {
        var count = 0;
        var (calendar, handler) = Create(respond: (_, _) =>
        {
            var page = ++count;
            var events = string.Join(",", Enumerable.Range(0, Constants.GraphPageSize).Select(i =>
                $$$"""{"id":"e{{{page}}}-{{{i}}}","subject":"Sync","start":{"dateTime":"2026-12-08T15:00:00","timeZone":"UTC"},"end":{"dateTime":"2026-12-08T16:00:00","timeZone":"UTC"}}"""));
            var next = page < 30 ? "\"@odata.nextLink\":\"https://graph.microsoft.com/v1.0/me/calendarView?$skiptoken=p" + page + "\"," : "";
            return FakeResponse.Ok("{" + next + "\"value\":[" + events + "]}");
        });

        var read = await calendar.ReadAsync(Window, CancellationToken.None);

        Assert.Equal(30, handler.Requests.Count);
        Assert.Equal(30 * Constants.GraphPageSize, read.Events.Count);
        Assert.True(read.Complete);
    }

    [Fact]
    public async Task CreateBlockAsync_BodyMatchesTheGraphSdk()
    {
        var (calendar, handler) = Create();

        await calendar.CreateBlockAsync(Block(), CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal("https://graph.microsoft.com/v1.0/me/events", request.Url.AbsoluteUri);
        Assert.Equal(
            """{"@odata.type":"#microsoft.graph.event","categories":["Padding"],"end":{"dateTime":"2026-12-08T15:00:00","timeZone":"UTC"},"isReminderOn":false,"sensitivity":"private","showAs":"busy","singleValueExtendedProperties":["""
            + BlockPropertyJson
            + """],"start":{"dateTime":"2026-12-08T14:30:00","timeZone":"UTC"},"subject":"Travel"}""",
            request.Body);
    }

    [Fact]
    public async Task UpdateBlockAsync_UrlAndBodyMatchTheGraphSdk()
    {
        var (calendar, handler) = Create();

        await calendar.UpdateBlockAsync("AAMk/a+b=", Block(), CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal("https://graph.microsoft.com/v1.0/me/events/AAMk%2Fa%2Bb%3D", request.Url.AbsoluteUri);
        Assert.Equal(
            """{"end":{"dateTime":"2026-12-08T15:00:00","timeZone":"UTC"},"showAs":"busy","start":{"dateTime":"2026-12-08T14:30:00","timeZone":"UTC"},"subject":"Travel"}""",
            request.Body);
    }

    [Fact]
    public async Task DeleteBlockAsync_EscapesTheIdLikeTheGraphSdk()
    {
        var (calendar, handler) = Create();

        await calendar.DeleteBlockAsync("AAMk/a+b=", CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal("https://graph.microsoft.com/v1.0/me/events/AAMk%2Fa%2Bb%3D", request.Url.AbsoluteUri);
        Assert.Null(request.Body);
    }
}
