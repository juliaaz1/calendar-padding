using CalendarPadding.Settings;

namespace CalendarPadding.Running;

public static class ServiceLock
{
    // Takes the run lock of dataDir with tryAcquire, trying up to ServiceLockAttempts times with wait in between.
    // Null when the lock stays held. Throws SettingsException naming the folder when it can't be made or locked.
    public static IDisposable? Acquire(string dataDir, Func<string, IDisposable?> tryAcquire, Action<TimeSpan> wait)
    {
        for (var attempt = 1; ; attempt++)
        {
            IDisposable? handle;
            try
            {
                handle = tryAcquire(dataDir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new SettingsException(
                    [string.Format(BackgroundConstants.DataFolderUnusable, Path.GetFullPath(dataDir), ex.Message, Constants.DataDirEnv)]);
            }
            if (handle is not null || attempt >= BackgroundConstants.ServiceLockAttempts)
            {
                return handle;
            }
            wait(TimeSpan.FromMilliseconds(BackgroundConstants.ServiceLockRetryMilliseconds));
        }
    }
}
