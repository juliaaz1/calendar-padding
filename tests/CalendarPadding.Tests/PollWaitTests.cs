using CalendarPadding.Running;

namespace CalendarPadding.Tests;

public sealed class PollWaitTests
{
    private sealed class FakeTime
    {
        public DateTime Now { get; set; } = new(2026, 12, 7, 8, 0, 0, DateTimeKind.Utc);

        public List<TimeSpan> Slices { get; } = [];

        // Each slice moves the clock by the slice, plus jump after the slice with that number.
        public Func<int, TimeSpan> Jump { get; init; } = _ => TimeSpan.Zero;

        public Task Delay(TimeSpan span, CancellationToken ct)
        {
            Slices.Add(span);
            Now += span + Jump(Slices.Count);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Wait_NoSleep_WaitsTheWholeSpanInSlices()
    {
        var time = new FakeTime();

        await new PollWait(() => time.Now, time.Delay).WaitAsync(TimeSpan.FromMinutes(2), CancellationToken.None);

        Assert.Equal(TimeSpan.FromMinutes(2), time.Slices.Aggregate(TimeSpan.Zero, (a, b) => a + b));
        Assert.All(time.Slices, s => Assert.True(s <= TimeSpan.FromSeconds(BackgroundConstants.PollSliceSeconds)));
    }

    [Fact]
    public async Task Wait_ComputerSleptDuringTheWait_CountsTheSleptTime()
    {
        var time = new FakeTime { Jump = n => n == 1 ? TimeSpan.FromMinutes(50) : TimeSpan.Zero };

        await new PollWait(() => time.Now, time.Delay).WaitAsync(TimeSpan.FromMinutes(60), CancellationToken.None);

        Assert.Equal(TimeSpan.FromMinutes(60), time.Slices.Aggregate(TimeSpan.Zero, (a, b) => a + b) + TimeSpan.FromMinutes(50));
    }

    [Fact]
    public async Task Wait_ClockSetBack_StillEndsAfterTheSpan()
    {
        var time = new FakeTime { Jump = n => n == 1 ? TimeSpan.FromHours(-3) : TimeSpan.Zero };

        await new PollWait(() => time.Now, time.Delay).WaitAsync(TimeSpan.FromMinutes(2), CancellationToken.None);

        Assert.Equal(TimeSpan.FromMinutes(2), time.Slices.Aggregate(TimeSpan.Zero, (a, b) => a + b));
    }

    [Fact]
    public async Task Wait_Cancelled_Throws()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var wait = new PollWait(() => DateTime.UtcNow, (span, ct) => Task.Delay(span, ct));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait.WaitAsync(TimeSpan.FromMinutes(1), cts.Token));
    }
}
