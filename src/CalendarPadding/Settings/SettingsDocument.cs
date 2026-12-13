using System.Text.Json.Serialization;
using YamlDotNet.Serialization;

namespace CalendarPadding.Settings;

// The settings file as written, before defaults and checks. Properties are in the order of settings.example.yaml.
internal sealed class SettingsDocument
{
    public string? TimeZone { get; set; }
    public int? HorizonDays { get; set; }
    public int? PollMinutes { get; set; }
    public List<string>? PadShowAs { get; set; }
    public DefaultPaddingDto? DefaultPadding { get; set; }
    public string? BlockCategory { get; set; }
    public string? NoPaddingCategory { get; set; }
    public string? PadCategoryPrefix { get; set; }
    public string? MirrorSubject { get; set; }
    public List<RuleDto?>? Rules { get; set; }
    public DailyLimitDto? DailyLimit
    {
        get => _dailyLimit;
        set
        {
            _dailyLimit = value;
            HasDailyLimit = true;
        }
    }
    public List<KeepFreeDto?>? KeepFree { get; set; }
    public List<ExtraCalendarDto?>? ExtraCalendars { get; set; }
    public ConnectionDto? Connection { get; set; }

    [YamlIgnore]
    [JsonIgnore]
    public bool HasDailyLimit { get; private set; }

    private DailyLimitDto? _dailyLimit;
}

internal sealed class DefaultPaddingDto
{
    public int? Before { get; set; }
    public int? After { get; set; }
    public string? Label { get; set; }
}

internal sealed class RuleDto
{
    public string? TitleContains { get; set; }
    public string? CategoryEquals { get; set; }
    public string? LocationContains { get; set; }
    public bool? Meetings { get; set; }
    public int? Before { get; set; }
    public int? After { get; set; }
    public string? LabelBefore { get; set; }
    public string? LabelAfter { get; set; }
}

internal sealed class DailyLimitDto
{
    public int? Max { get; set; }
    public string? DayStart { get; set; }
    public string? DayEnd { get; set; }
    public string? Label { get; set; }
    public CountWhenDto? CountWhen { get; set; }
}

internal sealed class CountWhenDto
{
    public string? TitleContains { get; set; }
    public string? CategoryEquals { get; set; }
    public string? LocationContains { get; set; }
    public bool? Meetings { get; set; }
}

internal sealed class KeepFreeDto
{
    public string? Label { get; set; }
    public List<string>? Days { get; set; }
    public string? From { get; set; }
    public string? To { get; set; }
    public int? Minutes { get; set; }
    public string? Prefer { get; set; }
}

internal sealed class ExtraCalendarDto
{
    public string? Key { get; set; }
    public string? Type { get; set; }
    public string? CalendarId { get; set; }
    public string? UrlEnv { get; set; }
    public string? UsernameEnv { get; set; }
    public string? PasswordEnv { get; set; }
    public string? Email { get; set; }
}

internal sealed class ConnectionDto
{
    public string? MicrosoftClientId { get; set; }
    public string? MicrosoftTenant { get; set; }
    public string? GoogleClientId { get; set; }
}
