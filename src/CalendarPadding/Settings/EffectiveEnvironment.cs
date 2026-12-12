using CalendarPadding.Security;

namespace CalendarPadding.Settings;

public static class EffectiveEnvironment
{
    public static Func<string, string?> Create(Func<string, string?> processEnv, ConnectionSettings? connection) =>
        name =>
        {
            var value = processEnv(name);
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
            var fallback = connection is null ? null : name switch
            {
                Constants.MsClientIdEnv => connection.MicrosoftClientId,
                Constants.MsTenantEnv => connection.MicrosoftTenant,
                Constants.GoogleClientIdEnv => connection.GoogleClientId,
                _ => null
            };
            return string.IsNullOrWhiteSpace(fallback) ? value : fallback;
        };

    public static Func<string, string?> WithGoogleSecret(Func<string, string?> getEnv, GoogleClientSecretStore secrets) =>
        name => name == Constants.GoogleClientSecretEnv ? secrets.Resolve(getEnv) : getEnv(name);
}
