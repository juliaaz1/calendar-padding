using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Microsoft.Identity.Client;

namespace CalendarPadding.Security;

// Before each access, replaces the cache in memory with the saved one, or empties it when nothing is saved. When the saved
// cache can't be decrypted, it logs a warning and keeps the cache in memory. After an access that changed the cache, saves it.
public static class MsalCacheBinder
{
    public static void Bind(ITokenCache cache, ITokenStore store, ILogger logger)
    {
        cache.SetBeforeAccess(args =>
        {
            byte[]? data;
            try
            {
                data = store.Read();
            }
            catch (CryptographicException)
            {
                logger.LogWarning(
                    "The token cache {Name} could not be decrypted with {Protection}; keeping any sign-in already loaded. Sign in again if this keeps happening.",
                    store.Name,
                    store.Protection);
                return;
            }
            args.TokenCache.DeserializeMsalV3(data, shouldClearExistingCache: true);
        });
        cache.SetAfterAccess(args =>
        {
            if (args.HasStateChanged)
            {
                store.Write(args.TokenCache.SerializeMsalV3());
            }
        });
    }
}
