using CalendarPadding.Running;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace CalendarPadding.Tray;

internal sealed class TrayController(
    Func<RunStatus?> readStatus, Func<SettingsProblem?> settingsProblem, int processId, IClock clock, CheckNow checkNow,
    Action? openSettings, Action stop, ILogger logger) : ITrayHandler, IDisposable
{
    private readonly object _gate = new();
    private readonly HashSet<string> _logged = [];
    private ITrayIcon? _icon;
    private Timer? _timer;
    private bool _disposed;

    public void Attach(ITrayIcon icon)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            _icon = icon;
            _timer = new Timer(_ => Refresh(), null, TimeSpan.FromSeconds(TrayConstants.RefreshSeconds), TimeSpan.FromSeconds(TrayConstants.RefreshSeconds));
        }
        checkNow.CheckEnded += Refresh;
        Refresh();
    }

    public void Refresh()
    {
        try
        {
            ITrayIcon? icon;
            lock (_gate)
            {
                icon = _icon;
            }
            icon?.Update(View());
        }
        catch (Exception ex)
        {
            LogOnce(TrayConstants.RefreshAction, ex);
        }
    }

    public TrayView View()
    {
        var line = TrayStatus.For(readStatus(), settingsProblem(), processId, clock.GetCurrentInstant());
        var lines = TrayStatus.Wrap(line.Text, TrayConstants.StatusLineWidth);
        var tooltip = TrayConstants.AppName + TrayConstants.TooltipSeparator + line.Text;
        if (tooltip.Length > TrayConstants.TooltipMaxChars)
        {
            tooltip = tooltip[..TrayConstants.TooltipMaxChars];
        }
        var menu = new List<TrayMenuItem>();
        menu.AddRange(lines.Select(text => new TrayMenuItem(TrayItemKind.Status, text, null, false)));
        menu.Add(Separator());
        menu.Add(new(TrayItemKind.Command, TrayConstants.OpenSettingsText, TrayCommand.OpenSettings, openSettings is not null));
        menu.Add(new(TrayItemKind.Command, TrayConstants.CheckNowText, TrayCommand.CheckNow, !checkNow.IsChecking));
        menu.Add(Separator());
        menu.Add(new(TrayItemKind.Command, TrayConstants.StopText, TrayCommand.Stop, true));
        return new(lines, line.NeedsAttention, tooltip, menu);
    }

    public void Click()
    {
        if (openSettings is not null)
        {
            Run(TrayCommand.OpenSettings);
        }
    }

    public void Run(TrayCommand command)
    {
        try
        {
            switch (command)
            {
                case TrayCommand.OpenSettings:
                    openSettings?.Invoke();
                    break;
                case TrayCommand.CheckNow:
                    checkNow.Request();
                    break;
                case TrayCommand.Stop:
                    stop();
                    break;
            }
        }
        catch (Exception ex)
        {
            LogOnce(command.ToString(), ex);
        }
    }

    public void Dispose()
    {
        Timer? timer;
        lock (_gate)
        {
            _disposed = true;
            timer = _timer;
            _timer = null;
        }
        timer?.Dispose();
        checkNow.CheckEnded -= Refresh;
    }

    private static TrayMenuItem Separator() => new(TrayItemKind.Separator, string.Empty, null, false);

    private void LogOnce(string action, Exception ex)
    {
        var reason = ex.Message;
        bool first;
        lock (_gate)
        {
            first = _logged.Add(action + TrayConstants.LogKeySeparator + reason);
        }
        if (first)
        {
            logger.LogWarning(TrayConstants.ActionFailedLog, action, reason);
        }
    }
}
