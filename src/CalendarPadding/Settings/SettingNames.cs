using System.Globalization;

namespace CalendarPadding.Settings;

// The names of the settings in settings.yaml, as errors and field paths use them.
public static class SettingNames
{
    public const string TimeZone = "timeZone";
    public const string HorizonDays = "horizonDays";
    public const string PollMinutes = "pollMinutes";
    public const string PadShowAs = "padShowAs";
    public const string DefaultPadding = "defaultPadding";
    public const string BlockCategory = "blockCategory";
    public const string NoPaddingCategory = "noPaddingCategory";
    public const string PadCategoryPrefix = "padCategoryPrefix";
    public const string MirrorSubject = "mirrorSubject";
    public const string Rules = "rules";
    public const string ExtraCalendars = "extraCalendars";
    public const string DailyLimit = "dailyLimit";
    public const string KeepFree = "keepFree";

    public const string Before = "before";
    public const string After = "after";
    public const string Label = "label";
    public const string LabelBefore = "labelBefore";
    public const string LabelAfter = "labelAfter";
    public const string TitleContains = "titleContains";
    public const string CategoryEquals = "categoryEquals";
    public const string LocationContains = "locationContains";
    public const string Meetings = "meetings";
    public const string UrlEnv = "urlEnv";
    public const string UsernameEnv = "usernameEnv";
    public const string PasswordEnv = "passwordEnv";
    public const string Max = "max";
    public const string DayStart = "dayStart";
    public const string DayEnd = "dayEnd";
    public const string CountWhen = "countWhen";
    public const string Days = "days";
    public const string From = "from";
    public const string To = "to";
    public const string Minutes = "minutes";
    public const string Prefer = "prefer";

    public const string Separator = ".";
    private const string ItemFormat = "{0}[{1}]";

    // A setting inside another, such as rules[0].before.
    public static string Field(string parent, string name) => parent + Separator + name;

    // An item of a list setting, such as rules[0].
    public static string Item(string list, int index) => string.Format(CultureInfo.InvariantCulture, ItemFormat, list, index);
}
