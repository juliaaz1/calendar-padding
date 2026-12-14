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

    // Windows tray icon.
    public const string WindowClassName = "CalendarPaddingTray";
    public const string ThreadName = "TrayIcon";
    public const string TaskbarClassName = "Shell_TrayWnd";
    public const string TaskbarCreatedMessageName = "TaskbarCreated";
    public const string AppIconResource = "CalendarPadding.Assets.app.ico";
    public const string WarningIconResource = "CalendarPadding.Assets.app-warning.ico";
    public const string User32Library = "user32.dll";
    public const string Shell32Library = "shell32.dll";
    public const string Kernel32Library = "kernel32.dll";
    public const string TaskbarNotReadyLog = "The taskbar isn't ready, so the tray icon is added when it starts";
    public const string WindowFailedLog = "The tray icon failed: {Reason}";
    public const string IconNotLoadedLog = "The tray icon image {Resource} couldn't be loaded";
    public const string WindowProcedureLogKey = "WindowProcedure";
    public const string ThreadLogKey = "Thread";
    public const string MenuAmpersand = "&";
    public const string MenuEscapedAmpersand = "&&";
    public const int AddRetrySeconds = 5;
    public const int AddRetryCount = 12;
    public const int JoinMilliseconds = 2000;
    public const int MillisecondsPerSecond = 1000;
    public const uint IconId = 1;
    public const nuint AddRetryTimerId = 1;
    public const int CommandIdBase = 100;
    public const int TipChars = 128;
    public const int InfoChars = 256;
    public const int InfoTitleChars = 64;

    // The .ico file layout.
    public const int IcoHeaderSize = 6;
    public const int IcoEntrySize = 16;
    public const int IcoReservedOffset = 0;
    public const int IcoTypeOffset = 2;
    public const int IcoCountOffset = 4;
    public const int IcoEntryLengthOffset = 8;
    public const int IcoEntryOffsetOffset = 12;
    public const ushort IcoType = 1;
    public const int IcoZeroWidthSize = 256;

    // Win32 values.
    public const uint WmNull = 0x0000;
    public const uint WmDestroy = 0x0002;
    public const uint WmClose = 0x0010;
    public const uint WmContextMenu = 0x007B;
    public const uint WmTimer = 0x0113;
    public const uint WmApp = 0x8000;
    public const uint CallbackMessage = WmApp + 1;
    public const uint UpdateMessage = WmApp + 2;
    public const uint StopMessage = WmApp + 3;
    public const uint DestroyMessage = WmApp + 4;
    public const uint NinSelect = 0x0400;
    public const uint NinKeySelect = 0x0401;
    public const uint NimAdd = 0x0;
    public const uint NimModify = 0x1;
    public const uint NimDelete = 0x2;
    public const uint NimSetVersion = 0x4;
    public const uint NifMessage = 0x01;
    public const uint NifIcon = 0x02;
    public const uint NifTip = 0x04;
    public const uint NifShowTip = 0x80;
    public const uint NotifyIconVersion4 = 4;
    public const uint WsPopup = 0x80000000;
    public const uint WsExToolWindow = 0x00000080;
    public const uint MsgFltAllow = 1;
    public const uint MfString = 0x0000;
    public const uint MfGrayed = 0x0001;
    public const uint MfSeparator = 0x0800;
    public const uint TpmRightButton = 0x0002;
    public const uint TpmNoNotify = 0x0080;
    public const uint TpmReturnCmd = 0x0100;
    public const int SmCxSmIcon = 49;
    public const nint DpiAwarenessPerMonitorV2 = -4;
    public const uint IconFormatVersion = 0x00030000;
    public const int IconResourceIsIcon = 1;
    public const uint AsfwAny = uint.MaxValue;
    public const int LowWordMask = 0xFFFF;
    public const int HighWordShift = 16;
}
