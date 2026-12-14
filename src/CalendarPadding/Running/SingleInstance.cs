using System.Security.Cryptography;
using System.Text;
using CalendarPadding.Security;

namespace CalendarPadding.Running;

public interface IInstanceState
{
    bool IsHeld(string dataDir);
    int? HolderProcessId(string dataDir);
}

public sealed class SystemInstanceState : IInstanceState
{
    public bool IsHeld(string dataDir) => SingleInstance.IsHeld(dataDir);

    public int? HolderProcessId(string dataDir) => SingleInstance.HolderProcessId(dataDir);
}

public static class SingleInstance
{
    // With recordHolder false, takes the lock without writing or deleting run.pid.
    public static IDisposable? TryAcquire(string dataDir, bool recordHolder = true)
    {
        var fullDir = Path.GetFullPath(dataDir);
        PrivateFiles.CreateFolder(fullDir);
        return Acquire(
            MutexName(fullDir),
            Path.Combine(fullDir, BackgroundConstants.LockFileName),
            recordHolder ? Path.Combine(fullDir, BackgroundConstants.PidFileName) : null);
    }

    // Holds the settings window lock for settingsFile, or returns null when another process holds it.
    internal static IDisposable? TryHoldSettingsWindow(string settingsFile)
    {
        var key = SettingsKey(settingsFile);
        return Acquire(
            BackgroundConstants.SettingsMutexNamePrefix + key,
            SettingsWindowFile(key, BackgroundConstants.SettingsLockExtension),
            SettingsWindowFile(key, BackgroundConstants.SettingsPidExtension));
    }

    // The process ID recorded by the holder of the settings window lock for settingsFile, or null when none is recorded.
    internal static int? SettingsWindowHolder(string settingsFile) =>
        ReadProcessId(SettingsWindowFile(SettingsKey(settingsFile), BackgroundConstants.SettingsPidExtension));

    // Takes the named mutex on Windows, else the lock file, and writes this process ID to pidPath when one is given.
    // Returns null when another process holds the lock.
    internal static IDisposable? Acquire(string mutexName, string lockPath, string? pidPath)
    {
        IDisposable? lockHandle;
        if (OperatingSystem.IsWindows())
        {
            var mutex = new Mutex(true, mutexName, out var created);
            if (!created)
            {
                mutex.Dispose();
                return null;
            }
            lockHandle = mutex;
        }
        else
        {
            try
            {
                lockHandle = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException)
            {
                return null;
            }
        }
        if (pidPath is null)
        {
            return lockHandle;
        }
        try
        {
            File.WriteAllText(pidPath, Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        catch (Exception)
        {
            lockHandle.Dispose();
            throw;
        }
        return new Holder(lockHandle, pidPath);
    }

    public static bool IsHeld(string dataDir)
    {
        var fullDir = Path.GetFullPath(dataDir);
        if (OperatingSystem.IsWindows())
        {
            if (!Mutex.TryOpenExisting(MutexName(fullDir), out var existing))
            {
                return false;
            }
            existing.Dispose();
            return true;
        }
        var lockPath = Path.Combine(fullDir, BackgroundConstants.LockFileName);
        if (!File.Exists(lockPath))
        {
            return false;
        }
        try
        {
            using var probe = new FileStream(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }

    public static int? HolderProcessId(string dataDir) =>
        ReadProcessId(Path.Combine(Path.GetFullPath(dataDir), BackgroundConstants.PidFileName));

    // The first characters of the SHA-256 hash of the full path, upper-cased except on Linux.
    internal static string SettingsKey(string settingsFile)
    {
        var fullPath = Path.GetFullPath(settingsFile);
        var normalized = OperatingSystem.IsLinux() ? fullPath : fullPath.ToUpperInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..BackgroundConstants.MutexHashChars];
    }

    private static string SettingsWindowFile(string key, string extension) =>
        Path.Combine(Path.GetTempPath(), BackgroundConstants.SettingsFilePrefix + key + extension);

    private static int? ReadProcessId(string pidPath)
    {
        try
        {
            var text = File.ReadAllText(pidPath);
            return int.TryParse(text.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) ? id : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static string MutexName(string dataDir)
    {
        var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataDir)).ToUpperInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..BackgroundConstants.MutexHashChars];
        return BackgroundConstants.MutexNamePrefix + hash;
    }

    private sealed class Holder(IDisposable lockHandle, string pidPath) : IDisposable
    {
        public void Dispose()
        {
            try
            {
                File.Delete(pidPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
            lockHandle.Dispose();
        }
    }
}
