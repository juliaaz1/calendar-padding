using System.Net;
using System.Text;
using CalendarPadding.Calendars.CalDav;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace CalendarPadding.Tests;

public sealed class CalDavReaderTests
{
    private static readonly DateTimeZone Zone = DateTimeZoneProviders.Tzdb["America/Chicago"];
    private static readonly Interval Window = new(Instant.FromUtc(2026, 12, 7, 0, 0), Instant.FromUtc(2026, 12, 14, 12, 30, 5));
    private static readonly Uri Url = new("https://caldav.example.com/calendars/sample/");
    private const HttpStatusCode MultiStatus = (HttpStatusCode)207;

    private static CalDavReader Create(FakeHttpHandler handler, ILogger<CalDavReader>? logger = null) =>
        new("personal", new HttpClient(handler), Url, "sample-user", "sample-pass", Zone, logger ?? NullLogger<CalDavReader>.Instance);

    private const string BrokenObject = "garbage";

    private static string GoodObject(string uid) =>
        string.Join("\r\n", "BEGIN:VCALENDAR", "VERSION:2.0", "PRODID:-//example.com//test//EN", "BEGIN:VEVENT",
            $"UID:{uid}@example.com", "DTSTAMP:20261101T000000Z", "DTSTART:20261209T150000Z", "DTEND:20261209T160000Z",
            "SUMMARY:Sample", "END:VEVENT", "END:VCALENDAR", "");

    private static string Multistatus(params string[] objects) =>
        "<D:multistatus xmlns:D=\"DAV:\" xmlns:C=\"urn:ietf:params:xml:ns:caldav\">" +
        string.Concat(objects.Select(o =>
            $"<D:response><D:href>/x.ics</D:href><D:propstat><D:prop><C:calendar-data>{o}</C:calendar-data></D:prop><D:status>HTTP/1.1 200 OK</D:status></D:propstat></D:response>")) +
        "</D:multistatus>";

    private static string Fixture() =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "caldav-report.xml"));

    [Fact]
    public async Task Read_SendsReportWithTimeRangeAndBasicAuth()
    {
        var handler = new FakeHttpHandler((_, _) => new FakeResponse(MultiStatus, Fixture()));
        var reader = Create(handler);

        await reader.ReadAsync(Window, CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal("REPORT", request.Method.Method);
        Assert.Equal(Url, request.Url);
        Assert.Equal("1", Assert.Single(request.Headers["Depth"]));
        var expected = Convert.ToBase64String(Encoding.UTF8.GetBytes("sample-user:sample-pass"));
        Assert.Equal("Basic " + expected, Assert.Single(request.Headers["Authorization"]));
        Assert.Contains("calendar-query", request.Body);
        Assert.Contains("name=\"VEVENT\"", request.Body);
        Assert.Contains("start=\"20261207T000000Z\"", request.Body);
        Assert.Contains("end=\"20261214T123005Z\"", request.Body);
    }

    [Fact]
    public async Task Read_ParsesEveryCalendarDataElement()
    {
        var handler = new FakeHttpHandler((_, _) => new FakeResponse(MultiStatus, Fixture()));
        var reader = Create(handler);

        var read = await reader.ReadAsync(Window, CancellationToken.None);
        var events = read.Events;

        Assert.False(read.Complete);
        Assert.Equal("personal", reader.Key);
        Assert.Equal(
            ["caldav-1@example.com", "caldav-2@example.com", "caldav-3@example.com"],
            events.Select(e => e.Id).Order().ToArray());
    }

    [Fact]
    public async Task Read_SkipsObjectThatFailsToParse()
    {
        var xml = Multistatus(GoodObject("caldav-1"), BrokenObject, GoodObject("caldav-3"));
        var handler = new FakeHttpHandler((_, _) => new FakeResponse(MultiStatus, xml));
        var logger = new CapturingLogger<CalDavReader>();
        var reader = Create(handler, logger);

        var read = await reader.ReadAsync(Window, CancellationToken.None);
        var events = read.Events;

        Assert.False(read.Complete);
        Assert.Equal(["caldav-1@example.com", "caldav-3@example.com"], events.Select(e => e.Id).Order().ToArray());
        Assert.Contains(logger.Messages, m => m.Contains("Skipped 1 unreadable"));
        Assert.DoesNotContain(logger.Messages, m => m.Contains(BrokenObject) || m.Contains("example.com"));
    }

    [Fact]
    public async Task Read_AllObjectsFail_Throws()
    {
        var xml = Multistatus(BrokenObject, BrokenObject);
        var handler = new FakeHttpHandler((_, _) => new FakeResponse(MultiStatus, xml));

        await Assert.ThrowsAsync<InvalidDataException>(() => Create(handler).ReadAsync(Window, CancellationToken.None));
    }

    [Fact]
    public async Task Read_EventWithGuest_IsMeeting()
    {
        var withGuest = GoodObject("caldav-1").Replace(
            "SUMMARY:Sample",
            "SUMMARY:Sample\r\nORGANIZER:mailto:owner@example.com\r\nATTENDEE:mailto:guest@example.com");
        var xml = Multistatus(withGuest, GoodObject("caldav-2"));
        var handler = new FakeHttpHandler((_, _) => new FakeResponse(MultiStatus, xml));

        var events = (await Create(handler).ReadAsync(Window, CancellationToken.None)).Events;

        Assert.True(events.Single(e => e.Id == "caldav-1@example.com").IsMeeting);
        Assert.False(events.Single(e => e.Id == "caldav-2@example.com").IsMeeting);
    }

    [Fact]
    public async Task Read_NonMultistatusRoot_Throws()
    {
        var handler = new FakeHttpHandler((_, _) => new FakeResponse(MultiStatus, "<html><body>login</body></html>"));

        await Assert.ThrowsAsync<InvalidDataException>(() => Create(handler).ReadAsync(Window, CancellationToken.None));
    }

    [Fact]
    public async Task Read_EmptyMultistatus_ReturnsEmptyAndWarns()
    {
        var handler = new FakeHttpHandler((_, _) => new FakeResponse(MultiStatus, Multistatus()));
        var logger = new CapturingLogger<CalDavReader>();

        Assert.Empty((await Create(handler, logger).ReadAsync(Window, CancellationToken.None)).Events);

        var warning = Assert.Single(logger.Messages, m => m.Contains("calendar collection"));
        Assert.Contains("personal", warning);
        Assert.DoesNotContain("example.com", warning);
    }

    [Fact]
    public async Task Read_EmptyMultistatusEveryPoll_WarnsOnce()
    {
        var handler = new FakeHttpHandler((_, _) => new FakeResponse(MultiStatus, Multistatus()));
        var logger = new CapturingLogger<CalDavReader>();
        var reader = Create(handler, logger);

        for (var i = 0; i < 3; i++)
        {
            Assert.Empty((await reader.ReadAsync(Window, CancellationToken.None)).Events);
        }

        Assert.Single(logger.Messages, m => m.Contains("calendar collection"));
        Assert.Equal(3, handler.Requests.Count);
    }

    [Fact]
    public async Task Read_OnlyNon200Propstats_ReturnsEmptyIncompleteReadWithoutCollectionWarning()
    {
        var xml = Multistatus(GoodObject("caldav-1")).Replace("200 OK", "404 Not Found");
        var handler = new FakeHttpHandler((_, _) => new FakeResponse(MultiStatus, xml));
        var logger = new CapturingLogger<CalDavReader>();

        var read = await Create(handler, logger).ReadAsync(Window, CancellationToken.None);

        Assert.Empty(read.Events);
        Assert.False(read.Complete);
        Assert.DoesNotContain(logger.Messages, m => m.Contains("calendar collection"));
    }

    [Theory]
    [InlineData("<C:calendar-data/>", "HTTP/1.1 403 Forbidden")]
    [InlineData("<C:calendar-data>  </C:calendar-data>", "HTTP/1.1 200 OK")]
    public async Task Read_ItemWithoutCalendarData_MakesReadIncomplete(string data, string status)
    {
        var missing = $"<D:response><D:href>/y.ics</D:href><D:propstat><D:prop>{data}</D:prop><D:status>{status}</D:status></D:propstat></D:response>";
        var xml = Multistatus(GoodObject("caldav-1")).Replace("</D:multistatus>", missing + "</D:multistatus>");
        var handler = new FakeHttpHandler((_, _) => new FakeResponse(MultiStatus, xml));
        var logger = new CapturingLogger<CalDavReader>();

        var read = await Create(handler, logger).ReadAsync(Window, CancellationToken.None);

        Assert.False(read.Complete);
        Assert.Equal("caldav-1@example.com", Assert.Single(read.Events).Id);
        Assert.Contains(logger.Messages, m => m.Contains("Skipped 1 CalDAV item"));
    }

    [Fact]
    public async Task Read_Unauthorized_Throws()
    {
        var handler = new FakeHttpHandler((_, _) => new FakeResponse(HttpStatusCode.Unauthorized, null));
        var reader = Create(handler);

        await Assert.ThrowsAsync<HttpRequestException>(() => reader.ReadAsync(Window, CancellationToken.None));
    }

    [Fact]
    public async Task Read_OkStatusInsteadOfMultiStatus_Throws()
    {
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(Fixture()));
        var reader = Create(handler);

        await Assert.ThrowsAsync<HttpRequestException>(() => reader.ReadAsync(Window, CancellationToken.None));
    }

    [Fact]
    public async Task Read_InvalidXml_Throws()
    {
        var handler = new FakeHttpHandler((_, _) => new FakeResponse(MultiStatus, "<not-xml"));
        var reader = Create(handler);

        await Assert.ThrowsAnyAsync<Exception>(() => reader.ReadAsync(Window, CancellationToken.None));
    }

    [Fact]
    public async Task Read_ObjectWithTooManyOccurrences_FailsTheRead()
    {
        var minutely = GoodObject("caldav-1").Replace("DTEND:20261209T160000Z", "DTEND:20261209T150100Z\r\nRRULE:FREQ=MINUTELY");
        var handler = new FakeHttpHandler((_, _) => new FakeResponse(MultiStatus, Multistatus(minutely, GoodObject("caldav-2"))));

        await Assert.ThrowsAsync<PaddingConfigurationException>(() => Create(handler).ReadAsync(Window, CancellationToken.None));
    }

    [Fact]
    public async Task Read_TooManyEventsAcrossObjects_FailsTheRead()
    {
        var hourly = GoodObject("caldav-1").Replace("DTEND:20261209T160000Z", "DTEND:20261209T153000Z\r\nRRULE:FREQ=HOURLY");
        var handler = new FakeHttpHandler((_, _) => new FakeResponse(MultiStatus, Multistatus(hourly, hourly.Replace("caldav-1", "caldav-2"))));
        var window = new Interval(Instant.FromUtc(2026, 12, 9, 0, 0), Instant.FromUtc(2026, 12, 9, 0, 0) + Duration.FromDays(150));

        await Assert.ThrowsAsync<PaddingConfigurationException>(() => Create(handler).ReadAsync(window, CancellationToken.None));
    }

    [Fact]
    public async Task Read_BodyOverLimit_Throws()
    {
        var xml = Multistatus(GoodObject("caldav-1")) + new string(' ', 20 * 1024 * 1024);
        var handler = new FakeHttpHandler((_, _) => new FakeResponse(MultiStatus, xml));

        await Assert.ThrowsAsync<PaddingConfigurationException>(() => Create(handler).ReadAsync(Window, CancellationToken.None));
    }

    [Theory]
    [InlineData("<D:response><D:href>/x.ics</D:href><D:status>HTTP/1.1 404 Not Found</D:status></D:response>")]
    [InlineData("<D:response><D:href>/cal/</D:href><D:status>HTTP/1.1 507 Insufficient Storage</D:status></D:response>")]
    [InlineData("<D:response><D:href>/cal/</D:href><D:propstat><D:prop/><D:status>HTTP/1.1 200 OK</D:status></D:propstat><D:status>HTTP/1.1 507 Insufficient Storage</D:status></D:response>")]
    public async Task Read_ResponseLevelFailureStatus_FailsTheRead(string failed)
    {
        var xml = Multistatus(GoodObject("caldav-1")).Replace("</D:multistatus>", failed + "</D:multistatus>");
        var handler = new FakeHttpHandler((_, _) => new FakeResponse(MultiStatus, xml));

        await Assert.ThrowsAsync<InvalidDataException>(() => Create(handler).ReadAsync(Window, CancellationToken.None));
    }

    [Fact]
    public async Task Read_ResponseLevelOkStatus_IsRead()
    {
        var xml = Multistatus(GoodObject("caldav-1")).Replace(
            "</D:multistatus>", "<D:response><D:href>/y.ics</D:href><D:status>HTTP/1.1 200 OK</D:status></D:response></D:multistatus>");
        var handler = new FakeHttpHandler((_, _) => new FakeResponse(MultiStatus, xml));

        Assert.Single((await Create(handler).ReadAsync(Window, CancellationToken.None)).Events);
    }

    [Fact]
    public async Task Read_OverrideInUnknownTimeZone_ReturnsIncompleteRead()
    {
        var series = IcsEventMapperTests.Calendar(IcsEventMapperTests.SeriesWithUnknownZoneOverride).Replace("&", "&amp;", StringComparison.Ordinal);
        var handler = new FakeHttpHandler((_, _) => new FakeResponse(MultiStatus, Multistatus(series, GoodObject("caldav-2"))));

        var read = await Create(handler).ReadAsync(Window, CancellationToken.None);

        Assert.False(read.Complete);
        Assert.Contains(read.Events, e => e.Id == "caldav-2@example.com");
        Assert.Contains(read.Events, e => e.Id.StartsWith("series-9@example.com", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Read_AsksForXml()
    {
        var handler = new FakeHttpHandler((_, _) => new FakeResponse(MultiStatus, Fixture()));

        await Create(handler).ReadAsync(Window, CancellationToken.None);

        Assert.Equal("application/xml", Assert.Single(Assert.Single(handler.Requests).Headers["Accept"]));
    }
}
