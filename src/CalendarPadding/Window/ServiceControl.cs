using System.Diagnostics;
using CalendarPadding.Running;

namespace CalendarPadding.Window;

// The sign-in entry as this copy of the program sees it. OtherPath is the program another copy's entry starts, when known.
internal sealed record BackgroundState(bool Enabled, bool EnabledHere, string? OtherPath);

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
}

// The background service that uses the data folder in the program's folder.
internal sealed class ServiceControl(
    BridgePaths paths, ServiceProcess process, IBackgroundStart background, Func<string, string[], ILaunchedProcess?> launch)
    : IServiceControl
{
    public bool IsRunning() => process.IsRunning(paths.ServiceDataFolder);

    public bool TryStop() => process.TryStop(paths.ServiceDataFolder);

    public ILaunchedProcess? Start() => launch(RequireExe(), [Constants.CommandRun]);

    public BackgroundState ReadBackground()
    {
        var entry = background.Read();
        if (entry is null)
        {
            return new BackgroundState(false, false, null);
        }
        var here = entry.ExePath is not null && paths.ExePath is not null && SameExe(entry.ExePath, paths.ExePath);
        return new BackgroundState(true, here, here ? null : entry.ExePath);
    }

    // Where the system doesn't start or stop the service with the entry, starts it when it isn't running, or stops it.
    public ILaunchedProcess? SetBackground(bool enabled)
    {
        if (enabled)
        {
            background.Enable(RequireExe());
            return background.StartsAndStops || IsRunning() ? null : Start();
        }
        background.Disable();
        if (!background.StartsAndStops && IsRunning())
        {
            TryStop();
        }
        return null;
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
