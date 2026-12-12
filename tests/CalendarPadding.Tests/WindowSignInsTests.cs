using System.Text;
using CalendarPadding.Auth;
using CalendarPadding.Window;
using Microsoft.Extensions.Logging.Abstractions;

namespace CalendarPadding.Tests;

public sealed class WindowSignInsTests : IDisposable
{
    private static readonly byte[] MsalCache = Encoding.UTF8.GetBytes("""{"Account":{"a":{}}}""");

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pad-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTokenStores _stores = new();
    private readonly Dictionary<string, string> _env = [];

    public WindowSignInsTests()
    {
        Directory.CreateDirectory(_dir);
        _env[Constants.DataDirEnv] = _dir;
        File.WriteAllText(SettingsPath, """
            timeZone: UTC
            extraCalendars:
              - key: home
                type: Google
              - key: other
                type: Outlook
              - key: feed
                type: Ics
                urlEnv: FEED_URL
            """);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private string SettingsPath => Path.Combine(_dir, "settings.yaml");

    private WindowSignIns SignIns(bool protectionAvailable = true)
    {
        var factory = TestTokenStores.Create(_env.GetValueOrDefault, protectionAvailable, _stores);
        return new WindowSignIns(factory, _env.GetValueOrDefault, SettingsPath, NullLoggerFactory.Instance);
    }

    private FakeTokenStore Microsoft(string key) =>
        (FakeTokenStore)_stores.Open(Constants.TokenFilePrefix + key + Constants.ProtectedTokenFileExtension);

    private Task SaveGoogle(string key)
    {
        var factory = TestTokenStores.Create(_env.GetValueOrDefault, protectionAvailable: true, _stores);
        GoogleSignIn.CreateDataStore(factory, NullLogger.Instance).Save(key, new CalendarPadding.Calendars.Google.GoogleToken { AccessToken = "token" });
        return Task.CompletedTask;
    }

    private bool HasGoogle(string key)
    {
        var factory = TestTokenStores.Create(_env.GetValueOrDefault, protectionAvailable: true, _stores);
        return GoogleSignIn.CreateDataStore(factory, NullLogger.Instance).HasToken(key);
    }

    [Fact]
    public async Task SignOut_Microsoft_DeletesOnlyThatKey()
    {
        Microsoft("work").Write(MsalCache);
        Microsoft("other").Write(MsalCache);

        await SignIns().SignOutAsync("work");

        Assert.Null(Microsoft("work").Data);
        Assert.Equal(MsalCache, Microsoft("other").Data);
    }

    [Fact]
    public async Task SignOut_Google_DeletesItsToken()
    {
        await SaveGoogle("home");
        Microsoft("work").Write(MsalCache);

        await SignIns().SignOutAsync("home");

        Assert.False(HasGoogle("home"));
        Assert.Equal(MsalCache, Microsoft("work").Data);
    }

    [Fact]
    public async Task SignOut_KeyNotInSettings_IsPlainError()
    {
        var ex = await Assert.ThrowsAsync<PaddingConfigurationException>(() => SignIns().SignOutAsync("nope"));

        Assert.Equal(string.Format(BridgeConstants.CalendarNotSaved, "nope"), ex.Message);
    }

    [Fact]
    public void List_ReportsEachCalendarsState()
    {
        Microsoft("work").Write(MsalCache);

        var list = SignIns().List();

        Assert.Equal(["work", "home", "other", "feed"], list.Select(c => c.Key));
        Assert.Equal(["microsoft", "google", "microsoft", "none"], list.Select(c => c.Kind));
        Assert.Equal(["signedIn", "signedOut", "signedOut", "notNeeded"], list.Select(c => c.State));
    }

    private static byte[] CacheFor(string clientId, string realm, long cachedAt) => Encoding.UTF8.GetBytes($$"""
        {
          "Account": { "a": { "realm": "{{realm}}" } },
          "AccessToken": { "t": { "client_id": "{{clientId}}", "realm": "{{realm}}", "cached_at": "{{cachedAt}}" } }
        }
        """);

    [Fact]
    public void List_SavedSignInForAnotherAppOrTenant_IsMismatch()
    {
        _env[Constants.MsClientIdEnv] = "11111111-1111-1111-1111-111111111111";
        Microsoft("work").Write(CacheFor("22222222-2222-2222-2222-222222222222", "33333333-3333-3333-3333-333333333333", 1765400000));
        Microsoft("other").Write(CacheFor("11111111-1111-1111-1111-111111111111", "9188040d-6c67-4c5b-b112-36a304b66dad", 1765400000));

        var list = SignIns().List();

        Assert.Equal("mismatch", list.Single(c => c.Key == "work").State);
        Assert.Equal("signedIn", list.Single(c => c.Key == "other").State);
    }

    [Fact]
    public async Task List_GivesWhenEachSignInWasSaved()
    {
        _env[Constants.MsClientIdEnv] = "11111111-1111-1111-1111-111111111111";
        Microsoft("work").Write(CacheFor("11111111-1111-1111-1111-111111111111", "33333333-3333-3333-3333-333333333333", 1765400000));
        var factory = TestTokenStores.Create(_env.GetValueOrDefault, protectionAvailable: true, _stores);
        var issued = new DateTime(2026, 12, 10, 9, 30, 0, DateTimeKind.Utc);
        GoogleSignIn.CreateDataStore(factory, NullLogger.Instance)
            .Save("home", new CalendarPadding.Calendars.Google.GoogleToken { AccessToken = "a", IssuedUtc = issued });

        var list = SignIns().List();

        Assert.Equal(DateTime.UnixEpoch.AddSeconds(1765400000), list.Single(c => c.Key == "work").SavedAtUtc);
        Assert.Equal(issued, list.Single(c => c.Key == "home").SavedAtUtc);
        Assert.Equal("signedIn", list.Single(c => c.Key == "home").State);
    }

    [Fact]
    public void List_SettingsThatDoNotLoad_ListsWorkOnly()
    {
        File.WriteAllText(SettingsPath, "timeZone: [broken\n");

        Assert.Equal(["work"], SignIns().List().Select(c => c.Key));
    }

    [Fact]
    public async Task SignIn_WithoutMicrosoftAppId_IsPlainError()
    {
        var ex = await Assert.ThrowsAsync<PaddingConfigurationException>(() => SignIns().SignInAsync("work", CancellationToken.None));

        Assert.Equal(BridgeConstants.MicrosoftAppIdMissing, ex.Message);
    }

    [Fact]
    public async Task SignIn_WithoutGoogleAppId_IsPlainError()
    {
        var ex = await Assert.ThrowsAsync<PaddingConfigurationException>(() => SignIns().SignInAsync("home", CancellationToken.None));

        Assert.Equal(BridgeConstants.GoogleAppMissing, ex.Message);
    }

    [Fact]
    public async Task SignIn_CalendarWithoutSignIn_IsPlainError()
    {
        var ex = await Assert.ThrowsAsync<PaddingConfigurationException>(() => SignIns().SignInAsync("feed", CancellationToken.None));

        Assert.Equal(string.Format(BridgeConstants.SignInNotNeeded, "feed"), ex.Message);
    }

    [Fact]
    public async Task SignIn_NoKeyringAndNoKey_GivesTheKeyringMessage()
    {
        var ex = await Assert.ThrowsAsync<PaddingConfigurationException>(
            () => SignIns(protectionAvailable: false).SignInAsync("home", CancellationToken.None));

        Assert.Contains("keyring", ex.Message);
        Assert.Contains(Constants.EncryptionKeyEnv, ex.Message);
    }
}
