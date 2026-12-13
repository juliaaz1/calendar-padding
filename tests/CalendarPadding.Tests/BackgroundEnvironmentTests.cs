using CalendarPadding.Running;
using CalendarPadding.Settings;
using NodaTime;

namespace CalendarPadding.Tests;

public sealed class BackgroundEnvironmentTests
{
    private static readonly PaddingSettings Settings = new()
    {
        Zone = DateTimeZone.Utc,
        ExtraCalendars =
        [
            new ExtraCalendarSettings("family", ExtraCalendarType.CalDav, null, "FAMILY_URL", "FAMILY_USER", "FAMILY_PASS"),
            new ExtraCalendarSettings("school", ExtraCalendarType.Ics, null, "SCHOOL_URL", null, null),
            new ExtraCalendarSettings("again", ExtraCalendarType.Ics, null, "FAMILY_URL", " ", null)
        ]
    };

    [Fact]
    public void NamedBySettings_GivesEachCalendarVariableOnce()
    {
        Assert.Equal(["FAMILY_URL", "FAMILY_USER", "FAMILY_PASS", "SCHOOL_URL"], BackgroundEnvironment.NamedBySettings(Settings));
        Assert.Empty(BackgroundEnvironment.NamedBySettings(null));
    }

    [Fact]
    public void Needed_TakesPadVariablesAndCalendarVariables_LeavesOthersAndBadNames()
    {
        var needed = BackgroundEnvironment.Needed(["PAD_MS_CLIENT_ID", "pad_lower", "PATH", "HOME", "PAD_BAD NAME", "PAD_A=B"], Settings);

        Assert.Equal(["FAMILY_PASS", "FAMILY_URL", "FAMILY_USER", "PAD_MS_CLIENT_ID", "SCHOOL_URL", "pad_lower"], needed);
    }

    [Fact]
    public void ForEntry_GivesSetValuesAndFullPaths()
    {
        var env = new Dictionary<string, string> { ["PAD_MS_CLIENT_ID"] = "id", ["FAMILY_URL"] = "https://x", ["PAD_EMPTY"] = "" };
        var settingsFile = Path.Combine(Path.GetTempPath(), "a", "..", "settings.yaml");
        var dataFolder = Path.Combine(Path.GetTempPath(), "data");

        var values = BackgroundEnvironment.ForEntry(env.GetValueOrDefault, env.Keys, Settings, settingsFile, dataFolder);

        Assert.Equal(
            new Dictionary<string, string>
            {
                ["FAMILY_URL"] = "https://x",
                ["PAD_DATA_DIR"] = dataFolder,
                ["PAD_MS_CLIENT_ID"] = "id",
                ["PAD_SETTINGS"] = Path.GetFullPath(settingsFile)
            },
            values);
    }

    [Fact]
    public void OnlyInProcess_GivesVariablesTheServiceLacks_LeavesThePathVariables()
    {
        var process = new Dictionary<string, string>
        {
            ["PAD_MS_CLIENT_ID"] = "id",
            ["PAD_SETTINGS"] = "elsewhere.yaml",
            ["FAMILY_URL"] = "https://x",
            ["FAMILY_USER"] = "me"
        };
        var service = new Dictionary<string, string> { ["FAMILY_USER"] = "me", ["SCHOOL_URL"] = "https://y" };

        var onlyHere = BackgroundEnvironment.OnlyInProcess(process.GetValueOrDefault, process.Keys, Settings, service.GetValueOrDefault);

        Assert.Equal(["FAMILY_URL", "PAD_MS_CLIENT_ID"], onlyHere);
    }
}
