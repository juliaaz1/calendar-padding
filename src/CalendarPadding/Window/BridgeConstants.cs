namespace CalendarPadding.Window;

public static class BridgeConstants
{
    public const string TypeReady = "ready";
    public const string TypeDone = "done";
    public const string TypeOpen = "open";
    public const string TypeValidate = "validate";
    public const string TypeSave = "save";
    public const string TypeStartFromDefaults = "startFromDefaults";
    public const string TypeStatus = "status";
    public const string TypeSignIn = "signIn";
    public const string TypeCancelSignIn = "cancelSignIn";
    public const string TypeSignOut = "signOut";
    public const string TypeSignedIn = "signedIn";
    public const string TypeCountBlocks = "countBlocks";
    public const string TypeRemoveAll = "removeAll";
    public const string TypeBackground = "background";
    public const string TypeSetBackground = "setBackground";
    public const string TypeStart = "start";
    public const string TypeStop = "stop";
    public const string TypeZones = "zones";
    public const string TypeSetGoogleSecret = "setGoogleSecret";
    public const string TypeClearGoogleSecret = "clearGoogleSecret";
    public const string TypeDirty = "dirty";
    public const string TypeClose = "close";
    public const string ReplyHello = "hello";

    public const string StateRunning = "running";
    public const string StateStopped = "stopped";
    public const string StateFailed = "failed";
    public const int StalePolls = 2;
    public const int StaleMinimumMinutes = 5;

    public const string KindMicrosoft = "microsoft";
    public const string KindGoogle = "google";
    public const string KindNone = "none";
    public const string SignedIn = "signedIn";
    public const string SignedOut = "signedOut";
    public const string SignInNotNeededState = "notNeeded";
    public const string SignInExpiredState = "expired";
    public const string SignInMismatchState = "mismatch";
    public const string SignInUnusableState = "unusable";

    public const int SignInTimeoutMinutes = 5;

    public const string UnknownRequest = "Unknown request.";
    public const string BadRequest = "The request could not be read.";
    public const string NotFromThePage = "The request did not come from the settings page.";
    public const int NonceBytes = 32;
    public const string SignInCancelled = "Sign-in cancelled";
    public const string SignInTimedOut = "Sign-in timed out after {0} minutes. Try again.";
    public const string SignInBusy = "Another sign-in is still open.";
    public const string SignInFailed = "Sign-in failed: {0}";
    public const string CalendarNotSaved = "Calendar '{0}' isn't in the saved settings. Save, then sign in.";
    public const string SignInNotNeeded = "Calendar '{0}' needs no sign-in.";
    public const string MicrosoftAppIdMissing = "Add the Microsoft app ID under Calendars, Connection, save, then sign in.";
    public const string GoogleAppMissing = "Add the Google app ID and client secret under Calendars, Connection, save, then sign in.";
    public const string GoogleSecretMissing = "Enter the Google client secret.";
    public const string SettingsHaveErrors = "The saved settings have errors. Fix them and save first.";
    public const string WorkNotSignedIn = "Sign in to your work calendar first.";
    public const string StopBeforeRemoving =
        "Calendar padding is running in the background and would add the blocks back. Stop it first.";
    public const string StopFailed = "Calendar padding could not be stopped.";
    public const string DefaultsNotWritten = "Calendar padding could not be stopped, so your settings file was left as it is.";
    public const string RemovingBlocks = "Removing blocks. Try again when it finishes.";
    public const string BackgroundOnFailed = "Could not turn on running in the background: {0}";
    public const string BackgroundOffFailed = "Could not turn off running in the background: {0}";
    public const string BackgroundElsewhere =
        "Run in the background uses the settings and data in the program's folder, {0}. Open the settings window from that folder to use it.";
    public const string ExeUnknown = "The program's location is unknown, so it can't run in the background.";
    public const int StartWaitMilliseconds = 5000;
    public const int StartPollMilliseconds = 250;
    public const int StatusTimeSlackSeconds = 1;
    public const int StartingGraceSeconds = 60;
    public const string StoppedAfterStart = "Calendar padding stopped right after starting. See the log file.";
    public const string StoppedAfterStartReason = "Calendar padding stopped right after starting. {0}";
    public const string RunningWithoutSettings = "Calendar padding is running, but your saved settings are not in use. {0}";

    public const string AppIdFromSettings = "settings";
    public const string AppIdFromEnvironment = "environment";
    public const string AppIdMissing = "missing";
    public const string MicrosoftAppIdPath = "connection.microsoftClientId";
    public const string GoogleAppIdPath = "connection.googleClientId";
    public const string GoogleSecretPath = "connection.googleClientSecret";
    public const string MicrosoftAppIdNeeded = "Enter the Microsoft app ID. Calendar padding needs it to read your work calendar.";
    public const string GoogleAppIdNeeded = "Enter the Google app ID. Your Google calendars need it.";
    public const string GoogleSecretNeeded = "Save the Google client secret. Your Google calendars need it.";
    public const string AddMicrosoftAppId = "Add the Microsoft app ID under Calendars, Connection, then save.";
    public const string AddGoogleAppId = "Add the Google app ID under Calendars, Connection, then save.";
    public const string SaveGoogleSecret = "Save the Google client secret under Calendars, Connection.";

    public const string SignInNeededPattern =
        @"^(?:(?<missing>No cached sign-in for)|(?<mismatch>The saved sign-in for)|The sign-in for|The Google sign-in for) '(?<key>[^']+)'.*Run: sign-in ";
    public const string MissingGroup = "missing";
    public const string MismatchGroup = "mismatch";
    public const string SignInTo = "Sign in to {0} under Calendars.";
    public const string SignInExpiredFor = "Sign-in expired for {0}. Sign in again under Calendars.";
    public const string SignInMismatchFor = "The saved sign-in for {0} was made for a different app or tenant. Sign in again under Calendars.";
    public const string BackgroundOnStartFailed = "Run in the background is on, but calendar padding could not start: {0}";
    internal static readonly IReadOnlyList<EnvironmentValue> ConnectionVariables = Array.AsReadOnly(
    [
        new EnvironmentValue("microsoftClientId", Constants.MsClientIdEnv, null),
        new EnvironmentValue("microsoftTenant", Constants.MsTenantEnv, null),
        new EnvironmentValue("googleClientId", Constants.GoogleClientIdEnv, null),
        new EnvironmentValue("googleClientSecret", Constants.GoogleClientSecretEnv, null)
    ]);
    public const string GoogleSecretField = "googleClientSecret";
    public const string WorkCalendarName = "your work calendar";
    public const string SignInAgain = "Sign in again under Calendars.";
    public const string CalendarUnreachable = "Could not reach the calendar service. It will try again at the next check.";
    public static readonly IReadOnlyList<string> SignInErrorTypes = Array.AsReadOnly(["MsalUiRequiredException"]);
    public static readonly IReadOnlyList<string> NetworkErrorTypes =
        Array.AsReadOnly(["HttpRequestException", "SocketException", "TaskCanceledException", "TimeoutException"]);
    public static readonly IReadOnlyList<string> UnreadableAnswerTypes = Array.AsReadOnly(["JsonException", "XmlException"]);
    public static readonly IReadOnlyList<string> GoogleAppGoneErrors =
        Array.AsReadOnly(["invalid_client", "deleted_client", "unauthorized_client"]);
    public const string ErrorCodePattern = @"^(?<type>[A-Za-z]*(?:Exception|Error))(?: (?<status>\d{3}))?(?: (?<code>\S+))?$";
    public const string TypeGroup = "type";
    public const string StatusGroup = "status";
    public const string CodeGroup = "code";
    public const string CalendarRefused = "The calendar refused the user name, password or link. Check them in settings.";
    public const string CalendarLinkGone = "The calendar link no longer works. Get a new link and update it.";
    public const string CalendarAnsweredFormat = "The calendar answered with error {0}. Check its settings under Calendars.";
    public const string MicrosoftSignInRefused = "Microsoft didn't accept the sign-in. Sign in again under Calendars.";
    public const string MicrosoftAccessDenied =
        "Microsoft didn't allow access to the calendar. Check the calendar ID in settings, or sign in again under Calendars.";
    public const string MicrosoftCalendarNotFound = "Microsoft couldn't find the calendar. Check the calendar ID in settings.";
    public const string MicrosoftAnsweredFormat = "Microsoft answered with error {0}. Check the calendar's settings under Calendars.";
    public const string GoogleSignInRefused = "Google didn't accept the sign-in. Sign in again under Calendars.";
    public const string GoogleAccessDenied =
        "Google didn't allow access to the calendar. Check the calendar ID in settings, or sign in again under Calendars.";
    public const string GoogleCalendarNotFound = "Google couldn't find the calendar. Check the calendar ID in settings.";
    public const string GoogleBusy = "Google is limiting requests right now. It will try again at the next check.";
    public const string GoogleAnsweredFormat = "Google answered with error {0}. Check the calendar's settings under Calendars.";
    public const string GoogleAppGone =
        "The Google app ID or secret no longer works. Update them under Calendars, Connection, save, then sign in again.";
    public const string GoogleTokenRefusedFormat = "Google refused the sign-in ({0}). Sign in again under Calendars.";
    public const string CalendarAnswerUnreadable =
        "The calendar service sent an answer that could not be read. It will try again at the next check.";
    public const string UnexpectedErrorFormat = "Something unexpected went wrong ({0}). See the log file for details.";

    public const string FolderParentMissing = "The data folder {0} can't be made because {1} doesn't exist.";
    public const string FolderCannotBeMade = "The data folder {0} can't be made. Check that this user can write to {1}.";
    public const string FolderIsFile = "The data folder {0} is a file. Move or rename that file so the folder can be made.";
    public const string FolderNotWritable = "The data folder {0} can't be written. Check that this user can write to it.";
    public const string WriteCheckFilePrefix = "write-check-";
    public const string GuidFileFormat = "N";
    public const int WriteCheckBufferBytes = 1;

    public const string ZoneOffsetPrefix = "UTC";
    public const string UtcZoneId = "UTC";
    public static readonly IReadOnlyList<string> ZoneRegions = Array.AsReadOnly(
        ["Africa/", "America/", "Antarctica/", "Asia/", "Atlantic/", "Australia/", "Europe/", "Indian/", "Pacific/"]);
    public const string ZoneOffsetHoursFormat = "{0}{1}{2}";
    public const string ZoneOffsetMinutesFormat = "{0}{1}{2}:{3:00}";
    public const char ZoneOffsetPlus = '+';
    public const char ZoneOffsetMinus = '-';
    public const char ZoneIdSeparator = '/';
    public const char ZoneIdSpaceMarker = '_';
    public const char Space = ' ';

    public const string ExtraCalendarsField = "extraCalendars";
    public const string ExtraCalendarErrorPattern = @"^extraCalendars '(?<key>[^']*)'";
    public const string FieldPathPattern = @"^(?<path>[a-z][A-Za-z]*(?:\[\d+\])?(?:\.[a-z][A-Za-z]*)*)(?=[ .])";
    public const string ExtraCalendarNoKeyPrefix = "An extra calendar";
    public const string KeyGroup = "key";
    public const string PathGroup = "path";
    public const string FieldIndexFormat = "{0}[{1}]";
}
