using CalendarPadding.Window;

namespace CalendarPadding.Tests;

public sealed class SettingsCommandTests
{
    private static readonly string Current = Path.Combine(Path.GetTempPath(), "somewhere");
    private static readonly string ProgramFolder = Path.Combine(Path.GetTempPath(), "calendar-padding");
    private static readonly string Exe = Path.Combine(ProgramFolder, "calendar-padding.exe");

    [Fact]
    public void OpenedByDoubleClick_UsesTheProgramFolder()
    {
        Assert.Equal(ProgramFolder, SettingsCommand.WorkingFolder(openedByDoubleClick: true, Current, Exe));
    }

    [Fact]
    public void OpenedFromATerminal_UsesTheCurrentFolder()
    {
        Assert.Equal(Current, SettingsCommand.WorkingFolder(openedByDoubleClick: false, Current, Exe));
    }

    [Fact]
    public void ProgramLocationUnknown_UsesTheCurrentFolder()
    {
        Assert.Equal(Current, SettingsCommand.WorkingFolder(openedByDoubleClick: true, Current, null));
    }

    [Theory]
    [InlineData(true, false, true, true)]
    [InlineData(false, true, true, true)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    public void ShowsErrorsInBox_WhenOpenedByDoubleClickOrStartedHiddenOnWindows(
        bool openedByDoubleClick, bool startedHidden, bool isWindows, bool expected)
    {
        Assert.Equal(expected, SettingsCommand.ShowsErrorsInBox(openedByDoubleClick, startedHidden, isWindows));
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void LeaveServiceGroup_StartsASessionOnlyWhenStartedHiddenOnMac(bool startedHidden, bool isMacOS, bool expected)
    {
        var started = false;

        SettingsCommand.LeaveServiceGroup(startedHidden, isMacOS, () => started = true);

        Assert.Equal(expected, started);
    }

    [Fact]
    public void OpenWindow_FailsWithErrors_ReleasesTheLockBeforeShowingThem()
    {
        var windowLock = new FakeLock();
        var errors = new StringWriter();
        var shown = new List<string>();

        var exit = SettingsCommand.OpenWindow(
            windowLock,
            () =>
            {
                Assert.False(windowLock.Released);
                errors.WriteLine("  No WebView2.  ");
                return Constants.ExitFailed;
            },
            errors,
            text => shown.Add($"{text} released={windowLock.Released}"));

        Assert.Equal(Constants.ExitFailed, exit);
        Assert.Equal(["No WebView2. released=True"], shown);
    }

    [Fact]
    public void OpenWindow_EndsWell_ShowsNothingAndReleasesTheLock()
    {
        var windowLock = new FakeLock();
        var errors = new StringWriter();
        var shown = new List<string>();

        var exit = SettingsCommand.OpenWindow(
            windowLock,
            () =>
            {
                errors.WriteLine("A warning.");
                return Constants.ExitOk;
            },
            errors,
            shown.Add);

        Assert.Equal(Constants.ExitOk, exit);
        Assert.Empty(shown);
        Assert.True(windowLock.Released);
    }

    [Fact]
    public void OpenWindow_NoErrorWriter_ShowsNothing()
    {
        var shown = new List<string>();

        var exit = SettingsCommand.OpenWindow(null, () => Constants.ExitFailed, null, shown.Add);

        Assert.Equal(Constants.ExitFailed, exit);
        Assert.Empty(shown);
    }

    private sealed class FakeLock : IDisposable
    {
        public bool Released { get; private set; }

        public void Dispose() => Released = true;
    }
}
