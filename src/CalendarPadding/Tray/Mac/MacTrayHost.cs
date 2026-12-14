using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;

namespace CalendarPadding.Tray.Mac;

// Shows the menu bar item and runs the AppKit event loop on the main thread while the service runs on a worker thread.
// When the item can't be shown, logs one warning and runs the service without it.
[SupportedOSPlatform("macos")]
internal sealed class MacTrayHost(ILogger logger) : ITrayHost
{
    public async Task RunAsync(TrayController controller, Func<Task> service)
    {
        var item = Start(controller);
        if (item is null)
        {
            try
            {
                await service();
            }
            finally
            {
                controller.Dispose();
            }
            return;
        }
        Task work;
        try
        {
            controller.Attach(item);
            work = Task.Run(service);
            _ = work.ContinueWith(
                _ => item.CloseMenu(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            RunEvents(work);
        }
        finally
        {
            controller.Dispose();
            item.Dispose();
        }
        await work;
    }

    // Starts the accessory application and adds the menu bar item. Returns null when that fails.
    private MacStatusItem? Start(TrayController controller)
    {
        try
        {
            if (ObjC.pthread_main_np() != TrayConstants.PthreadMainThread)
            {
                logger.LogWarning(TrayConstants.TrayFailedLog, TrayConstants.NotMainThreadReason);
                return null;
            }
            ObjC.LoadAppKit();
            var pool = ObjC.objc_autoreleasePoolPush();
            try
            {
                var app = SharedApplication();
                ObjC.objc_msgSend(
                    app, ObjC.Sel(TrayConstants.SetActivationPolicySelector), TrayConstants.ActivationPolicyAccessory);
                ObjC.objc_msgSend(app, ObjC.Sel(TrayConstants.FinishLaunchingSelector));
            }
            finally
            {
                ObjC.objc_autoreleasePoolPop(pool);
            }
            return MacStatusItem.Create(controller, logger);
        }
        catch (Exception ex)
        {
            logger.LogWarning(TrayConstants.TrayFailedLog, ex.Message);
            return null;
        }
    }

    // Dispatches AppKit events until work ends. When the loop fails, logs one warning and returns.
    private void RunEvents(Task work)
    {
        try
        {
            var app = SharedApplication();
            var nextEvent = ObjC.Sel(TrayConstants.NextEventSelector);
            var sendEvent = ObjC.Sel(TrayConstants.SendEventSelector);
            var sinceNow = ObjC.Sel(TrayConstants.DateSinceNowSelector);
            var dateClass = ObjC.Class(TrayConstants.NSDateClass);
            while (!work.IsCompleted)
            {
                var pool = ObjC.objc_autoreleasePoolPush();
                try
                {
                    var until = ObjC.objc_msgSend(dateClass, sinceNow, TrayConstants.MacLoopSliceSeconds);
                    var next = ObjC.objc_msgSend(
                        app, nextEvent, TrayConstants.EventMaskAny, until, ObjC.String(TrayConstants.RunLoopDefaultMode),
                        TrayConstants.ObjCYes);
                    if (next != 0)
                    {
                        ObjC.objc_msgSend(app, sendEvent, next);
                    }
                }
                finally
                {
                    ObjC.objc_autoreleasePoolPop(pool);
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(TrayConstants.TrayFailedLog, ex.Message);
        }
    }

    private static nint SharedApplication() =>
        ObjC.objc_msgSend(ObjC.Class(TrayConstants.NSApplicationClass), ObjC.Sel(TrayConstants.SharedApplicationSelector));
}
