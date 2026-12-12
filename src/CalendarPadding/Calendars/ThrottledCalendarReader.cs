using System.Runtime.ExceptionServices;
using NodaTime;

namespace CalendarPadding.Calendars;

// Reads the inner calendar at most once per interval. Between reads it gives the events of the last good read that overlap
// the window asked for, marked as not fresh. After a read that fails, it throws that failure again without reading until
// a wait from retryWaits has passed: the first wait after one failure, the second after two failures in a row, and so on,
// keeping the last wait after more. A good read starts again from the first wait.
public sealed class ThrottledCalendarReader(
    ICalendarReader inner, Duration interval, IReadOnlyList<Duration> retryWaits, IClock clock) : ICalendarReader
{
    private CalendarRead? _last;
    private Instant _lastReadAt;
    private ExceptionDispatchInfo? _failure;
    private Instant _failedAt;
    private int _failuresInARow;

    public string Key => inner.Key;

    public async Task<CalendarRead> ReadAsync(Interval window, CancellationToken ct)
    {
        var now = clock.GetCurrentInstant();
        if (_failure is not null && now - _failedAt < RetryWait())
        {
            _failure.Throw();
        }
        if (_failure is null && _last is { } last && now - _lastReadAt < interval)
        {
            return new CalendarRead(last.Events.Where(e => e.End > window.Start && e.Start < window.End).ToList(), last.Complete, false);
        }
        try
        {
            var read = await inner.ReadAsync(window, ct);
            _last = read;
            _lastReadAt = now;
            _failure = null;
            _failuresInARow = 0;
            return read;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _failure = ExceptionDispatchInfo.Capture(ex);
            _failedAt = now;
            _failuresInARow++;
            throw;
        }
    }

    private Duration RetryWait() =>
        retryWaits.Count == 0 ? Duration.Zero : retryWaits[Math.Min(_failuresInARow, retryWaits.Count) - 1];
}
