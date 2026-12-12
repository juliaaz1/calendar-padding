using System.Runtime.Versioning;
using System.Security.Cryptography;
using CalendarPadding.Security;

namespace CalendarPadding.Tests;

public sealed class EncryptedFileStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pad-" + Guid.NewGuid().ToString("N"));

    private static byte[] NewKey() => RandomNumberGenerator.GetBytes(32);

    private string FilePath => Path.Combine(_dir, "tokens-test.bin");

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    [Fact]
    public void WriteRead_RoundTrips()
    {
        var key = NewKey();
        var data = "cache contents"u8.ToArray();
        new EncryptedFileStore(FilePath, key).Write(data);

        Assert.Equal(data, new EncryptedFileStore(FilePath, key).Read());
        Assert.NotEqual(data, File.ReadAllBytes(FilePath).AsSpan(28).ToArray());
    }

    [Fact]
    public void Read_WrongKey_Throws()
    {
        new EncryptedFileStore(FilePath, NewKey()).Write([1, 2, 3]);

        Assert.ThrowsAny<CryptographicException>(() => new EncryptedFileStore(FilePath, NewKey()).Read());
    }

    [Fact]
    public void Read_TamperedByte_Throws()
    {
        var key = NewKey();
        var store = new EncryptedFileStore(FilePath, key);
        store.Write([1, 2, 3, 4, 5]);
        var blob = File.ReadAllBytes(FilePath);
        blob[^1] ^= 0xFF;
        File.WriteAllBytes(FilePath, blob);

        Assert.ThrowsAny<CryptographicException>(() => store.Read());
    }

    [Fact]
    public void Read_MissingFile_ReturnsNull()
    {
        Assert.Null(new EncryptedFileStore(FilePath, NewKey()).Read());
    }

    [Fact]
    public void Delete_RemovesTheFile_AndMissingFileIsFine()
    {
        ITokenStore store = new EncryptedFileStore(FilePath, NewKey());
        store.Write([1, 2, 3]);

        store.Delete();
        store.Delete();

        Assert.False(File.Exists(FilePath));
        Assert.Null(store.Read());
        new EncryptedFileStore(Path.Combine(_dir, "missing", "tokens-test.bin"), NewKey()).Delete();
    }

    [Fact]
    public void Delete_ByPath_RemovesTheFileWithoutTheKey_AndMissingFileIsFine()
    {
        new EncryptedFileStore(FilePath, NewKey()).Write([1, 2, 3]);

        EncryptedFileStore.Delete(FilePath);
        EncryptedFileStore.Delete(FilePath);

        Assert.False(File.Exists(FilePath));
        EncryptedFileStore.Delete(Path.Combine(_dir, "missing", "tokens-test.bin"));
    }

    [Fact]
    public void Store_NamesItsFileAndTheKeyVariable()
    {
        ITokenStore store = new EncryptedFileStore(FilePath, NewKey());

        Assert.Equal(FilePath, store.Name);
        Assert.Equal("PAD_ENCRYPTION_KEY", store.Protection);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(16)]
    [InlineData(31)]
    [InlineData(33)]
    public void Constructor_KeyNot32Bytes_Throws(int length)
    {
        var ex = Assert.Throws<ArgumentException>(() => new EncryptedFileStore(FilePath, new byte[length]));

        Assert.Contains("32 bytes", ex.Message);
    }

    [Fact]
    public void Write_LeftoverTempPath_StillWrites()
    {
        Directory.CreateDirectory(FilePath + ".tmp");
        var key = NewKey();

        new EncryptedFileStore(FilePath, key).Write([1, 2, 3]);

        Assert.Equal([1, 2, 3], new EncryptedFileStore(FilePath, key).Read());
    }

    [Fact]
    public void Write_Succeeds_LeavesOnlyTheFile()
    {
        new EncryptedFileStore(FilePath, NewKey()).Write([1, 2, 3]);

        Assert.Equal([FilePath], Directory.GetFileSystemEntries(_dir));
    }

    [Fact]
    public void Write_MoveFails_DeletesTempFile()
    {
        Directory.CreateDirectory(FilePath);

        var ex = Record.Exception(() => new EncryptedFileStore(FilePath, NewKey()).Write([1, 2, 3]));

        Assert.True(ex is IOException or UnauthorizedAccessException, ex?.ToString());
        Assert.Equal([FilePath], Directory.GetFileSystemEntries(_dir));
    }

    [UnixFact]
    [UnsupportedOSPlatform("windows")]
    public void Write_OnUnix_KeepsFolderAndFilePrivate()
    {
        new EncryptedFileStore(FilePath, NewKey()).Write([1, 2, 3]);

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(_dir));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(FilePath));
    }

    internal sealed class UnixFactAttribute : FactAttribute
    {
        public UnixFactAttribute()
        {
            if (OperatingSystem.IsWindows())
            {
                Skip = "File modes apply only on Linux and macOS.";
            }
        }
    }
}
