using System.Runtime.Versioning;
using CalendarPadding.Tray.Mac;
using CalendarPadding.Tray.Windows;
using Microsoft.Extensions.Logging;

namespace CalendarPadding.Tray;

internal enum TrayKind
{
    None,
    Windows,
    Mac
}

// Runs the service to its end with the tray icon shown, then disposes the controller and removes the icon. Callers invoke
// RunAsync on the main thread before any await.
internal interface ITrayHost
{
    Task RunAsync(TrayController controller, Func<Task> service);
}

internal sealed class NoTrayHost : ITrayHost
{
    public async Task RunAsync(TrayController controller, Func<Task> service)
    {
        try
        {
            await service();
        }
        finally
        {
            controller.Dispose();
        }
    }
}

// Creates the icon with createIcon. When that fails, logs one warning and runs the service without an icon.
internal sealed class IconTrayHost(Func<ITrayHandler, ITrayIcon> createIcon, ILogger logger) : ITrayHost
{
    public async Task RunAsync(TrayController controller, Func<Task> service)
    {
        ITrayIcon? icon = null;
        try
        {
            try
            {
                icon = createIcon(controller);
            }
            catch (Exception ex)
            {
                logger.LogWarning(TrayConstants.TrayFailedLog, ex.Message);
            }
            if (icon is not null)
            {
                controller.Attach(icon);
            }
            await service();
        }
        finally
        {
            controller.Dispose();
            icon?.Dispose();
        }
    }
}

internal static class TrayHost
{
    public static TrayKind Choose(bool noTray, bool isWindows, bool isMac, bool hasDesktop)
    {
        if (noTray || !hasDesktop)
        {
            return TrayKind.None;
        }
        if (isWindows)
        {
            return TrayKind.Windows;
        }
        return isMac ? TrayKind.Mac : TrayKind.None;
    }

    // The host for this system. Environment.UserInteractive is false in a Windows window station without a desktop. On
    // macOS there's a desktop when the process runs in a window server session.
    public static ITrayHost ForThisSystem(bool noTray, ILogger logger)
    {
        var hasDesktop = OperatingSystem.IsMacOS() ? MacSession.HasDesktop() : Environment.UserInteractive;
        var kind = Choose(noTray, OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), hasDesktop);
        if (kind == TrayKind.Windows && OperatingSystem.IsWindows())
        {
            return WindowsHost(logger);
        }
        if (kind == TrayKind.Mac && OperatingSystem.IsMacOS())
        {
            return new MacTrayHost(logger);
        }
        return new NoTrayHost();
    }

    [SupportedOSPlatform("windows")]
    private static IconTrayHost WindowsHost(ILogger logger) =>
        new(handler => WindowsTrayIcon.Start(handler, logger), logger);
}
