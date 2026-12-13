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
}
