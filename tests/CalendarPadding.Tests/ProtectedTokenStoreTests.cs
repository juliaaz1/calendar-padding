using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using CalendarPadding.Security;

namespace CalendarPadding.Tests;

public sealed class ProtectedTokenStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pad-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    public static TheoryData<Exception> KeychainReadFailures() =>
    [
        new InvalidOperationException("sample-secret-detail"),
        new FormatException("sample-secret-detail"),
        new DllNotFoundException("sample-secret-detail")
    ];

    [Theory]
    [MemberData(nameof(KeychainReadFailures))]
    public void Read_KeychainFails_ThrowsCryptographicExceptionKeepingTheCause(Exception failure)
    {
        var store = new ProtectedTokenStore(_dir, "tokens-test.protected", new FakeKeychainStorage { ReadFailure = failure });

        var ex = Assert.ThrowsAny<CryptographicException>(() => store.Read());

        Assert.Same(failure, ex.InnerException);
        Assert.Contains("tokens-test.protected", ex.Message);
        Assert.DoesNotContain("sample-secret-detail", ex.Message);
    }

    [Fact]
    public void Write_AfterAFailedRead_ReplacesTheItem()
    {
        var keychain = new FakeKeychainStorage { ReadFailure = new FormatException("Bad base64.") };
        var store = new ProtectedTokenStore(_dir, "tokens-test.protected", keychain);
        Assert.ThrowsAny<CryptographicException>(() => store.Read());

        store.Write([1, 2, 3]);

        Assert.Equal([1, 2, 3], store.Read());
    }

    [Fact]
    public void VerifyKeychain_UsesANewItemEachTime_AndClearsIt()
    {
        var opened = new Dictionary<string, FakeKeychainStorage>();
        IKeychainStorage Open(string name)
        {
            var storage = new FakeKeychainStorage();
            opened.Add(name, storage);
            return storage;
        }

        ProtectedTokenStore.VerifyKeychain(Open);
        ProtectedTokenStore.VerifyKeychain(Open);

        Assert.Equal(2, opened.Count);
        Assert.All(opened, item =>
        {
            Assert.StartsWith("protection-check-", item.Key);
            Assert.Equal(1, item.Value.Clears);
            Assert.Empty(item.Value.Data);
        });
    }

    [Fact]
    public void VerifyKeychain_ReadBackDiffers_Fails()
    {
        var storage = new FakeKeychainStorage { ReadOverride = [1, 2, 3] };

        Assert.Throws<Microsoft.Identity.Client.Extensions.Msal.MsalCachePersistenceException>(
            () => ProtectedTokenStore.VerifyKeychain(_ => storage));
        Assert.Equal(1, storage.Clears);
    }

    [Fact]
    public void VerifyKeychain_DataFolderNotWritable_PassesTheErrorOn()
    {
        var failure = new UnauthorizedAccessException("Access to the path is denied.");
        var storage = new FakeKeychainStorage { WriteFailure = failure };

        var ex = Assert.Throws<UnauthorizedAccessException>(() => ProtectedTokenStore.VerifyKeychain(_ => storage));

        Assert.Same(failure, ex);
    }

    [Fact]
    public void VerifyKeychain_StorageFails_FailsKeepingTheCause()
    {
        var failure = new DllNotFoundException("Sample library is missing.");
        var storage = new FakeKeychainStorage { WriteFailure = failure };

        var ex = Assert.Throws<Microsoft.Identity.Client.Extensions.Msal.MsalCachePersistenceException>(
            () => ProtectedTokenStore.VerifyKeychain(_ => storage));

        Assert.Same(failure, ex.InnerException);
        Assert.Equal(1, storage.Clears);
    }

    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void WriteRead_RoundTripsThroughWindowsDataProtection()
    {
        var store = new ProtectedTokenStore(_dir, "tokens-test.protected");
        var data = "sample-refresh-text"u8.ToArray();
        Assert.Null(store.Read());

        store.Write(data);

        Assert.Equal(data, new ProtectedTokenStore(_dir, "tokens-test.protected").Read());
        var onDisk = File.ReadAllBytes(Path.Combine(_dir, "tokens-test.protected"));
        Assert.DoesNotContain("sample-refresh-text", Encoding.UTF8.GetString(onDisk));
        Assert.DoesNotContain("sample-refresh-text", Encoding.Unicode.GetString(onDisk));
        Assert.Equal(
            data,
            ProtectedData.Unprotect(onDisk, Encoding.UTF8.GetBytes("calendar-padding sign-in"), DataProtectionScope.CurrentUser));
        Assert.ThrowsAny<CryptographicException>(() => ProtectedData.Unprotect(onDisk, null, DataProtectionScope.CurrentUser));
        Assert.Equal("Windows data protection", store.Protection);
        Assert.Equal(Path.Combine(_dir, "tokens-test.protected"), store.Name);
    }

    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void Write_ReplacesTheFile_AndLeavesOnlyTheFile()
    {
        var store = new ProtectedTokenStore(_dir, "tokens-test.protected");
        store.Write([1, 2, 3]);

        store.Write([4, 5]);

        Assert.Equal([4, 5], store.Read());
        Assert.Equal([Path.Combine(_dir, "tokens-test.protected")], Directory.GetFileSystemEntries(_dir));
    }

    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void Write_FailsPartway_KeepsTheOldContentReadable()
    {
        new ProtectedTokenStore(_dir, "tokens-test.protected").Write([1, 2, 3]);
        var failing = new ProtectedTokenStore(_dir, "tokens-test.protected", (stream, blob) =>
        {
            stream.Write(blob, 0, blob.Length / 2);
            throw new IOException("Sample write failure.");
        });

        Assert.Throws<IOException>(() => failing.Write([4, 5, 6]));

        Assert.Equal([1, 2, 3], new ProtectedTokenStore(_dir, "tokens-test.protected").Read());
        Assert.Equal([Path.Combine(_dir, "tokens-test.protected")], Directory.GetFileSystemEntries(_dir));
    }

    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void Delete_RemovesTheFile()
    {
        var store = new ProtectedTokenStore(_dir, "tokens-test.protected");
        store.Write([1, 2, 3]);

        store.Delete();
        store.Delete();

        Assert.Null(store.Read());
        Assert.Empty(Directory.GetFileSystemEntries(_dir));
    }

    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void Read_DataNotProtectedForThisUser_Throws()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllBytes(Path.Combine(_dir, "tokens-test.protected"), [1, 2, 3, 4, 5, 6, 7, 8]);

        Assert.ThrowsAny<CryptographicException>(() => new ProtectedTokenStore(_dir, "tokens-test.protected").Read());
    }

    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void Verify_CreatesTheFolderAndLeavesNoFiles()
    {
        ProtectedTokenStore.Verify(_dir);

        Assert.True(Directory.Exists(_dir));
        Assert.Empty(Directory.GetFileSystemEntries(_dir));
    }

    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void Verify_WritesNothingToTheDataFolder()
    {
        var folder = Directory.CreateDirectory(_dir);
        var security = folder.GetAccessControl();
        var denyNewFiles = new System.Security.AccessControl.FileSystemAccessRule(
            System.Security.Principal.WindowsIdentity.GetCurrent().User!,
            System.Security.AccessControl.FileSystemRights.CreateFiles | System.Security.AccessControl.FileSystemRights.CreateDirectories,
            System.Security.AccessControl.AccessControlType.Deny);
        security.AddAccessRule(denyNewFiles);
        folder.SetAccessControl(security);
        try
        {
            ProtectedTokenStore.Verify(_dir);
        }
        finally
        {
            security.RemoveAccessRule(denyNewFiles);
            folder.SetAccessControl(security);
        }

        Assert.Empty(Directory.GetFileSystemEntries(_dir));
    }

    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void Factory_WithWindowsProtection_MovesAnOldFile()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        new EncryptedFileStore(Path.Combine(_dir, "tokens-work.bin"), key).Write([1, 2, 3]);
        var factory = new TokenStoreFactory(
            name => name switch
            {
                "PAD_DATA_DIR" => _dir,
                "PAD_ENCRYPTION_KEY" => Convert.ToBase64String(key),
                _ => null
            },
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);

        Assert.Equal([1, 2, 3], factory.Open("tokens-work").Read());

        Assert.Equal([Path.Combine(_dir, "tokens-work.protected")], Directory.GetFileSystemEntries(_dir));
        Assert.Equal([1, 2, 3], new ProtectedTokenStore(_dir, "tokens-work.protected").Read());
    }

    private sealed class WindowsFactAttribute : FactAttribute
    {
        public WindowsFactAttribute()
        {
            if (!OperatingSystem.IsWindows())
            {
                Skip = "Windows data protection applies only on Windows.";
            }
        }
    }

    [Fact]
    public void KeychainItemName_DependsOnTheFullDataFolder()
    {
        var here = ProtectedTokenStore.KeychainItemName(_dir, "tokens-work.protected");

        Assert.StartsWith("tokens-work.protected-", here);
        Assert.Equal(here, ProtectedTokenStore.KeychainItemName(_dir + Path.DirectorySeparatorChar, "tokens-work.protected"));
        Assert.NotEqual(here, ProtectedTokenStore.KeychainItemName(Path.Combine(_dir, "other"), "tokens-work.protected"));
        Assert.NotEqual(here, ProtectedTokenStore.KeychainItemName(_dir, "tokens-home.protected"));
    }

    [Fact]
    public void Read_OnlyTheItemWithoutTheFolderExists_CopiesItAndKeepsIt()
    {
        var keychain = new FakeKeychainStorage();
        var legacy = new FakeKeychainStorage { Data = [1, 2, 3] };
        var store = new ProtectedTokenStore(_dir, "tokens-work.protected", keychain, legacy);

        Assert.Equal([1, 2, 3], store.Read());

        Assert.Equal([1, 2, 3], keychain.Data);
        Assert.Equal([1, 2, 3], legacy.Data);
        Assert.Equal(0, legacy.Clears);
    }

    [Fact]
    public void Read_ItemForTheFolderExists_IgnoresTheItemWithoutTheFolder()
    {
        var legacy = new FakeKeychainStorage { Data = [9] };
        var store = new ProtectedTokenStore(_dir, "tokens-work.protected", new FakeKeychainStorage { Data = [1, 2, 3] }, legacy);

        Assert.Equal([1, 2, 3], store.Read());
    }

    [Fact]
    public void Read_AfterDelete_DoesNotCopyTheItemWithoutTheFolderAgain()
    {
        var keychain = new FakeKeychainStorage();
        var legacy = new FakeKeychainStorage { Data = [1, 2, 3] };
        Assert.Equal([1, 2, 3], new ProtectedTokenStore(_dir, "tokens-work.protected", keychain, legacy).Read());

        new ProtectedTokenStore(_dir, "tokens-work.protected", keychain, legacy).Delete();

        Assert.Null(new ProtectedTokenStore(_dir, "tokens-work.protected", keychain, legacy).Read());
        Assert.Equal([1, 2, 3], legacy.Data);
    }

    [Fact]
    public void Read_DeletedBeforeAnyCopy_DoesNotCopyTheItemWithoutTheFolder()
    {
        var keychain = new FakeKeychainStorage();
        var legacy = new FakeKeychainStorage { Data = [1, 2, 3] };

        new ProtectedTokenStore(_dir, "tokens-work.protected", keychain, legacy).Delete();

        Assert.Null(new ProtectedTokenStore(_dir, "tokens-work.protected", keychain, legacy).Read());
    }
}
