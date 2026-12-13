using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace CalendarPadding.Calendars.Graph;

// Sends Microsoft Graph v1.0 requests. Paths are relative to GraphBaseUrl; absolute URLs (next page links) are used as given.
public sealed class GraphClient(HttpClient http)
{
    private static readonly Uri BaseUri = new(Constants.GraphBaseUrl);

    public static HttpClient CreateHttpClient(IAccessTokenProvider tokens) =>
        CreateHttpClient(
            tokens,
            new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.All,
                MaxAutomaticRedirections = Constants.GraphMaxRedirects,
                PooledConnectionLifetime = TimeSpan.FromMinutes(Constants.GraphConnectionLifetimeMinutes)
            },
            TimeProvider.System,
            Task.Delay,
            TimeSpan.FromSeconds(Constants.GraphAttemptTimeoutSeconds));

    internal static HttpClient CreateHttpClient(
        IAccessTokenProvider tokens,
        HttpMessageHandler innerHandler,
        TimeProvider time,
        Func<TimeSpan, CancellationToken, Task> delay,
        TimeSpan attemptTimeout) =>
        new(new GraphAuthHandler(tokens)
        {
            InnerHandler = new GraphRetryHandler(time, delay, attemptTimeout, Constants.GraphRetryStatuses) { InnerHandler = innerHandler }
        })
        {
            Timeout = Timeout.InfiniteTimeSpan
        };

    public async Task<T?> GetAsync<T>(string url, IReadOnlyList<string> preferences, JsonTypeInfo<T> type, CancellationToken ct)
        where T : class
    {
        using var request = NewRequest(HttpMethod.Get, url);
        AddPreferences(request, preferences);
        using var response = await http.SendAsync(request, ct);
        await ThrowIfFailedAsync(response, ct);
        return ReadJson(await response.Content.ReadAsByteArrayAsync(ct), type);
    }

    // Returns the event Graph sends back.
    public Task<Event?> PostAsync<T>(
        string url, T body, JsonTypeInfo<T> type, IReadOnlyList<string> preferences, CancellationToken ct) =>
        SendJsonAsync(HttpMethod.Post, url, body, type, preferences, ct);

    // Returns the event Graph sends back.
    public Task<Event?> PatchAsync<T>(
        string url, T body, JsonTypeInfo<T> type, IReadOnlyList<string> preferences, CancellationToken ct) =>
        SendJsonAsync(HttpMethod.Patch, url, body, type, preferences, ct);

    public async Task DeleteAsync(string url, CancellationToken ct)
    {
        using var request = NewRequest(HttpMethod.Delete, url);
        using var response = await http.SendAsync(request, ct);
        await ThrowIfFailedAsync(response, ct);
    }

    private async Task<Event?> SendJsonAsync<T>(
        HttpMethod method, string url, T body, JsonTypeInfo<T> type, IReadOnlyList<string> preferences, CancellationToken ct)
    {
        using var request = NewRequest(method, url);
        AddPreferences(request, preferences);
        request.Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(body, type));
        request.Content.Headers.ContentType = new MediaTypeHeaderValue(Constants.GraphJsonContentType);
        using var response = await http.SendAsync(request, ct);
        await ThrowIfFailedAsync(response, ct);
        return ReadJson(await response.Content.ReadAsByteArrayAsync(ct), GraphJsonContext.Default.Event);
    }

    // Reads an empty body or a JSON value that is not an object as null.
    private static T? ReadJson<T>(byte[] bytes, JsonTypeInfo<T> type) where T : class
    {
        if (bytes.Length == 0)
        {
            return null;
        }
        var reader = new Utf8JsonReader(bytes);
        if (reader.Read() && reader.TokenType != JsonTokenType.StartObject)
        {
            reader.Skip();
            reader.Read();
            return null;
        }
        return JsonSerializer.Deserialize(bytes, type);
    }

    private static void AddPreferences(HttpRequestMessage request, IReadOnlyList<string> preferences)
    {
        foreach (var preference in preferences)
        {
            request.Headers.Add(Constants.GraphPreferHeader, preference);
        }
    }

    private static HttpRequestMessage NewRequest(HttpMethod method, string url)
    {
        var request = new HttpRequestMessage(method, new Uri(BaseUri, url));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(Constants.GraphJsonContentType));
        request.Headers.CacheControl = new CacheControlHeaderValue { NoStore = true, NoCache = true };
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue(new ProductHeaderValue(Constants.GraphUserAgent)));
        request.Headers.Add(Constants.GraphClientRequestIdHeader, Guid.NewGuid().ToString());
        return request;
    }

    private static async Task ThrowIfFailedAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }
        MainError? error = null;
        try
        {
            var body = ReadJson(await response.Content.ReadAsByteArrayAsync(ct), GraphJsonContext.Default.ODataErrorBody);
            error = body?.Error;
        }
        catch (JsonException)
        {
        }
        throw new ODataError { ResponseStatusCode = (int)response.StatusCode, Error = error };
    }
}
