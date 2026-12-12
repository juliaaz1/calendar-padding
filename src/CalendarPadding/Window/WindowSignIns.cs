using System.Globalization;
using CalendarPadding.Auth;
using CalendarPadding.Security;
using CalendarPadding.Settings;
using CalendarPadding.Calendars.Google;
using Microsoft.Extensions.Logging;
using Microsoft.Identity.Client;

namespace CalendarPadding.Window;

// Signs calendars in and out with the same sign-ins as the sign-in command, for the calendars in the saved settings.
internal sealed class WindowSignIns(
    TokenStoreFactory stores, Func<string, string?> processEnv, string settingsPath, ILoggerFactory loggerFactory) : ISignInService
{
    public async Task SignInAsync(string key, CancellationToken ct)
    {
        try
        {
            await SignInWithAsync(key, ct);
        }
        catch (MsalException ex) when (!ct.IsCancellationRequested)
        {
            throw new PaddingConfigurationException(string.Format(BridgeConstants.SignInFailed, ex.ErrorCode), ex);
        }
        catch (GoogleTokenException ex) when (!ct.IsCancellationRequested)
        {
            throw new PaddingConfigurationException(string.Format(BridgeConstants.SignInFailed, ex.Error ?? ex.StatusCode?.ToString(CultureInfo.InvariantCulture)), ex);
        }
    }

    private async Task SignInWithAsync(string key, CancellationToken ct)
    {
        var settings = LoadSettings();
        var route = Route(key, settings);
        var env = Environment(settings);
        stores.EnsureAvailable();
        if (route.Kind == SignInKind.Google)
        {
            if (ConnectionCheck.GoogleMissing(env).Count > 0)
            {
                throw new PaddingConfigurationException(BridgeConstants.GoogleAppMissing);
            }
            await new GoogleSignIn(loggerFactory.CreateLogger<GoogleSignIn>(), stores).SignInAsync(route.Key, env, ct);
            return;
        }
        if (ConnectionCheck.MicrosoftAppIdMissing(env))
        {
            throw new PaddingConfigurationException(BridgeConstants.MicrosoftAppIdMissing);
        }
        await new MicrosoftSignIn(loggerFactory.CreateLogger<MicrosoftSignIn>(), env, stores).SignInAsync(route.Key, false, ct);
    }

    public Task SignOutAsync(string key)
    {
        var route = Route(key, LoadSettings());
        if (route.Kind == SignInKind.Google)
        {
            GoogleSignIn.CreateDataStore(stores, loggerFactory.CreateLogger<GoogleSignIn>()).Delete(route.Key);
        }
        else
        {
            stores.Open(Constants.TokenFilePrefix + route.Key).Delete();
        }
        return Task.CompletedTask;
    }

    public IReadOnlyList<CalendarSignIn> List()
    {
        var problems = stores.CheckEnvironment();
        if (problems.Count > 0)
        {
            throw new PaddingConfigurationException(string.Join(BridgeConstants.Space, problems));
        }
        var settings = LoadSettings();
        var microsoft = new MicrosoftSignIn(loggerFactory.CreateLogger<MicrosoftSignIn>(), Environment(settings), stores);
        var google = settings?.ExtraCalendars.Any(c => c.Type == ExtraCalendarType.Google) == true
            ? GoogleSignIn.CreateDataStore(stores, loggerFactory.CreateLogger<GoogleSignIn>())
            : null;
        var keys = new List<string> { Constants.WorkCalendarKey };
        keys.AddRange(settings?.ExtraCalendars.Select(c => c.Key) ?? []);
        return keys.Select(key => SignInRouter.Resolve(key, settings)).Select(route => route.Kind switch
        {
            SignInKind.Microsoft => MicrosoftEntry(microsoft, route.Key),
            SignInKind.Google => google?.HasToken(route.Key) == true
                ? new CalendarSignIn(route.Key, BridgeConstants.KindGoogle, BridgeConstants.SignedIn, google.IssuedUtc(route.Key))
                : new CalendarSignIn(route.Key, BridgeConstants.KindGoogle, BridgeConstants.SignedOut),
            _ => new CalendarSignIn(route.Key, BridgeConstants.KindNone, BridgeConstants.SignInNotNeededState)
        }).ToList();
    }

    // Signed in, signed out, or a saved sign-in made for another app ID or tenant than the ones in use now.
    private static CalendarSignIn MicrosoftEntry(MicrosoftSignIn microsoft, string key)
    {
        if (!microsoft.HasSavedSignIn(key))
        {
            return new CalendarSignIn(key, BridgeConstants.KindMicrosoft, BridgeConstants.SignedOut);
        }
        var saved = microsoft.ReadSaved(key);
        var state = saved is null || microsoft.Fits(saved, key) ? BridgeConstants.SignedIn : BridgeConstants.SignInMismatchState;
        return new CalendarSignIn(key, BridgeConstants.KindMicrosoft, state, saved?.SavedAtUtc);
    }

    private static SignInRoute Route(string key, PaddingSettings? settings)
    {
        var route = SignInRouter.Resolve(key, settings);
        return route.Kind switch
        {
            SignInKind.UnknownKey => throw new PaddingConfigurationException(string.Format(BridgeConstants.CalendarNotSaved, key)),
            SignInKind.NotNeeded => throw new PaddingConfigurationException(string.Format(BridgeConstants.SignInNotNeeded, route.Key)),
            _ => route
        };
    }

    private Func<string, string?> Environment(PaddingSettings? settings) =>
        EffectiveEnvironment.WithGoogleSecret(
            EffectiveEnvironment.Create(processEnv, settings?.Connection), new GoogleClientSecretStore(stores));

    // The saved settings, or null when the file is missing or doesn't load.
    private PaddingSettings? LoadSettings()
    {
        try
        {
            return SettingsLoader.Load(settingsPath);
        }
        catch (SettingsException)
        {
            return null;
        }
    }
}
