using System.Text.Json;
using CalendarPadding.Settings;

namespace CalendarPadding.Tests;

public sealed class SettingsWriterTests
{
    private const string Header = "# Written by the calendar padding settings window.";

    [Fact]
    public void ExampleFile_RoundTrips()
    {
        var path = ExamplePath();
        var expected = SettingsLoader.Load(path);

        var yaml = SettingsWriter.ToYaml(SettingsLoader.ReadDto(File.ReadAllText(path)));

        AssertSameSettings(expected, LoadText(yaml));
    }

    [Fact]
    public void ExampleFileUncommented_RoundTrips()
    {
        var text = UncommentedExample();
        var expected = LoadText(text);

        var yaml = SettingsWriter.ToYaml(SettingsLoader.ReadDto(text));

        Assert.NotNull(expected.DailyLimit);
        Assert.NotEmpty(expected.KeepFree);
        Assert.Equal(4, expected.ExtraCalendars.Count);
        Assert.NotNull(expected.Connection);
        Assert.Equal(5, expected.Rules.Count);
        AssertSameSettings(expected, LoadText(yaml));
    }

    [Fact]
    public void ToYaml_StartsWithHeader_AndFollowsExampleKeyOrder()
    {
        var text = UncommentedExample();

        var yaml = SettingsWriter.ToYaml(SettingsLoader.ReadDto(text));

        Assert.StartsWith(Header + "\n", yaml);
        Assert.Equal(TopLevelKeys(text), TopLevelKeys(yaml));
    }

    [Fact]
    public void ToYaml_OmitsNulls()
    {
        var yaml = SettingsWriter.ToYaml(new SettingsDocument { TimeZone = "America/Chicago" });

        Assert.Equal(Header + "\ntimeZone: America/Chicago\n", yaml);
    }

    [Fact]
    public void ToYaml_KeepsEmptyListsThatChangeMeaning()
    {
        var yaml = SettingsWriter.ToYaml(new SettingsDocument { TimeZone = "America/Chicago", PadShowAs = [] });

        var ex = Assert.Throws<SettingsException>(() => LoadText(yaml));
        Assert.Contains("padShowAs must list at least one status.", ex.Errors);
    }

    [Theory]
    [InlineData("Prep: 1:1")]
    [InlineData("\"quoted\"")]
    [InlineData("# not a comment")]
    [InlineData(" leading space")]
    [InlineData("Zoë café")]
    [InlineData("yes")]
    [InlineData("null")]
    [InlineData("012")]
    [InlineData("trailing space ")]
    [InlineData("No")]
    [InlineData("TRUE")]
    [InlineData("off")]
    [InlineData("~")]
    [InlineData("- dash")]
    [InlineData("[list]")]
    [InlineData("{map}")]
    [InlineData("&anchor")]
    [InlineData("*alias")]
    [InlineData("!tag")]
    [InlineData("%percent")]
    [InlineData("@at")]
    [InlineData("`tick")]
    [InlineData("|pipe")]
    [InlineData(">fold")]
    [InlineData("'single'")]
    [InlineData("it's")]
    [InlineData("back\\slash")]
    [InlineData("tab\there")]
    [InlineData("line\nbreak")]
    [InlineData("1e3")]
    [InlineData(".inf")]
    [InlineData("0x1F")]
    [InlineData("a #b")]
    [InlineData("a, b")]
    [InlineData("key:")]
    [InlineData("?question")]
    [InlineData("日本語 😀")]
    [InlineData("A  label  with  double  spaces  that  runs  well  past  the  usual  eighty  column  line  width  of  a  YAML  writer")]
    public void TrickyText_RoundTrips(string text)
    {
        var doc = new SettingsDocument
        {
            TimeZone = "America/Chicago",
            DefaultPadding = new DefaultPaddingDto { Label = text },
            MirrorSubject = text,
            Rules =
            [
                new RuleDto { TitleContains = text, Before = 5, After = 5, LabelBefore = text, LabelAfter = text }
            ],
            DailyLimit = new DailyLimitDto { Max = 3, Label = text },
            KeepFree = [new KeepFreeDto { Label = text, From = "11:30", To = "14:00" }],
            Connection = new ConnectionDto { MicrosoftTenant = text }
        };

        var yaml = SettingsWriter.ToYaml(doc);
        var settings = LoadText(yaml);
        var read = SettingsLoader.ReadDto(yaml);

        Assert.Equal(text, settings.DefaultLabel);
        Assert.Equal(text, settings.MirrorSubject);
        Assert.Equal(text, settings.Rules[0].TitleContains);
        Assert.Equal(text, settings.Rules[0].LabelBefore);
        Assert.Equal(text, settings.Rules[0].LabelAfter);
        Assert.Equal(text, settings.DailyLimit?.Label);
        Assert.Equal(text, settings.KeepFree[0].Label);
        Assert.Equal(text, settings.Connection?.MicrosoftTenant);
        Assert.Equal(text, read.Rules![0]!.LabelBefore);
        Assert.Equal(yaml, SettingsWriter.ToYaml(read));
    }

    [Fact]
    public void Json_RoundTrips_WithYamlKeyNames()
    {
        var doc = SettingsLoader.ReadDto(UncommentedExample());

        var json = JsonSerializer.Serialize(doc, SettingsJsonContext.Default.SettingsDocument);
        var back = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.SettingsDocument);

        Assert.Contains("\"timeZone\":", json);
        Assert.Contains("\"labelBefore\":", json);
        Assert.Contains("\"extraCalendars\":", json);
        Assert.Contains("\"microsoftClientId\":", json);
        Assert.DoesNotContain("hasDailyLimit", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(":null", json);
        Assert.Equal(SettingsWriter.ToYaml(doc), SettingsWriter.ToYaml(back!));
    }

    [Fact]
    public void Json_UnknownKeys_NeverReachTheFile()
    {
        const string json = """{"timeZone":"UTC","googleClientSecret":"s3cret","connection":{"googleClientSecret":"s3cret","googleClientId":"g"}}""";

        var doc = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.SettingsDocument)!;
        var yaml = SettingsWriter.ToYaml(doc);

        Assert.DoesNotContain("s3cret", yaml);
        Assert.Equal(Header + "\ntimeZone: UTC\nconnection:\n  googleClientId: g\n", yaml);
    }

    internal static string ExamplePath() => Path.Combine(AppContext.BaseDirectory, "settings.example.yaml");

    // Uncomments the example's optional sections and its commented rule.
    internal static string UncommentedExample()
    {
        var lines = File.ReadAllLines(ExamplePath()).ToList();
        var rule = lines.IndexOf("#  - meetings: true");
        for (var i = rule; i < lines.Count && lines[i].StartsWith('#'); i++)
        {
            lines[i] = lines[i][1..];
        }
        foreach (var section in new[] { "# dailyLimit:", "# keepFree:", "# extraCalendars:", "# connection:" })
        {
            for (var i = lines.IndexOf(section); i < lines.Count && lines[i].StartsWith('#'); i++)
            {
                lines[i] = lines[i][2..];
            }
        }
        return string.Join("\n", lines);
    }

    internal static PaddingSettings LoadText(string yaml)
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

    private static List<string> TopLevelKeys(string yaml) =>
        yaml.Split('\n')
            .Where(l => l.Length > 0 && char.IsLetter(l[0]))
            .Select(l => l[..l.IndexOf(':')])
            .ToList();

    internal static void AssertSameSettings(PaddingSettings expected, PaddingSettings actual)
    {
        var compared = new[]
        {
            nameof(PaddingSettings.Zone), nameof(PaddingSettings.HorizonDays), nameof(PaddingSettings.PollMinutes),
            nameof(PaddingSettings.PadShowAs), nameof(PaddingSettings.DefaultBefore), nameof(PaddingSettings.DefaultAfter),
            nameof(PaddingSettings.DefaultLabel), nameof(PaddingSettings.BlockCategory), nameof(PaddingSettings.NoPaddingCategory),
            nameof(PaddingSettings.PadCategoryPrefix), nameof(PaddingSettings.MirrorSubject), nameof(PaddingSettings.Rules),
            nameof(PaddingSettings.ExtraCalendars), nameof(PaddingSettings.DailyLimit), nameof(PaddingSettings.KeepFree),
            nameof(PaddingSettings.Connection)
        };
        Assert.Equal(
            typeof(PaddingSettings).GetProperties().Select(p => p.Name).Order(),
            compared.Order());

        Assert.Equal(expected.Zone.Id, actual.Zone.Id);
        Assert.Equal(expected.HorizonDays, actual.HorizonDays);
        Assert.Equal(expected.PollMinutes, actual.PollMinutes);
        Assert.True(expected.PadShowAs.SetEquals(actual.PadShowAs));
        Assert.Equal(expected.DefaultBefore, actual.DefaultBefore);
        Assert.Equal(expected.DefaultAfter, actual.DefaultAfter);
        Assert.Equal(expected.DefaultLabel, actual.DefaultLabel);
        Assert.Equal(expected.BlockCategory, actual.BlockCategory);
        Assert.Equal(expected.NoPaddingCategory, actual.NoPaddingCategory);
        Assert.Equal(expected.PadCategoryPrefix, actual.PadCategoryPrefix);
        Assert.Equal(expected.MirrorSubject, actual.MirrorSubject);
        Assert.Equal(expected.Rules, actual.Rules);
        Assert.Equal(expected.ExtraCalendars, actual.ExtraCalendars);
        Assert.Equal(expected.DailyLimit, actual.DailyLimit);
        Assert.Equal(expected.KeepFree.Count, actual.KeepFree.Count);
        for (var i = 0; i < expected.KeepFree.Count; i++)
        {
            var e = expected.KeepFree[i];
            var a = actual.KeepFree[i];
            Assert.Equal(e.Label, a.Label);
            Assert.True(e.Days.SetEquals(a.Days));
            Assert.Equal(e.From, a.From);
            Assert.Equal(e.To, a.To);
            Assert.Equal(e.Minutes, a.Minutes);
            Assert.Equal(e.Prefer, a.Prefer);
        }
        Assert.Equal(expected.Connection, actual.Connection);
    }
}
