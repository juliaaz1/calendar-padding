using CalendarPadding.Settings;

namespace CalendarPadding.Auth;

public enum SignInKind
{
    Microsoft,
    Google,
    NotNeeded,
    UnknownKey
}

public sealed record SignInRoute(SignInKind Kind, string Key);

public static class SignInRouter
{
    public static SignInRoute Resolve(string calendarKey, PaddingSettings? settings)
    {
        if (calendarKey.Equals(Constants.WorkCalendarKey, StringComparison.OrdinalIgnoreCase))
        {
            return new SignInRoute(SignInKind.Microsoft, Constants.WorkCalendarKey);
        }
        var extra = settings?.ExtraCalendars.FirstOrDefault(c => c.Key.Equals(calendarKey, StringComparison.OrdinalIgnoreCase));
        if (extra is null)
        {
            return new SignInRoute(SignInKind.UnknownKey, calendarKey);
        }
        return new SignInRoute(KindFor(extra.Type), extra.Key);
    }

    private static SignInKind KindFor(ExtraCalendarType type) => type switch
    {
        ExtraCalendarType.Outlook => SignInKind.Microsoft,
        ExtraCalendarType.Google => SignInKind.Google,
        ExtraCalendarType.CalDav or ExtraCalendarType.Ics => SignInKind.NotNeeded,
        _ => SignInKind.UnknownKey
    };
}
