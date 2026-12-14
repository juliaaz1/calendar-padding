using CalendarPadding.Running;
using CalendarPadding.Tray;
using NodaTime;
using NodaTime.Testing;

namespace CalendarPadding.Tests;

public sealed class TrayHostTests
{
    private readonly CapturingLogger<TrayHostTests> _logger = new();
    private readonly CheckNow _checkNow = new();

    private TrayController Controller() =>
        new(() => null, () => null, 1, new FakeClock(Instant.FromUtc(2026, 12, 13, 12, 0)), _checkNow, null, () => { }, _logger);

    [Theory]
    [InlineData(true, true, false, true, "None")]
    [InlineData(true, false, true, true, "None")]
    [InlineData(true, false, false, true, "None")]
    [InlineData(false, false, false, true, "None")]
    [InlineData(false, true, false, false, "None")]
    [InlineData(false, true, false, true, "Windows")]
    [InlineData(false, false, true, true, "Mac")]
    public void Choose(bool noTray, bool isWindows, bool isMac, bool hasDesktop, string expected)
    {
        Assert.Equal(expected, TrayHost.Choose(noTray, isWindows, isMac, hasDesktop).ToString());
    }

    [Fact]
    public async Task IconHost_CreateThrows_ServiceStillRunsAndOneWarningIsLogged()
    {
        var host = new IconTrayHost(_ => throw new InvalidOperationException("no taskbar"), _logger);
        var ran = false;

        await host.RunAsync(Controller(), () =>
        {
            ran = true;
            return Task.CompletedTask;
        });

        Assert.True(ran);
        var warning = Assert.Single(_logger.Warnings);
        Assert.Contains("no taskbar", warning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task IconHost_ServiceEnds_IconIsDisposed()
    {
        var icon = new FakeTrayIcon();
        var host = new IconTrayHost(_ => icon, _logger);

        await host.RunAsync(Controller(), () =>
        {
            Assert.False(icon.Disposed);
            Assert.NotEmpty(icon.Updates);
            return Task.CompletedTask;
        });

        Assert.True(icon.Disposed);
        Assert.Empty(_logger.Warnings);
    }

    [Fact]
    public async Task NoTrayHost_ServiceEnds_ControllerIsDisposed()
    {
        var controller = Controller();
        var ran = false;

        await new NoTrayHost().RunAsync(controller, () =>
        {
            ran = true;
            return Task.CompletedTask;
        });
        var icon = new FakeTrayIcon();
        controller.Attach(icon);

        Assert.True(ran);
        Assert.Empty(icon.Updates);
    }

    [Fact]
    public void SettingsOpener_Open_AllowsForegroundThenStartsSettingsHiddenInTheGivenFolder()
    {
        var calls = new List<string>();
        var opener = new SettingsOpener(
            "C:/app/calendar-padding.exe",
            "C:/work",
            (exe, args, folder) =>
            {
                calls.Add($"launch {exe} {string.Join(' ', args)} {folder}");
                return null;
            },
            () => calls.Add("allow"));

        opener.Open();

        Assert.Equal(["allow", "launch C:/app/calendar-padding.exe settings --hidden C:/work"], calls);
    }
}
