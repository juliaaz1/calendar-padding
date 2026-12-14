using CalendarPadding.Running;
using CalendarPadding.Security;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace CalendarPadding.Window;

internal static class SettingsCommand
{
    // Opens the settings window. Opened by a double-click, or started hidden on Windows, it logs nothing and shows a startup
    // failure in a message box. Started hidden on macOS, it first starts a new session.
    public static int Run(bool selfTest, bool openedByDoubleClick, bool startedHidden)
    {
        if (SettingsWindow.NoScreenMessage(OperatingSystem.IsLinux(), Environment.GetEnvironmentVariable) is { } noScreen)
        {
            Console.Error.WriteLine(noScreen);
            return Constants.ExitFailed;
        }
        LeaveServiceGroup(startedHidden, OperatingSystem.IsMacOS(), UnixSession.StartNewSession);
        var errorsInBox = ShowsErrorsInBox(openedByDoubleClick, startedHidden, OperatingSystem.IsWindows());
        using var loggerFactory = LoggerFactory.Create(b =>
        {
            if (!errorsInBox)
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
        StringWriter? errors = null;
        if (errorsInBox)
        {
            errors = new StringWriter();
            Console.SetError(errors);
        }
        return OpenWindow(windowLock, () =>
        {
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
            return SettingsWindow.Run(bridge.HandleAsync, () => bridge.HasUnsavedChanges, nonce, selfTest);
        }, errors, ConsoleWindow.ShowError);
    }

    // True when a startup failure shows in a message box: when opened by a double-click, or started hidden on Windows.
    internal static bool ShowsErrorsInBox(bool openedByDoubleClick, bool startedHidden, bool isWindows) =>
        openedByDoubleClick || (startedHidden && isWindows);

    // Calls startSession when started hidden on macOS, which takes the window out of the process group of the service
    // that started it.
    internal static void LeaveServiceGroup(bool startedHidden, bool isMacOS, Action startSession)
    {
        if (startedHidden && isMacOS)
        {
            startSession();
        }
    }

    // Runs openWindow while windowLock is held, then releases the lock. When errors is given and the window ended with a
    // failure, shows the text written to errors with showError after the lock is released.
    internal static int OpenWindow(IDisposable? windowLock, Func<int> openWindow, StringWriter? errors, Action<string> showError)
    {
        int exitCode;
        using (windowLock)
        {
            exitCode = openWindow();
        }
        var text = errors?.ToString().Trim() ?? string.Empty;
        if (exitCode != Constants.ExitOk && text.Length > 0)
        {
            showError(text);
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
