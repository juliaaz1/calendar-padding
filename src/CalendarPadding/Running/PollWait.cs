namespace CalendarPadding.Running;

// Waits for a poll interval in slices of at most PollSliceSeconds. The wait ends when utcNow passes the end, so time the
// computer spent asleep counts, or when the slices add up to the interval.
public sealed class PollWait(Func<DateTime> utcNow, Func<TimeSpan, CancellationToken, Task> sliceDelay)
{
    private static readonly TimeSpan Slice = TimeSpan.FromSeconds(BackgroundConstants.PollSliceSeconds);

    public async Task WaitAsync(TimeSpan span, CancellationToken ct)
    {
        var end = utcNow() + span;
        var waited = TimeSpan.Zero;
        while (waited < span)
        {
            var left = Min(end - utcNow(), span - waited);
            if (left <= TimeSpan.Zero)
            {
                return;
            }
            var slice = Min(left, Slice);
            await sliceDelay(slice, ct);
            waited += slice;
        }
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;
}
