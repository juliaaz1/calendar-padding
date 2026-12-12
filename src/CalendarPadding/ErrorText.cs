using CalendarPadding.Calendars.Google;
using CalendarPadding.Calendars.Graph;

namespace CalendarPadding;

public static class ErrorText
{
    public static string Describe(Exception ex) => ex switch
    {
        PaddingConfigurationException => ex.Message,
        ODataError graph => string.IsNullOrWhiteSpace(graph.Error?.Code)
            ? $"{nameof(ODataError)} {graph.ResponseStatusCode}"
            : $"{nameof(ODataError)} {graph.ResponseStatusCode} {graph.Error.Code}",
        GoogleApiError google => string.IsNullOrWhiteSpace(google.Reason)
            ? $"{nameof(GoogleApiError)} {google.ResponseStatusCode}"
            : $"{nameof(GoogleApiError)} {google.ResponseStatusCode} {google.Reason}",
        GoogleTokenException { StatusCode: null } token => $"{nameof(GoogleTokenException)} {token.Error}",
        GoogleTokenException { Error: null } token => $"{nameof(GoogleTokenException)} {token.StatusCode}",
        GoogleTokenException token => $"{nameof(GoogleTokenException)} {token.StatusCode} {token.Error}",
        _ => ex.GetType().Name
    };
}
