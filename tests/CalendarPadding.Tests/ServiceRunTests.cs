using CalendarPadding.Running;
using CalendarPadding.Tray;
using NodaTime;
using NodaTime.Testing;

namespace CalendarPadding.Tests;

public sealed class ServiceRunTests : IDisposable
{
    private readonly CapturingLogger<ServiceRunTests> _logger = new();
    private readonly CheckNow _checkNow = new();
    private readonly CancellationTokenSource _stop = new();

    private TrayController Controller() =>
        new(() => null, () => null, 1, new FakeClock(Instant.FromUtc(2026, 12, 13, 12, 0)), _checkNow, null, _stop.Cancel, _logger);

    [Fact]
    public async Task Run_StopFromTheTray_ReturnsExitOk()
    {
        var host = new StoppingHost();

        var exit = await ServiceRun.RunAsync(host, Controller(), ct => Task.Delay(Timeout.Infinite, ct), _stop);

        Assert.Equal(Constants.ExitOk, exit);
    }

    [Fact]
    public async Task Run_StopDuringACheck_ReturnsExitOkAndRemovesTheIcon()
    {
        var icon = new FakeTrayIcon();
        var host = new IconTrayHost(_ => icon, _logger);
        var controller = Controller();
        var checking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var run = ServiceRun.RunAsync(host, controller, async ct =>
        {
            _checkNow.BeginCheck();
            try
            {
                checking.SetResult();
                await Task.Delay(Timeout.Infinite, ct);
            }
            finally
            {
                _checkNow.EndCheck();
            }
        }, _stop);
        await checking.Task;
        Assert.False(icon.Disposed);
        controller.Run(TrayCommand.Stop);

        Assert.Equal(Constants.ExitOk, await run);
        Assert.True(icon.Disposed);
    }

    [Fact]
    public async Task Run_StopActionFromTheTray_DisposesTheIconOnAnotherThread()
    {
        var icon = new FakeTrayIcon();
        var host = new IconTrayHost(_ => icon, _logger);
        var controller = new TrayController(
            () => null, () => null, 1, new FakeClock(Instant.FromUtc(2026, 12, 13, 12, 0)), _checkNow, null,
            ServiceRun.StopAction(_stop), _logger);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // The loop ends inline on the thread that cancels ct.
        var run = Task.Run(() => ServiceRun.RunAsync(host, controller, async ct =>
        {
            var cancelled = new TaskCompletionSource();
            using var registration = ct.Register(() => cancelled.SetCanceled(ct));
            started.SetResult();
            await cancelled.Task;
        }, _stop));
        await started.Task;
        var stopThreadId = 0;
        var stopper = new Thread(() =>
        {
            stopThreadId = Environment.CurrentManagedThreadId;
            controller.Run(TrayCommand.Stop);
        });
        stopper.Start();
        stopper.Join();

        Assert.Equal(Constants.ExitOk, await run);
        Assert.True(icon.Disposed);
        Assert.NotEqual(stopThreadId, icon.DisposeThreadId);
    }

    [Fact]
    public async Task Run_LoopThrows_Propagates()
    {
        var icon = new FakeTrayIcon();
        var host = new IconTrayHost(_ => icon, _logger);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => ServiceRun.RunAsync(host, Controller(), _ => throw new InvalidOperationException("loop failed"), _stop));

        Assert.True(icon.Disposed);
    }

    public void Dispose() => _stop.Dispose();

    // Runs the service and presses Stop once it has started.
    private sealed class StoppingHost : ITrayHost
    {
        public async Task RunAsync(TrayController controller, Func<Task> service)
        {
            var running = service();
            controller.Run(TrayCommand.Stop);
            await running;
        }
    }
}
