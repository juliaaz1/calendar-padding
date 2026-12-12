using System.Text.RegularExpressions;
using CalendarPadding.Running;
using CalendarPadding.Settings;

namespace CalendarPadding.Window;

// The status file's errors in the window's words.
internal static partial class StatusText
{
    // Sign-in and network problems get the window's words. Any other error stays as it is.
    public static string? ForCheckError(string? error)
    {
        if (error is null)
        {
            return null;
        }
        var signIn = SignInNeeded().Match(error);
        if (signIn.Success)
        {
            var name = CalendarName(signIn.Groups[BridgeConstants.KeyGroup].Value);
            var format = signIn.Groups[BridgeConstants.MissingGroup].Success ? BridgeConstants.SignInTo
                : signIn.Groups[BridgeConstants.MismatchGroup].Success ? BridgeConstants.SignInMismatchFor
                : BridgeConstants.SignInExpiredFor;
            return string.Format(format, name);
        }
        if (BridgeConstants.SignInErrorTypes.Contains(error))
        {
            return BridgeConstants.SignInAgain;
        }
        return BridgeConstants.NetworkErrorTypes.Contains(error) ? BridgeConstants.CalendarUnreachable : error;
    }

    // One calendar's error from the last check in the window's words.
    public static string ForCalendarError(CalendarError error) => error.SignIn switch
    {
        Constants.SignInExpiredStatus => string.Format(BridgeConstants.SignInExpiredFor, CalendarName(error.Calendar)),
        Constants.SignInMismatchStatus => string.Format(BridgeConstants.SignInMismatchFor, CalendarName(error.Calendar)),
        Constants.SignInMissingStatus => string.Format(BridgeConstants.SignInTo, CalendarName(error.Calendar)),
        _ => ForCheckError(error.Error)!
    };

    // The service's errors for a missing app ID or client secret get the window's words. Other settings errors stay as they are.
    public static string? ForSettingsError(string? error) =>
        error?.Replace(ConnectionCheck.Message(MissingConnection.MicrosoftAppId), BridgeConstants.AddMicrosoftAppId)
            .Replace(ConnectionCheck.Message(MissingConnection.GoogleAppId), BridgeConstants.AddGoogleAppId)
            .Replace(ConnectionCheck.Message(MissingConnection.GoogleSecret), BridgeConstants.SaveGoogleSecret);

    private static string CalendarName(string key) =>
        key.Equals(Constants.WorkCalendarKey, StringComparison.OrdinalIgnoreCase) ? BridgeConstants.WorkCalendarName : key;

    [GeneratedRegex(BridgeConstants.SignInNeededPattern)]
    private static partial Regex SignInNeeded();
}
