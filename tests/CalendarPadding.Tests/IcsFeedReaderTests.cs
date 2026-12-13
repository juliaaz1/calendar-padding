using System.Net;
using CalendarPadding.Calendars.Ics;
using Microsoft.Extensions.Logging.Abstractions;
using NodaTime;

namespace CalendarPadding.Tests;

public sealed class IcsFeedReaderTests
{
    private static readonly DateTimeZone Zone = DateTimeZoneProviders.Tzdb["America/Chicago"];
    private static readonly Interval Window = new(Instant.FromUtc(2026, 12, 7, 0, 0), Instant.FromUtc(2026, 12, 14, 0, 0));
    private const string Url = "https://calendar.example.com/feed/abc.ics";

    private static IcsFeedReader Create(FakeHttpHandler handler) =>
        new("personal", new HttpClient(handler), Url, Zone, NullLogger<IcsFeedReader>.Instance);

    [Fact]
    public async Task FeedReader_Success_MapsEvents()
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "cancelled.ics"));
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(text));
        var reader = Create(handler);

        var events = (await reader.ReadAsync(Window, CancellationToken.None)).Events;

        Assert.Equal("personal", reader.Key);
        Assert.Equal("kept-1@example.com", Assert.Single(events).Id);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal(Url, request.Url.ToString());
    }

    [Fact]
    public async Task FeedReader_HttpError_Throws()
    {
        var handler = new FakeHttpHandler((_, _) => new FakeResponse(HttpStatusCode.Forbidden, null));
        var reader = Create(handler);

        await Assert.ThrowsAsync<HttpRequestException>(() => reader.ReadAsync(Window, CancellationToken.None));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  \r\n ")]
    public async Task FeedReader_EmptyBody_Throws(string body)
    {
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(body));
        var reader = Create(handler);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadAsync(Window, CancellationToken.None));
        Assert.DoesNotContain("example.com", error.Message);
    }

    [Fact]
    public async Task FeedReader_BodyOverLimit_Throws()
    {
        var text = "BEGIN:VCALENDAR\r\n" + new string('X', (20 * 1024 * 1024) + 1);
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(text));

        var error = await Assert.ThrowsAsync<PaddingConfigurationException>(() => Create(handler).ReadAsync(Window, CancellationToken.None));
        Assert.Contains("20 MB", error.Message);
    }

    [Fact]
    public async Task FeedReader_OverrideInUnknownTimeZone_ReturnsIncompleteRead()
    {
        var text = IcsEventMapperTests.Calendar(IcsEventMapperTests.SeriesWithUnknownZoneOverride, IcsEventMapperTests.GoodEvent);
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(text));

        var read = await Create(handler).ReadAsync(Window, CancellationToken.None);

        Assert.False(read.Complete);
        Assert.Contains(read.Events, e => e.Id == "good-2@example.com");
        Assert.Contains(read.Events, e => e.Id.StartsWith("series-9@example.com", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FeedReader_AsksForCalendarText()
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "cancelled.ics"));
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(text));

        await Create(handler).ReadAsync(Window, CancellationToken.None);

        Assert.Equal("text/calendar", Assert.Single(Assert.Single(handler.Requests).Headers["Accept"]));
    }

    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    [Fact]
    public async Task FeedReader_WebPageWithOkStatus_SaysTheLinkGaveAWebPage()
    {
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(Fixture("sign-in-page.html")));

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => Create(handler).ReadAsync(Window, CancellationToken.None));

        Assert.Equal("The calendar link returned a web page instead of calendar data. Check the link in settings.", error.Message);
    }

    [Fact]
    public async Task FeedReader_ByteOrderMarkAndBlankLinesBeforeTheCalendar_AreRead()
    {
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok("﻿\r\n  \r\n" + Fixture("cancelled.ics")));

        var events = (await Create(handler).ReadAsync(Window, CancellationToken.None)).Events;

        Assert.Equal("kept-1@example.com", Assert.Single(events).Id);
    }

    [Fact]
    public async Task FeedReader_EventWithRawNewlineInDescription_SkipsOnlyThatEventAndReadIsIncomplete()
    {
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(Fixture("raw-newline.ics")));

        var read = await Create(handler).ReadAsync(Window, CancellationToken.None);

        Assert.False(read.Complete);
        Assert.DoesNotContain(read.Events, e => e.Id.StartsWith("broken-1", StringComparison.Ordinal));
        Assert.Equal(
            [
                Instant.FromUtc(2026, 12, 8, 3, 30),
                Instant.FromUtc(2026, 12, 10, 15, 0),
                Instant.FromUtc(2026, 12, 11, 17, 0),
                Instant.FromUtc(2026, 12, 12, 15, 0)
            ],
            read.Events.Select(e => e.Start).Order().ToArray());
    }
}
