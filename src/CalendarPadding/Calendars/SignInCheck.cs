using CalendarPadding.Auth;
using CalendarPadding.Security;
using CalendarPadding.Settings;
using Microsoft.Extensions.Logging;

namespace CalendarPadding.Calendars;

public sealed class SignInCheck(
    Func<PaddingSettings, MicrosoftSignIn> createMicrosoft,
    TokenStoreFactory tokenStores,
    ILoggerFactory loggerFactory)
{
    private PaddingSettings? _for;
    private MicrosoftSignIn? _microsoft;
    private GoogleTokenDataStore? _google;

    // True only when the calendar's saved sign-in reads back and is present. False on any failure.
    public bool IsSignedIn(PaddingSettings settings, string key)
    {
        try
        {
            var calendar = settings.ExtraCalendars.FirstOrDefault(c => c.Key == key);
            if (calendar is null)
            {
                return false;
            }
            if (!ReferenceEquals(_for, settings))
            {
                _microsoft = createMicrosoft(settings);
                _google = settings.ExtraCalendars.Any(c => c.Type == ExtraCalendarType.Google)
                    ? GoogleSignIn.CreateDataStore(tokenStores, loggerFactory.CreateLogger<GoogleTokenDataStore>())
                    : null;
                _for = settings;
            }
            return ExtraCalendarFactory.HasSavedSignIn(calendar, _microsoft!, _google);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
