using System.Runtime.Serialization;
using CalendarPadding.Planning;
using NodaTime;
using NodaTime.Text;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;
using YamlDotNet.Serialization.NodeDeserializers;

namespace CalendarPadding.Settings;

public sealed class SettingsException : Exception
{
    public IReadOnlyList<string> Errors { get; }

    public bool ReadFailed { get; }

    public SettingsException(IReadOnlyList<string> errors, bool readFailed = false)
        : base("Invalid settings: " + string.Join("; ", errors))
    {
        Errors = errors;
        ReadFailed = readFailed;
    }
}

public static class SettingsLoader
{
    private const string Matchers =
        $"{SettingNames.TitleContains}, {SettingNames.CategoryEquals}, {SettingNames.LocationContains} or {SettingNames.Meetings}: true";

    private static readonly LocalTimePattern DailyLimitTimePattern =
        LocalTimePattern.CreateWithInvariantCulture(Constants.DailyLimitTimeFormat);

    public static PaddingSettings Load(string path) => Load(path, ReadText(path));

    internal static string ReadText(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SettingsException([$"Cannot read settings file {path}: {ex.Message}"], readFailed: true);
        }
    }

    // Checks text read from the file at path. The path appears only in error messages.
    internal static PaddingSettings Load(string path, string text)
    {
        SettingsDocument dto;
        try
        {
            dto = ReadDto(text);
        }
        catch (YamlException ex) when ((ex as TagMismatchException ?? ex.InnerException as TagMismatchException) is { } tag)
        {
            var setting = SettingAt(text, tag.Start) ?? "A setting";
            throw new SettingsException(
            [
                $"Cannot parse {path} at line {tag.Start.Line}, column {tag.Start.Column}: "
                + $"{setting} has a YAML tag that doesn't match its type. Remove the tag."
            ]);
        }
        catch (YamlException ex)
        {
            var reason = ex.InnerException?.Message ?? ex.Message;
            throw new SettingsException([$"Cannot parse {path} at line {ex.Start.Line}, column {ex.Start.Column}: {reason}"]);
        }

        var errors = new List<string>();
        var settings = Build(dto, errors);
        if (errors.Count > 0)
        {
            throw new SettingsException(errors);
        }
        return settings!;
    }

    // Reads the text without checking values. Throws YamlException when it doesn't parse.
    internal static SettingsDocument ReadDto(string text)
    {
        var deserializer = new StaticDeserializerBuilder(new SettingsYamlContext())
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .WithDuplicateKeyChecking()
            .WithTypeInspector(inner => new SettingNameInspector(inner))
            .WithNodeDeserializer(new ShapeCheck(), s => s.After<NullNodeDeserializer>())
            .WithNodeTypeResolver(new TagCheck(), s => s.OnTop())
            .Build();
        return deserializer.Deserialize<SettingsDocument?>(text) ?? new SettingsDocument();
    }

    private static PaddingSettings? Build(SettingsDocument dto, List<string> errors)
    {
        DateTimeZone? zone = null;
        if (string.IsNullOrWhiteSpace(dto.TimeZone))
        {
            errors.Add($"{SettingNames.TimeZone} is required.");
        }
        else
        {
            zone = DateTimeZoneProviders.Tzdb.GetZoneOrNull(dto.TimeZone);
            if (zone is null)
            {
                errors.Add($"{SettingNames.TimeZone} '{dto.TimeZone}' is not a known IANA time zone.");
            }
        }

        var horizonDays = dto.HorizonDays ?? Constants.DefaultHorizonDays;
        CheckRange(SettingNames.HorizonDays, horizonDays, Constants.MinHorizonDays, Constants.MaxHorizonDays, errors);
        var pollMinutes = dto.PollMinutes ?? Constants.DefaultPollMinutes;
        CheckRange(SettingNames.PollMinutes, pollMinutes, Constants.MinPollMinutes, Constants.MaxPollMinutes, errors);

        var padShowAs = new HashSet<ShowAs>();
        if (dto.PadShowAs is null)
        {
            padShowAs.Add(ShowAs.Busy);
            padShowAs.Add(ShowAs.OutOfOffice);
        }
        else if (dto.PadShowAs.Count == 0)
        {
            errors.Add($"{SettingNames.PadShowAs} must list at least one status.");
        }
        else
        {
            foreach (var name in dto.PadShowAs)
            {
                if (TryParseName<ShowAs>(name, out var value))
                {
                    padShowAs.Add(value);
                }
                else
                {
                    errors.Add($"{SettingNames.PadShowAs} value '{name}' is not one of: {string.Join(", ", Enum.GetNames<ShowAs>())}.");
                }
            }
        }

        var defaultBefore = dto.DefaultPadding?.Before ?? Constants.DefaultPaddingMinutes;
        var defaultAfter = dto.DefaultPadding?.After ?? Constants.DefaultPaddingMinutes;
        CheckRange(SettingNames.Field(SettingNames.DefaultPadding, SettingNames.Before), defaultBefore, Constants.MinPaddingMinutes, Constants.MaxPaddingMinutes, errors);
        CheckRange(SettingNames.Field(SettingNames.DefaultPadding, SettingNames.After), defaultAfter, Constants.MinPaddingMinutes, Constants.MaxPaddingMinutes, errors);
        var defaultLabel = dto.DefaultPadding?.Label ?? Constants.DefaultLabel;
        CheckText(SettingNames.Field(SettingNames.DefaultPadding, SettingNames.Label), defaultLabel, errors);
        var blockCategory = dto.BlockCategory ?? Constants.DefaultBlockCategory;
        var noPaddingCategory = dto.NoPaddingCategory ?? Constants.DefaultNoPaddingCategory;
        var padCategoryPrefix = dto.PadCategoryPrefix ?? Constants.DefaultPadCategoryPrefix;
        var mirrorSubject = dto.MirrorSubject ?? Constants.DefaultMirrorSubject;
        CheckText(SettingNames.BlockCategory, blockCategory, errors);
        CheckText(SettingNames.NoPaddingCategory, noPaddingCategory, errors);
        CheckText(SettingNames.PadCategoryPrefix, padCategoryPrefix, errors);
        CheckText(SettingNames.MirrorSubject, mirrorSubject, errors);

        var rules = new List<PaddingRule>();
        for (var i = 0; i < (dto.Rules?.Count ?? 0); i++)
        {
            var rule = dto.Rules![i] ?? new RuleDto();
            var name = SettingNames.Item(SettingNames.Rules, i);
            CheckMatcher(name, rule.TitleContains, rule.CategoryEquals, rule.LocationContains, rule.Meetings, errors);

            var before = rule.Before ?? defaultBefore;
            var after = rule.After ?? defaultAfter;
            CheckRange(SettingNames.Field(name, SettingNames.Before), before, Constants.MinPaddingMinutes, Constants.MaxPaddingMinutes, errors);
            CheckRange(SettingNames.Field(name, SettingNames.After), after, Constants.MinPaddingMinutes, Constants.MaxPaddingMinutes, errors);
            var labelBefore = rule.LabelBefore ?? defaultLabel;
            var labelAfter = rule.LabelAfter ?? defaultLabel;
            CheckText(SettingNames.Field(name, SettingNames.LabelBefore), labelBefore, errors);
            CheckText(SettingNames.Field(name, SettingNames.LabelAfter), labelAfter, errors);
            rules.Add(new PaddingRule(
                rule.TitleContains, rule.CategoryEquals, rule.LocationContains,
                before, after, labelBefore, labelAfter, rule.Meetings == true));
        }

        var calendars = new List<ExtraCalendarSettings>();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Constants.WorkCalendarKey };
        foreach (var calendar in (dto.ExtraCalendars ?? []).Select(c => c ?? new ExtraCalendarDto()))
        {
            var key = calendar.Key ?? string.Empty;
            var name = $"{SettingNames.ExtraCalendars} '{key}'";
            if (string.IsNullOrWhiteSpace(key))
            {
                errors.Add("An extra calendar has no key.");
            }
            else if (!key.All(c => char.IsAsciiLetterOrDigit(c) || Constants.CalendarKeySymbols.Contains(c)))
            {
                errors.Add($"{name} may only use letters, digits, '-' and '_'.");
            }
            else if (key.StartsWith(Constants.FlagPrefix, StringComparison.Ordinal))
            {
                errors.Add($"{name} must not start with '{Constants.FlagPrefix}'.");
            }
            else if (key.Equals(Constants.WorkCalendarKey, StringComparison.OrdinalIgnoreCase))
            {
                errors.Add($"{name} uses the reserved key '{Constants.WorkCalendarKey}'.");
            }
            else if (!seenKeys.Add(key))
            {
                errors.Add($"{name} is listed more than once.");
            }

            if (!TryParseName<ExtraCalendarType>(calendar.Type, out var type))
            {
                errors.Add($"{name} type '{calendar.Type}' is not one of: {string.Join(", ", Enum.GetNames<ExtraCalendarType>())}.");
                continue;
            }
            if (type is ExtraCalendarType.CalDav or ExtraCalendarType.Ics && string.IsNullOrWhiteSpace(calendar.UrlEnv))
            {
                errors.Add($"{name} of type {type} needs {SettingNames.UrlEnv}.");
            }
            if (type is ExtraCalendarType.CalDav
                && (string.IsNullOrWhiteSpace(calendar.UsernameEnv) || string.IsNullOrWhiteSpace(calendar.PasswordEnv)))
            {
                errors.Add($"{name} of type {type} needs {SettingNames.UsernameEnv} and {SettingNames.PasswordEnv}.");
            }
            if (calendar.Email is not null && type is not (ExtraCalendarType.CalDav or ExtraCalendarType.Ics))
            {
                errors.Add($"{name} of type {type} cannot use email. Only CalDav and Ics calendars read it.");
            }
            calendars.Add(new ExtraCalendarSettings(
                key, type, calendar.CalendarId, calendar.UrlEnv, calendar.UsernameEnv, calendar.PasswordEnv, calendar.Email));
        }

        var dailyLimit = dto.HasDailyLimit ? BuildDailyLimit(dto.DailyLimit ?? new DailyLimitDto(), errors) : null;
        var keepFree = BuildKeepFree(dto.KeepFree, errors);

        if (zone is null)
        {
            return null;
        }
        return new PaddingSettings
        {
            Zone = zone,
            HorizonDays = horizonDays,
            PollMinutes = pollMinutes,
            PadShowAs = padShowAs,
            DefaultBefore = defaultBefore,
            DefaultAfter = defaultAfter,
            DefaultLabel = defaultLabel,
            BlockCategory = blockCategory,
            NoPaddingCategory = noPaddingCategory,
            PadCategoryPrefix = padCategoryPrefix,
            MirrorSubject = mirrorSubject,
            Rules = rules,
            ExtraCalendars = calendars,
            DailyLimit = dailyLimit,
            KeepFree = keepFree,
            Connection = dto.Connection is { } c ? new ConnectionSettings(c.MicrosoftClientId, c.MicrosoftTenant, c.GoogleClientId) : null
        };
    }

    private static DailyLimitSettings? BuildDailyLimit(DailyLimitDto dto, List<string> errors)
    {
        const string name = SettingNames.DailyLimit;
        var errorCount = errors.Count;
        if (dto.Max is null)
        {
            errors.Add($"{SettingNames.Field(name, SettingNames.Max)} is required.");
        }
        else
        {
            CheckRange(SettingNames.Field(name, SettingNames.Max), dto.Max.Value, Constants.MinDailyLimit, Constants.MaxDailyLimit, errors);
        }

        var dayStart = ParseTime(SettingNames.Field(name, SettingNames.DayStart), dto.DayStart ?? Constants.DefaultDailyLimitDayStart, errors);
        var dayEnd = ParseTime(SettingNames.Field(name, SettingNames.DayEnd), dto.DayEnd ?? Constants.DefaultDailyLimitDayEnd, errors);
        if (dayStart is not null && dayEnd is not null && dayEnd.Value <= dayStart.Value)
        {
            errors.Add($"{SettingNames.Field(name, SettingNames.DayEnd)} must be after {SettingNames.Field(name, SettingNames.DayStart)}.");
        }

        var label = dto.Label ?? Constants.DefaultDailyLimitLabel;
        CheckText(SettingNames.Field(name, SettingNames.Label), label, errors);

        var countWhen = new EventMatch(null, null, null, true);
        if (dto.CountWhen is not null)
        {
            var match = dto.CountWhen;
            CheckMatcher(SettingNames.Field(name, SettingNames.CountWhen), match.TitleContains, match.CategoryEquals, match.LocationContains, match.Meetings, errors);
            countWhen = new EventMatch(match.TitleContains, match.CategoryEquals, match.LocationContains, match.Meetings == true);
        }

        if (errors.Count > errorCount || dto.Max is null || dayStart is null || dayEnd is null)
        {
            return null;
        }
        return new DailyLimitSettings(dto.Max.Value, dayStart.Value, dayEnd.Value, label, countWhen);
    }

    private static List<KeepFreeRule> BuildKeepFree(List<KeepFreeDto?>? dtos, List<string> errors)
    {
        var rules = new List<KeepFreeRule>();
        if (dtos is null)
        {
            return rules;
        }
        if (dtos.Count > Constants.MaxKeepFreeRules)
        {
            errors.Add($"{SettingNames.KeepFree} lists {dtos.Count} rules but allows at most {Constants.MaxKeepFreeRules}.");
            return rules;
        }
        for (var i = 0; i < dtos.Count; i++)
        {
            var rule = BuildKeepFreeRule(SettingNames.Item(SettingNames.KeepFree, i), dtos[i] ?? new KeepFreeDto(), errors);
            if (rule is not null)
            {
                rules.Add(rule);
            }
        }
        return rules;
    }

    private static KeepFreeRule? BuildKeepFreeRule(string name, KeepFreeDto dto, List<string> errors)
    {
        var errorCount = errors.Count;
        if (dto.Label is null)
        {
            errors.Add($"{SettingNames.Field(name, SettingNames.Label)} is required.");
        }
        else
        {
            CheckText(SettingNames.Field(name, SettingNames.Label), dto.Label, errors);
        }

        var days = BuildDays(SettingNames.Field(name, SettingNames.Days), dto.Days, errors);
        var from = RequiredTime(SettingNames.Field(name, SettingNames.From), dto.From, errors);
        var to = RequiredTime(SettingNames.Field(name, SettingNames.To), dto.To, errors);
        if (from is not null && to is not null && to.Value <= from.Value)
        {
            errors.Add($"{SettingNames.Field(name, SettingNames.To)} must be after {SettingNames.Field(name, SettingNames.From)}.");
        }

        var prefer = dto.Prefer is null ? null : ParseTime(SettingNames.Field(name, SettingNames.Prefer), dto.Prefer, errors);
        if (errors.Count > errorCount || dto.Label is null || from is null || to is null)
        {
            return null;
        }

        var windowMinutes = (int)Period.Between(from.Value, to.Value, PeriodUnits.Minutes).Minutes;
        if (dto.Minutes is { } minutes)
        {
            CheckRange(SettingNames.Field(name, SettingNames.Minutes), minutes, Constants.MinKeepFreeMinutes, windowMinutes, errors);
            var latestStart = to.Value.PlusMinutes(-minutes);
            if (prefer is not null && errors.Count == errorCount && (prefer.Value < from.Value || prefer.Value > latestStart))
            {
                errors.Add(
                    $"{SettingNames.Field(name, SettingNames.Prefer)} must be between {DailyLimitTimePattern.Format(from.Value)} and {DailyLimitTimePattern.Format(latestStart)}.");
            }
        }
        else if (prefer is not null)
        {
            errors.Add($"{SettingNames.Field(name, SettingNames.Prefer)} needs {SettingNames.Minutes}.");
        }

        if (errors.Count > errorCount)
        {
            return null;
        }
        return new KeepFreeRule(dto.Label, days, from.Value, to.Value, dto.Minutes, prefer ?? from.Value);
    }

    private static HashSet<IsoDayOfWeek> BuildDays(string name, List<string>? names, List<string> errors)
    {
        var all = Enum.GetValues<IsoDayOfWeek>().Where(d => d != IsoDayOfWeek.None).ToList();
        if (names is null)
        {
            return all.Where(d => d < IsoDayOfWeek.Saturday).ToHashSet();
        }
        if (names.Count == 0)
        {
            errors.Add($"{name} must list at least one day.");
        }

        var days = new HashSet<IsoDayOfWeek>();
        foreach (var text in names)
        {
            var day = all.FirstOrDefault(d => DayName(d).Equals(text, StringComparison.OrdinalIgnoreCase));
            if (day == IsoDayOfWeek.None)
            {
                errors.Add($"{name} value '{text}' is not one of: {string.Join(", ", all.Select(DayName))}.");
            }
            else if (!days.Add(day))
            {
                errors.Add($"{name} lists '{text}' more than once.");
            }
        }
        return days;
    }

    private static string DayName(IsoDayOfWeek day) => day.ToString()[..Constants.KeepFreeDayNameLength];

    private static LocalTime? RequiredTime(string name, string? text, List<string> errors)
    {
        if (text is null)
        {
            errors.Add($"{name} is required.");
            return null;
        }
        return ParseTime(name, text, errors);
    }

    private static LocalTime? ParseTime(string name, string text, List<string> errors)
    {
        var result = DailyLimitTimePattern.Parse(text);
        if (result.Success)
        {
            return result.Value;
        }
        errors.Add($"{name} '{text}' is not a time in {Constants.DailyLimitTimeFormat} form.");
        return null;
    }

    private static void CheckMatcher(
        string name, string? titleContains, string? categoryEquals, string? locationContains, bool? meetings, List<string> errors)
    {
        var matchers = new[] { titleContains, categoryEquals, locationContains }
            .Count(m => !string.IsNullOrWhiteSpace(m))
            + (meetings == true ? 1 : 0);
        if (meetings == false)
        {
            errors.Add($"{SettingNames.Field(name, SettingNames.Meetings)} can only be true. Leave it out to match by title, category or location.");
        }
        else if (matchers == 0)
        {
            errors.Add($"{name} needs one of {Matchers}.");
        }
        else if (matchers > 1)
        {
            errors.Add($"{name} must use only one of {Matchers}.");
        }
    }

    private static bool TryParseName<T>(string? text, out T value) where T : struct, Enum
    {
        value = default;
        return text is not null
            && Enum.GetNames<T>().Any(n => n.Equals(text, StringComparison.OrdinalIgnoreCase))
            && Enum.TryParse(text, true, out value);
    }

    private static void CheckText(string name, string value, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add($"{name} must not be empty.");
        }
    }

    private static void CheckRange(string name, int value, int min, int max, List<string> errors)
    {
        if (value < min || value > max)
        {
            errors.Add($"{name} is {value} but must be between {min} and {max}.");
        }
    }

    // Returns the name of the setting whose value starts at the mark, such as rules[0].before.
    private static string? SettingAt(string text, Mark mark)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(text));
        var root = stream.Documents.FirstOrDefault()?.RootNode;
        return root is null ? null : SettingAt(root, string.Empty, mark);
    }

    private static string? SettingAt(YamlNode node, string name, Mark mark)
    {
        if (node.Start.Index == mark.Index)
        {
            return name.Length == 0 ? null : name;
        }
        switch (node)
        {
            case YamlMappingNode mapping:
                foreach (var (key, value) in mapping.Children)
                {
                    var keyName = (key as YamlScalarNode)?.Value ?? key.ToString();
                    var found = SettingAt(value, name.Length == 0 ? keyName : SettingNames.Field(name, keyName), mark);
                    if (found is not null)
                    {
                        return found;
                    }
                }
                break;
            case YamlSequenceNode sequence:
                for (var i = 0; i < sequence.Children.Count; i++)
                {
                    var found = SettingAt(sequence.Children[i], SettingNames.Item(name, i), mark);
                    if (found is not null)
                    {
                        return found;
                    }
                }
                break;
        }
        return null;
    }

    private sealed class TagMismatchException(Mark start, Mark end) : YamlException(start, end, string.Empty);

    // Throws when a core schema tag (str, int, float, bool) is on a value of another type. Other tags are left to YamlDotNet.
    private sealed class TagCheck : INodeTypeResolver
    {
        public bool Resolve(NodeEvent? nodeEvent, ref Type currentType)
        {
            if (nodeEvent is not Scalar scalar || scalar.Tag.IsEmpty || scalar.Tag.IsNonSpecific)
            {
                return false;
            }
            var underlying = Nullable.GetUnderlyingType(currentType) ?? currentType;
            var fits = underlying == typeof(object) || scalar.Tag.Value switch
            {
                Constants.YamlStrTag => underlying == typeof(string),
                Constants.YamlIntTag => underlying == typeof(int),
                Constants.YamlFloatTag => underlying == typeof(double),
                Constants.YamlBoolTag => underlying == typeof(bool),
                _ => true
            };
            if (!fits)
            {
                throw new TagMismatchException(scalar.Start, scalar.End);
            }
            return false;
        }
    }

    private enum NodeShape
    {
        Value,
        List,
        Mapping
    }

    private sealed class ShapeCheck : INodeDeserializer
    {
        public bool Deserialize(
            IParser reader,
            Type expectedType,
            Func<IParser, Type, object?> nestedObjectDeserializer,
            out object? value,
            ObjectDeserializer rootDeserializer)
        {
            value = null;
            NodeShape? found = reader.Current switch
            {
                Scalar => NodeShape.Value,
                SequenceStart => NodeShape.List,
                MappingStart => NodeShape.Mapping,
                _ => null
            };
            var expected = ShapeOf(expectedType);
            if (found is null || expected is null || found == expected)
            {
                return false;
            }
            throw new YamlException(
                reader.Current!.Start, reader.Current.End, $"Expected {Describe(expected.Value)}, but found {Describe(found.Value)}.");
        }

        private static NodeShape? ShapeOf(Type type)
        {
            var underlying = Nullable.GetUnderlyingType(type) ?? type;
            if (underlying == typeof(object))
            {
                return null;
            }
            if (underlying == typeof(string) || underlying.IsPrimitive || underlying.IsEnum)
            {
                return NodeShape.Value;
            }
            return typeof(System.Collections.IEnumerable).IsAssignableFrom(underlying) ? NodeShape.List : NodeShape.Mapping;
        }

        private static string Describe(NodeShape shape) => shape switch
        {
            NodeShape.Value => "a single value",
            NodeShape.List => "a list",
            _ => "key: value settings"
        };
    }

    private sealed class SettingNameInspector(ITypeInspector inner) : ITypeInspector
    {
        public IEnumerable<IPropertyDescriptor> GetProperties(Type type, object? container) =>
            inner.GetProperties(type, container);

        public IPropertyDescriptor GetProperty(
            Type type, object? container, string name, bool ignoreUnmatched, bool caseInsensitivePropertyMatching)
        {
            try
            {
                return inner.GetProperty(type, container, name, ignoreUnmatched, caseInsensitivePropertyMatching);
            }
            catch (SerializationException)
            {
                throw new SerializationException($"Unknown setting '{name}'.");
            }
        }

        public string GetEnumName(Type enumType, string name) => inner.GetEnumName(enumType, name);

        public string GetEnumValue(object enumValue) => inner.GetEnumValue(enumValue);

        public bool HasParseMethod(Type type) => inner.HasParseMethod(type);

        public object? Parse(string value, Type type) => inner.Parse(value, type);
    }
}
