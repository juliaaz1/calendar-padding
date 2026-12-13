using System.Security.Cryptography;
using System.Text;
using CalendarPadding.Calendars.Google;
using CalendarPadding.Security;

namespace CalendarPadding.Tests;

public sealed class GoogleTokenDataStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pad-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    private GoogleTokenDataStore KeyStore(byte[] key, CapturingLogger<GoogleTokenDataStoreTests>? logger = null) =>
        new(_dir, name => new EncryptedFileStore(Path.Combine(_dir, name + ".bin"), key), logger);

    [Fact]
    public void DataStore_StoresEncrypted_RoundTrips()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var store = KeyStore(key);
        var token = new GoogleToken { AccessToken = "sample-access-text", RefreshToken = "sample-refresh-text" };

        store.Save("user-a", token);

        var loaded = KeyStore(key).Load("user-a");
        Assert.Equal("sample-access-text", loaded?.AccessToken);
        Assert.Equal("sample-refresh-text", loaded?.RefreshToken);
        var file = Assert.Single(Directory.GetFiles(_dir));
        var text = Encoding.UTF8.GetString(File.ReadAllBytes(file));
        Assert.DoesNotContain("sample-access-text", text);
        Assert.DoesNotContain("sample-refresh-text", text);
    }

    [Fact]
    public void DataStore_UsesOneFilePerKey()
    {
        var store = KeyStore(RandomNumberGenerator.GetBytes(32));
        store.Save("user-a", new GoogleToken { AccessToken = "a" });
        store.Save("user-b", new GoogleToken { AccessToken = "b" });

        Assert.Equal(2, Directory.GetFiles(_dir).Length);
        Assert.Equal("b", store.Load("user-b")?.AccessToken);
    }

    [Fact]
    public void DataStore_MissingOrDeleted_ReturnsNull()
    {
        var store = KeyStore(RandomNumberGenerator.GetBytes(32));
        Assert.Null(store.Load("user-a"));

        store.Save("user-a", new GoogleToken { AccessToken = "a" });
        store.Delete("user-a");

        Assert.Null(store.Load("user-a"));
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public void DataStore_ChangedKey_ReadsAsMissing()
    {
        KeyStore(RandomNumberGenerator.GetBytes(32)).Save("user-a", new GoogleToken { AccessToken = "a" });

        var loaded = KeyStore(RandomNumberGenerator.GetBytes(32)).Load("user-a");

        Assert.Null(loaded);
    }

    [Fact]
    public void DataStore_NamesEachItemByAHashOfTheKey()
    {
        var stores = new FakeTokenStores();
        var store = new GoogleTokenDataStore(_dir, stores.Open);

        store.Save("user-a", new GoogleToken { AccessToken = "a" });

        var name = Assert.Single(stores.Stores.Keys);
        var hash = Convert.ToHexStringLower(SHA256.HashData("user-a"u8))[..32];
        Assert.Equal("google-" + hash, name);
        Assert.Equal("a", store.Load("user-a")?.AccessToken);
    }

    [Fact]
    public void DataStore_StoreCantBeRead_ReturnsNullAndWarns()
    {
        var stores = new FakeTokenStores();
        var logger = new CapturingLogger<GoogleTokenDataStoreTests>();
        var store = new GoogleTokenDataStore(_dir, stores.Open, logger);
        store.Save("user-a", new GoogleToken { AccessToken = "sample-access-text" });
        stores.Stores.Values.Single().Unreadable = true;

        Assert.Null(store.Load("user-a"));

        var warning = Assert.Single(logger.Warnings);
        Assert.Contains("test protection", warning);
        Assert.Contains("sign-in", warning);
        Assert.DoesNotContain("sample-access-text", warning);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    [InlineData("\"sample-access-text\"")]
    public void DataStore_ContentIsNotAToken_ReturnsNullAndWarnsWithoutTheContent(string content)
    {
        var stores = new FakeTokenStores();
        var logger = new CapturingLogger<GoogleTokenDataStoreTests>();
        var store = new GoogleTokenDataStore(_dir, stores.Open, logger);
        store.Save("user-a", new GoogleToken());
        stores.Stores.Values.Single().Data = Encoding.UTF8.GetBytes(content);

        Assert.Null(store.Load("user-a"));
        Assert.Null(store.IssuedUtc("user-a"));
        Assert.True(store.HasToken("user-a"));

        var warning = Assert.Single(logger.Warnings);
        Assert.Contains("sign-in", warning);
        Assert.DoesNotContain("sample-access-text", warning);
    }

    [Fact]
    public void DataStore_KeychainReadFails_ReturnsNullAndWarns_ThenSignInReplacesIt()
    {
        var keychain = new FakeKeychainStorage { ReadFailure = new FormatException("Sample bad data.") };
        var logger = new CapturingLogger<GoogleTokenDataStoreTests>();
        var store = new GoogleTokenDataStore(_dir, name => new ProtectedTokenStore(_dir, name + ".protected", keychain), logger);

        Assert.Null(store.Load("user-a"));
        Assert.Contains("sign-in", Assert.Single(logger.Warnings));

        store.Save("user-a", new GoogleToken { AccessToken = "a" });

        Assert.Equal("a", store.Load("user-a")?.AccessToken);
    }

    [Fact]
    public void DataStore_OpensEachItemOnce()
    {
        var opens = new List<string>();
        var stores = new FakeTokenStores();
        var store = new GoogleTokenDataStore(_dir, name =>
        {
            opens.Add(name);
            return stores.Open(name);
        });

        store.Load("user-a");
        store.Save("user-a", new GoogleToken { AccessToken = "a" });
        store.Load("user-a");
        store.Delete("user-a");
        store.Load("user-b");

        Assert.Equal(2, opens.Count);
        Assert.Equal(2, opens.Distinct().Count());
    }

    [Fact]
    public void DataStore_Delete_DeletesTheItem()
    {
        var stores = new FakeTokenStores();
        var store = new GoogleTokenDataStore(_dir, stores.Open);
        store.Save("user-a", new GoogleToken { AccessToken = "a" });

        store.Delete("user-a");

        var item = stores.Stores.Values.Single();
        Assert.Equal(1, item.Deletes);
        Assert.Null(item.Data);
    }

    [Fact]
    public void DataStore_Clear_DeletesOnlyGoogleItems()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var store = KeyStore(key);
        store.Save("user-a", new GoogleToken { AccessToken = "a" });
        store.Save("user-b", new GoogleToken { AccessToken = "b" });
        var other = Path.Combine(_dir, "tokens-work.bin");
        new EncryptedFileStore(other, key).Write([1, 2, 3]);

        store.Clear();

        Assert.Equal([other], Directory.GetFiles(_dir));
    }

    [Fact]
    public void DataStore_Clear_KeepsTheGoogleClientSecret()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var store = KeyStore(key);
        store.Save("user-a", new GoogleToken { AccessToken = "a" });
        var secret = Path.Combine(_dir, Constants.GoogleClientSecretItem + ".bin");
        new EncryptedFileStore(secret, key).Write([1, 2, 3]);

        store.Clear();

        Assert.Equal([secret], Directory.GetFiles(_dir));
    }
}
