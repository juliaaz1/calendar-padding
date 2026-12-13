using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CalendarPadding.Calendars.Google;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CalendarPadding.Security;

// Keeps one saved Google sign-in per calendar key, in a token store named google- and a hash of the key.
public sealed class GoogleTokenDataStore(string directory, Func<string, ITokenStore> openStore, ILogger? logger = null)
{
    private readonly ILogger _logger = logger ?? NullLogger.Instance;
    private readonly ConcurrentDictionary<string, ITokenStore> _stores = new(StringComparer.Ordinal);

    public void Save(string storeKey, GoogleToken token) => StoreFor(storeKey).Write(token.ToJson());

    public void Delete(string storeKey) => StoreFor(storeKey).Delete();

    // The saved token, or null when there is none, or it can't be decrypted or isn't a token.
    public GoogleToken? Load(string storeKey)
    {
        var store = StoreFor(storeKey);
        byte[]? data;
        try
        {
            data = store.Read();
        }
        catch (CryptographicException)
        {
            _logger.LogWarning(GoogleConstants.TokenFileUndecryptableLog, store.Name, store.Protection);
            return null;
        }
        if (data is null)
        {
            return null;
        }
        try
        {
            return GoogleToken.FromJson(data);
        }
        catch (JsonException)
        {
            _logger.LogWarning(GoogleConstants.TokenFileUnreadableLog, store.Name);
            return null;
        }
    }

    // True only when the token reads back as absent. False when it can't be read.
    public bool LacksToken(string storeKey)
    {
        try
        {
            return StoreFor(storeKey).Read() is null;
        }
        catch (Exception)
        {
            return false;
        }
    }

    // True only when the token reads back and is present. False on any failure.
    public bool HasToken(string storeKey)
    {
        try
        {
            return StoreFor(storeKey).Read() is not null;
        }
        catch (Exception)
        {
            return false;
        }
    }

    // When the saved token was issued, or null when there is none or it can't be read.
    public DateTime? IssuedUtc(string storeKey)
    {
        try
        {
            var data = StoreFor(storeKey).Read();
            return data is null ? null : GoogleToken.FromJson(data).IssuedAtUtc();
        }
        catch (Exception)
        {
            return null;
        }
    }

    // Deletes every saved Google sign-in in the folder and keeps the saved Google client secret.
    public void Clear()
    {
        if (!Directory.Exists(directory))
        {
            return;
        }
        var items = Directory.GetFiles(directory, Constants.GoogleTokenFilePrefix + Constants.AnyFileNamePattern)
            .Where(file => Path.GetExtension(file) is Constants.TokenFileExtension or Constants.ProtectedTokenFileExtension)
            .Select(file => Path.GetFileNameWithoutExtension(file))
            .Where(item => item != Constants.GoogleClientSecretItem)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        foreach (var item in items)
        {
            StoreForItem(item).Delete();
        }
    }

    private ITokenStore StoreFor(string storeKey) =>
        StoreForItem(Constants.GoogleTokenFilePrefix + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(storeKey)))
            [..Constants.GoogleTokenFileNameHashChars]);

    private ITokenStore StoreForItem(string itemName) => _stores.GetOrAdd(itemName, openStore);
}
