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
        IDisposable? lockHandle;
        if (OperatingSystem.IsWindows())
        {
            var mutex = new Mutex(true, MutexName(fullDir), out var created);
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
                lockHandle = new FileStream(
                    Path.Combine(fullDir, BackgroundConstants.LockFileName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException)
            {
                return null;
            }
        }
        if (!recordHolder)
        {
            return lockHandle;
        }
        var pidPath = Path.Combine(fullDir, BackgroundConstants.PidFileName);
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

    public static int? HolderProcessId(string dataDir)
    {
        try
        {
            var text = File.ReadAllText(Path.Combine(Path.GetFullPath(dataDir), BackgroundConstants.PidFileName));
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
