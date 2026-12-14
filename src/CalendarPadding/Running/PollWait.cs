namespace CalendarPadding.Running;

// Waits for a poll interval in slices of at most PollSliceSeconds. The wait ends when utcNow passes the end, so time the
// computer spent asleep counts, or when the slices add up to the interval. A request on checkNow ends the wait at once.
public sealed class PollWait(
    Func<DateTime> utcNow, Func<TimeSpan, CancellationToken, Task> sliceDelay, CheckNow? checkNow = null)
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
            if (await WaitSliceAsync(slice, ct))
            {
                return;
            }
            waited += slice;
        }
    }

    // Returns true when a check was requested during the slice.
    private async Task<bool> WaitSliceAsync(TimeSpan slice, CancellationToken ct)
    {
        if (checkNow is null)
        {
            await sliceDelay(slice, ct);
            return false;
        }
        var requested = checkNow.Requested;
        if (requested.IsCompleted)
        {
            ct.ThrowIfCancellationRequested();
            return true;
        }
        using var sliceCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var delay = sliceDelay(slice, sliceCts.Token);
        if (await Task.WhenAny(delay, requested) != requested)
        {
            await delay;
            return false;
        }
        await sliceCts.CancelAsync();
        await delay.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        ct.ThrowIfCancellationRequested();
        return true;
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;
}
