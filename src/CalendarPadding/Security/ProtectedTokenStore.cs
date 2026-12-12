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

    public ProtectedTokenStore(string directory, string fileName)
        : this(
            directory,
            fileName,
            WriteBytes,
            OperatingSystem.IsWindows() ? null : new LibraryKeychainStorage(CreateStorage(directory, fileName)))
    {
    }

    internal ProtectedTokenStore(string directory, string fileName, Action<Stream, byte[]> writeContent)
        : this(directory, fileName, writeContent, null)
    {
    }

    internal ProtectedTokenStore(string directory, string fileName, IKeychainStorage keychain)
        : this(directory, fileName, WriteBytes, keychain)
    {
    }

    private ProtectedTokenStore(string directory, string fileName, Action<Stream, byte[]> writeContent, IKeychainStorage? keychain)
    {
        _directory = directory;
        _writeContent = writeContent;
        _keychain = keychain;
        Name = Path.Combine(directory, fileName);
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
        VerifyKeychain(name => new LibraryKeychainStorage(CreateStorage(directory, name)));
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
        byte[] data;
        try
        {
            data = Keychain.ReadData();
        }
        catch (Exception ex) when (ex is not CryptographicException)
        {
            throw new CryptographicException($"The saved sign-in {Name} could not be read from {Protection}.", ex);
        }
        return data.Length == 0 ? null : data;
    }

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
    }

    public void Delete()
    {
        if (_keychain is not null || !OperatingSystem.IsWindows())
        {
            Keychain.Clear();
        }
        else if (File.Exists(Name))
        {
            File.Delete(Name);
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

    private static Storage CreateStorage(string directory, string fileName) =>
        Storage.Create(new StorageCreationPropertiesBuilder(fileName, directory)
            .WithMacKeyChain(Constants.ProtectedStoreName, fileName)
            .WithLinuxKeyring(
                Constants.ProtectedStoreName,
                Constants.LinuxKeyringCollection,
                Constants.LinuxKeyringLabel,
                new KeyValuePair<string, string>(Constants.LinuxKeyringApplicationAttribute, Constants.ProtectedStoreName),
                new KeyValuePair<string, string>(Constants.LinuxKeyringItemAttribute, fileName))
            .Build());
}
