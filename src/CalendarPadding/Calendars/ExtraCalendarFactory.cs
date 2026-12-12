using CalendarPadding.Auth;
using CalendarPadding.Calendars.CalDav;
using CalendarPadding.Calendars.Google;
using CalendarPadding.Calendars.Graph;
using CalendarPadding.Calendars.Ics;
using CalendarPadding.Security;
using CalendarPadding.Settings;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace CalendarPadding.Calendars;

public static class ExtraCalendarFactory
{
    public static IReadOnlyList<ICalendarReader> Create(
        PaddingSettings settings,
        MicrosoftSignIn microsoft,
        TokenStoreFactory tokenStores,
        HttpClient http,
        Func<string, string?> getEnv,
        ILoggerFactory loggerFactory,
        ICollection<string>? needsSignIn = null,
        IClock? clock = null)
    {
        var errors = new List<string>();
        var readers = new List<ICalendarReader>();
        GoogleTokenDataStore? googleStore = null;
        GoogleApp? googleApp = null;

        if (settings.ExtraCalendars.Any(c => c.Type == ExtraCalendarType.Google))
        {
            var googleMissing = ConnectionCheck.GoogleMissing(getEnv);
            errors.AddRange(googleMissing.Select(ConnectionCheck.Message));
            if (googleMissing.Count == 0)
            {
                googleApp = GoogleSignIn.ReadApp(getEnv);
            }
            try
            {
                googleStore = GoogleSignIn.CreateDataStore(tokenStores, loggerFactory.CreateLogger<GoogleTokenDataStore>());
            }
            catch (PaddingConfigurationException ex)
            {
                errors.Add(ex.Message);
            }
        }

        if (settings.ExtraCalendars.Any(c => c.Type == ExtraCalendarType.Outlook))
        {
            errors.AddRange(microsoft.CheckEnvironment());
        }

        foreach (var calendar in settings.ExtraCalendars)
        {
            if (errors.Count == 0 && NeedsSignIn(calendar, microsoft, googleStore))
            {
                needsSignIn?.Add(calendar.Key);
                loggerFactory.CreateLogger(nameof(ExtraCalendarFactory)).LogWarning(Constants.CalendarNotSignedInMessage, calendar.Key, $"{Constants.CommandSignIn} {calendar.Key}");
                continue;
            }
            var reader = calendar.Type switch
            {
                ExtraCalendarType.Outlook => CreateOutlook(calendar, settings, microsoft, loggerFactory),
                ExtraCalendarType.Google => CreateGoogle(calendar, settings, googleApp, googleStore, loggerFactory),
                ExtraCalendarType.CalDav => CreateCalDav(calendar, settings, http, getEnv, loggerFactory, errors),
                ExtraCalendarType.Ics => CreateIcs(calendar, settings, http, getEnv, loggerFactory, errors, clock ?? SystemClock.Instance),
                _ => throw new ArgumentOutOfRangeException(nameof(settings), calendar.Type, "Unknown calendar type.")
            };
            if (reader is not null)
            {
                readers.Add(reader);
            }
        }

        if (errors.Count > 0)
        {
            throw new SettingsException(errors.Distinct().ToList());
        }
        return readers;
    }

    public static string ResolveGoogleCalendarId(ExtraCalendarSettings calendar) =>
        string.IsNullOrWhiteSpace(calendar.CalendarId) ? Constants.GooglePrimaryCalendarId : calendar.CalendarId;

    public static bool NeedsSignIn(ExtraCalendarSettings calendar, MicrosoftSignIn microsoft, GoogleTokenDataStore? googleStore) =>
        calendar.Type switch
        {
            ExtraCalendarType.Outlook => microsoft.LacksSavedSignIn(calendar.Key),
            ExtraCalendarType.Google => googleStore?.LacksToken(calendar.Key) == true,
            _ => false
        };

    public static bool HasSavedSignIn(ExtraCalendarSettings calendar, MicrosoftSignIn microsoft, GoogleTokenDataStore? googleStore) =>
        calendar.Type switch
        {
            ExtraCalendarType.Outlook => microsoft.HasSavedSignIn(calendar.Key),
            ExtraCalendarType.Google => googleStore?.HasToken(calendar.Key) == true,
            _ => false
        };

    private static ICalendarReader CreateOutlook(
        ExtraCalendarSettings calendar,
        PaddingSettings settings,
        MicrosoftSignIn microsoft,
        ILoggerFactory loggerFactory) =>
        new GraphCalendar(
            calendar.Key,
            new GraphClient(GraphClient.CreateHttpClient(microsoft.CreateTokenProvider(calendar.Key))),
            settings,
            loggerFactory.CreateLogger<GraphCalendar>(),
            string.IsNullOrWhiteSpace(calendar.CalendarId) ? null : calendar.CalendarId);

    private static ICalendarReader? CreateGoogle(
        ExtraCalendarSettings calendar,
        PaddingSettings settings,
        GoogleApp? app,
        GoogleTokenDataStore? store,
        ILoggerFactory loggerFactory)
    {
        if (app is null || store is null)
        {
            return null;
        }
        var tokens = new GoogleTokenClient(GoogleTokenClient.CreateHttpClient(), app, TimeProvider.System);
        var credential = new StoredGoogleCredential(calendar.Key, store, tokens, TimeProvider.System);
        return new GoogleCalendarReader(
            calendar.Key,
            GoogleCalendarReader.CreateHttpClient(credential),
            ResolveGoogleCalendarId(calendar),
            settings.Zone,
            loggerFactory.CreateLogger<GoogleCalendarReader>());
    }

    private static ICalendarReader? CreateCalDav(
        ExtraCalendarSettings calendar,
        PaddingSettings settings,
        HttpClient http,
        Func<string, string?> getEnv,
        ILoggerFactory loggerFactory,
        List<string> errors)
    {
        var url = Require(getEnv, calendar.UrlEnv, calendar.Key, errors);
        var username = Require(getEnv, calendar.UsernameEnv, calendar.Key, errors);
        var password = Require(getEnv, calendar.PasswordEnv, calendar.Key, errors);
        if (url is null || username is null || password is null)
        {
            return null;
        }
        if (username.Contains(Constants.BasicCredentialSeparator))
        {
            errors.Add($"Environment variable {calendar.UsernameEnv} must not contain '{Constants.BasicCredentialSeparator}' (calendar '{calendar.Key}').");
            return null;
        }
        var uri = RequireHttps(ParseUrl(url, calendar.UrlEnv!, calendar.Key, errors), calendar, errors);
        return uri is null
            ? null
            : new CalDavReader(
                calendar.Key, http, uri, username, password, settings.Zone, loggerFactory.CreateLogger<CalDavReader>(), calendar.Email);
    }

    private static ICalendarReader? CreateIcs(
        ExtraCalendarSettings calendar,
        PaddingSettings settings,
        HttpClient http,
        Func<string, string?> getEnv,
        ILoggerFactory loggerFactory,
        List<string> errors,
        IClock clock)
    {
        var url = Require(getEnv, calendar.UrlEnv, calendar.Key, errors);
        if (url is null)
        {
            return null;
        }
        var uri = ParseUrl(url, calendar.UrlEnv!, calendar.Key, errors);
        if (uri is not null && uri.Scheme == Constants.WebcalScheme)
        {
            uri = new UriBuilder(uri) { Scheme = Uri.UriSchemeHttps }.Uri;
        }
        uri = RequireHttps(uri, calendar, errors);
        return uri is null
            ? null
            : new ThrottledCalendarReader(
                new IcsFeedReader(calendar.Key, http, uri.AbsoluteUri, settings.Zone, loggerFactory.CreateLogger<IcsFeedReader>(), calendar.Email),
                Duration.FromMinutes(Constants.IcsReadIntervalMinutes),
                Constants.IcsRetryWaitMinutes.Select(minutes => Duration.FromMinutes(minutes)).ToList(),
                clock);
    }

    private static Uri? RequireHttps(Uri? uri, ExtraCalendarSettings calendar, List<string> errors)
    {
        if (uri is null || uri.Scheme == Uri.UriSchemeHttps)
        {
            return uri;
        }
        errors.Add($"Environment variable {calendar.UrlEnv} must be an https:// URL (calendar '{calendar.Key}').");
        return null;
    }

    private static Uri? ParseUrl(string value, string envName, string calendarKey, List<string> errors)
    {
        if (Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            return uri;
        }
        errors.Add($"Environment variable {envName} is not a valid URL (calendar '{calendarKey}').");
        return null;
    }

    private static string? Require(Func<string, string?> getEnv, string? name, string? calendarKey, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            errors.Add($"Calendar '{calendarKey}' is missing the name of an environment variable.");
            return null;
        }
        var value = getEnv(name);
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add(calendarKey is null
                ? $"Environment variable {name} is not set."
                : $"Environment variable {name} is not set (calendar '{calendarKey}').");
            return null;
        }
        return value;
    }
}
