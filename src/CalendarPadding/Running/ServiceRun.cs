using System.Runtime.InteropServices;
using CalendarPadding.Tray;

namespace CalendarPadding.Running;

internal static class ServiceRun
{
    // Returns an action that cancels cts with its callbacks on the thread pool, so the shutdown they run happens off the
    // calling thread.
    public static Action StopAction(CancellationTokenSource cts) => () => _ = cts.CancelAsync();

    // Returns a console close handler that cancels cts, then calls wait with ConsoleCloseWaitMilliseconds as the longest
    // time to hold the handler thread. Windows ends the process when the handler returns.
    public static Action<PosixSignalContext> ConsoleCloseHandler(CancellationTokenSource cts, Action<TimeSpan> wait) => context =>
    {
        context.Cancel = true;
        cts.Cancel();
        wait(TimeSpan.FromMilliseconds(BackgroundConstants.ConsoleCloseWaitMilliseconds));
    };

    // Runs loop inside host until it ends. Returns ExitOk when the loop ends or is cancelled through stop, and lets any
    // other exception through.
    public static async Task<int> RunAsync(
        ITrayHost host, TrayController controller, Func<CancellationToken, Task> loop, CancellationTokenSource stop)
    {
        try
        {
            await host.RunAsync(controller, () => loop(stop.Token));
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
        }
        return Constants.ExitOk;
    }
}
