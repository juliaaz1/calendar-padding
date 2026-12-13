using CalendarPadding.Running;
using CalendarPadding.Settings;

namespace CalendarPadding.Tests;

public sealed class ServiceLockTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pad-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
        if (File.Exists(_dir))
        {
            File.Delete(_dir);
        }
    }

    private sealed class Handle : IDisposable
    {
        public void Dispose()
        {
        }
    }

    [Fact]
    public void Acquire_LockBrieflyHeld_TriesAgainAndGetsIt()
    {
        var handle = new Handle();
        var tries = 0;
        var waits = new List<TimeSpan>();

        var acquired = ServiceLock.Acquire(_dir, _ => ++tries < 3 ? null : handle, waits.Add);

        Assert.Same(handle, acquired);
        Assert.Equal(3, tries);
        Assert.Equal(2, waits.Count);
    }

    [Fact]
    public void Acquire_LockHeldThroughout_GivesUpAfterTheLastTry()
    {
        var tries = 0;
        var waits = new List<TimeSpan>();

        var acquired = ServiceLock.Acquire(_dir, _ => { tries++; return null; }, waits.Add);

        Assert.Null(acquired);
        Assert.Equal(BackgroundConstants.ServiceLockAttempts, tries);
        Assert.Equal(BackgroundConstants.ServiceLockAttempts - 1, waits.Count);
    }

    [Fact]
    public void Acquire_DataFolderIsAFile_SaysWhichFolderCantBeUsed()
    {
        File.WriteAllText(_dir, "not a folder");

        var ex = Assert.Throws<SettingsException>(
            () => ServiceLock.Acquire(_dir, dir => SingleInstance.TryAcquire(dir), _ => { }));

        var error = Assert.Single(ex.Errors);
        Assert.Contains(_dir, error);
        Assert.Contains(Constants.DataDirEnv, error);
    }
}
