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
    [InlineData(HttpStatusCode.Unauthorized, "HttpRequestException 401")]
    [InlineData(HttpStatusCode.NotFound, "HttpRequestException 404")]
    [InlineData(HttpStatusCode.Gone, "HttpRequestException 410")]
    public async Task FeedReader_HttpError_KeepsTheStatusInTheErrorText(HttpStatusCode status, string text)
    {
        var handler = new FakeHttpHandler((_, _) => new FakeResponse(status, null));

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => Create(handler).ReadAsync(Window, CancellationToken.None));

        Assert.Equal(text, ErrorText.Describe(error));
    }

    [Fact]
    public async Task FeedReader_EmptyBody_SaysTheLinkReturnedNothing()
    {
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(""));

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => Create(handler).ReadAsync(Window, CancellationToken.None));

        Assert.Equal("The calendar link returned nothing. Check the link in settings.", ErrorText.Describe(error));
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
    public async Task FeedReader_BodyStreamedPastTheLimit_StopsReadingAtTheLimit()
    {
        var body = new CountingBodyStream(3 * Constants.MaxCalendarResponseBytes);
        using var http = new HttpClient(new StreamingBodyHandler(HttpStatusCode.OK, body));
        var reader = new IcsFeedReader("personal", http, Url, Zone, NullLogger<IcsFeedReader>.Instance);

        var error = await Assert.ThrowsAsync<PaddingConfigurationException>(() => reader.ReadAsync(Window, CancellationToken.None));

        Assert.Contains("20 MB", error.Message);
        Assert.True(body.Produced <= Constants.MaxCalendarResponseBytes + Constants.HttpReadChunkBytes, $"Read {body.Produced} bytes.");
    }

    [Fact]
    public async Task FeedReader_BodyThatNeverEnds_TimesOut()
    {
        using var http = new HttpClient(new StreamingBodyHandler(HttpStatusCode.OK, new HangingBodyStream()))
        {
            Timeout = TimeSpan.FromMilliseconds(50)
        };
        var reader = new IcsFeedReader("personal", http, Url, Zone, NullLogger<IcsFeedReader>.Instance);

        var error = await Assert.ThrowsAsync<TaskCanceledException>(() => reader.ReadAsync(Window, CancellationToken.None));

        Assert.IsType<TimeoutException>(error.InnerException);
    }

    [Fact]
    public async Task FeedReader_RedirectToAnotherHttpsHost_IsFollowed()
    {
        var text = Fixture("cancelled.ics");
        var handler = new FakeHttpHandler((request, _) => request.RequestUri!.Host == "calendar.example.com"
            ? new FakeResponse(HttpStatusCode.Found, null, Location: "https://feeds.example.org/abc.ics")
            : FakeResponse.Ok(text));

        var events = (await Create(handler).ReadAsync(Window, CancellationToken.None)).Events;

        Assert.Equal("kept-1@example.com", Assert.Single(events).Id);
        Assert.Equal(
            ["https://calendar.example.com/feed/abc.ics", "https://feeds.example.org/abc.ics"],
            handler.Requests.Select(r => r.Url.ToString()).ToArray());
    }

    [Fact]
    public async Task FeedReader_RedirectToHttp_IsNotFollowed()
    {
        var handler = new FakeHttpHandler((_, _) => new FakeResponse(HttpStatusCode.MovedPermanently, null, Location: "http://calendar.example.com/feed/abc.ics"));

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => Create(handler).ReadAsync(Window, CancellationToken.None));

        Assert.Equal(HttpStatusCode.MovedPermanently, error.StatusCode);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task FeedReader_TooManyRedirects_Stops()
    {
        var count = 0;
        var handler = new FakeHttpHandler((_, _) => new FakeResponse(HttpStatusCode.TemporaryRedirect, null, Location: $"/feed/{++count}.ics"));

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => Create(handler).ReadAsync(Window, CancellationToken.None));

        Assert.Equal(HttpStatusCode.TemporaryRedirect, error.StatusCode);
        Assert.Equal(Constants.GraphMaxRedirects + 1, handler.Requests.Count);
        Assert.Equal("https://calendar.example.com/feed/1.ics", handler.Requests[1].Url.ToString());
    }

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

    private static string BrokenEventOn(string date, string extraLine = "") =>
        Fixture("raw-newline.ics")
            .Replace("DTSTART:20261209T150000Z", "DTSTART:" + date + "T150000Z")
            .Replace("DTEND:20261209T160000Z", "DTEND:" + date + "T160000Z" + extraLine);

    [Fact]
    public async Task FeedReader_OldEventWithRawNewline_LeavesTheReadComplete()
    {
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(BrokenEventOn("20190109")));

        var read = await Create(handler).ReadAsync(Window, CancellationToken.None);

        Assert.True(read.Complete);
        Assert.Equal(4, read.Events.Count);
    }

    [Fact]
    public async Task FeedReader_BrokenEventEndingJustBeforeTheWindow_MakesTheReadIncomplete()
    {
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(BrokenEventOn("20261206")));

        var read = await Create(handler).ReadAsync(Window, CancellationToken.None);

        Assert.False(read.Complete);
    }

    [Theory]
    [InlineData("\r\nRRULE:FREQ=WEEKLY")]
    [InlineData("\r\nRDATE:20261210T150000Z")]
    public async Task FeedReader_OldRepeatingEventWithRawNewline_MakesTheReadIncomplete(string repeat)
    {
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(BrokenEventOn("20190109", repeat)));

        var read = await Create(handler).ReadAsync(Window, CancellationToken.None);

        Assert.False(read.Complete);
    }

    [Fact]
    public async Task FeedReader_BrokenEventWithUnreadableStart_MakesTheReadIncomplete()
    {
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(BrokenEventOn("2019")));

        var read = await Create(handler).ReadAsync(Window, CancellationToken.None);

        Assert.False(read.Complete);
    }

    [Theory]
    [InlineData("\r\nRECURRENCE-ID:20261210T150000Z", false)]
    [InlineData("\r\nRECURRENCE-ID;TZID=America/Chicago:20261210T090000", false)]
    [InlineData("\r\nRECURRENCE-ID:soon", false)]
    [InlineData("\r\nRECURRENCE-ID:20190108T150000Z", true)]
    public async Task FeedReader_OldBrokenOverride_CountsWhenItsRecurrenceIdMayReachTheWindow(string recurrenceId, bool complete)
    {
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(BrokenEventOn("20190109", recurrenceId)));

        var read = await Create(handler).ReadAsync(Window, CancellationToken.None);

        Assert.Equal(complete, read.Complete);
    }

    [Fact]
    public async Task FeedReader_OldBrokenEventWithAnAlarm_LeavesTheReadComplete()
    {
        const string alarm = "\r\nBEGIN:VALARM\r\nTRIGGER:-PT15M\r\nDURATION:PT5M\r\nREPEAT:1\r\nACTION:DISPLAY\r\nEND:VALARM";
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(BrokenEventOn("20190109", alarm)));

        var read = await Create(handler).ReadAsync(Window, CancellationToken.None);

        Assert.True(read.Complete);
    }

    [Fact]
    public async Task FeedReader_OldBrokenEventRepeatingAfterAnAlarm_MakesTheReadIncomplete()
    {
        const string alarmThenRule = "\r\nBEGIN:VALARM\r\nTRIGGER:-PT15M\r\nACTION:DISPLAY\r\nEND:VALARM\r\nRRULE:FREQ=DAILY";
        var handler = new FakeHttpHandler((_, _) => FakeResponse.Ok(BrokenEventOn("20190109", alarmThenRule)));

        var read = await Create(handler).ReadAsync(Window, CancellationToken.None);

        Assert.False(read.Complete);
    }
}
