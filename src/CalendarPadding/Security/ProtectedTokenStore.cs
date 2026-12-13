using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Identity.Client.Extensions.Msal;

namespace CalendarPadding.Security;

public sealed class ProtectedTokenStore : ITokenStore
{
    private static readonly byte[] WindowsEntropy = Encoding.UTF8.GetBytes(Constants.WindowsProtectionEntropy);

    private readonly string _directory;
    private readonly Action<Stream, byte[]> _writeContent;
    private readonly IKeychainStorage? _keychain;
    private readonly IKeychainStorage? _legacy;
    private readonly string _movedMarker;

    public ProtectedTokenStore(string directory, string fileName)
        : this(
            directory,
            fileName,
            WriteBytes,
            OperatingSystem.IsWindows() ? null : new LibraryKeychainStorage(CreateStorage(directory, fileName, KeychainItemName(directory, fileName))),
            OperatingSystem.IsWindows() ? null : new LibraryKeychainStorage(CreateStorage(directory, fileName, fileName)))
    {
    }

    internal ProtectedTokenStore(string directory, string fileName, Action<Stream, byte[]> writeContent)
        : this(directory, fileName, writeContent, null, null)
    {
    }

    // legacy is the item named without the data folder, read once when the item for this folder is missing.
    internal ProtectedTokenStore(string directory, string fileName, IKeychainStorage keychain, IKeychainStorage? legacy = null)
        : this(directory, fileName, WriteBytes, keychain, legacy)
    {
    }

    private ProtectedTokenStore(
        string directory, string fileName, Action<Stream, byte[]> writeContent, IKeychainStorage? keychain, IKeychainStorage? legacy)
    {
        _directory = directory;
        _writeContent = writeContent;
        _keychain = keychain;
        _legacy = legacy;
        Name = Path.Combine(directory, fileName);
        _movedMarker = Name + Constants.KeychainItemMovedExtension;
    }

    public static string SystemProtection =>
        OperatingSystem.IsWindows() ? Constants.WindowsProtectionName
        : OperatingSystem.IsMacOS() ? Constants.MacProtectionName
        : Constants.LinuxProtectionName;

    public string Name { get; }

    public string Protection => SystemProtection;

    private IKeychainStorage Keychain =>
        _keychain ?? throw new PlatformNotSupportedException("The keychain storage is not used on Windows.");

    public static void Verify(string directory)
    {
        PrivateFiles.CreateFolder(directory);
        if (OperatingSystem.IsWindows())
        {
            CheckRoundTrip(WindowsRoundTrip);
            return;
        }
        VerifyKeychain(name => new LibraryKeychainStorage(CreateStorage(directory, name, name)));
    }

    internal static void VerifyKeychain(Func<string, IKeychainStorage> openStorage)
    {
        CheckRoundTrip(sample =>
        {
            var storage = openStorage(Constants.ProtectionCheckNamePrefix
                + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(Constants.ProtectionCheckRandomBytes)));
            try
            {
                storage.WriteData(sample);
                return storage.ReadData();
            }
            finally
            {
                storage.Clear();
            }
        });
    }

    public byte[]? Read()
    {
        if (_keychain is null && OperatingSystem.IsWindows())
        {
            return ReadWindows();
        }
        var data = ReadKeychain(Keychain);
        if (data.Length > 0 || _legacy is null || File.Exists(_movedMarker))
        {
            return data.Length == 0 ? null : data;
        }
        var legacy = ReadKeychain(_legacy);
        if (legacy.Length == 0)
        {
            return null;
        }
        Write(legacy);
        return legacy;
    }

    // Writes the item for this data folder. The item named without the folder is left for other copies.
    public void Write(byte[] data)
    {
        if (_keychain is null && OperatingSystem.IsWindows())
        {
            WriteWindows(data);
            return;
        }
        PrivateFiles.CreateFolder(_directory);
        Keychain.WriteData(data);
        if (!data.AsSpan().SequenceEqual(Keychain.ReadData()))
        {
            throw new IOException($"The saved sign-in {Name} could not be written to {Protection}.");
        }
        MarkMoved();
    }

    public void Delete()
    {
        if (_keychain is not null || !OperatingSystem.IsWindows())
        {
            Keychain.Clear();
            MarkMoved();
        }
        else if (File.Exists(Name))
        {
            File.Delete(Name);
        }
    }

    // The Keychain account or keyring item of fileName in the data folder: the file name and a hash of the full folder path.
    internal static string KeychainItemName(string directory, string fileName)
    {
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        var normalized = OperatingSystem.IsLinux() ? folder : folder.ToUpperInvariant();
        return fileName + Constants.KeychainFolderSeparator
            + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..Constants.KeychainFolderHashChars];
    }

    private byte[] ReadKeychain(IKeychainStorage storage)
    {
        try
        {
            return storage.ReadData();
        }
        catch (Exception ex) when (ex is not CryptographicException)
        {
            throw new CryptographicException($"The saved sign-in {Name} could not be read from {Protection}.", ex);
        }
    }

    // Records that the item named without the data folder is no longer read for this folder.
    private void MarkMoved()
    {
        if (_legacy is not null && !File.Exists(_movedMarker))
        {
            PrivateFiles.WriteAtomically(_movedMarker, _ => { });
        }
    }

    [SupportedOSPlatform("windows")]
    private byte[]? ReadWindows() =>
        File.Exists(Name)
            ? ProtectedData.Unprotect(File.ReadAllBytes(Name), WindowsEntropy, DataProtectionScope.CurrentUser)
            : null;

    [SupportedOSPlatform("windows")]
    private void WriteWindows(byte[] data)
    {
        var blob = ProtectedData.Protect(data, WindowsEntropy, DataProtectionScope.CurrentUser);
        PrivateFiles.WriteAtomically(Name, stream => _writeContent(stream, blob));
    }

    [SupportedOSPlatform("windows")]
    private static byte[] WindowsRoundTrip(byte[] sample) =>
        ProtectedData.Unprotect(
            ProtectedData.Protect(sample, WindowsEntropy, DataProtectionScope.CurrentUser),
            WindowsEntropy,
            DataProtectionScope.CurrentUser);

    private static void CheckRoundTrip(Func<byte[], byte[]?> saveAndRead)
    {
        var sample = RandomNumberGenerator.GetBytes(Constants.ProtectionCheckRandomBytes);
        byte[]? read;
        try
        {
            read = saveAndRead(sample);
        }
        catch (Exception ex) when (ex is not (MsalCachePersistenceException or IOException or UnauthorizedAccessException))
        {
            throw new MsalCachePersistenceException("Saving and reading a test item failed.", ex);
        }
        if (read is null || !sample.AsSpan().SequenceEqual(read))
        {
            throw new MsalCachePersistenceException("A test item read back differently than it was saved.");
        }
    }

    private static void WriteBytes(Stream stream, byte[] data) => stream.Write(data);

    // itemName is the Keychain account and the keyring item attribute.
    private static Storage CreateStorage(string directory, string fileName, string itemName) =>
        Storage.Create(new StorageCreationPropertiesBuilder(fileName, directory)
            .WithMacKeyChain(Constants.ProtectedStoreName, itemName)
            .WithLinuxKeyring(
                Constants.ProtectedStoreName,
                Constants.LinuxKeyringCollection,
                Constants.LinuxKeyringLabel,
                new KeyValuePair<string, string>(Constants.LinuxKeyringApplicationAttribute, Constants.ProtectedStoreName),
                new KeyValuePair<string, string>(Constants.LinuxKeyringItemAttribute, itemName))
            .Build());
}
