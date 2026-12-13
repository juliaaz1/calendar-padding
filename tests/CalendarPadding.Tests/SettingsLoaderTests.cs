using CalendarPadding.Planning;
using CalendarPadding.Settings;
using NodaTime;

namespace CalendarPadding.Tests;

public sealed class SettingsLoaderTests
{
    [Fact]
    public void Load_ExampleFile_ParsesRulesInOrder()
    {
        var settings = SettingsLoader.Load(Path.Combine(AppContext.BaseDirectory, "settings.example.yaml"));

        Assert.Equal("America/Chicago", settings.Zone.Id);
        Assert.Equal("Gym", settings.Rules[0].TitleContains);
        Assert.Equal(30, settings.Rules[0].Before);
        Assert.Equal("Travel", settings.Rules[0].LabelBefore);
        Assert.Equal("Team Demo", settings.Rules[1].TitleContains);
        Assert.Equal(0, settings.Rules[1].Before);
        Assert.Equal(0, settings.Rules[1].After);
        Assert.Equal("Demo", settings.Rules[2].TitleContains);
        Assert.Equal(new HashSet<ShowAs> { ShowAs.Busy, ShowAs.OutOfOffice }, settings.PadShowAs);
        Assert.Equal(60, settings.HorizonDays);
        Assert.Null(settings.DailyLimit);
    }

    [Fact]
    public void Load_RuleWithoutLabels_UsesDefaultLabel()
    {
        var settings = LoadText("""
            timeZone: America/Chicago
            rules:
              - titleContains: Standup
                before: 5
                after: 5
            """);

        Assert.Equal("Padding", settings.Rules[0].LabelBefore);
        Assert.Equal("Padding", settings.Rules[0].LabelAfter);
    }

    [Fact]
    public void Load_InvalidFile_ListsEveryError()
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText("""
            timeZone: Mars/Base
            rules:
              - before: 5
              - titleContains: A
                categoryEquals: B
              - titleContains: C
                before: 721
                after: -1
            extraCalendars:
              - key: home
                type: google
              - key: home
                type: google
              - key: work
                type: google
              - key: "a|b"
                type: google
            """));

        Assert.Equal(8, ex.Errors.Count);
        Assert.Contains(ex.Errors, e => e.Contains("Mars/Base"));
        Assert.Contains(ex.Errors, e => e.Contains("rules[0]"));
        Assert.Contains(ex.Errors, e => e.Contains("rules[1]"));
        Assert.Contains(ex.Errors, e => e.Contains("rules[2].before"));
        Assert.Contains(ex.Errors, e => e.Contains("rules[2].after"));
        Assert.Contains(ex.Errors, e => e.Contains("'home'"));
        Assert.Contains(ex.Errors, e => e.Contains("'work'"));
        Assert.Contains(ex.Errors, e => e.Contains("'a|b'"));
    }

    [Fact]
    public void Load_ExtraCalendarMissingRequiredField_Fails()
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText("""
            timeZone: America/Chicago
            extraCalendars:
              - key: family
                type: caldav
                usernameEnv: FAMILY_USER
                passwordEnv: FAMILY_PASSWORD
              - key: holidays
                type: ics
            """));

        Assert.Equal(2, ex.Errors.Count);
        Assert.Contains(ex.Errors, e => e.Contains("'family'"));
        Assert.Contains(ex.Errors, e => e.Contains("'holidays'"));
    }

    [Theory]
    [InlineData("    passwordEnv: FAMILY_PASSWORD")]
    [InlineData("    usernameEnv: FAMILY_USER")]
    [InlineData("    usernameEnv: \" \"\n    passwordEnv: FAMILY_PASSWORD")]
    public void Load_CalDavWithoutCredentialNames_Fails(string credentials)
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText(
            "timeZone: America/Chicago\nextraCalendars:\n  - key: fam\n    type: caldav\n    urlEnv: FAMILY_URL\n" + credentials));

        Assert.Equal("extraCalendars 'fam' of type CalDav needs usernameEnv and passwordEnv.", Assert.Single(ex.Errors));
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("a/b")]
    [InlineData("a\\\\b")]
    [InlineData("a.b")]
    [InlineData("a b")]
    [InlineData("café")]
    public void Load_CalendarKeyWithPathCharacters_Fails(string key)
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText(
            $"timeZone: America/Chicago\nextraCalendars:\n  - key: \"{key}\"\n    type: google"));

        Assert.EndsWith("may only use letters, digits, '-' and '_'.", Assert.Single(ex.Errors));
        Assert.StartsWith("extraCalendars '", ex.Errors[0]);
    }

    [Theory]
    [InlineData("-x")]
    [InlineData("--device-code")]
    [InlineData("-")]
    public void Load_CalendarKeyStartingWithADash_Fails(string key)
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText(
            $"timeZone: America/Chicago\nextraCalendars:\n  - key: \"{key}\"\n    type: google"));

        Assert.Equal($"extraCalendars '{key}' must not start with '-'.", Assert.Single(ex.Errors));
    }

    [Fact]
    public void Load_CalendarKeyWithLettersDigitsDashAndUnderscore_Parses()
    {
        var settings = LoadText("""
            timeZone: America/Chicago
            extraCalendars:
              - key: Home-2_b
                type: google
            """);

        Assert.Equal("Home-2_b", Assert.Single(settings.ExtraCalendars).Key);
    }

    [Fact]
    public void Load_EmptyPadShowAs_Fails()
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText("""
            timeZone: America/Chicago
            padShowAs: []
            """));

        Assert.Equal("padShowAs must list at least one status.", Assert.Single(ex.Errors));
    }

    [Fact]
    public void Load_ExtraCalendarEmail_ReadForCalDavAndIcs()
    {
        var settings = LoadText("""
            timeZone: America/Chicago
            extraCalendars:
              - key: family
                type: caldav
                urlEnv: FAMILY_URL
                usernameEnv: FAMILY_USER
                passwordEnv: FAMILY_PASS
                email: me@example.com
              - key: holidays
                type: ics
                urlEnv: HOLIDAYS_URL
            """);

        Assert.Equal("me@example.com", settings.ExtraCalendars[0].Email);
        Assert.Null(settings.ExtraCalendars[1].Email);
    }

    [Theory]
    [InlineData("google")]
    [InlineData("outlook")]
    public void Load_ExtraCalendarEmailOnOtherType_Fails(string type)
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText($"""
            timeZone: America/Chicago
            extraCalendars:
              - key: home
                type: {type}
                email: me@example.com
            """));

        var error = Assert.Single(ex.Errors);
        Assert.Contains("'home'", error);
        Assert.Contains("email", error);
    }

    [Fact]
    public void Load_MissingFile_ThrowsSettingsException()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".yaml");

        var ex = Assert.Throws<SettingsException>(() => SettingsLoader.Load(path));

        Assert.Single(ex.Errors);
        Assert.Contains(path, ex.Errors[0]);
    }

    [Theory]
    [InlineData("timeZone: America/Chicago\nhorizonDays: abc", "line 2, column 14")]
    [InlineData("timeZone: America/Chicago\nhorizonDays: 99999999999", "line 2, column 14")]
    [InlineData("timeZone: America/Chicago\nrules:\n  - titleContains: Gym\n    before: [5]", "line 4, column 13")]
    [InlineData("- timeZone: America/Chicago", "line 1, column 1")]
    [InlineData("timeZone: [America/Chicago]", "line 1, column 11")]
    [InlineData("timeZone: a: b", "line 1, column 12")]
    public void Load_ParseError_GivesLocationAndReason(string yaml, string location)
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText(yaml));

        var error = Assert.Single(ex.Errors);
        Assert.StartsWith("Cannot parse ", error);
        Assert.Contains($" at {location}: ", error);
        Assert.DoesNotContain("Exception during deserialization", error);
        Assert.DoesNotContain("SettingsDto", error);
        Assert.DoesNotContain("SettingsDocument", error);
        Assert.DoesNotContain("(Line:", error);
    }

    [Theory]
    [InlineData("timeZone: America/Chicago\nhorizonDays: !!str 5", "line 2, column 14: horizonDays")]
    [InlineData("timeZone: America/Chicago\nhorizonDays: !!float 5", "line 2, column 14: horizonDays")]
    [InlineData("timeZone: America/Chicago\nhorizonDays: !!bool true", "line 2, column 14: horizonDays")]
    [InlineData("timeZone: !!int 5", "line 1, column 11: timeZone")]
    [InlineData("timeZone: America/Chicago\nrules:\n  - titleContains: Gym\n    before: !!str 5", "line 4, column 13: rules[0].before")]
    [InlineData("timeZone: America/Chicago\nrules:\n  - titleContains: Gym\n    meetings: !!int 1", "line 4, column 15: rules[0].meetings")]
    [InlineData("timeZone: America/Chicago\ndailyLimit:\n  max: !!str 3", "line 3, column 8: dailyLimit.max")]
    [InlineData("timeZone: America/Chicago\nkeepFree:\n  - label: Lunch\n    days: [!!int 5]", "line 4, column 12: keepFree[0].days[0]")]
    [InlineData("--- !!str\nx", "line 1, column 5: A setting")]
    public void Load_TagThatDoesNotMatchTheType_NamesTheSetting(string yaml, string expected)
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText(yaml));

        Assert.EndsWith($" at {expected} has a YAML tag that doesn't match its type. Remove the tag.", Assert.Single(ex.Errors));
    }

    [Fact]
    public void Load_TagThatMatchesTheType_IsRead()
    {
        var settings = LoadText(
            "timeZone: !!str America/Chicago\nhorizonDays: !!int 5\nrules:\n  - titleContains: Gym\n    before: 5\ndailyLimit:\n  max: 2\n  countWhen:\n    meetings: !!bool true");

        Assert.Equal("America/Chicago", settings.Zone.Id);
        Assert.Equal(5, settings.HorizonDays);
        Assert.Equal(2, settings.DailyLimit?.Max);
    }

    [Theory]
    [InlineData("timeZone: America/Chicago\nhorizonDay: 5", "line 2, column 1: Unknown setting 'horizonDay'.")]
    [InlineData("timeZone: America/Chicago\nrules:\n  - titleContain: Gym", "line 3, column 5: Unknown setting 'titleContain'.")]
    public void Load_UnknownKey_NamesTheKey(string yaml, string expected)
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText(yaml));

        Assert.EndsWith($" at {expected}", Assert.Single(ex.Errors));
    }

    [Theory]
    [InlineData("timeZone: America/Chicago\nhorizonDays: 5\nhorizonDays: 6", "line 3, column 1", "horizonDays")]
    [InlineData("timeZone: America/Chicago\nrules:\n  - titleContains: Gym\n    before: 5\n    before: 10", "line 5, column 5", "before")]
    public void Load_DuplicateKey_Fails(string yaml, string location, string key)
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText(yaml));

        var error = Assert.Single(ex.Errors);
        Assert.Contains($" at {location}: ", error);
        Assert.Contains(key, error);
    }

    [Fact]
    public void Load_NumericPadShowAs_Fails()
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText("""
            timeZone: America/Chicago
            padShowAs: ["7"]
            """));

        Assert.Single(ex.Errors);
    }

    [Fact]
    public void Load_BlankText_NamesTheField()
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText("""
            timeZone: America/Chicago
            mirrorSubject: " "
            rules:
              - titleContains: A
                labelBefore: ""
            """));

        Assert.Equal(2, ex.Errors.Count);
        Assert.Contains(ex.Errors, e => e.Contains("mirrorSubject"));
        Assert.Contains(ex.Errors, e => e.Contains("rules[0].labelBefore"));
    }

    [Fact]
    public void Load_MeetingsRule_Parses()
    {
        var settings = LoadText("""
            timeZone: America/Chicago
            rules:
              - titleContains: Gym
                before: 30
              - meetings: true
                before: 10
                after: 5
                labelBefore: Prep
                labelAfter: Wrap-up
            """);

        Assert.False(settings.Rules[0].Meetings);
        Assert.Equal(new PaddingRule(null, null, null, 10, 5, "Prep", "Wrap-up", true), settings.Rules[1]);
    }

    [Fact]
    public void Load_MeetingsRuleErrors_NameTheRule()
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText("""
            timeZone: America/Chicago
            rules:
              - meetings: false
                before: 5
              - meetings: true
                titleContains: Sync
              - meetings: true
                locationContains: Room
            """));

        Assert.Equal(3, ex.Errors.Count);
        Assert.Contains(ex.Errors, e => e.Contains("rules[0].meetings"));
        Assert.Contains(ex.Errors, e => e.Contains("rules[1]") && e.Contains("only one"));
        Assert.Contains(ex.Errors, e => e.Contains("rules[2]") && e.Contains("only one"));
    }

    [Fact]
    public void Load_RuleWithoutMatcher_MentionsMeetings()
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText("""
            timeZone: America/Chicago
            rules:
              - before: 5
            """));

        Assert.Contains("meetings: true", Assert.Single(ex.Errors));
    }

    [Fact]
    public void Load_ExampleDailyLimitUncommented_UsesDefaults()
    {
        var lines = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "settings.example.yaml")).ToList();
        var first = lines.IndexOf("# dailyLimit:");
        for (var i = first; i < lines.Count && lines[i].StartsWith('#'); i++)
        {
            lines[i] = lines[i][2..];
        }

        var settings = LoadText(string.Join("\n", lines));

        Assert.True(first > 0);
        Assert.Equal(
            new DailyLimitSettings(4, new LocalTime(8, 0), new LocalTime(18, 0), "Fully booked", new EventMatch(null, null, null, true)),
            settings.DailyLimit);
    }

    [Fact]
    public void Load_ExampleKeepFreeUncommented_Parses()
    {
        var lines = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "settings.example.yaml")).ToList();
        var first = lines.IndexOf("# keepFree:");
        for (var i = first; i < lines.Count && lines[i].StartsWith('#'); i++)
        {
            lines[i] = lines[i][2..];
        }

        var settings = LoadText(string.Join("\n", lines));

        Assert.True(first > 0);
        var rule = Assert.Single(settings.KeepFree);
        Assert.Equal("Lunch", rule.Label);
        Assert.Equal(5, rule.Days.Count);
        Assert.Equal(new LocalTime(11, 30), rule.From);
        Assert.Equal(new LocalTime(14, 0), rule.To);
        Assert.Equal(60, rule.Minutes);
        Assert.Equal(new LocalTime(12, 0), rule.Prefer);
    }

    [Fact]
    public void Load_NoDailyLimit_FeatureOff()
    {
        var settings = LoadText("timeZone: America/Chicago");

        Assert.Null(settings.DailyLimit);
    }

    [Fact]
    public void Load_DailyLimit_Defaults()
    {
        var settings = LoadText("""
            timeZone: America/Chicago
            dailyLimit:
              max: 4
            """);

        Assert.Equal(
            new DailyLimitSettings(4, new LocalTime(8, 0), new LocalTime(18, 0), "Fully booked", new EventMatch(null, null, null, true)),
            settings.DailyLimit);
    }

    [Fact]
    public void Load_DailyLimit_AllFields()
    {
        var settings = LoadText("""
            timeZone: America/Chicago
            dailyLimit:
              max: 50
              dayStart: "07:30"
              dayEnd: "16:45"
              label: No more demos
              countWhen:
                titleContains: Demo
            """);

        Assert.Equal(
            new DailyLimitSettings(50, new LocalTime(7, 30), new LocalTime(16, 45), "No more demos", new EventMatch("Demo", null, null, false)),
            settings.DailyLimit);
    }

    [Theory]
    [InlineData("  max: 0", "dailyLimit.max is 0 but must be between 1 and 50.")]
    [InlineData("  max: 51", "dailyLimit.max is 51 but must be between 1 and 50.")]
    [InlineData("  label: Full", "dailyLimit.max is required.")]
    [InlineData("", "dailyLimit.max is required.")]
    [InlineData("  ~", "dailyLimit.max is required.")]
    [InlineData("  max: 4\n  dayStart: \"8am\"", "dailyLimit.dayStart '8am' is not a time in HH:mm form.")]
    [InlineData("  max: 4\n  dayEnd: \"24:00\"", "dailyLimit.dayEnd '24:00' is not a time in HH:mm form.")]
    [InlineData("  max: 4\n  dayStart: \"09:00\"\n  dayEnd: \"09:00\"", "dailyLimit.dayEnd must be after dailyLimit.dayStart.")]
    [InlineData("  max: 4\n  dayStart: \"19:00\"", "dailyLimit.dayEnd must be after dailyLimit.dayStart.")]
    [InlineData("  max: 4\n  label: \" \"", "dailyLimit.label must not be empty.")]
    [InlineData("  max: 4\n  countWhen:\n    titleContains: Demo\n    meetings: true",
        "dailyLimit.countWhen must use only one of titleContains, categoryEquals, locationContains or meetings: true.")]
    [InlineData("  max: 4\n  countWhen:\n    categoryEquals: Client\n    locationContains: Room",
        "dailyLimit.countWhen must use only one of titleContains, categoryEquals, locationContains or meetings: true.")]
    [InlineData("  max: 4\n  countWhen:\n    meetings: false",
        "dailyLimit.countWhen.meetings can only be true. Leave it out to match by title, category or location.")]
    [InlineData("  max: 4\n  countWhen: {}",
        "dailyLimit.countWhen needs one of titleContains, categoryEquals, locationContains or meetings: true.")]
    public void Load_DailyLimitError_NamesTheField(string body, string expected)
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText("timeZone: America/Chicago\ndailyLimit:\n" + body));

        Assert.Equal(expected, Assert.Single(ex.Errors));
    }

    [Fact]
    public void Load_NoKeepFree_FeatureOff()
    {
        var settings = LoadText("timeZone: America/Chicago");

        Assert.Empty(settings.KeepFree);
    }

    [Fact]
    public void Load_KeepFree_Defaults()
    {
        var settings = LoadText("""
            timeZone: America/Chicago
            keepFree:
              - label: Lunch
                from: "11:30"
                to: "14:00"
            """);

        var rule = Assert.Single(settings.KeepFree);
        Assert.Equal("Lunch", rule.Label);
        Assert.Equal(
            [IsoDayOfWeek.Monday, IsoDayOfWeek.Tuesday, IsoDayOfWeek.Wednesday, IsoDayOfWeek.Thursday, IsoDayOfWeek.Friday],
            rule.Days.Order());
        Assert.Equal(new LocalTime(11, 30), rule.From);
        Assert.Equal(new LocalTime(14, 0), rule.To);
        Assert.Null(rule.Minutes);
        Assert.Equal(new LocalTime(11, 30), rule.Prefer);
    }

    [Fact]
    public void Load_KeepFree_AllFields()
    {
        var settings = LoadText("""
            timeZone: America/Chicago
            keepFree:
              - label: Lunch
                days: [mon, TUE, Sat]
                from: "11:30"
                to: "14:00"
                minutes: 60
                prefer: "12:00"
              - label: Focus day
                days: [Wed]
                from: "08:00"
                to: "18:00"
            """);

        Assert.Equal(2, settings.KeepFree.Count);
        var lunch = settings.KeepFree[0];
        Assert.Equal([IsoDayOfWeek.Monday, IsoDayOfWeek.Tuesday, IsoDayOfWeek.Saturday], lunch.Days.Order());
        Assert.Equal(60, lunch.Minutes);
        Assert.Equal(new LocalTime(12, 0), lunch.Prefer);
        Assert.Equal("Focus day", settings.KeepFree[1].Label);
        Assert.Equal([IsoDayOfWeek.Wednesday], settings.KeepFree[1].Days);
    }

    [Fact]
    public void Load_KeepFreePreferAtLatestStart_Parses()
    {
        var settings = LoadText("""
            timeZone: America/Chicago
            keepFree:
              - label: Lunch
                from: "11:30"
                to: "14:00"
                minutes: 150
                prefer: "11:30"
              - label: Walk
                from: "15:00"
                to: "16:00"
                minutes: 5
                prefer: "15:55"
            """);

        Assert.Equal(150, settings.KeepFree[0].Minutes);
        Assert.Equal(new LocalTime(15, 55), settings.KeepFree[1].Prefer);
    }

    [Theory]
    [InlineData("    from: \"11:30\"\n    to: \"14:00\"", "keepFree[0].label is required.")]
    [InlineData("    label: \" \"\n    from: \"11:30\"\n    to: \"14:00\"", "keepFree[0].label must not be empty.")]
    [InlineData("    label: Lunch\n    to: \"14:00\"", "keepFree[0].from is required.")]
    [InlineData("    label: Lunch\n    from: \"11:30\"", "keepFree[0].to is required.")]
    [InlineData("    label: Lunch\n    from: \"noon\"\n    to: \"14:00\"", "keepFree[0].from 'noon' is not a time in HH:mm form.")]
    [InlineData("    label: Lunch\n    from: \"11:30\"\n    to: \"24:00\"", "keepFree[0].to '24:00' is not a time in HH:mm form.")]
    [InlineData("    label: Lunch\n    from: \"11:30\"\n    to: \"11:30\"", "keepFree[0].to must be after keepFree[0].from.")]
    [InlineData("    label: Lunch\n    from: \"14:00\"\n    to: \"11:30\"", "keepFree[0].to must be after keepFree[0].from.")]
    [InlineData("    label: Lunch\n    from: \"11:30\"\n    to: \"14:00\"\n    minutes: 4", "keepFree[0].minutes is 4 but must be between 5 and 150.")]
    [InlineData("    label: Lunch\n    from: \"11:30\"\n    to: \"14:00\"\n    minutes: 151", "keepFree[0].minutes is 151 but must be between 5 and 150.")]
    [InlineData("    label: Lunch\n    from: \"11:30\"\n    to: \"14:00\"\n    minutes: 60\n    prefer: \"1pm\"", "keepFree[0].prefer '1pm' is not a time in HH:mm form.")]
    [InlineData("    label: Lunch\n    from: \"11:30\"\n    to: \"14:00\"\n    minutes: 60\n    prefer: \"11:00\"", "keepFree[0].prefer must be between 11:30 and 13:00.")]
    [InlineData("    label: Lunch\n    from: \"11:30\"\n    to: \"14:00\"\n    minutes: 60\n    prefer: \"13:01\"", "keepFree[0].prefer must be between 11:30 and 13:00.")]
    [InlineData("    label: Lunch\n    from: \"11:30\"\n    to: \"14:00\"\n    prefer: \"12:00\"", "keepFree[0].prefer needs minutes.")]
    [InlineData("    label: Lunch\n    days: []\n    from: \"11:30\"\n    to: \"14:00\"", "keepFree[0].days must list at least one day.")]
    [InlineData("    label: Lunch\n    days: [Monday]\n    from: \"11:30\"\n    to: \"14:00\"", "keepFree[0].days value 'Monday' is not one of: Mon, Tue, Wed, Thu, Fri, Sat, Sun.")]
    [InlineData("    label: Lunch\n    days: [Mon, Tue, mon]\n    from: \"11:30\"\n    to: \"14:00\"", "keepFree[0].days lists 'mon' more than once.")]
    public void Load_KeepFreeError_NamesTheField(string body, string expected)
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText("timeZone: America/Chicago\nkeepFree:\n  -\n" + body));

        Assert.Equal(expected, Assert.Single(ex.Errors));
    }

    [Fact]
    public void Load_KeepFreeEmptyItem_NamesTheRequiredFields()
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText("timeZone: America/Chicago\nkeepFree:\n  - label: Lunch\n    from: \"11:30\"\n    to: \"14:00\"\n  -"));

        Assert.Equal(
            ["keepFree[1].label is required.", "keepFree[1].from is required.", "keepFree[1].to is required."],
            ex.Errors);
    }

    [Fact]
    public void Load_TooManyKeepFreeRules_Fails()
    {
        var rules = string.Concat(Enumerable.Range(0, 11).Select(i => $"  - label: Block {i}\n    from: \"09:00\"\n    to: \"10:00\"\n"));

        var ex = Assert.Throws<SettingsException>(() => LoadText("timeZone: America/Chicago\nkeepFree:\n" + rules));

        Assert.Equal("keepFree lists 11 rules but allows at most 10.", Assert.Single(ex.Errors));
    }

    [Theory]
    [InlineData("timeZone: America/Chicago\nkeepFree:\n  - label: Lunch\n    from: \"11:30\"\n    from: \"12:00\"", "line 5, column 5", "from")]
    [InlineData("timeZone: America/Chicago\nkeepFree:\n  - label: Lunch\n    minute: 60", "line 4, column 5", "minute")]
    [InlineData("timeZone: America/Chicago\nkeepFree:\n  - label: Lunch\n    days: Mon", "line 4, column 11", "list")]
    [InlineData("timeZone: America/Chicago\nkeepFree:\n  label: Lunch", "line 3, column 3", "list")]
    public void Load_KeepFreeParseError_GivesLocation(string yaml, string location, string text)
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText(yaml));

        var error = Assert.Single(ex.Errors);
        Assert.Contains($" at {location}: ", error);
        Assert.Contains(text, error);
    }

    [Fact]
    public void Connection_IsRead()
    {
        var settings = LoadText("""
            timeZone: America/Chicago
            connection:
              microsoftClientId: abc
              microsoftTenant: consumers
              googleClientId: g
            """);

        Assert.Equal(new ConnectionSettings("abc", "consumers", "g"), settings.Connection);
    }

    [Fact]
    public void Connection_Missing_IsNull()
    {
        Assert.Null(LoadText("timeZone: America/Chicago").Connection);
    }

    [Fact]
    public void Connection_UnknownKey_IsAnError()
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText("""
            timeZone: America/Chicago
            connection:
              microsoftClientSecret: abc
            """));

        Assert.Contains("Unknown setting 'microsoftClientSecret'", Assert.Single(ex.Errors));
    }

    [Fact]
    public void Load_EmptyRuleItem_NamesTheRule()
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText("timeZone: America/Chicago\nrules:\n  -\n"));

        Assert.Equal(
            ["rules[0] needs one of titleContains, categoryEquals, locationContains or meetings: true."], ex.Errors);
    }

    [Fact]
    public void Load_EmptyExtraCalendarItem_SaysItHasNoKey()
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText("timeZone: America/Chicago\nextraCalendars:\n  -\n"));

        Assert.Contains("An extra calendar has no key.", ex.Errors);
    }

    private static PaddingSettings LoadText(string yaml)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".yaml");
        File.WriteAllText(path, yaml);
        try
        {
            return SettingsLoader.Load(path);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
