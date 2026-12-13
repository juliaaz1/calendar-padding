namespace CalendarPadding.Settings;

public enum CalendarVariableProblem
{
    NotSet,
    NotAUrl,
    NotHttps
}

// A variable named by an extra calendar that the calendar can't use. Index is the calendar's place in extraCalendars and
// Setting is urlEnv, usernameEnv or passwordEnv.
public sealed record CalendarVariableIssue(int Index, string Setting, string Variable, CalendarVariableProblem Problem);

// The checks the service makes on the variables of CalDav and Ics calendars before it reads them.
public static class CalendarVariables
{
    // Each named variable that is blank in getEnv, and each URL that isn't an https:// address. An Ics webcal:// address
    // counts as https.
    public static IReadOnlyList<CalendarVariableIssue> Check(PaddingSettings settings, Func<string, string?> getEnv)
    {
        var issues = new List<CalendarVariableIssue>();
        for (var i = 0; i < settings.ExtraCalendars.Count; i++)
        {
            var calendar = settings.ExtraCalendars[i];
            if (calendar.Type is not (ExtraCalendarType.CalDav or ExtraCalendarType.Ics))
            {
                continue;
            }
            CheckUrl(i, calendar, getEnv, issues);
            if (calendar.Type == ExtraCalendarType.CalDav)
            {
                CheckSet(i, SettingNames.UsernameEnv, calendar.UsernameEnv, getEnv, issues);
                CheckSet(i, SettingNames.PasswordEnv, calendar.PasswordEnv, getEnv, issues);
            }
        }
        return issues;
    }

    private static void CheckUrl(int index, ExtraCalendarSettings calendar, Func<string, string?> getEnv, List<CalendarVariableIssue> issues)
    {
        var value = CheckSet(index, SettingNames.UrlEnv, calendar.UrlEnv, getEnv, issues);
        if (value is null)
        {
            return;
        }
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            issues.Add(new CalendarVariableIssue(index, SettingNames.UrlEnv, calendar.UrlEnv!, CalendarVariableProblem.NotAUrl));
        }
        else if (uri.Scheme != Uri.UriSchemeHttps && !(calendar.Type == ExtraCalendarType.Ics && uri.Scheme == Constants.WebcalScheme))
        {
            issues.Add(new CalendarVariableIssue(index, SettingNames.UrlEnv, calendar.UrlEnv!, CalendarVariableProblem.NotHttps));
        }
    }

    // The variable's value, or null after adding a NotSet issue when it is blank.
    private static string? CheckSet(
        int index, string setting, string? variable, Func<string, string?> getEnv, List<CalendarVariableIssue> issues)
    {
        if (string.IsNullOrWhiteSpace(variable))
        {
            return null;
        }
        var value = getEnv(variable);
        if (string.IsNullOrWhiteSpace(value))
        {
            issues.Add(new CalendarVariableIssue(index, setting, variable, CalendarVariableProblem.NotSet));
            return null;
        }
        return value;
    }
}
