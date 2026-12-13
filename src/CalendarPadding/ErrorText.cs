using System.Net;
using System.Security.Cryptography;
using CalendarPadding.Calendars.Google;
using CalendarPadding.Calendars.Graph;

namespace CalendarPadding;

// A short text for an error that holds no calendar content: the message of errors written for the user, a sentence for
// sign-in and secure storage failures, otherwise the error's type with its status and code.
public static class ErrorText
{
    public static string Describe(Exception ex) => ex switch
    {
        PaddingConfigurationException or InvalidDataException => ex.Message,
        ODataError graph => string.IsNullOrWhiteSpace(graph.Error?.Code)
            ? $"{nameof(ODataError)} {graph.ResponseStatusCode}"
            : $"{nameof(ODataError)} {graph.ResponseStatusCode} {graph.Error.Code}",
        GoogleApiError google => string.IsNullOrWhiteSpace(google.Reason)
            ? $"{nameof(GoogleApiError)} {google.ResponseStatusCode}"
            : $"{nameof(GoogleApiError)} {google.ResponseStatusCode} {google.Reason}",
        GoogleTokenException { StatusCode: null } token => $"{nameof(GoogleTokenException)} {token.Error}",
        GoogleTokenException { Error: null } token => $"{nameof(GoogleTokenException)} {token.StatusCode}",
        GoogleTokenException token => $"{nameof(GoogleTokenException)} {token.StatusCode} {token.Error}",
        HttpRequestException { StatusCode: { } status } => $"{nameof(HttpRequestException)} {(int)status}",
        HttpListenerException => Constants.SignInLoopbackFailedMessage,
        CryptographicException => Constants.SecureStorageFailedMessage,
        _ => ex.GetType().Name
    };
}
