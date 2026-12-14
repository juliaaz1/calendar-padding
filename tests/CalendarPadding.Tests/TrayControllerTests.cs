using CalendarPadding.Running;
using CalendarPadding.Tray;
using NodaTime;
using NodaTime.Testing;

namespace CalendarPadding.Tests;

public sealed class TrayControllerTests
{
    private const int Pid = 4242;

    private readonly CheckNow _checkNow = new();
    private readonly CapturingLogger<TrayControllerTests> _logger = new();
    private readonly FakeClock _clock = new(Instant.FromUtc(2026, 12, 13, 12, 0));
    private RunStatus? _status;
    private int _opened;
    private int _stopped;

    private TrayController Controller(bool canOpen = true, Action? onOpen = null, Action? onStop = null) =>
        new(() => _status, () => null, Pid, _clock, _checkNow, canOpen ? onOpen ?? (() => _opened++) : null, onStop ?? (() => _stopped++), _logger);

    [Fact]
    public void View_Menu_HasStatusOpenSettingsCheckNowStopInOrder()
    {
        var menu = Controller().View().Menu;

        Assert.Equal(
            [TrayItemKind.Status, TrayItemKind.Separator, TrayItemKind.Command, TrayItemKind.Command, TrayItemKind.Separator, TrayItemKind.Command],
            menu.Select(item => item.Kind));
        Assert.Equal("Running. Waiting for the first check.", menu[0].Text);
        Assert.False(menu[0].Enabled);
        Assert.Equal(["Open settings", "Check now", "Stop"], new[] { menu[2].Text, menu[3].Text, menu[5].Text });
        Assert.Equal([TrayCommand.OpenSettings, TrayCommand.CheckNow, TrayCommand.Stop], new[] { menu[2].Command, menu[3].Command, menu[5].Command });
        Assert.All(new[] { menu[2], menu[3], menu[5] }, item => Assert.True(item.Enabled));
    }

    [Fact]
    public void View_LongStatus_HasOneStatusItemPerLine()
    {
        _status = new RunStatus("2026-12-13T11:58:00Z", false, 0, 0, 0, new string('e', 10) + " " + new string('f', 70), 5, Pid);

        var view = Controller().View();

        Assert.True(view.StatusLines.Count > 1);
        Assert.Equal(view.StatusLines.Count, view.Menu.Count(item => item.Kind == TrayItemKind.Status));
    }

    [Fact]
    public void View_Tooltip_HasTheNameAndStatusCutToTheLimit()
    {
        var view = Controller().View();

        Assert.Equal("Calendar padding\nRunning. Waiting for the first check.", view.Tooltip);
        _status = new RunStatus("2026-12-13T11:58:00Z", false, 0, 0, 0, new string('e', 300), 5, Pid);
        Assert.Equal(127, Controller().View().Tooltip.Length);
    }

    [Fact]
    public void View_WhileChecking_DisablesCheckNow()
    {
        _checkNow.BeginCheck();

        var menu = Controller().View().Menu;

        Assert.False(menu[3].Enabled);
    }

    [Fact]
    public void View_WithoutAnExeToStart_DisablesOpenSettingsAndClickDoesNothing()
    {
        var controller = Controller(canOpen: false);

        Assert.False(controller.View().Menu[2].Enabled);
        controller.Click();
        Assert.Equal(0, _opened);
    }

    [Fact]
    public void View_NeedsAttention_FollowsTheStatus()
    {
        var controller = Controller();
        Assert.False(controller.View().NeedsAttention);

        _status = new RunStatus("2026-12-13T11:58:00Z", false, 0, 0, 0, null, 5, Pid);

        Assert.True(controller.View().NeedsAttention);
    }

    [Fact]
    public void Run_CheckNow_RequestsACheck()
    {
        Controller().Run(TrayCommand.CheckNow);

        Assert.True(_checkNow.Requested.IsCompleted);
    }

    [Fact]
    public void Run_Stop_CallsStop()
    {
        Controller().Run(TrayCommand.Stop);

        Assert.Equal(1, _stopped);
    }

    [Fact]
    public void Click_OpensSettings()
    {
        Controller().Click();

        Assert.Equal(1, _opened);
    }

    [Fact]
    public void Run_OpenSettings_CallsOpenSettings()
    {
        Controller().Run(TrayCommand.OpenSettings);

        Assert.Equal(1, _opened);
    }

    [Fact]
    public void Run_ActionThrows_LogsOnceAndDoesNotThrow()
    {
        var controller = Controller(onStop: () => throw new InvalidOperationException("nope"));

        controller.Run(TrayCommand.Stop);
        controller.Run(TrayCommand.Stop);

        var warning = Assert.Single(_logger.Warnings);
        Assert.Contains("Stop", warning);
        Assert.Contains("nope", warning);
    }

    [Fact]
    public void Attach_PushesTheViewAndRefreshesAfterEachCheck()
    {
        using var controller = Controller();
        var icon = new FakeTrayIcon();

        controller.Attach(icon);
        Assert.Single(icon.Updates);

        _checkNow.BeginCheck();
        _checkNow.EndCheck();
        Assert.Equal(2, icon.Updates.Count);
    }

    [Fact]
    public void Dispose_StopsRefreshingAndLeavesTheIcon()
    {
        var controller = Controller();
        var icon = new FakeTrayIcon();
        controller.Attach(icon);

        controller.Dispose();
        _checkNow.EndCheck();

        Assert.Single(icon.Updates);
        Assert.False(icon.Disposed);
    }
}
