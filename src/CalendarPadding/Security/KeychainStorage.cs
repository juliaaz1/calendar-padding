using Microsoft.Identity.Client.Extensions.Msal;

namespace CalendarPadding.Security;

internal interface IKeychainStorage
{
    byte[] ReadData();

    void WriteData(byte[] data);

    void Clear();
}

internal sealed class LibraryKeychainStorage(Storage storage) : IKeychainStorage
{
    public byte[] ReadData() => storage.ReadData();

    public void WriteData(byte[] data) => storage.WriteData(data);

    public void Clear() => storage.Clear();
}
