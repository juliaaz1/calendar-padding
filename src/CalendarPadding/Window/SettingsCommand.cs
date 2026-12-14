using CalendarPadding.Running;
using CalendarPadding.Security;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace CalendarPadding.Window;

internal static class SettingsCommand
{
    // Opens the settings window. Opened by a double-click, it logs nothing and shows a startup failure in a message box.
    public static int Run(bool selfTest, bool openedByDoubleClick)
    {
        if (SettingsWindow.NoScreenMessage(OperatingSystem.IsLinux(), Environment.GetEnvironmentVariable) is { } noScreen)
        {
            Console.Error.WriteLine(noScreen);
            return Constants.ExitFailed;
        }
        using var loggerFactory = LoggerFactory.Create(b =>
        {
            if (!openedByDoubleClick)
            {
                ConsoleLogging.AddTo(b);
            }
        });
        Func<string, string?> getEnv = Environment.GetEnvironmentVariable;
        Directory.SetCurrentDirectory(WorkingFolder(openedByDoubleClick, Environment.CurrentDirectory, Environment.ProcessPath));
        var paths = BridgePaths.Resolve(
            getEnv, Environment.CurrentDirectory, Environment.ProcessPath, OperatingSystem.IsWindows() ? SavedEnvironment.Get : null);
        IDisposable? windowLock = null;
        if (!selfTest && (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()))
        {
            try
            {
                windowLock = SingleInstance.TryHoldSettingsWindow(paths.SettingsFile);
                if (windowLock is null)
                {
                    if (OpenWindowHolder(paths.SettingsFile) is { } holder)
                    {
                        WindowFront.Bring(holder);
                    }
                    Console.WriteLine(WindowConstants.AlreadyOpen);
                    return Constants.ExitOk;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
        using var heldWindowLock = windowLock;
        var stores = new TokenStoreFactory(getEnv, loggerFactory.CreateLogger<TokenStoreFactory>());
        var nonce = BridgeNonce.Create();
        var bridge = new SettingsBridge(
            paths,
            SystemClock.Instance,
            new SignInCoordinator(
                new WindowSignIns(stores, getEnv, paths.SettingsFile, loggerFactory),
                TimeSpan.FromMinutes(BridgeConstants.SignInTimeoutMinutes)),
            new ServiceControl(
                paths, new ServiceProcess(loggerFactory.CreateLogger<SystemProcessLookup>()), BackgroundStart.ForThisSystem(), (exe, args) => LaunchedProcess.From(HiddenLaunch.Launch(exe, args))),
            new WorkCalendarBlocks(stores, getEnv, paths.SettingsFile, loggerFactory, SystemClock.Instance),
            new GoogleClientSecretStore(stores),
            getEnv,
            nonce);
        if (!openedByDoubleClick)
        {
            return SettingsWindow.Run(bridge.HandleAsync, () => bridge.HasUnsavedChanges, nonce, selfTest);
        }
        var errors = new StringWriter();
        Console.SetError(errors);
        var exitCode = SettingsWindow.Run(bridge.HandleAsync, () => bridge.HasUnsavedChanges, nonce, selfTest);
        var text = errors.ToString().Trim();
        if (exitCode != Constants.ExitOk && text.Length > 0)
        {
            ConsoleWindow.ShowError(text);
        }
        return exitCode;
    }

    // The process ID of the open settings window for settingsFile, read again while its holder is still recording it.
    private static int? OpenWindowHolder(string settingsFile)
    {
        for (var attempt = 1; ; attempt++)
        {
            if (SingleInstance.SettingsWindowHolder(settingsFile) is { } holder)
            {
                return holder;
            }
            if (attempt >= BackgroundConstants.ServiceLockAttempts)
            {
                return null;
            }
            Thread.Sleep(BackgroundConstants.ServiceLockRetryMilliseconds);
        }
    }

    // The folder relative settings and data paths start from: the program's folder when opened by a double-click and
    // its location is known, else the current folder.
    internal static string WorkingFolder(bool openedByDoubleClick, string currentDirectory, string? exePath) =>
        openedByDoubleClick && exePath is not null && Path.GetDirectoryName(Path.GetFullPath(exePath)) is { Length: > 0 } folder
            ? folder
            : currentDirectory;
}
