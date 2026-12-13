using System.Security.Cryptography;
using CalendarPadding.Auth;
using CalendarPadding.Security;
using CalendarPadding.Calendars.Google;
using Microsoft.Identity.Client.Extensions.Msal;

namespace CalendarPadding.Tests;

public sealed class TokenStoreFactoryTests : IDisposable
{
    private static readonly byte[] Key = RandomNumberGenerator.GetBytes(32);
    private static readonly string KeyText = Convert.ToBase64String(Key);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pad-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTokenStores _protected = new();
    private readonly CapturingLogger<TokenStoreFactoryTests> _logger = new();
    private readonly List<string> _verifiedDirectories = [];

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    private TokenStoreFactory Factory(
        bool protectionAvailable, string? key, Exception? unavailableReason = null, string? protectionMode = null) =>
        new(
            name => name switch
            {
                "PAD_DATA_DIR" => _dir,
                "PAD_ENCRYPTION_KEY" => key,
                "PAD_TOKEN_PROTECTION" => protectionMode,
                _ => null
            },
            _logger,
            directory =>
            {
                _verifiedDirectories.Add(directory);
                if (!protectionAvailable)
                {
                    throw unavailableReason ?? new MsalCachePersistenceException(
                        "Persistence check failed.", new DllNotFoundException("Sample library is missing."));
                }
            },
            (directory, fileName) =>
            {
                Assert.Equal(_dir, directory);
                return _protected.Open(fileName);
            });

    private string OldPath(string item) => Path.Combine(_dir, item + ".bin");

    private void WriteOldFile(string item, byte[] data, byte[] key) => new EncryptedFileStore(OldPath(item), key).Write(data);

    [Fact]
    public void ProtectionAvailable_UsesProtectedStore_EvenWithKeySet()
    {
        var store = Factory(protectionAvailable: true, KeyText).Open("tokens-work");

        store.Write([1, 2, 3]);

        Assert.Equal([1, 2, 3], _protected.Stores["tokens-work.protected"].Data);
        Assert.Equal("test protection", store.Protection);
        Assert.False(File.Exists(OldPath("tokens-work")));
        var info = Assert.Single(_logger.Information);
        Assert.Contains(ProtectedTokenStore.SystemProtection, info);
        Assert.DoesNotContain(KeyText, string.Join("\n", _logger.Messages));
    }

    [Fact]
    public void ProtectionAvailable_VerifiesOnceInTheDataFolder_AndLogsOnce()
    {
        var factory = Factory(protectionAvailable: true, key: null);

        Assert.Empty(factory.CheckEnvironment());
        factory.EnsureAvailable();
        factory.Open("tokens-work");
        factory.Open("google-abc");

        Assert.Equal([_dir], _verifiedDirectories);
        Assert.Single(_logger.Information);
        Assert.Equal(_dir, factory.Directory);
    }

    [Fact]
    public void ProtectionUnavailable_WithKey_UsesTheKeyFile()
    {
        var store = Factory(protectionAvailable: false, KeyText).Open("tokens-work");

        store.Write([1, 2, 3]);

        Assert.Equal([1, 2, 3], new EncryptedFileStore(OldPath("tokens-work"), Key).Read());
        Assert.Equal("PAD_ENCRYPTION_KEY", store.Protection);
        Assert.Empty(_protected.Stores);
        Assert.Contains(_logger.Information, m => m.Contains("Sample library is missing."));
        Assert.Contains(_logger.Information, m => m.Contains("protected with PAD_ENCRYPTION_KEY"));
        Assert.DoesNotContain(KeyText, string.Join("\n", _logger.Messages));
    }

    [Fact]
    public void ProtectionUnavailable_KeyFileIsTheCurrentFile_AndIsNotMoved()
    {
        WriteOldFile("tokens-work", [4, 5, 6], Key);

        var store = Factory(protectionAvailable: false, KeyText).Open("tokens-work");

        Assert.Equal([4, 5, 6], store.Read());
        Assert.True(File.Exists(OldPath("tokens-work")));
        Assert.DoesNotContain(_logger.Information, m => m.Contains("Moved"));
    }

    [Fact]
    public void ProtectionUnavailable_NoKey_FailsAskingForTheKey()
    {
        var factory = Factory(protectionAvailable: false, key: null);

        var ex = Assert.Throws<PaddingConfigurationException>(() => factory.Open("tokens-work"));

        Assert.Contains("system keyring", ex.Message);
        Assert.Contains("PAD_ENCRYPTION_KEY", ex.Message);
        Assert.Contains("setup guide", ex.Message);
        Assert.Equal([ex.Message], factory.CheckEnvironment());
        Assert.Throws<PaddingConfigurationException>(factory.EnsureAvailable);
        Assert.Equal(3, _verifiedDirectories.Count);
    }

    [Theory]
    [InlineData("not base64!", "not valid base64")]
    [InlineData("AAAAAAAAAAA=", "must decode to 32 bytes")]
    public void ProtectionUnavailable_InvalidKey_ReportsTheKeyProblem(string key, string expected)
    {
        var errors = Factory(protectionAvailable: false, key).CheckEnvironment();

        var error = Assert.Single(errors);
        Assert.Contains("PAD_ENCRYPTION_KEY", error);
        Assert.Contains(expected, error);
        Assert.DoesNotContain(key, error);
    }

    [Fact]
    public void ProtectionCheckNotSupported_FallsBackToTheKey()
    {
        var store = Factory(protectionAvailable: false, KeyText, new PlatformNotSupportedException()).Open("tokens-work");

        Assert.Equal("PAD_ENCRYPTION_KEY", store.Protection);
    }

    [Theory]
    [InlineData("key")]
    [InlineData(" Key ")]
    public void ForcedKey_WithProtectionAvailable_UsesTheKeyFileAndSkipsTheCheck(string mode)
    {
        var store = Factory(protectionAvailable: true, KeyText, protectionMode: mode).Open("tokens-work");

        store.Write([1, 2, 3]);

        Assert.Equal([1, 2, 3], new EncryptedFileStore(OldPath("tokens-work"), Key).Read());
        Assert.Equal("PAD_ENCRYPTION_KEY", store.Protection);
        Assert.Empty(_protected.Stores);
        Assert.Empty(_verifiedDirectories);
        var info = Assert.Single(_logger.Information);
        Assert.Contains("PAD_ENCRYPTION_KEY", info);
        Assert.Contains("PAD_TOKEN_PROTECTION", info);
        Assert.DoesNotContain(KeyText, string.Join("\n", _logger.Messages));
    }

    [Fact]
    public void ForcedKey_OldFileIsTheCurrentFile_AndIsNotMoved()
    {
        WriteOldFile("tokens-work", [4, 5, 6], Key);

        var store = Factory(protectionAvailable: true, KeyText, protectionMode: "key").Open("tokens-work");

        Assert.Equal([4, 5, 6], store.Read());
        Assert.True(File.Exists(OldPath("tokens-work")));
        Assert.Empty(_protected.Stores);
        Assert.DoesNotContain(_logger.Information, m => m.Contains("Moved"));
    }

    [Theory]
    [InlineData(null, "is not set")]
    [InlineData("not base64!", "not valid base64")]
    public void ForcedKey_WithoutAValidKey_ReportsTheKeyProblem(string? key, string expected)
    {
        var factory = Factory(protectionAvailable: true, key, protectionMode: "key");

        var error = Assert.Single(factory.CheckEnvironment());

        Assert.Contains("PAD_ENCRYPTION_KEY", error);
        Assert.Contains(expected, error);
        Assert.Throws<PaddingConfigurationException>(() => factory.Open("tokens-work"));
        Assert.Empty(_verifiedDirectories);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("auto")]
    [InlineData("AUTO")]
    public void AutoMode_UsesProtectionWhenAvailable(string? mode)
    {
        var store = Factory(protectionAvailable: true, KeyText, protectionMode: mode).Open("tokens-work");

        Assert.Equal("test protection", store.Protection);
        Assert.Single(_verifiedDirectories);
    }

    [Fact]
    public void AutoMode_FallsBackToTheKeyWhenProtectionIsUnavailable()
    {
        var store = Factory(protectionAvailable: false, KeyText, protectionMode: "auto").Open("tokens-work");

        Assert.Equal("PAD_ENCRYPTION_KEY", store.Protection);
    }

    [Fact]
    public void InvalidMode_IsAConfigurationErrorNamingTheAllowedValues()
    {
        var factory = Factory(protectionAvailable: true, KeyText, protectionMode: "keychain");

        var error = Assert.Single(factory.CheckEnvironment());

        Assert.Contains("PAD_TOKEN_PROTECTION", error);
        Assert.Contains("auto", error);
        Assert.Contains("key", error);
        Assert.DoesNotContain("keychain", error);
        Assert.Throws<PaddingConfigurationException>(() => factory.Open("tokens-work"));
        Assert.Empty(_verifiedDirectories);
    }

    public static TheoryData<Exception> FolderFailures() =>
    [
        new UnauthorizedAccessException("Access to the path is denied."),
        new IOException("The disk is full.")
    ];

    [Theory]
    [MemberData(nameof(FolderFailures))]
    public void DataFolderUnusable_IsAConfigurationErrorNamingTheFolder(Exception failure)
    {
        var factory = Factory(protectionAvailable: false, KeyText, failure);

        var error = Assert.Single(factory.CheckEnvironment());

        Assert.Contains(_dir, error);
        Assert.Contains(failure.Message, error);
        var ex = Assert.Throws<PaddingConfigurationException>(() => factory.Open("tokens-work"));
        Assert.Same(failure, ex.InnerException);
    }

    [Fact]
    public async Task GoogleMigrationWarning_IsLoggedOncePerCalendar()
    {
        var google = GoogleSignIn.CreateDataStore(Factory(protectionAvailable: true, key: null), _logger);
        google.Save("home", new GoogleToken { AccessToken = "a" });
        var item = Assert.Single(_protected.Stores.Keys)[..^".protected".Length];
        _protected.Stores[item + ".protected"].Data = null;
        WriteOldFile(item, [1], Key);

        Assert.Null(google.Load("home"));
        Assert.Null(google.Load("home"));

        Assert.Single(_logger.Warnings);
    }

    [Fact]
    public void Migration_OldFileAndRightKey_MovesItAndDeletesTheOldFile()
    {
        WriteOldFile("tokens-work", [1, 2, 3], Key);
        var store = Factory(protectionAvailable: true, KeyText).Open("tokens-work");

        Assert.Equal([1, 2, 3], store.Read());
        Assert.Equal([1, 2, 3], store.Read());

        Assert.Equal([1, 2, 3], _protected.Stores["tokens-work.protected"].Data);
        Assert.Equal(1, _protected.Stores["tokens-work.protected"].Writes);
        Assert.False(File.Exists(OldPath("tokens-work")));
        var moved = Assert.Single(_logger.Information, m => m.Contains("Moved"));
        Assert.Contains(OldPath("tokens-work"), moved);
        Assert.Contains("test protection", moved);
        Assert.Contains("PAD_ENCRYPTION_KEY", moved);
        Assert.Empty(_logger.Warnings);
    }

    [Fact]
    public void Migration_OldFileWithoutKey_WarnsOnceKeepsTheFileAndReadsEmpty()
    {
        WriteOldFile("tokens-work", [1, 2, 3], Key);
        var store = Factory(protectionAvailable: true, key: null).Open("tokens-work");

        Assert.Null(store.Read());
        Assert.Null(store.Read());

        Assert.True(File.Exists(OldPath("tokens-work")));
        Assert.Equal(0, _protected.Stores["tokens-work.protected"].Writes);
        var warning = Assert.Single(_logger.Warnings);
        Assert.Contains(OldPath("tokens-work"), warning);
        Assert.Contains("PAD_ENCRYPTION_KEY", warning);
        Assert.Contains("sign-in", warning);
    }

    [Fact]
    public void Migration_OldFileWithWrongKey_WarnsAndKeepsTheFile()
    {
        WriteOldFile("tokens-work", [1, 2, 3], RandomNumberGenerator.GetBytes(32));
        var store = Factory(protectionAvailable: true, KeyText).Open("tokens-work");

        Assert.Null(store.Read());

        Assert.True(File.Exists(OldPath("tokens-work")));
        Assert.Equal(0, _protected.Stores["tokens-work.protected"].Writes);
        var warning = Assert.Single(_logger.Warnings);
        Assert.Contains("PAD_ENCRYPTION_KEY", warning);
        Assert.Contains("sign-in", warning);
        Assert.DoesNotContain(KeyText, warning);
    }

    [Fact]
    public void Migration_ProtectedStoreHasData_LeavesTheOldFileAlone()
    {
        WriteOldFile("tokens-work", [1, 2, 3], Key);
        var factory = Factory(protectionAvailable: true, KeyText);
        var store = factory.Open("tokens-work");
        _protected.Stores["tokens-work.protected"].Data = [9];

        Assert.Equal([9], store.Read());

        Assert.Equal([1, 2, 3], new EncryptedFileStore(OldPath("tokens-work"), Key).Read());
        Assert.DoesNotContain(_logger.Information, m => m.Contains("Moved"));
        Assert.Empty(_logger.Warnings);
    }

    [Fact]
    public void Migration_ProtectedWriteFails_KeepsTheOldFile()
    {
        WriteOldFile("tokens-work", [1, 2, 3], Key);
        var store = Factory(protectionAvailable: true, KeyText).Open("tokens-work");
        _protected.Stores["tokens-work.protected"].FailWrites = true;

        Assert.Throws<IOException>(() => store.Read());

        Assert.Equal([1, 2, 3], new EncryptedFileStore(OldPath("tokens-work"), Key).Read());
    }

    [Fact]
    public void Delete_RemovesTheProtectedItemAndTheOldFile()
    {
        WriteOldFile("tokens-work", [1, 2, 3], RandomNumberGenerator.GetBytes(32));
        var store = Factory(protectionAvailable: true, KeyText).Open("tokens-work");
        store.Write([4]);

        store.Delete();

        Assert.Equal(1, _protected.Stores["tokens-work.protected"].Deletes);
        Assert.False(File.Exists(OldPath("tokens-work")));
    }

    [Fact]
    public async Task GoogleStore_DeleteAndClear_RemoveOldAndNewForms()
    {
        var factory = Factory(protectionAvailable: true, KeyText);
        var google = GoogleSignIn.CreateDataStore(factory, _logger);
        google.Save("home", new GoogleToken { AccessToken = "a" });
        var homeItem = Assert.Single(_protected.Stores.Keys);
        WriteOldFile(homeItem[..^".protected".Length], [1], RandomNumberGenerator.GetBytes(32));
        WriteOldFile("google-0123", [2], RandomNumberGenerator.GetBytes(32));
        File.WriteAllBytes(Path.Combine(_dir, "google-4567.protected"), []);
        WriteOldFile("tokens-work", [3], Key);

        google.Delete("home");

        Assert.Equal(1, _protected.Stores[homeItem].Deletes);
        Assert.False(File.Exists(Path.Combine(_dir, homeItem[..^".protected".Length] + ".bin")));

        google.Clear();

        Assert.False(File.Exists(OldPath("google-0123")));
        Assert.Equal(1, _protected.Stores["google-0123.protected"].Deletes);
        Assert.Equal(1, _protected.Stores["google-4567.protected"].Deletes);
        Assert.True(File.Exists(OldPath("tokens-work")));
    }

    [Fact]
    public void ProtectionCheckFailsOnce_IsTriedAgainNextTime()
    {
        var fails = true;
        var factory = new TokenStoreFactory(
            name => name == "PAD_DATA_DIR" ? _dir : null,
            _logger,
            _ =>
            {
                if (fails)
                {
                    fails = false;
                    throw new IOException("Not ready yet.");
                }
            },
            (_, fileName) => _protected.Open(fileName));

        Assert.Single(factory.CheckEnvironment());
        Assert.Empty(factory.CheckEnvironment());
    }
}
