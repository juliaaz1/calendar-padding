using CalendarPadding.Auth;
using CalendarPadding.Security;
using CalendarPadding.Settings;
using Microsoft.Extensions.Logging.Abstractions;

namespace CalendarPadding.Tests;

public sealed class EffectiveEnvironmentTests
{
    private const string SampleId = "00000000-0000-0000-0000-000000000000";

    private static readonly ConnectionSettings Connection = new(SampleId, "consumers", "google-sample");

    [Fact]
    public void EnvWins_WhenSet()
    {
        var env = EffectiveEnvironment.Create(
            name => name == "PAD_MS_CLIENT_ID" ? "from-env" : null, Connection);

        Assert.Equal("from-env", env("PAD_MS_CLIENT_ID"));
        Assert.Equal("consumers", env("PAD_MS_TENANT"));
        Assert.Equal("google-sample", env("PAD_GOOGLE_CLIENT_ID"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ConnectionUsed_WhenEnvBlank(string blank)
    {
        var env = EffectiveEnvironment.Create(_ => blank, Connection);

        Assert.Equal(SampleId, env("PAD_MS_CLIENT_ID"));
    }

    [Fact]
    public void OtherNames_PassThrough()
    {
        var env = EffectiveEnvironment.Create(name => name == "OTHER" ? "value" : null, Connection);

        Assert.Equal("value", env("OTHER"));
        Assert.Null(env("MISSING"));
    }

    [Fact]
    public void NoConnection_ReturnsProcessValues()
    {
        var env = EffectiveEnvironment.Create(name => name == "PAD_MS_CLIENT_ID" ? "x" : null, null);

        Assert.Equal("x", env("PAD_MS_CLIENT_ID"));
        Assert.Null(env("PAD_MS_TENANT"));
    }

    [Fact]
    public void BlankConnectionValue_IsNull()
    {
        var env = EffectiveEnvironment.Create(_ => null, new ConnectionSettings(" ", null, null));

        Assert.Null(env("PAD_MS_CLIENT_ID"));
    }

    [Fact]
    public void SignIn_UsesConnectionClientId_WhenNoEnv()
    {
        var raw = (Func<string, string?>)(name => name == "PAD_ENCRYPTION_KEY" ? Convert.ToBase64String(new byte[32]) : null);
        var effective = EffectiveEnvironment.Create(raw, Connection);
        var stores = TestTokenStores.Create(effective, protectionAvailable: false);

        var withConnection = new MicrosoftSignIn(NullLogger<MicrosoftSignIn>.Instance, effective, stores);
        var without = new MicrosoftSignIn(NullLogger<MicrosoftSignIn>.Instance, raw, stores);

        Assert.Empty(withConnection.CheckEnvironment());
        Assert.Contains(without.CheckEnvironment(), e => e.Contains("PAD_MS_CLIENT_ID"));
    }

    [Fact]
    public void GoogleSecret_EnvThenStore()
    {
        var stores = new FakeTokenStores();
        var factory = TestTokenStores.Create(name => name == "PAD_ENCRYPTION_KEY" ? Convert.ToBase64String(new byte[32]) : null, true, stores);
        var secrets = new GoogleClientSecretStore(factory);
        secrets.Write("stored-secret");

        var fromStore = EffectiveEnvironment.WithGoogleSecret(_ => null, secrets);
        var fromEnv = EffectiveEnvironment.WithGoogleSecret(
            name => name == "PAD_GOOGLE_CLIENT_SECRET" ? "env-secret" : null, secrets);

        Assert.Equal("stored-secret", fromStore("PAD_GOOGLE_CLIENT_SECRET"));
        Assert.Equal("env-secret", fromEnv("PAD_GOOGLE_CLIENT_SECRET"));
        Assert.Null(fromStore("PAD_MS_CLIENT_ID"));
    }
}
