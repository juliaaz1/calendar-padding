using System.Diagnostics;
using CalendarPadding.Running;
using CalendarPadding.Settings;

namespace CalendarPadding.Window;

// The sign-in entry as this copy of the program sees it. OtherPath is the program another copy's entry starts, or the
// settings file it uses when it starts this program with other files, when known.
internal sealed record BackgroundState(bool Enabled, bool EnabledHere, string? OtherPath);

// The environment the window runs in. Get and Names read this process's variables. SavedForUser reads the variables saved
// for the user, which a program started at sign-in gets on Windows. Unix is true on macOS and Linux.
internal sealed record WindowEnvironment(
    Func<string, string?> Get, Func<IReadOnlyCollection<string>> Names, Func<string, string?> SavedForUser, bool Unix)
{
    public static WindowEnvironment ThisProcess() =>
        new(Environment.GetEnvironmentVariable, BackgroundEnvironment.ProcessNames, SavedEnvironment.Get, !OperatingSystem.IsWindows());
}

// Where the service gets its environment variables.
internal enum ServiceEnvironmentSource
{
    // Started from the window, it gets the window's variables.
    Window,

    // Started by the sign-in entry on macOS or Linux, it gets the variables written into the entry.
    Entry,

    // Started by the sign-in entry on Windows, it gets the variables saved for the user.
    SavedForUser
}

// Get reads a variable as the service gets it.
internal sealed record ServiceEnvironment(Func<string, string?> Get, ServiceEnvironmentSource Source);

// A started service process.
internal interface ILaunchedProcess : IDisposable
{
    bool HasExited { get; }
}

internal sealed class LaunchedProcess(Process process) : ILaunchedProcess
{
    public bool HasExited => process.HasExited;

    public void Dispose() => process.Dispose();

    public static ILaunchedProcess? From(Process? process) => process is null ? null : new LaunchedProcess(process);
}

internal interface IServiceControl
{
    bool IsRunning();

    // True when the service was stopped.
    bool TryStop();

    // The started process, or null when the launch gave none.
    ILaunchedProcess? Start();

    BackgroundState ReadBackground();

    // Turns the sign-in entry on or off and starts or stops the service now. Returns the process it started, if any.
    ILaunchedProcess? SetBackground(bool enabled);

    RunStatus? ReadStatus();

    // Null when the service's data folder exists and can be written, or is missing and its parent can be written. Else plain words.
    string? DataFolderProblem();

    // Takes the run locks of the service's data folder and of the window's data folder, without recording a holder pid.
    // Skips a folder that can't be made or locked. Null when another holder has either lock.
    IDisposable? TryHoldRunLock();

    // The environment the service gets, or null when it isn't known.
    ServiceEnvironment? ReadServiceEnvironment() => null;
}

// The background service that uses the data folder in the program's folder. loadSettings gives the saved settings, or null
// when they don't load.
internal sealed class ServiceControl(
    BridgePaths paths,
    ServiceProcess process,
    IBackgroundStart background,
    Func<string, string[], ILaunchedProcess?> launch,
    WindowEnvironment? environment = null,
    Func<PaddingSettings?>? loadSettings = null)
    : IServiceControl
{
    private static readonly IReadOnlyDictionary<string, string> NoVariables = new Dictionary<string, string>();
    private readonly WindowEnvironment _environment = environment ?? WindowEnvironment.ThisProcess();
    private readonly Func<PaddingSettings?> _loadSettings = loadSettings ?? (() => LoadOrNull(paths.SettingsFile));

    public bool IsRunning() => process.IsRunning(paths.ServiceDataFolder);

    public bool TryStop() => process.TryStop(paths.ServiceDataFolder);

    // Through the sign-in entry when it is on here and the system starts the service. Else as a child process, which on
    // macOS and Linux leaves the window's session.
    public ILaunchedProcess? Start()
    {
        if (background.StartsAndStops && ReadBackground().EnabledHere)
        {
            background.StartNow();
            return null;
        }
        return launch(
            RequireExe(), _environment.Unix ? [Constants.CommandRun, BackgroundConstants.HiddenFlag] : [Constants.CommandRun]);
    }

    public BackgroundState ReadBackground() => StateOf(background.Read());

    // Turning it on refuses, where the entry can't give the service variables, when a variable the service needs is set
    // only for this window. Where the system starts the service with the entry, a running service is stopped first, and
    // turning it on refuses when that service doesn't stop. Elsewhere the service of the copy the entry started is stopped, and this copy's is started when it isn't running.
    // Turning it off stops a service that is still running.
    public ILaunchedProcess? SetBackground(bool enabled)
    {
        if (!enabled)
        {
            background.Disable();
            if (IsRunning())
            {
                TryStop();
            }
            return null;
        }
        var exe = RequireExe();
        var settings = _loadSettings();
        IReadOnlyDictionary<string, string>? variables = null;
        if (background.CarriesEnvironment)
        {
            variables = BackgroundEnvironment.ForEntry(
                _environment.Get, _environment.Names(), settings, paths.SettingsFile, paths.ServiceDataFolder);
        }
        else
        {
            RefuseVariablesOnlyInWindow(settings);
        }
        if (background.StartsAndStops)
        {
            if (IsRunning() && !TryStop())
            {
                throw new PaddingConfigurationException(BackgroundConstants.StillRunning);
            }
        }
        else
        {
            StopOtherCopy();
        }
        background.Enable(exe, variables);
        return background.StartsAndStops || IsRunning() ? null : Start();
    }

    // The window's variables when the entry isn't on here. Else the entry's variables, or the user's saved variables where
    // the entry can't hold any.
    public ServiceEnvironment ReadServiceEnvironment()
    {
        var entry = background.Read();
        if (!StateOf(entry).EnabledHere)
        {
            return new ServiceEnvironment(_environment.Get, ServiceEnvironmentSource.Window);
        }
        if (!background.CarriesEnvironment)
        {
            return new ServiceEnvironment(_environment.SavedForUser, ServiceEnvironmentSource.SavedForUser);
        }
        var values = entry!.Environment ?? NoVariables;
        return new ServiceEnvironment(name => values.GetValueOrDefault(name), ServiceEnvironmentSource.Entry);
    }

    public RunStatus? ReadStatus() => StatusFile.Read(paths.ServiceDataFolder);

    public string? DataFolderProblem()
    {
        var folder = paths.ServiceDataFolder;
        if (File.Exists(folder))
        {
            return string.Format(BridgeConstants.FolderIsFile, folder);
        }
        if (Directory.Exists(folder))
        {
            return CanWrite(folder) ? null : string.Format(BridgeConstants.FolderNotWritable, folder);
        }
        var parent = Path.GetDirectoryName(folder);
        if (parent is null || !Directory.Exists(parent))
        {
            return string.Format(BridgeConstants.FolderParentMissing, folder, parent);
        }
        return CanWrite(parent) ? null : string.Format(BridgeConstants.FolderCannotBeMade, folder, parent);
    }

    public IDisposable? TryHoldRunLock()
    {
        IReadOnlyList<string> folders = BridgePaths.SamePath(paths.DataFolder, paths.ServiceDataFolder)
            ? [paths.ServiceDataFolder]
            : [paths.ServiceDataFolder, paths.DataFolder];
        var held = new List<IDisposable>();
        try
        {
            foreach (var folder in folders)
            {
                IDisposable? handle;
                try
                {
                    handle = SingleInstance.TryAcquire(folder, recordHolder: false);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    continue;
                }
                if (handle is null)
                {
                    Release(held);
                    return null;
                }
                held.Add(handle);
            }
        }
        catch (Exception)
        {
            Release(held);
            throw;
        }
        return new HeldLocks(held);
    }

    // True when both paths name the same file after making them full paths. Case counts only on Linux.
    internal static bool SameExe(string a, string b)
    {
        try
        {
            return BridgePaths.SamePath(Path.GetFullPath(a), Path.GetFullPath(b));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    // On here when the entry starts this program with this window's settings file and data folder, where it names them.
    private BackgroundState StateOf(BackgroundEntry? entry)
    {
        if (entry is null)
        {
            return new BackgroundState(false, false, null);
        }
        var sameExe = entry.ExePath is not null && paths.ExePath is not null && SameExe(entry.ExePath, paths.ExePath);
        var otherFiles = sameExe ? OtherFiles(entry) : null;
        var here = sameExe && otherFiles is null;
        return new BackgroundState(true, here, here ? null : otherFiles ?? entry.ExePath);
    }

    // The settings file, or else the data folder, the entry gives the service when either isn't this window's. Null when
    // both are, or the entry gives none.
    private string? OtherFiles(BackgroundEntry entry)
    {
        if (entry.Environment is not { } values)
        {
            return null;
        }
        var settingsFile = values.GetValueOrDefault(Constants.SettingsPathEnv);
        var dataFolder = values.GetValueOrDefault(Constants.DataDirEnv);
        var same = (settingsFile is null || SameExe(settingsFile, paths.SettingsFile))
            && (dataFolder is null || SameExe(dataFolder, paths.ServiceDataFolder));
        return same ? null : settingsFile ?? dataFolder;
    }

    private void RefuseVariablesOnlyInWindow(PaddingSettings? settings)
    {
        var onlyHere = BackgroundEnvironment.OnlyInProcess(_environment.Get, _environment.Names(), settings, _environment.SavedForUser);
        if (onlyHere.Count > 0)
        {
            throw new PaddingConfigurationException(EnvironmentText.OnlyInWindow(onlyHere));
        }
    }

    // Stops the service of the copy the entry starts when that is another copy: the one that holds the data folder the
    // user's saved variables give it, and whose process has that copy's name.
    private void StopOtherCopy()
    {
        if (background.Read()?.ExePath is not { } other || paths.ExePath is null || SameExe(other, paths.ExePath))
        {
            return;
        }
        string? otherFolder;
        try
        {
            otherFolder = Path.GetDirectoryName(Path.GetFullPath(other));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return;
        }
        if (otherFolder is null)
        {
            return;
        }
        var dataSetting = _environment.SavedForUser(Constants.DataDirEnv);
        var dataFolder = Path.GetFullPath(string.IsNullOrWhiteSpace(dataSetting) ? Constants.DefaultDataDir : dataSetting, otherFolder);
        process.TryStop(dataFolder, Path.GetFileNameWithoutExtension(other));
    }

    private static PaddingSettings? LoadOrNull(string settingsFile)
    {
        try
        {
            return SettingsLoader.Load(settingsFile);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static void Release(List<IDisposable> held)
    {
        foreach (var handle in held)
        {
            handle.Dispose();
        }
        held.Clear();
    }

    private static bool CanWrite(string folder)
    {
        try
        {
            var probe = Path.Combine(folder, BridgeConstants.WriteCheckFilePrefix + Guid.NewGuid().ToString(BridgeConstants.GuidFileFormat));
            using var stream = new FileStream(
                probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, BridgeConstants.WriteCheckBufferBytes, FileOptions.DeleteOnClose);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private string RequireExe() => paths.ExePath ?? throw new PaddingConfigurationException(BridgeConstants.ExeUnknown);

    private sealed class HeldLocks(List<IDisposable> held) : IDisposable
    {
        public void Dispose() => Release(held);
    }
}
