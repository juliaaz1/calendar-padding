using System.Net.Http.Headers;

namespace CalendarPadding.Calendars.Graph;

public sealed class GraphAuthHandler(IAccessTokenProvider tokens) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (request.Headers.Authorization is null && request.RequestUri is { } uri)
        {
            var token = await tokens.GetAuthorizationTokenAsync(uri, ct);
            if (!string.IsNullOrEmpty(token))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue(Constants.BearerScheme, token);
            }
        }
        return await base.SendAsync(request, ct);
    }
}
