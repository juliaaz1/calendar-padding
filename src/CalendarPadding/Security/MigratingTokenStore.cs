using System.Security.Cryptography;
using Microsoft.Extensions.Logging;

namespace CalendarPadding.Security;

internal sealed class MigratingTokenStore(ITokenStore current, string oldPath, byte[]? key, ILogger logger) : ITokenStore
{
    private int _warned;

    public string Name => current.Name;

    public string Protection => current.Protection;

    public byte[]? Read()
    {
        var data = current.Read();
        if (data is not null || !File.Exists(oldPath))
        {
            return data;
        }
        if (key is null)
        {
            if (FirstWarning())
            {
                logger.LogWarning(
                    "The old saved sign-in {Path} needs a valid {Variable} once to move to {Protection}. Set it and start again, or run sign-in again; treating it as empty.",
                    oldPath,
                    Constants.EncryptionKeyEnv,
                    current.Protection);
            }
            return null;
        }
        byte[]? old;
        try
        {
            old = new EncryptedFileStore(oldPath, key).Read();
        }
        catch (CryptographicException)
        {
            if (FirstWarning())
            {
                logger.LogWarning(
                    "The old saved sign-in {Path} could not be decrypted with {Variable}, so it was not moved to {Protection}. Set the key it was saved with and start again, or run sign-in again; treating it as empty.",
                    oldPath,
                    Constants.EncryptionKeyEnv,
                    current.Protection);
            }
            return null;
        }
        if (old is null)
        {
            return null;
        }
        current.Write(old);
        EncryptedFileStore.Delete(oldPath);
        logger.LogInformation(
            "Moved the saved sign-in {Path} to {Protection}; it no longer needs {Variable}.",
            oldPath,
            current.Protection,
            Constants.EncryptionKeyEnv);
        return old;
    }

    public void Write(byte[] data) => current.Write(data);

    public void Delete()
    {
        current.Delete();
        EncryptedFileStore.Delete(oldPath);
    }

    private bool FirstWarning() => Interlocked.Exchange(ref _warned, 1) == 0;
}
