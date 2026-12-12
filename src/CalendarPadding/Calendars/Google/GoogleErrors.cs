using System.Globalization;

namespace CalendarPadding.Calendars.Google;

// A Calendar API answer that was not a success. Reason is the first error's reason, or the error status.
public sealed class GoogleApiError : Exception
{
    public int ResponseStatusCode { get; init; }

    public string? Reason { get; init; }

    public override string Message =>
        string.Format(CultureInfo.InvariantCulture, GoogleConstants.ApiErrorMessageFormat, ResponseStatusCode);
}

// A refusal from the token endpoint or the sign-in page. Error is the OAuth error code, such as invalid_grant or
// access_denied. StatusCode is null for a refusal the browser brought back.
public sealed class GoogleTokenException : Exception
{
    public int? StatusCode { get; init; }

    public string? Error { get; init; }

    public override string Message =>
        string.Format(CultureInfo.InvariantCulture, GoogleConstants.TokenErrorMessageFormat, Error ?? StatusCode?.ToString(CultureInfo.InvariantCulture));
}
