using System.Text;
using CalendarPadding.Auth;

namespace CalendarPadding.Tests;

public sealed class SavedMicrosoftSignInTests
{
    private const string App = "11111111-1111-1111-1111-111111111111";
    private const string OtherApp = "22222222-2222-2222-2222-222222222222";
    private const string Tenant = "33333333-3333-3333-3333-333333333333";
    private const string Consumers = "9188040d-6c67-4c5b-b112-36a304b66dad";

    private static byte[] Cache(string realm, string clientId, params long[] cachedAt)
    {
        var tokens = string.Join(",", cachedAt.Select((t, i) => $$"""
            "at{{i}}": { "client_id": "{{clientId}}", "realm": "{{realm}}", "cached_at": "{{t}}", "secret": "sample-access-token" }
            """));
        return Encoding.UTF8.GetBytes($$"""
            {
              "Account": { "a": { "realm": "{{realm}}", "username": "someone@example.com" } },
              "RefreshToken": { "r": { "client_id": "{{clientId}}", "secret": "sample-refresh-token" } },
              "AccessToken": { {{tokens}} },
              "IdToken": {},
              "AppMetadata": {}
            }
            """);
    }

    [Fact]
    public void Parse_ReadsAccountAppAndNewestAccessTokenTime()
    {
        var saved = SavedMicrosoftSignIn.Parse(Cache(Tenant, App, 1765400000, 1765450000))!;

        Assert.True(saved.HasAccount);
        Assert.Equal([App], saved.ClientIds);
        Assert.Equal([Tenant], saved.Realms);
        Assert.Equal(DateTime.UnixEpoch.AddSeconds(1765450000), saved.SavedAtUtc);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("[]")]
    [InlineData("not json")]
    public void Parse_NothingUsable_IsNull(string? text)
    {
        Assert.Null(SavedMicrosoftSignIn.Parse(text is null ? null : Encoding.UTF8.GetBytes(text)));
    }

    [Fact]
    public void Parse_NoAccessToken_HasNoTime()
    {
        var saved = SavedMicrosoftSignIn.Parse(Encoding.UTF8.GetBytes("""{"Account":{}}"""))!;

        Assert.False(saved.HasAccount);
        Assert.Null(saved.SavedAtUtc);
        Assert.True(saved.Fits(App, "organizations"));
    }

    [Theory]
    [InlineData(Tenant, App, App, "organizations", true)]
    [InlineData(Tenant, App, OtherApp, "organizations", false)]
    [InlineData(Tenant, App, App, Tenant, true)]
    [InlineData(Tenant, App, App, "44444444-4444-4444-4444-444444444444", false)]
    [InlineData(Tenant, App, App, "consumers", false)]
    [InlineData(Tenant, App, App, "contoso.onmicrosoft.com", true)]
    [InlineData(Consumers, App, App, "contoso.onmicrosoft.com", false)]
    [InlineData(Consumers, App, App, "consumers", true)]
    [InlineData(Consumers, App, App, "organizations", false)]
    [InlineData(Consumers, App, App, Tenant, false)]
    [InlineData(Consumers, App, App, "common", true)]
    [InlineData(Consumers, App, null, "consumers", true)]
    [InlineData("consumers", App, App, "consumers", true)]
    [InlineData("consumers", App, App, "common", true)]
    [InlineData("consumers", App, App, "organizations", false)]
    [InlineData("consumers", App, App, Tenant, false)]
    [InlineData("consumers", App, App, "contoso.onmicrosoft.com", false)]
    public void Fits_ComparesTheAppIdAndTenant(string realm, string savedApp, string? app, string tenant, bool fits)
    {
        Assert.Equal(fits, SavedMicrosoftSignIn.Parse(Cache(realm, savedApp, 1765400000))!.Fits(app, tenant));
    }
}
