using System.Text;
using CalendarPadding.Security;

namespace CalendarPadding.Tests;

public sealed class GoogleClientSecretStoreTests
{
    [Fact]
    public void SecretStore_RoundTrips_AndEnvWins()
    {
        var stores = new FakeTokenStores();
        var factory = TestTokenStores.Create(_ => null, protectionAvailable: true, stores);
        var secrets = new GoogleClientSecretStore(factory);

        Assert.Null(secrets.Read());
        secrets.Write("sample-secret");
        Assert.Equal("sample-secret", secrets.Read());
        Assert.Equal(
            "sample-secret",
            Encoding.UTF8.GetString(stores.Stores["google-client-secret.protected"].Data!));

        Assert.Equal("env-secret", secrets.Resolve(name => name == "PAD_GOOGLE_CLIENT_SECRET" ? "env-secret" : null));
        Assert.Equal("sample-secret", secrets.Resolve(_ => " "));

        secrets.Delete();
        Assert.Null(secrets.Read());
    }
}
