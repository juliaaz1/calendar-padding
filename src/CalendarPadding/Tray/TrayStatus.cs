using System.Globalization;
using CalendarPadding.Running;
using CalendarPadding.Window;
using NodaTime;
using NodaTime.Text;

namespace CalendarPadding.Tray;

internal sealed record TrayStatusLine(string Text, bool NeedsAttention);

internal static class TrayStatus
{
    private static readonly InstantPattern StatusTime = InstantPattern.CreateWithInvariantCulture(Constants.StatusTimeFormat);

    public static TrayStatusLine For(RunStatus? status, SettingsProblem? settings, int processId, Instant now)
    {
        if (settings is not null)
        {
            return new(TrayConstants.Running + string.Format(TrayConstants.SettingsNotInUseFormat, StatusText.ForSettingsError(settings.Error)), true);
        }
        if (status is not null && status.ProcessId != processId)
        {
            status = null;
        }
        if (status is { Ok: false })
        {
            var reason = status.CalendarErrors is { Length: > 0 } errors
                ? StatusText.ForCalendarError(errors[0])
                : StatusText.ForCheckError(status.Error);
            var failed = reason is null
                ? TrayConstants.LastCheckFailed
                : string.Format(TrayConstants.LastCheckFailedFormat, reason);
            return new(TrayConstants.Running + failed, true);
        }
        if (status?.NeedsSignIn is { Length: > 0 } signIn)
        {
            return new(
                TrayConstants.Running + TrayConstants.WordSeparator + string.Format(BridgeConstants.SignInTo, StatusText.CalendarName(signIn[0])),
                true);
        }
        if (status is not null && StatusTime.Parse(status.LastCheckUtc) is { Success: true } parsed)
        {
            var elapsed = now - parsed.Value;
            return new(TrayConstants.Running + string.Format(TrayConstants.LastCheckFormat, TimeAgo(elapsed)), false);
        }
        return new(TrayConstants.Running + TrayConstants.WaitingForFirstCheck, false);
    }

    public static string TimeAgo(Duration elapsed)
    {
        if (elapsed < Duration.Zero)
        {
            elapsed = Duration.Zero;
        }
        if (elapsed < Duration.FromMinutes(1))
        {
            return TrayConstants.LessThanAMinuteAgo;
        }
        if (elapsed < Duration.FromHours(1))
        {
            var minutes = (int)elapsed.TotalMinutes;
            return minutes == 1 ? TrayConstants.OneMinuteAgo : string.Format(CultureInfo.InvariantCulture, TrayConstants.MinutesAgoFormat, minutes);
        }
        if (elapsed < Duration.FromHours(TrayConstants.HoursBeforeDays))
        {
            var hours = (int)elapsed.TotalHours;
            return hours == 1 ? TrayConstants.OneHourAgo : string.Format(CultureInfo.InvariantCulture, TrayConstants.HoursAgoFormat, hours);
        }
        return string.Format(CultureInfo.InvariantCulture, TrayConstants.DaysAgoFormat, (int)elapsed.TotalDays);
    }

    public static IReadOnlyList<string> Wrap(string text, int width)
    {
        var lines = new List<string>();
        var line = string.Empty;
        foreach (var word in text.Split(TrayConstants.WordSeparator))
        {
            if (line.Length == 0)
            {
                line = word;
            }
            else if (line.Length + 1 + word.Length <= width)
            {
                line += TrayConstants.WordSeparator + word;
            }
            else
            {
                lines.Add(line);
                line = word;
            }
        }
        lines.Add(line);
        return lines;
    }
}
