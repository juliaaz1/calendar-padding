using System.Security.Cryptography;
using System.Text;
using CalendarPadding.Auth;
using CalendarPadding.Security;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Identity.Client;

namespace CalendarPadding.Tests;

public sealed class MsalCacheBinderTests : IDisposable
{
    private const string ClientId = "00000000-0000-0000-0000-000000000001";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pad-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    [Fact]
    public async Task BeforeAccess_FileWrittenWithOtherKey_TreatsCacheAsEmpty()
    {
        var path = Path.Combine(_dir, "tokens-test.bin");
        new EncryptedFileStore(path, RandomNumberGenerator.GetBytes(32)).Write([1, 2, 3]);
        var app = PublicClientApplicationBuilder.Create(Guid.NewGuid().ToString()).Build();
        MsalCacheBinder.Bind(app.UserTokenCache, new EncryptedFileStore(path, RandomNumberGenerator.GetBytes(32)), NullLogger.Instance);

        var accounts = await app.GetAccountsAsync();

        Assert.Empty(accounts);
    }

    [Fact]
    public async Task BeforeAccess_StoreCantBeRead_TreatsCacheAsEmptyAndWarns()
    {
        var store = new FakeTokenStore("tokens-test") { Unreadable = true };
        var logger = new CapturingLogger<MsalCacheBinderTests>();
        var app = PublicClientApplicationBuilder.Create(ClientId).Build();
        MsalCacheBinder.Bind(app.UserTokenCache, store, logger);

        var accounts = await app.GetAccountsAsync();

        Assert.Empty(accounts);
        var warning = Assert.Single(logger.Warnings);
        Assert.Contains("tokens-test", warning);
        Assert.Contains("test protection", warning);
        Assert.Contains("sign-in", warning);
        Assert.Equal(0, store.Writes);
    }

    [Fact]
    public async Task BeforeAccess_KeychainReadFails_TreatsCacheAsEmptyAndWarns()
    {
        var keychain = new FakeKeychainStorage { ReadFailure = new InvalidOperationException("Sample keychain failure.") };
        var store = new ProtectedTokenStore(_dir, "tokens-test.protected", keychain);
        var logger = new CapturingLogger<MsalCacheBinderTests>();
        var app = PublicClientApplicationBuilder.Create(ClientId).Build();
        MsalCacheBinder.Bind(app.UserTokenCache, store, logger);

        var accounts = await app.GetAccountsAsync();

        Assert.Empty(accounts);
        var warning = Assert.Single(logger.Warnings);
        Assert.Contains("tokens-test.protected", warning);
        Assert.Contains("sign-in", warning);
    }

    [Fact]
    public async Task Cache_ReadsFromAndWritesChangesToTheStore()
    {
        var store = new FakeTokenStore("tokens-test") { Data = Encoding.UTF8.GetBytes(MicrosoftSignInTests.TwoAccountCache()) };
        var app = PublicClientApplicationBuilder.Create(ClientId).Build();
        MsalCacheBinder.Bind(app.UserTokenCache, store, NullLogger.Instance);
        var accounts = (await app.GetAccountsAsync()).ToList();
        Assert.Equal(2, accounts.Count);

        await MicrosoftSignIn.RemoveOtherAccountsAsync(app, accounts.Single(a => a.Username == "second@example.com"));

        Assert.True(store.Writes > 0);
        var reloaded = PublicClientApplicationBuilder.Create(ClientId).Build();
        MsalCacheBinder.Bind(reloaded.UserTokenCache, store, NullLogger.Instance);
        Assert.Equal("second@example.com", Assert.Single(await reloaded.GetAccountsAsync()).Username);
    }

    [Fact]
    public async Task Cache_SignInSavedByAnotherProcess_IsReadAtTheNextAccessOfTheSameApp()
    {
        var store = new FakeTokenStore("tokens-test");
        var app = PublicClientApplicationBuilder.Create(ClientId).Build();
        MsalCacheBinder.Bind(app.UserTokenCache, store, NullLogger.Instance);
        Assert.Empty(await app.GetAccountsAsync());

        store.Data = Encoding.UTF8.GetBytes(MicrosoftSignInTests.TwoAccountCache());

        Assert.Equal(2, (await app.GetAccountsAsync()).Count());
    }

    [Fact]
    public async Task Cache_ReplacedByAnotherProcess_DropsAccountsThatAreNoLongerSaved()
    {
        var store = new FakeTokenStore("tokens-test") { Data = Encoding.UTF8.GetBytes(MicrosoftSignInTests.TwoAccountCache()) };
        var app = PublicClientApplicationBuilder.Create(ClientId).Build();
        MsalCacheBinder.Bind(app.UserTokenCache, store, NullLogger.Instance);
        Assert.Equal(2, (await app.GetAccountsAsync()).Count());
        var other = new FakeTokenStore("tokens-other") { Data = store.Data };
        var otherApp = PublicClientApplicationBuilder.Create(ClientId).Build();
        MsalCacheBinder.Bind(otherApp.UserTokenCache, other, NullLogger.Instance);
        await MicrosoftSignIn.RemoveOtherAccountsAsync(
            otherApp, (await otherApp.GetAccountsAsync()).Single(a => a.Username == "second@example.com"));

        store.Data = other.Data;

        Assert.Equal("second@example.com", Assert.Single(await app.GetAccountsAsync()).Username);
    }

    [Fact]
    public async Task Cache_UnreadableAfterALoad_KeepsTheLoadedAccounts()
    {
        var store = new FakeTokenStore("tokens-test") { Data = Encoding.UTF8.GetBytes(MicrosoftSignInTests.TwoAccountCache()) };
        var app = PublicClientApplicationBuilder.Create(ClientId).Build();
        MsalCacheBinder.Bind(app.UserTokenCache, store, NullLogger.Instance);
        Assert.Equal(2, (await app.GetAccountsAsync()).Count());

        store.Unreadable = true;

        Assert.Equal(2, (await app.GetAccountsAsync()).Count());
    }

    [Fact]
    public async Task Cache_DeletedByAnotherProcess_HasNoAccounts()
    {
        var store = new FakeTokenStore("tokens-test") { Data = Encoding.UTF8.GetBytes(MicrosoftSignInTests.TwoAccountCache()) };
        var app = PublicClientApplicationBuilder.Create(ClientId).Build();
        MsalCacheBinder.Bind(app.UserTokenCache, store, NullLogger.Instance);
        Assert.Equal(2, (await app.GetAccountsAsync()).Count());

        store.Data = null;

        Assert.Empty(await app.GetAccountsAsync());
    }

    [Fact]
    public async Task Cache_EmptyStore_HasNoAccountsAndWritesNothing()
    {
        var store = new FakeTokenStore("tokens-test");
        var app = PublicClientApplicationBuilder.Create(ClientId).Build();
        MsalCacheBinder.Bind(app.UserTokenCache, store, NullLogger.Instance);

        Assert.Empty(await app.GetAccountsAsync());
        Assert.Equal(0, store.Writes);
    }
}
