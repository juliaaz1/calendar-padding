using System.Net;
using System.Net.Http.Headers;
using CalendarPadding.Security;

namespace CalendarPadding.Calendars.Google;

// Gives the saved access token of one Google calendar. When the token expires within TokenRefreshWindowMinutes or Google
// refused it, it first takes a newer saved token, and otherwise refreshes the token with the refresh token and saves the
// result. After Google rejects the refresh token, the next call loads the saved token again.
public sealed class StoredGoogleCredential(string calendarKey, GoogleTokenDataStore store, GoogleTokenClient tokens, TimeProvider time)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private GoogleToken? _token;

    // refused is an access token Google answered 401 to, or null.
    public async Task<string> AccessTokenAsync(string? refused, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            _token ??= store.Load(calendarKey) ?? throw Missing();
            if (Usable(_token, refused) is { } access)
            {
                return access;
            }
            if (store.Load(calendarKey) is { } saved && IsNewer(saved, _token))
            {
                _token = saved;
                if (Usable(_token, refused) is { } savedAccess)
                {
                    return savedAccess;
                }
            }
            if (string.IsNullOrEmpty(_token.RefreshToken))
            {
                _token = null;
                throw Rejected(null);
            }
            var started = _token;
            GoogleToken refreshed;
            try
            {
                refreshed = await tokens.RefreshAsync(started.RefreshToken, ct);
            }
            catch (GoogleTokenException ex) when (ex.Error == Constants.GoogleInvalidGrant)
            {
                _token = null;
                throw Rejected(ex);
            }
            if (store.Load(calendarKey) is { } signedIn && IsNewer(signedIn, started))
            {
                _token = signedIn;
                return signedIn.AccessToken is { Length: > 0 } stored ? stored : refreshed.AccessToken!;
            }
            refreshed.RefreshToken ??= started.RefreshToken;
            _token = refreshed;
            store.Save(calendarKey, refreshed);
            return refreshed.AccessToken!;
        }
        finally
        {
            _gate.Release();
        }
    }

    // The access token, or null when there is none, Google refused it or it needs a refresh.
    private string? Usable(GoogleToken token, string? refused) =>
        token.AccessToken is { Length: > 0 } access && access != refused && !token.NeedsRefresh(time.GetUtcNow().UtcDateTime)
            ? access
            : null;

    private static bool IsNewer(GoogleToken saved, GoogleToken current) =>
        saved.IssuedAtUtc() is { } savedAt && (current.IssuedAtUtc() is not { } currentAt || savedAt > currentAt);

    private PaddingConfigurationException Missing() =>
        new(string.Format(Constants.NoSavedSignInFormat, calendarKey)) { SignIn = SignInFailure.Missing, Calendar = calendarKey };

    private PaddingConfigurationException Rejected(Exception? inner) =>
        new(string.Format(Constants.GoogleSignInRejectedFormat, calendarKey), inner) { SignIn = SignInFailure.Expired, Calendar = calendarKey };
}

// Adds the calendar's access token to https requests for the Calendar API host. After a 401 it sends the request once
// more with a refreshed token.
public sealed class GoogleAuthHandler(StoredGoogleCredential credential) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (request.RequestUri is not { } uri
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.Equals(uri.Host, GoogleConstants.CalendarHost, StringComparison.OrdinalIgnoreCase))
        {
            return await base.SendAsync(request, ct);
        }
        var token = await credential.AccessTokenAsync(null, ct);
        request.Headers.Authorization = new AuthenticationHeaderValue(Constants.BearerScheme, token);
        var response = await base.SendAsync(request, ct);
        if (response.StatusCode != HttpStatusCode.Unauthorized)
        {
            return response;
        }
        response.Dispose();
        token = await credential.AccessTokenAsync(token, ct);
        request.Headers.Authorization = new AuthenticationHeaderValue(Constants.BearerScheme, token);
        return await base.SendAsync(request, ct);
    }
}
