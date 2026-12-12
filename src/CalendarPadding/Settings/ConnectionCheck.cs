namespace CalendarPadding.Settings;

// A value the service needs to sign in and doesn't have.
public enum MissingConnection
{
    MicrosoftAppId,
    GoogleAppId,
    GoogleSecret
}

// The checks the service makes before it starts that need no network: the app IDs and the Google client secret.
// getEnv is the effective environment, with the connection settings and the saved Google client secret.
public static class ConnectionCheck
{
    public static bool MicrosoftAppIdMissing(Func<string, string?> getEnv) => IsBlank(getEnv(Constants.MsClientIdEnv));

    // The Google values that are missing. The service needs them when the settings list a Google calendar.
    public static IReadOnlyList<MissingConnection> GoogleMissing(Func<string, string?> getEnv)
    {
        var missing = new List<MissingConnection>();
        if (IsBlank(getEnv(Constants.GoogleClientIdEnv)))
        {
            missing.Add(MissingConnection.GoogleAppId);
        }
        if (IsBlank(getEnv(Constants.GoogleClientSecretEnv)))
        {
            missing.Add(MissingConnection.GoogleSecret);
        }
        return missing;
    }

    // Everything the service would find missing for these settings.
    public static IReadOnlyList<MissingConnection> Missing(PaddingSettings settings, Func<string, string?> getEnv)
    {
        var missing = new List<MissingConnection>();
        if (MicrosoftAppIdMissing(getEnv))
        {
            missing.Add(MissingConnection.MicrosoftAppId);
        }
        if (settings.ExtraCalendars.Any(c => c.Type == ExtraCalendarType.Google))
        {
            missing.AddRange(GoogleMissing(getEnv));
        }
        return missing;
    }

    // The service's error for a missing value.
    public static string Message(MissingConnection missing) =>
        string.Format(Constants.EnvironmentNotSetFormat, missing switch
        {
            MissingConnection.MicrosoftAppId => Constants.MsClientIdEnv,
            MissingConnection.GoogleAppId => Constants.GoogleClientIdEnv,
            _ => Constants.GoogleClientSecretEnv
        });

    private static bool IsBlank(string? value) => string.IsNullOrWhiteSpace(value);
}
