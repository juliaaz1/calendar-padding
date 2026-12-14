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

    // macOS menu bar item.
    public const string ObjCLibrary = "/usr/lib/libobjc.A.dylib";
    public const string SystemLibrary = "/usr/lib/libSystem.dylib";
    public const string AppKitLibrary = "/System/Library/Frameworks/AppKit.framework/AppKit";
    public const string CoreGraphicsLibrary = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    public const string CoreFoundationLibrary = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    public const string MsgSendEntryPoint = "objc_msgSend";
    public const string MenubarResource = "CalendarPadding.Assets.menubar.png";
    public const string MenubarWarningResource = "CalendarPadding.Assets.menubar-warning.png";
    public const string TargetClassName = "CalendarPaddingTrayTarget";
    public const string TargetMethodTypes = "v@:@";
    public const string RunLoopDefaultMode = "kCFRunLoopDefaultMode";
    public const string NotMainThreadReason = "the menu bar item needs the main thread";
    public const string NoTargetClassReason = "the menu bar target class couldn't be made";
    public const string NoTargetMethodReason = "a menu bar target method couldn't be added";
    public const string NoStatusButtonReason = "the status item has no button";
    public const string MenubarImageNotLoadedReason = "the menu bar image couldn't be loaded";
    public const string MenubarFailedLog = "The menu bar item failed: {Reason}";
    public const string ClickedLogKey = "Clicked";
    public const string MenuItemLogKey = "MenuItem";
    public const string RefreshLogKey = "Refresh";
    public const string DisposeLogKey = "Dispose";
    public const string CloseMenuLogKey = "CloseMenu";
    public const string WarningImageLogKey = "WarningImage";
    public const double MacLoopSliceSeconds = 0.25;
    public const double MenubarImagePoints = 18;
    public const double VariableStatusItemLength = -1;
    public const long ActivationPolicyAccessory = 1;
    public const ulong EventTypeRightMouseUp = 4;
    public const ulong EventModifierFlagControl = 1UL << 18;
    public const long EventMaskLeftMouseUp = 1L << 2;
    public const long EventMaskRightMouseUp = 1L << 4;
    public const ulong EventMaskAny = ulong.MaxValue;
    public const nint Utf8StringEncoding = 4;
    public const byte ObjCYes = 1;
    public const byte ObjCNo = 0;
    public const int PthreadMainThread = 1;

    // AppKit classes.
    public const string NSObjectClass = "NSObject";
    public const string NSApplicationClass = "NSApplication";
    public const string NSStatusBarClass = "NSStatusBar";
    public const string NSMenuClass = "NSMenu";
    public const string NSMenuItemClass = "NSMenuItem";
    public const string NSImageClass = "NSImage";
    public const string NSDataClass = "NSData";
    public const string NSStringClass = "NSString";
    public const string NSDateClass = "NSDate";

    // AppKit selectors.
    public const string AllocSelector = "alloc";
    public const string InitSelector = "init";
    public const string RetainSelector = "retain";
    public const string ReleaseSelector = "release";
    public const string AutoreleaseSelector = "autorelease";
    public const string SharedApplicationSelector = "sharedApplication";
    public const string SetActivationPolicySelector = "setActivationPolicy:";
    public const string FinishLaunchingSelector = "finishLaunching";
    public const string CurrentEventSelector = "currentEvent";
    public const string TypeSelector = "type";
    public const string ModifierFlagsSelector = "modifierFlags";
    public const string NextEventSelector = "nextEventMatchingMask:untilDate:inMode:dequeue:";
    public const string SendEventSelector = "sendEvent:";
    public const string DateSinceNowSelector = "dateWithTimeIntervalSinceNow:";
    public const string SystemStatusBarSelector = "systemStatusBar";
    public const string StatusItemWithLengthSelector = "statusItemWithLength:";
    public const string RemoveStatusItemSelector = "removeStatusItem:";
    public const string ButtonSelector = "button";
    public const string SetImageSelector = "setImage:";
    public const string SetToolTipSelector = "setToolTip:";
    public const string SetTargetSelector = "setTarget:";
    public const string SetActionSelector = "setAction:";
    public const string SendActionOnSelector = "sendActionOn:";
    public const string SetMenuSelector = "setMenu:";
    public const string PerformClickSelector = "performClick:";
    public const string SetAutoenablesItemsSelector = "setAutoenablesItems:";
    public const string InitMenuItemSelector = "initWithTitle:action:keyEquivalent:";
    public const string SeparatorItemSelector = "separatorItem";
    public const string AddItemSelector = "addItem:";
    public const string SetTagSelector = "setTag:";
    public const string TagSelector = "tag";
    public const string SetEnabledSelector = "setEnabled:";
    public const string InitWithDataSelector = "initWithData:";
    public const string SetSizeSelector = "setSize:";
    public const string SetTemplateSelector = "setTemplate:";
    public const string InitWithBytesSelector = "initWithBytes:length:encoding:";
    public const string DataWithBytesSelector = "dataWithBytes:length:";
    public const string PerformOnMainThreadSelector = "performSelectorOnMainThread:withObject:waitUntilDone:";
    public const string ClickedSelector = "clicked:";
    public const string MenuItemSelector = "menuItem:";
    public const string RefreshSelector = "refresh:";
    public const string CancelTrackingSelector = "cancelTracking";
}
