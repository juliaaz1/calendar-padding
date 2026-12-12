using System.Text;

namespace CalendarPadding.Security;

public sealed class GoogleClientSecretStore(TokenStoreFactory stores)
{
    public string? Read()
    {
        var data = stores.Open(Constants.GoogleClientSecretItem).Read();
        if (data is null)
        {
            return null;
        }
        var secret = Encoding.UTF8.GetString(data);
        return string.IsNullOrWhiteSpace(secret) ? null : secret;
    }

    public void Write(string secret) =>
        stores.Open(Constants.GoogleClientSecretItem).Write(Encoding.UTF8.GetBytes(secret));

    public void Delete() => stores.Open(Constants.GoogleClientSecretItem).Delete();

    public string? Resolve(Func<string, string?> getEnv)
    {
        var fromEnv = getEnv(Constants.GoogleClientSecretEnv);
        if (!string.IsNullOrWhiteSpace(fromEnv))
        {
            return fromEnv;
        }
        try
        {
            return Read();
        }
        catch (PaddingConfigurationException)
        {
            return null;
        }
    }
}
