using System.Runtime.Versioning;
using CalendarPadding.Tray;
using CalendarPadding.Tray.Windows;

namespace CalendarPadding.Tests;

public sealed class WindowsTrayIconTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private readonly CapturingLogger<WindowsTrayIconTests> _logger = new();
    private readonly FakeTrayHandler _handler = new();

    [TaskbarFact]
    [SupportedOSPlatform("windows")]
    public void SmokeTest_AddsUpdatesAndRemovesARealIcon()
    {
        var tray = WindowsTrayIcon.Start(_handler, _logger);
        try
        {
            Assert.True(SpinWait.SpinUntil(() => tray.IsShown, Wait));

            tray.Update(View(needsAttention: true));
            tray.Update(View(needsAttention: false));
        }
        finally
        {
            tray.Dispose();
        }

        Assert.False(tray.IsShown);
        Assert.False(tray.IsThreadAlive);
        Assert.Empty(_logger.Warnings);
    }

    [TaskbarFact]
    [SupportedOSPlatform("windows")]
    public void SmokeTest_UpdateAfterDispose_IsIgnored()
    {
        var tray = WindowsTrayIcon.Start(_handler, _logger);
        tray.Dispose();

        tray.Update(View(needsAttention: true));
        tray.Dispose();

        Assert.False(tray.IsShown);
        Assert.False(tray.IsThreadAlive);
    }

    [TaskbarFact]
    [SupportedOSPlatform("windows")]
    public void SmokeTest_TaskbarCreated_AddsTheIconAgain()
    {
        var tray = WindowsTrayIcon.Start(_handler, _logger);
        try
        {
            Assert.True(SpinWait.SpinUntil(() => tray.IsShown, Wait));

            tray.SimulateTaskbarCreated();

            Assert.True(SpinWait.SpinUntil(() => tray.AddCount >= 2, Wait));
            Assert.True(tray.IsShown);
        }
        finally
        {
            tray.Dispose();
        }
        Assert.False(tray.IsShown);
    }

    [TaskbarFact]
    [SupportedOSPlatform("windows")]
    public void AskToStop_FindsThisProcessesTrayWindow()
    {
        var tray = WindowsTrayIcon.Start(_handler, _logger);
        try
        {
            Assert.True(WindowsTrayIcon.AskToStop(Environment.ProcessId));

            Assert.True(SpinWait.SpinUntil(() => _handler.Commands.Contains(TrayCommand.Stop), Wait));
        }
        finally
        {
            tray.Dispose();
        }
    }

    [TaskbarFact]
    [SupportedOSPlatform("windows")]
    public void AskToStop_NoTrayWindow_IsFalse()
    {
        Assert.False(WindowsTrayIcon.AskToStop(Environment.ProcessId));
    }

    [TaskbarFact]
    [SupportedOSPlatform("windows")]
    public void SmokeTest_CloseFromOutside_RunsStopAndKeepsTheIcon()
    {
        var tray = WindowsTrayIcon.Start(_handler, _logger);
        try
        {
            Assert.True(SpinWait.SpinUntil(() => tray.IsShown, Wait));

            Assert.NotEqual(0, User32.PostMessageW(tray.WindowHandle, TrayConstants.WmClose, 0, 0));

            Assert.True(SpinWait.SpinUntil(() => _handler.Commands.Contains(TrayCommand.Stop), Wait));
            Assert.True(tray.IsShown);
            Assert.True(tray.IsThreadAlive);
        }
        finally
        {
            tray.Dispose();
        }
        Assert.False(tray.IsShown);
        Assert.False(tray.IsThreadAlive);
    }

    [TaskbarFact]
    [SupportedOSPlatform("windows")]
    public void SmokeTest_RetryWhileShown_AddsTheIconAgain()
    {
        var tray = WindowsTrayIcon.Start(_handler, _logger);
        try
        {
            Assert.True(SpinWait.SpinUntil(() => tray.IsShown, Wait));

            User32.PostMessageW(tray.WindowHandle, TrayConstants.WmTimer, (nint)TrayConstants.AddRetryTimerId, 0);

            Assert.True(SpinWait.SpinUntil(() => tray.AddCount >= 2, Wait));
            Assert.True(tray.IsShown);
        }
        finally
        {
            tray.Dispose();
        }
    }

    [TaskbarFact]
    [SupportedOSPlatform("windows")]
    public void SmokeTest_FailuresWithChangingMessages_AreLoggedOnce()
    {
        _handler.ThrowOnRun = true;
        var tray = WindowsTrayIcon.Start(_handler, _logger);
        try
        {
            Assert.True(WindowsTrayIcon.AskToStop(Environment.ProcessId));
            Assert.True(WindowsTrayIcon.AskToStop(Environment.ProcessId));

            Assert.True(SpinWait.SpinUntil(() => _handler.Commands.Count == 2, Wait));
        }
        finally
        {
            tray.Dispose();
        }
        Assert.Single(_logger.Warnings);
    }

    [Theory]
    [SupportedOSPlatform("windows")]
    [InlineData("Check now", "Check now")]
    [InlineData("Last check failed: Q&A calendar", "Last check failed: Q&&A calendar")]
    [InlineData("&&", "&&&&")]
    public void MenuText_EscapesAmpersands(string text, string expected)
    {
        Assert.Equal(expected, WindowsTrayIcon.MenuText(text));
    }

    private static TrayView View(bool needsAttention) =>
        new(["Running."], needsAttention, "Calendar padding\nRunning.", [new(TrayItemKind.Command, "Stop", TrayCommand.Stop, true)]);

    private sealed class FakeTrayHandler : ITrayHandler
    {
        private readonly object _gate = new();
        private readonly List<TrayCommand> _commands = [];

        public bool ThrowOnRun { get; set; }

        public IReadOnlyList<TrayCommand> Commands
        {
            get
            {
                lock (_gate)
                {
                    return [.. _commands];
                }
            }
        }

        public TrayView View() => WindowsTrayIconTests.View(needsAttention: false);

        public void Click()
        {
        }

        public void Run(TrayCommand command)
        {
            int count;
            lock (_gate)
            {
                _commands.Add(command);
                count = _commands.Count;
            }
            if (ThrowOnRun)
            {
                throw new InvalidOperationException("Run failed " + count);
            }
        }
    }

    internal sealed class TaskbarFactAttribute : FactAttribute
    {
        public TaskbarFactAttribute()
        {
            if (!OperatingSystem.IsWindows() || User32.FindWindowExW(0, 0, TrayConstants.TaskbarClassName, null) == 0)
            {
                Skip = "A real notify icon needs a Windows taskbar.";
            }
        }
    }
}
