using System.Net;
using System.Text;

namespace CalendarPadding.Tests;

public sealed record RecordedRequest(
    HttpMethod Method,
    Uri Url,
    IReadOnlyDictionary<string, string[]> Headers,
    string? Body);

public sealed class FakeHttpHandler(Func<HttpRequestMessage, string?, FakeResponse> respond) : HttpMessageHandler
{
    public List<RecordedRequest> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
        var headers = request.Headers.ToDictionary(h => h.Key, h => h.Value.ToArray(), StringComparer.OrdinalIgnoreCase);
        Requests.Add(new RecordedRequest(request.Method, request.RequestUri!, headers, body));

        var response = respond(request, body);
        var message = new HttpResponseMessage(response.Status);
        if (response.Json is not null)
        {
            message.Content = new StringContent(response.Json, Encoding.UTF8, "application/json");
        }
        if (response.Location is not null)
        {
            message.Headers.Location = new Uri(response.Location, UriKind.RelativeOrAbsolute);
        }
        if (response.RetryAfter is not null)
        {
            message.Headers.TryAddWithoutValidation("Retry-After", response.RetryAfter);
        }
        return message;
    }
}

public sealed record FakeResponse(HttpStatusCode Status, string? Json, string? RetryAfter = null, string? Location = null)
{
    public static FakeResponse Ok(string json) => new(HttpStatusCode.OK, json);

    public static FakeResponse NoContent() => new(HttpStatusCode.NoContent, null);
}
