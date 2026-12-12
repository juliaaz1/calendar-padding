using CalendarPadding.Calendars;
using CalendarPadding.Planning;
using NodaTime;
using NodaTime.Testing;

namespace CalendarPadding.Tests;

public sealed class ThrottledCalendarReaderTests
{
    private static readonly Instant Now = Instant.FromUtc(2026, 12, 11, 9, 0);
    private readonly FakeClock _clock = new(Now);
    private readonly CountingReader _inner = new();

    private static readonly Duration[] Waits =
        [Duration.FromMinutes(1), Duration.FromMinutes(2), Duration.FromMinutes(4), Duration.FromMinutes(8), Duration.FromMinutes(15)];

    private ThrottledCalendarReader Reader() => new(_inner, Duration.FromMinutes(15), Waits, _clock);

    private static Interval Window(Instant now) => new(now - Duration.FromDays(1), now + Duration.FromDays(30));

    private static CalendarEvent Event(string id, Instant start) =>
        new("feed", id, start, start + Duration.FromHours(1), false, ShowAs.Busy, "Holiday", [], null, null);

    [Fact]
    public async Task ReadsAgainOnlyAfterTheInterval()
    {
        var reader = Reader();

        await reader.ReadAsync(Window(_clock.GetCurrentInstant()), CancellationToken.None);
        _clock.Advance(Duration.FromMinutes(14));
        await reader.ReadAsync(Window(_clock.GetCurrentInstant()), CancellationToken.None);
        _clock.Advance(Duration.FromMinutes(1));
        await reader.ReadAsync(Window(_clock.GetCurrentInstant()), CancellationToken.None);

        Assert.Equal(2, _inner.Reads);
        Assert.Equal("feed", reader.Key);
    }

    [Fact]
    public async Task BetweenReads_GivesTheLastReadInTheNewWindow()
    {
        _inner.Events = [Event("old", Now - Duration.FromHours(23)), Event("soon", Now + Duration.FromHours(2))];
        _inner.Complete = false;
        var reader = Reader();
        await reader.ReadAsync(Window(Now), CancellationToken.None);
        _clock.Advance(Duration.FromMinutes(10));
        _inner.Events = [];

        var later = Now + Duration.FromHours(2);
        var read = await reader.ReadAsync(new Interval(later - Duration.FromDays(1), later + Duration.FromDays(30)), CancellationToken.None);

        Assert.Equal(["soon"], read.Events.Select(e => e.Id));
        Assert.False(read.Complete);
        Assert.False(read.Fresh);
        Assert.Equal(1, _inner.Reads);
    }

    [Fact]
    public async Task AFailedRead_IsReportedAgainWithoutReadingUntilTheRetryTime()
    {
        _inner.Failure = new HttpRequestException("feed down");
        var reader = Reader();

        var first = await Assert.ThrowsAsync<HttpRequestException>(() => reader.ReadAsync(Window(Now), CancellationToken.None));
        _inner.Failure = null;
        _clock.Advance(Duration.FromSeconds(59));
        var again = await Assert.ThrowsAsync<HttpRequestException>(() => reader.ReadAsync(Window(_clock.GetCurrentInstant()), CancellationToken.None));
        Assert.Same(first, again);
        Assert.Equal(1, _inner.Reads);
        _clock.Advance(Duration.FromSeconds(1));
        var read = await reader.ReadAsync(Window(_clock.GetCurrentInstant()), CancellationToken.None);

        Assert.Equal(2, _inner.Reads);
        Assert.True(read.Fresh);
    }

    [Fact]
    public async Task AFailureAfterAGoodRead_IsReportedInsteadOfTheOldRead()
    {
        _inner.Events = [Event("soon", Now + Duration.FromHours(2))];
        var reader = Reader();
        await reader.ReadAsync(Window(Now), CancellationToken.None);
        _inner.Failure = new HttpRequestException("feed down");
        _clock.Advance(Duration.FromMinutes(15));
        await Assert.ThrowsAsync<HttpRequestException>(() => reader.ReadAsync(Window(_clock.GetCurrentInstant()), CancellationToken.None));
        _clock.Advance(Duration.FromSeconds(30));

        await Assert.ThrowsAsync<HttpRequestException>(() => reader.ReadAsync(Window(_clock.GetCurrentInstant()), CancellationToken.None));

        Assert.Equal(2, _inner.Reads);
    }

    [Fact]
    public async Task FailuresInARow_WaitLongerEachTimeUpToTheLastWait()
    {
        _inner.Failure = new HttpRequestException("feed down");
        var reader = Reader();
        var readAfter = new List<int>();

        for (var minute = 0; minute <= 60; minute++)
        {
            var before = _inner.Reads;
            await Assert.ThrowsAsync<HttpRequestException>(() => reader.ReadAsync(Window(_clock.GetCurrentInstant()), CancellationToken.None));
            if (_inner.Reads > before)
            {
                readAfter.Add(minute);
            }
            _clock.Advance(Duration.FromMinutes(1));
        }

        Assert.Equal([0, 1, 3, 7, 15, 30, 45, 60], readAfter);
    }

    [Fact]
    public async Task AGoodRead_StartsTheWaitsAgainFromTheFirst()
    {
        _inner.Failure = new HttpRequestException("feed down");
        var reader = Reader();
        await Assert.ThrowsAsync<HttpRequestException>(() => reader.ReadAsync(Window(Now), CancellationToken.None));
        _clock.Advance(Duration.FromMinutes(1));
        await Assert.ThrowsAsync<HttpRequestException>(() => reader.ReadAsync(Window(_clock.GetCurrentInstant()), CancellationToken.None));
        _clock.Advance(Duration.FromMinutes(2));
        _inner.Failure = null;
        await reader.ReadAsync(Window(_clock.GetCurrentInstant()), CancellationToken.None);
        _inner.Failure = new HttpRequestException("feed down again");
        _clock.Advance(Duration.FromMinutes(15));
        await Assert.ThrowsAsync<HttpRequestException>(() => reader.ReadAsync(Window(_clock.GetCurrentInstant()), CancellationToken.None));
        Assert.Equal(4, _inner.Reads);

        _clock.Advance(Duration.FromMinutes(1));
        await Assert.ThrowsAsync<HttpRequestException>(() => reader.ReadAsync(Window(_clock.GetCurrentInstant()), CancellationToken.None));

        Assert.Equal(5, _inner.Reads);
    }

    [Fact]
    public async Task ACancelledRead_IsNotKeptAsAFailure()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        _inner.Failure = new OperationCanceledException();
        var reader = Reader();

        await Assert.ThrowsAsync<OperationCanceledException>(() => reader.ReadAsync(Window(Now), cts.Token));
        _inner.Failure = null;
        await reader.ReadAsync(Window(Now), CancellationToken.None);

        Assert.Equal(2, _inner.Reads);
    }

    private sealed class CountingReader : ICalendarReader
    {
        public int Reads { get; private set; }
        public IReadOnlyList<CalendarEvent> Events { get; set; } = [];
        public bool Complete { get; set; } = true;
        public Exception? Failure { get; set; }

        public string Key => "feed";

        public Task<CalendarRead> ReadAsync(Interval window, CancellationToken ct)
        {
            Reads++;
            if (Failure is not null)
            {
                throw Failure;
            }
            return Task.FromResult(new CalendarRead(Events.Where(e => e.End > window.Start && e.Start < window.End).ToList(), Complete));
        }
    }
}
