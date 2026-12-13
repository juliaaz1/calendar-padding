namespace CalendarPadding.Calendars.Graph;

public interface IAccessTokenProvider
{
    IReadOnlyCollection<string> AllowedHosts { get; }

    // Returns an empty string for a URL that must not carry the token. forceRefresh gets a new token instead of a cached one.
    Task<string> GetAuthorizationTokenAsync(Uri uri, bool forceRefresh = false, CancellationToken ct = default);
}
