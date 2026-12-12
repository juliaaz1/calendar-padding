using System.Security.Cryptography;
using CalendarPadding.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Identity.Client.Extensions.Msal;

namespace CalendarPadding.Tests;

public sealed class FakeTokenStore(string name) : ITokenStore
{
    public string Name { get; } = name;

    public string Protection => "test protection";

    public byte[]? Data { get; set; }

    public bool Unreadable { get; set; }

    public Exception? ReadError { get; set; }

    public bool FailWrites { get; set; }

    public int Writes { get; private set; }

    public int Deletes { get; private set; }

    public byte[]? Read() => ReadError is not null ? throw ReadError : Unreadable ? throw new CryptographicException("The test store can't be read.") : Data;

    public void Write(byte[] data)
    {
        if (FailWrites)
        {
            throw new IOException("The test store can't be written.");
        }
        Data = data;
        Writes++;
    }

    public void Delete()
    {
        Data = null;
        Deletes++;
    }
}

public sealed class FakeTokenStores
{
    public Dictionary<string, FakeTokenStore> Stores { get; } = [];

    public Exception? ReadError { get; set; }

    public ITokenStore Open(string itemName)
    {
        if (!Stores.TryGetValue(itemName, out var store))
        {
            store = new FakeTokenStore(itemName) { ReadError = ReadError };
            Stores[itemName] = store;
        }
        return store;
    }
}

public static class TestTokenStores
{
    public static TokenStoreFactory Create(
        Func<string, string?> getEnv,
        bool protectionAvailable,
        FakeTokenStores? protectedStores = null,
        ILogger? logger = null)
    {
        var stores = protectedStores ?? new FakeTokenStores();
        return new TokenStoreFactory(
            getEnv,
            logger ?? NullLogger.Instance,
            _ =>
            {
                if (!protectionAvailable)
                {
                    throw new MsalCachePersistenceException("Persistence check failed. Sample reason.");
                }
            },
            (_, fileName) => stores.Open(fileName));
    }
}

internal sealed class FakeKeychainStorage : IKeychainStorage
{
    public byte[] Data { get; set; } = [];

    public Exception? ReadFailure { get; set; }

    public Exception? WriteFailure { get; set; }

    public byte[]? ReadOverride { get; set; }

    public int Clears { get; private set; }

    public byte[] ReadData() => ReadFailure is not null ? throw ReadFailure : ReadOverride ?? Data;

    public void WriteData(byte[] data)
    {
        if (WriteFailure is not null)
        {
            throw WriteFailure;
        }
        Data = data;
        ReadFailure = null;
    }

    public void Clear()
    {
        Data = [];
        Clears++;
    }
}
