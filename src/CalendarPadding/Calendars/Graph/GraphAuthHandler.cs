using System.Net;
using System.Net.Http.Headers;

namespace CalendarPadding.Calendars.Graph;

// Adds the token to a request that has none. A 401 to a request it added the token to is sent once more with a fresh token.
public sealed class GraphAuthHandler(IAccessTokenProvider tokens) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (request.Headers.Authorization is not null || request.RequestUri is not { } uri)
        {
            return await base.SendAsync(request, ct);
        }
        var token = await tokens.GetAuthorizationTokenAsync(uri, false, ct);
        if (string.IsNullOrEmpty(token))
        {
            return await base.SendAsync(request, ct);
        }
        request.Headers.Authorization = new AuthenticationHeaderValue(Constants.BearerScheme, token);
        var response = await base.SendAsync(request, ct);
        if (response.StatusCode != HttpStatusCode.Unauthorized)
        {
            return response;
        }
        string fresh;
        try
        {
            fresh = await tokens.GetAuthorizationTokenAsync(uri, true, ct);
        }
        catch
        {
            response.Dispose();
            throw;
        }
        if (string.IsNullOrEmpty(fresh))
        {
            return response;
        }
        response.Dispose();
        request.Headers.Authorization = new AuthenticationHeaderValue(Constants.BearerScheme, fresh);
        return await base.SendAsync(request, ct);
    }
}
