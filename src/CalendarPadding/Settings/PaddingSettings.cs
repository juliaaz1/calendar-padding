using CalendarPadding.Planning;
using NodaTime;

namespace CalendarPadding.Settings;

public enum ExtraCalendarType
{
    Outlook,
    Google,
    CalDav,
    Ics
}

public sealed record EventMatch(string? TitleContains, string? CategoryEquals, string? LocationContains, bool Meetings);

public sealed record PaddingRule(
    string? TitleContains,
    string? CategoryEquals,
    string? LocationContains,
    int Before,
    int After,
    string LabelBefore,
    string LabelAfter,
    bool Meetings = false)
{
    public EventMatch Match => new(TitleContains, CategoryEquals, LocationContains, Meetings);
}

public sealed record DailyLimitSettings(int Max, LocalTime DayStart, LocalTime DayEnd, string Label, EventMatch CountWhen);

public sealed record KeepFreeRule(
    string Label, IReadOnlySet<IsoDayOfWeek> Days, LocalTime From, LocalTime To, int? Minutes, LocalTime Prefer);

public sealed record ExtraCalendarSettings(
    string Key,
    ExtraCalendarType Type,
    string? CalendarId,
    string? UrlEnv,
    string? UsernameEnv,
    string? PasswordEnv,
    string? Email = null);

public sealed record ConnectionSettings(string? MicrosoftClientId, string? MicrosoftTenant, string? GoogleClientId);

public sealed class PaddingSettings
{
    public required DateTimeZone Zone { get; init; }
    public int HorizonDays { get; init; } = Constants.DefaultHorizonDays;
    public int PollMinutes { get; init; } = Constants.DefaultPollMinutes;
    public IReadOnlySet<ShowAs> PadShowAs { get; init; } = new HashSet<ShowAs> { ShowAs.Busy, ShowAs.OutOfOffice };
    public int DefaultBefore { get; init; }
    public int DefaultAfter { get; init; }
    public string DefaultLabel { get; init; } = Constants.DefaultLabel;
    public string BlockCategory { get; init; } = Constants.DefaultBlockCategory;
    public string NoPaddingCategory { get; init; } = Constants.DefaultNoPaddingCategory;
    public string PadCategoryPrefix { get; init; } = Constants.DefaultPadCategoryPrefix;
    public string MirrorSubject { get; init; } = Constants.DefaultMirrorSubject;
    public IReadOnlyList<PaddingRule> Rules { get; init; } = [];
    public IReadOnlyList<ExtraCalendarSettings> ExtraCalendars { get; init; } = [];
    public DailyLimitSettings? DailyLimit { get; init; }
    public IReadOnlyList<KeepFreeRule> KeepFree { get; init; } = [];
    public ConnectionSettings? Connection { get; init; }
}
