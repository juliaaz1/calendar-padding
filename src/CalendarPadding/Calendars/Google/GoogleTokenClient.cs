using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using CalendarPadding.Calendars.Graph;

namespace CalendarPadding.Calendars.Google;

public sealed record GoogleApp(string ClientId, string ClientSecret);

// Calls Google's OAuth token endpoint: trades a sign-in code for tokens and refreshes an access token.
public sealed class GoogleTokenClient(HttpClient http, GoogleApp app, TimeProvider time)
{
    public static HttpClient CreateHttpClient() =>
        CreateHttpClient(
            new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.All,
                AllowAutoRedirect = false,
                PooledConnectionLifetime = TimeSpan.FromMinutes(Constants.GraphConnectionLifetimeMinutes)
            },
            TimeProvider.System,
            Task.Delay,
            TimeSpan.FromSeconds(Constants.GraphAttemptTimeoutSeconds));

    internal static HttpClient CreateHttpClient(
        HttpMessageHandler innerHandler,
        TimeProvider time,
        Func<TimeSpan, CancellationToken, Task> delay,
        TimeSpan attemptTimeout) =>
        new(new GraphRetryHandler(time, delay, attemptTimeout, GoogleConstants.RetryStatuses) { InnerHandler = innerHandler })
        {
            Timeout = Timeout.InfiniteTimeSpan
        };

    public Task<GoogleToken> ExchangeCodeAsync(string code, string codeVerifier, Uri redirectUri, CancellationToken ct) =>
        PostAsync(
            [
                new(GoogleConstants.CodeParam, code),
                new(GoogleConstants.CodeVerifierParam, codeVerifier),
                new(GoogleConstants.RedirectUriParam, redirectUri.AbsoluteUri),
                new(GoogleConstants.GrantTypeParam, GoogleConstants.GrantTypeAuthorizationCode)
            ],
            ct);

    public Task<GoogleToken> RefreshAsync(string refreshToken, CancellationToken ct) =>
        PostAsync(
            [
                new(GoogleConstants.RefreshTokenParam, refreshToken),
                new(GoogleConstants.GrantTypeParam, GoogleConstants.GrantTypeRefreshToken)
            ],
            ct);

    // Returns the answer with its issue time set to now. Throws GoogleTokenException when the endpoint refuses or the
    // answer has no access token.
    private async Task<GoogleToken> PostAsync(List<KeyValuePair<string, string>> form, CancellationToken ct)
    {
        form.Add(new(GoogleConstants.ClientIdParam, app.ClientId));
        form.Add(new(GoogleConstants.ClientSecretParam, app.ClientSecret));
        using var request = new HttpRequestMessage(HttpMethod.Post, GoogleConstants.TokenUrl) { Content = new FormUrlEncodedContent(form) };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(GoogleConstants.JsonContentType));
        request.Headers.CacheControl = new CacheControlHeaderValue { NoStore = true, NoCache = true };
        using var response = await http.SendAsync(request, ct);
        var body = await ReadLimits.ReadBodyAsync(response.Content, Constants.MaxCalendarResponseBytes, ct);
        var status = (int)response.StatusCode;
        if (!response.IsSuccessStatusCode)
        {
            throw new GoogleTokenException { StatusCode = status, Error = ErrorCode(body) };
        }
        GoogleToken? token = null;
        try
        {
            token = JsonSerializer.Deserialize(body, GoogleJsonContext.Default.GoogleToken);
        }
        catch (JsonException)
        {
        }
        if (string.IsNullOrEmpty(token?.AccessToken))
        {
            throw new GoogleTokenException { StatusCode = status };
        }
        token.SetIssued(time.GetUtcNow().UtcDateTime);
        return token;
    }

    private static string? ErrorCode(string body)
    {
        try
        {
            return JsonSerializer.Deserialize(body, GoogleJsonContext.Default.GoogleTokenError)?.Error;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
