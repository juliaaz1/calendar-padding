namespace CalendarPadding.Calendars.Graph;

public interface IAccessTokenProvider
{
    IReadOnlyCollection<string> AllowedHosts { get; }

    // Returns an empty string for a URL that must not carry the token.
    Task<string> GetAuthorizationTokenAsync(Uri uri, CancellationToken ct = default);
}
