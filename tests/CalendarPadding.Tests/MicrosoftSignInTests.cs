using System.Text;
using CalendarPadding.Auth;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Identity.Client;

namespace CalendarPadding.Tests;

public sealed class MicrosoftSignInTests
{
    private const string ClientId = "00000000-0000-0000-0000-000000000001";

    [Fact]
    public async Task RemoveOtherAccounts_KeepsOnlyTheSignedInAccount()
    {
        var app = PublicClientApplicationBuilder.Create(ClientId).Build();
        var cache = Encoding.UTF8.GetBytes(TwoAccountCache());
        app.UserTokenCache.SetBeforeAccess(args =>
        {
            if (cache is not null)
            {
                args.TokenCache.DeserializeMsalV3(cache);
                cache = null;
            }
        });
        var accounts = (await app.GetAccountsAsync()).ToList();
        Assert.Equal(2, accounts.Count);
        var kept = accounts.Single(a => a.Username == "second@example.com");

        await MicrosoftSignIn.RemoveOtherAccountsAsync(app, kept);

        var left = Assert.Single(await app.GetAccountsAsync());
        Assert.Equal(kept.HomeAccountId.Identifier, left.HomeAccountId.Identifier);
    }

    internal static string TwoAccountCache() => $$"""
        {
          "Account": {
            {{AccountEntry("uid1", "first@example.com")}},
            {{AccountEntry("uid2", "second@example.com")}}
          },
          "RefreshToken": {
            {{RefreshTokenEntry("uid1")}},
            {{RefreshTokenEntry("uid2")}}
          },
          "AccessToken": {},
          "IdToken": {},
          "AppMetadata": {}
        }
        """;

    private static string AccountEntry(string uid, string username) => $$"""
        "{{uid}}.utid-login.microsoftonline.com-utid": {
          "home_account_id": "{{uid}}.utid",
          "environment": "login.microsoftonline.com",
          "realm": "utid",
          "local_account_id": "{{uid}}",
          "username": "{{username}}",
          "authority_type": "MSSTS"
        }
        """;

    private static string RefreshTokenEntry(string uid) => $$"""
        "{{uid}}.utid-login.microsoftonline.com-refreshtoken-{{ClientId}}--": {
          "home_account_id": "{{uid}}.utid",
          "environment": "login.microsoftonline.com",
          "client_id": "{{ClientId}}",
          "credential_type": "RefreshToken",
          "secret": "sample-refresh-token"
        }
        """;

    [Fact]
    public async Task AuthProvider_ReadsTheAccountsProtectedStore()
    {
        Func<string, string?> getEnv = name => name == "PAD_MS_CLIENT_ID" ? ClientId : null;
        var stores = new FakeTokenStores();
        var signIn = new MicrosoftSignIn(NullLogger<MicrosoftSignIn>.Instance, getEnv, TestTokenStores.Create(getEnv, true, stores));

        var ex = await Assert.ThrowsAsync<PaddingConfigurationException>(() =>
            signIn.CreateTokenProvider("personal").GetAuthorizationTokenAsync(new Uri("https://graph.microsoft.com/v1.0/me/events")));

        Assert.Contains("sign-in personal", ex.Message);
        Assert.Equal(["tokens-personal.protected"], stores.Stores.Keys);
    }

    [Fact]
    public async Task AuthProvider_OnlyGivesTokensForGraphOverHttps()
    {
        var signIn = new MicrosoftSignIn(NullLogger<MicrosoftSignIn>.Instance, _ => null, TestTokenStores.Create(_ => null, false));
        var tokens = signIn.CreateTokenProvider("work");

        Assert.Equal(["graph.microsoft.com"], tokens.AllowedHosts);
        Assert.Equal(string.Empty, await tokens.GetAuthorizationTokenAsync(new Uri("https://graph.microsoft.com.example.com/v1.0/me/events")));
        Assert.Equal(string.Empty, await tokens.GetAuthorizationTokenAsync(new Uri("https://example.com/v1.0/me/events")));
        Assert.Equal(string.Empty, await tokens.GetAuthorizationTokenAsync(new Uri("http://graph.microsoft.com/v1.0/me/events")));
        await Assert.ThrowsAsync<PaddingConfigurationException>(() =>
            tokens.GetAuthorizationTokenAsync(new Uri("https://graph.microsoft.com/v1.0/me/events")));
    }

    [Theory]
    [InlineData("work", null, "organizations")]
    [InlineData("work", "", "organizations")]
    [InlineData("work", "   ", "organizations")]
    [InlineData("work", "sample-tenant-id", "sample-tenant-id")]
    [InlineData("personal", "sample-tenant-id", "consumers")]
    public void ResolveTenant_BlankMeansDefault(string accountKey, string? tenant, string expected)
    {
        Assert.Equal(expected, MicrosoftSignIn.ResolveTenant(accountKey, name => name == "PAD_MS_TENANT" ? tenant : null));
    }

    [Fact]
    public async Task AuthProvider_NoSavedSignIn_IsAMissingSignIn()
    {
        Func<string, string?> getEnv = name => name == "PAD_MS_CLIENT_ID" ? ClientId : null;
        var signIn = new MicrosoftSignIn(NullLogger<MicrosoftSignIn>.Instance, getEnv, TestTokenStores.Create(getEnv, true, new FakeTokenStores()));

        var ex = await Assert.ThrowsAsync<PaddingConfigurationException>(() =>
            signIn.CreateTokenProvider("work").GetAuthorizationTokenAsync(new Uri("https://graph.microsoft.com/v1.0/me/events")));

        Assert.Equal("No cached sign-in for 'work'. Run: sign-in work", ex.Message);
        Assert.Equal(SignInFailure.Missing, ex.SignIn);
        Assert.Equal("work", ex.Calendar);
    }

    [Theory]
    [InlineData(ClientId, null, true)]
    [InlineData("00000000-0000-0000-0000-000000000009", null, false)]
    [InlineData(ClientId, "consumers", false)]
    [InlineData(ClientId, "organizations", true)]
    [InlineData(ClientId, "common", true)]
    public void SavedSignInFits_ComparesTheAppIdAndTenantInUse(string clientId, string? tenant, bool fits)
    {
        Func<string, string?> getEnv = name => name switch
        {
            "PAD_MS_CLIENT_ID" => clientId,
            "PAD_MS_TENANT" => tenant,
            _ => null
        };
        var stores = TestTokenStores.Create(getEnv, true, new FakeTokenStores());
        stores.Open("tokens-work").Write(Encoding.UTF8.GetBytes(TwoAccountCache()));

        Assert.Equal(fits, new MicrosoftSignIn(NullLogger<MicrosoftSignIn>.Instance, getEnv, stores).SavedSignInFits("work"));
    }

    [Fact]
    public void SavedSignInFits_NothingSaved_Fits()
    {
        Func<string, string?> getEnv = name => name == "PAD_MS_CLIENT_ID" ? ClientId : null;
        var signIn = new MicrosoftSignIn(NullLogger<MicrosoftSignIn>.Instance, getEnv, TestTokenStores.Create(getEnv, true, new FakeTokenStores()));

        Assert.True(signIn.SavedSignInFits("work"));
        Assert.Null(signIn.ReadSaved("work"));
    }
}
