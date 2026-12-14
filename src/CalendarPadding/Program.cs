using Constants = CalendarPadding.Constants;
using System.Runtime.InteropServices;
using CalendarPadding;
using CalendarPadding.Auth;
using CalendarPadding.Calendars;
using CalendarPadding.Calendars.Graph;
using CalendarPadding.Running;
using CalendarPadding.Security;
using CalendarPadding.Settings;
using CalendarPadding.Tray;
using CalendarPadding.Tray.Windows;
using CalendarPadding.Window;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using NodaTime;

const string Help = """
    Usage: calendar-padding <command>

    Commands:
      run [--no-tray]              Reconcile every poll interval until stopped. --no-tray leaves out the tray icon.
      once                         Reconcile once.
      dry-run                      Print the changes a run would make and write nothing.
      sign-in <key> [--device-code]  Sign in a calendar account and cache the token.
      remove-all [--dry-run]       Delete every block the service created.
      settings                     Open the settings window.
    """;

var openedByDoubleClick = args.Length == 0 && ConsoleWindow.IsAloneInConsole();
if (openedByDoubleClick)
{
    ConsoleWindow.Release();
}
else if (args.Length == 0 || args[0] == Constants.HelpFlag)
{
    Console.WriteLine(Help);
    return Constants.ExitOk;
}

var command = openedByDoubleClick ? Constants.CommandSettings : args[0];
if (command is not (Constants.CommandRun or Constants.CommandOnce or Constants.CommandDryRun
    or Constants.CommandSignIn or Constants.CommandRemoveAll or Constants.CommandSettings))
{
    Console.Error.WriteLine($"Unknown command '{command}'.");
    Console.Error.WriteLine(Help);
    return Constants.ExitFailed;
}

if (CommandLine.UnknownArgument(args) is { } unknownArgument)
{
    Console.Error.WriteLine(unknownArgument);
    Console.Error.WriteLine(Help);
    return Constants.ExitFailed;
}

if (command == Constants.CommandSettings)
{
    return SettingsCommand.Run(args.Contains(Constants.SelfTestFlag), openedByDoubleClick, args.Contains(BackgroundConstants.HiddenFlag));
}

var exePath = Environment.ProcessPath;
if (command == Constants.CommandRun && args.Contains(BackgroundConstants.HiddenFlag)
    && OperatingSystem.IsWindows() && exePath is not null
    && OwnExe.Name(exePath, AppContext.BaseDirectory) is not null)
{
    Directory.SetCurrentDirectory(Path.GetDirectoryName(exePath)!);
    HiddenLaunch.Start(exePath, CommandLine.RelaunchArguments(args));
    return Constants.ExitOk;
}
if (command == Constants.CommandRun && args.Contains(BackgroundConstants.HiddenFlag) && !OperatingSystem.IsWindows())
{
    UnixSession.Detach();
}

var dataDir = Environment.GetEnvironmentVariable(Constants.DataDirEnv) ?? Constants.DefaultDataDir;
using var loggerFactory = LoggerFactory.Create(b =>
{
    ConsoleLogging.AddTo(b);
    b.AddFilter<ConsoleLoggerProvider>(Constants.SettingsLogCategory, LogLevel.None);
    if (command is Constants.CommandRun or Constants.CommandOnce)
    {
        FileLog.AddTo(b, dataDir);
    }
});
var programLogger = loggerFactory.CreateLogger(Constants.ProgramLogCategory);
var settingsLogger = loggerFactory.CreateLogger(Constants.SettingsLogCategory);

using var cts = new CancellationTokenSource();
ConsoleCancelEventHandler onCancelKeyPress = (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};
Console.CancelKeyPress += onCancelKeyPress;
using var sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
{
    context.Cancel = true;
    cts.Cancel();
});
var commandEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
using var consoleClose = OperatingSystem.IsWindows()
    ? PosixSignalRegistration.Create(PosixSignal.SIGHUP, ServiceRun.ConsoleCloseHandler(cts, wait => commandEnded.Task.Wait(wait)))
    : null;

using var extrasHttp = CalendarHttp.CreateClient();
var tokenStores = new TokenStoreFactory(Environment.GetEnvironmentVariable, loggerFactory.CreateLogger<TokenStoreFactory>());

try
{
    if (command == Constants.CommandSignIn)
    {
        if (CommandLine.SignInKey(args) is not { } signInKey)
        {
            Console.Error.WriteLine("sign-in needs a calendar key.");
            return Constants.ExitFailed;
        }
        var deviceCode = args.Contains(Constants.DeviceCodeFlag);
        var isWork = signInKey.Equals(Constants.WorkCalendarKey, StringComparison.OrdinalIgnoreCase);
        PaddingSettings? signInSettings = null;
        if (!isWork || File.Exists(SettingsPath()))
        {
            signInSettings = LoadSettings(warnOnly: isWork);
            if (signInSettings is null && !isWork)
            {
                return Constants.ExitSettings;
            }
        }
        var signInEnv = BuildEnvironment(signInSettings);
        var signInRoute = SignInRouter.Resolve(signInKey, signInSettings);
        signInKey = signInRoute.Key;
        var signInKind = signInRoute.Kind;
        if (signInKind == SignInKind.UnknownKey)
        {
            Console.Error.WriteLine($"Calendar '{signInKey}' is not in the settings file.");
            return Constants.ExitSettings;
        }
        if (signInKind == SignInKind.NotNeeded)
        {
            Console.WriteLine($"Calendar '{signInKey}' needs no sign-in. Its URL and any password come from environment variables.");
            return Constants.ExitOk;
        }
        if (signInKind == SignInKind.Google)
        {
            if (deviceCode)
            {
                Console.Error.WriteLine($"{Constants.DeviceCodeFlag} is not supported for Google calendars.");
                return Constants.ExitFailed;
            }
            await new GoogleSignIn(loggerFactory.CreateLogger<GoogleSignIn>(), tokenStores)
                .SignInAsync(signInKey, signInEnv, cts.Token, Console.Out);
            return Constants.ExitOk;
        }
        var signIn = new MicrosoftSignIn(loggerFactory.CreateLogger<MicrosoftSignIn>(), signInEnv, tokenStores);
        await signIn.SignInAsync(signInKey, deviceCode, cts.Token);
        return Constants.ExitOk;
    }

    if (command == Constants.CommandRun)
    {
        using var instance = ServiceLock.Acquire(dataDir, dir => SingleInstance.TryAcquire(dir), Thread.Sleep);
        if (instance is null)
        {
            programLogger.LogError(BackgroundConstants.AlreadyRunningMessage);
            return Constants.ExitFailed;
        }
        var signInCheck = new SignInCheck(
            s => new MicrosoftSignIn(loggerFactory.CreateLogger<MicrosoftSignIn>(), BuildEnvironment(s), tokenStores),
            tokenStores,
            loggerFactory);
        var settingsStatus = new SettingsErrorStatus(dataDir, SystemClock.Instance, programLogger);
        var checkNow = new CheckNow();
        var trayLogger = loggerFactory.CreateLogger(TrayConstants.LogCategory);
        Action? openSettings = OwnExe.Current() is not null
            ? new SettingsOpener(
                exePath!, Environment.CurrentDirectory, HiddenLaunch.Launch,
                OperatingSystem.IsWindows() ? WindowsTrayIcon.AllowAnyForeground : () => { }).Open
            : null;
        var controller = new TrayController(
            () => StatusFile.Read(dataDir), () => settingsStatus.Current, Environment.ProcessId, SystemClock.Instance, checkNow,
            openSettings, ServiceRun.StopAction(cts), trayLogger);
        var loop = new ServiceLoop(
            (s, history) =>
            {
                var skipped = new List<string>();
                var built = BuildRunner(s, skipped, history);
                return new StatusReportingRunner(
                    built, dataDir, s.PollMinutes, SystemClock.Instance, programLogger, skipped, () => settingsStatus.Current);
            },
            SettingsLoader.Load, SettingsPath(), programLogger,
            new PollWait(() => DateTime.UtcNow, (span, token) => Task.Delay(span, token), checkNow).WaitAsync, signInCheck.IsSignedIn,
            settingsStatus.Report, checkNow);
        return await ServiceRun.RunAsync(
            TrayHost.ForThisSystem(args.Contains(TrayConstants.NoTrayFlag), trayLogger), controller, loop.RunAsync, cts);
    }

    var settings = LoadSettings();
    if (settings is null)
    {
        return Constants.ExitSettings;
    }

    var needsSignIn = new List<string>();
    var runner = BuildRunner(settings, needsSignIn);

    if (command == Constants.CommandRemoveAll)
    {
        var removeDryRun = args.Contains(Constants.DryRunFlag);
        var removed = await runner.RemoveAllAsync(removeDryRun, cts.Token);
        if (removed.SomeMayRemain)
        {
            Console.Error.WriteLine(removeDryRun ? Constants.RemoveAllIncompleteDryRunMessage : Constants.RemoveAllIncompleteMessage);
            return Constants.ExitFailed;
        }
        return Constants.ExitOk;
    }

    if (command == Constants.CommandDryRun)
    {
        var dryRunResult = await runner.RunOnceAsync(true, cts.Token);
        return CommandLine.RunExitCode(dryRunResult);
    }

    var reporter = new StatusReporter(dataDir, settings.PollMinutes, SystemClock.Instance, programLogger, needsSignIn);
    RunResult result;
    try
    {
        result = await runner.RunOnceAsync(false, cts.Token);
    }
    catch (Exception ex) when (!cts.IsCancellationRequested)
    {
        reporter.ReportFailure(ex);
        throw;
    }
    reporter.Report(result);
    return CommandLine.RunExitCode(result);
}
catch (OperationCanceledException) when (cts.IsCancellationRequested)
{
    if (command == Constants.CommandRun)
    {
        return Constants.ExitOk;
    }
    programLogger.LogWarning("Command stopped before it finished");
    return Constants.ExitFailed;
}
catch (SettingsException ex)
{
    PrintErrors(ex);
    return Constants.ExitSettings;
}
catch (Exception ex)
{
    programLogger.LogError("Command failed: {Reason}", ErrorText.Describe(ex));
    return Constants.ExitFailed;
}
finally
{
    commandEnded.TrySetResult();
    Console.CancelKeyPress -= onCancelKeyPress;
}

string SettingsPath() =>
    Environment.GetEnvironmentVariable(Constants.SettingsPathEnv) ?? Constants.DefaultSettingsPath;

Func<string, string?> BuildEnvironment(PaddingSettings? loaded) =>
    EffectiveEnvironment.WithGoogleSecret(
        EffectiveEnvironment.Create(Environment.GetEnvironmentVariable, loaded?.Connection),
        new GoogleClientSecretStore(tokenStores));

PaddingSettings? LoadSettings(bool warnOnly = false)
{
    try
    {
        return SettingsLoader.Load(SettingsPath());
    }
    catch (SettingsException ex)
    {
        if (warnOnly)
        {
            Console.Error.WriteLine(Constants.SettingsIgnoredWarning);
        }
        PrintErrors(ex);
        return null;
    }
}

// Prints each settings error, and writes it to the log file when the command keeps one.
void PrintErrors(SettingsException ex)
{
    foreach (var error in ex.Errors)
    {
        Console.Error.WriteLine(error);
        settingsLogger.LogError(Constants.SettingsFailedMessage, error);
    }
}

PaddingRunner BuildRunner(PaddingSettings settings, List<string> needsSignIn, PollHistory? history = null)
{
    var runEnv = BuildEnvironment(settings);
    var microsoft = new MicrosoftSignIn(loggerFactory.CreateLogger<MicrosoftSignIn>(), runEnv, tokenStores);
    var microsoftErrors = microsoft.CheckEnvironment();
    if (microsoftErrors.Count > 0)
    {
        throw new SettingsException(microsoftErrors);
    }
    var client = new GraphClient(GraphClient.CreateHttpClient(microsoft.CreateTokenProvider(Constants.WorkCalendarKey)));
    var work = new GraphCalendar(Constants.WorkCalendarKey, client, settings, loggerFactory.CreateLogger<GraphCalendar>());
    var extras = ExtraCalendarFactory.Create(settings, microsoft, tokenStores, extrasHttp, runEnv, loggerFactory, needsSignIn);
    return new PaddingRunner(
        work, extras, settings, SystemClock.Instance, loggerFactory.CreateLogger<PaddingRunner>(), Console.Out, needsSignIn, history);
}
