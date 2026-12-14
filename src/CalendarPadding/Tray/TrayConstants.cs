namespace CalendarPadding.Tray;

internal static class TrayConstants
{
    public const string AppName = "Calendar padding";
    public const string OpenSettingsText = "Open settings";
    public const string CheckNowText = "Check now";
    public const string StopText = "Stop";

    // The running branch of statusLine in Ui/logic.js.
    public const string Running = "Running.";
    public const string WaitingForFirstCheck = " Waiting for the first check.";
    public const string LastCheckFormat = " Last check {0}.";
    public const string LastCheckFailed = " Last check failed.";
    public const string LastCheckFailedFormat = " Last check failed: {0}";
    public const string SettingsNotInUseFormat = " Your saved settings are not in use: {0}";

    // timeAgo in Ui/logic.js.
    public const string LessThanAMinuteAgo = "less than a minute ago";
    public const string OneMinuteAgo = "1 minute ago";
    public const string MinutesAgoFormat = "{0} minutes ago";
    public const string OneHourAgo = "1 hour ago";
    public const string HoursAgoFormat = "{0} hours ago";
    public const string DaysAgoFormat = "{0} days ago";
    public const int HoursBeforeDays = 48;

    public const int StatusLineWidth = 64;
    public const int TooltipMaxChars = 127;
    public const int RefreshSeconds = 15;
    public const char WordSeparator = ' ';
    public const string TooltipSeparator = "\n";
    public const char LogKeySeparator = '|';

    public const string LogCategory = "CalendarPaddingTray";
    public const string NoTrayFlag = "--no-tray";

    public const string ActionFailedLog = "The tray menu item {Action} failed: {Reason}";
    public const string TrayFailedLog = "Calendar padding runs without its tray icon: {Reason}";
    public const string RefreshAction = "Refresh";
}
