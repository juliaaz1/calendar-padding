using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using CalendarPadding.Calendars.Google;
using CalendarPadding.Calendars.Graph;
using CalendarPadding.Running;
using CalendarPadding.Settings;

namespace CalendarPadding.Window;

// The status file's errors in the window's words.
internal static partial class StatusText
{
    // Sign-in problems and error types with their status and code get the window's words. A sentence stays as it is.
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
        var code = ErrorCode().Match(error);
        return code.Success ? ForErrorCode(error, code) : error;
    }

    private static string ForErrorCode(string error, Match match)
    {
        var type = match.Groups[BridgeConstants.TypeGroup].Value;
        var statusGroup = match.Groups[BridgeConstants.StatusGroup];
        int? status = statusGroup.Success ? int.Parse(statusGroup.Value, CultureInfo.InvariantCulture) : null;
        var codeGroup = match.Groups[BridgeConstants.CodeGroup];
        var code = codeGroup.Success ? codeGroup.Value : null;
        if (status is { } retried && WillPassOnItsOwn(retried))
        {
            return BridgeConstants.CalendarUnreachable;
        }
        return type switch
        {
            nameof(HttpRequestException) when status is { } value => ForCalendarLink(value),
            nameof(ODataError) when status is { } value => ForMicrosoft(value),
            nameof(GoogleApiError) when status is { } value => ForGoogle(value, code),
            nameof(GoogleTokenException) when code is not null => ForGoogleToken(code),
            nameof(GoogleTokenException) => string.Format(BridgeConstants.GoogleTokenRefusedFormat, status),
            _ when BridgeConstants.SignInErrorTypes.Contains(error) => BridgeConstants.SignInAgain,
            _ when BridgeConstants.NetworkErrorTypes.Contains(error) => BridgeConstants.CalendarUnreachable,
            _ when BridgeConstants.UnreadableAnswerTypes.Contains(error) => BridgeConstants.CalendarAnswerUnreadable,
            _ => string.Format(BridgeConstants.UnexpectedErrorFormat, error)
        };
    }

    private static bool WillPassOnItsOwn(int status) =>
        status is (int)HttpStatusCode.RequestTimeout or (int)HttpStatusCode.TooManyRequests
        || status >= (int)HttpStatusCode.InternalServerError;

    private static string ForCalendarLink(int status) => status switch
    {
        (int)HttpStatusCode.Unauthorized or (int)HttpStatusCode.Forbidden => BridgeConstants.CalendarRefused,
        >= (int)HttpStatusCode.MultipleChoices and < (int)HttpStatusCode.BadRequest => BridgeConstants.CalendarRefused,
        (int)HttpStatusCode.NotFound or (int)HttpStatusCode.Gone => BridgeConstants.CalendarLinkGone,
        _ => string.Format(BridgeConstants.CalendarAnsweredFormat, status)
    };

    private static string ForMicrosoft(int status) => status switch
    {
        (int)HttpStatusCode.Unauthorized => BridgeConstants.MicrosoftSignInRefused,
        (int)HttpStatusCode.Forbidden => BridgeConstants.MicrosoftAccessDenied,
        (int)HttpStatusCode.NotFound => BridgeConstants.MicrosoftCalendarNotFound,
        _ => string.Format(BridgeConstants.MicrosoftAnsweredFormat, status)
    };

    private static string ForGoogle(int status, string? reason) => status switch
    {
        (int)HttpStatusCode.Unauthorized => BridgeConstants.GoogleSignInRefused,
        (int)HttpStatusCode.Forbidden when reason is not null && GoogleConstants.RateLimitReasons.Contains(reason) =>
            BridgeConstants.GoogleBusy,
        (int)HttpStatusCode.Forbidden => BridgeConstants.GoogleAccessDenied,
        (int)HttpStatusCode.NotFound => BridgeConstants.GoogleCalendarNotFound,
        _ => string.Format(BridgeConstants.GoogleAnsweredFormat, status)
    };

    private static string ForGoogleToken(string error) =>
        BridgeConstants.GoogleAppGoneErrors.Contains(error) ? BridgeConstants.GoogleAppGone
        : error == Constants.GoogleInvalidGrant ? BridgeConstants.SignInAgain
        : string.Format(BridgeConstants.GoogleTokenRefusedFormat, error);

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

    internal static string CalendarName(string key) =>
        key.Equals(Constants.WorkCalendarKey, StringComparison.OrdinalIgnoreCase) ? BridgeConstants.WorkCalendarName : key;

    [GeneratedRegex(BridgeConstants.ErrorCodePattern)]
    private static partial Regex ErrorCode();

    [GeneratedRegex(BridgeConstants.SignInNeededPattern)]
    private static partial Regex SignInNeeded();
}
