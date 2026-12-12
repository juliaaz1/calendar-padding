using CalendarPadding.Settings;
using CalendarPadding.Window;
using NodaTime;

namespace CalendarPadding.Tests;

public sealed class ConnectionCheckTests
{
    private static PaddingSettings Settings(params ExtraCalendarType[] types) => new()
    {
        Zone = DateTimeZoneProviders.Tzdb["Europe/London"],
        ExtraCalendars = types.Select((t, i) => new ExtraCalendarSettings("c" + i, t, null, null, null, null, null)).ToList()
    };

    private static Func<string, string?> Env(params string[] set) => name => set.Contains(name) ? "sample" : null;

    [Fact]
    public void Missing_NoMicrosoftAppId_IsMissing()
    {
        Assert.Equal([MissingConnection.MicrosoftAppId], ConnectionCheck.Missing(Settings(), Env()));
    }

    [Fact]
    public void Missing_EverythingSet_IsEmpty()
    {
        Assert.Empty(ConnectionCheck.Missing(
            Settings(ExtraCalendarType.Google),
            Env(Constants.MsClientIdEnv, Constants.GoogleClientIdEnv, Constants.GoogleClientSecretEnv)));
    }

    [Fact]
    public void Missing_GoogleValues_MatterOnlyWithAGoogleCalendar()
    {
        Assert.Empty(ConnectionCheck.Missing(Settings(ExtraCalendarType.Outlook, ExtraCalendarType.Ics), Env(Constants.MsClientIdEnv)));
        Assert.Equal(
            [MissingConnection.GoogleAppId, MissingConnection.GoogleSecret],
            ConnectionCheck.Missing(Settings(ExtraCalendarType.Google), Env(Constants.MsClientIdEnv)));
    }

    [Fact]
    public void Missing_BlankValue_CountsAsMissing()
    {
        Assert.True(ConnectionCheck.MicrosoftAppIdMissing(_ => "  "));
    }

    [Fact]
    public void Message_IsTheServicesWords()
    {
        Assert.Equal("Environment variable PAD_MS_CLIENT_ID is not set.", ConnectionCheck.Message(MissingConnection.MicrosoftAppId));
        Assert.Equal("Environment variable PAD_GOOGLE_CLIENT_ID is not set.", ConnectionCheck.Message(MissingConnection.GoogleAppId));
        Assert.Equal("Environment variable PAD_GOOGLE_CLIENT_SECRET is not set.", ConnectionCheck.Message(MissingConnection.GoogleSecret));
    }

    [Fact]
    public void NoScreen_LinuxWithoutADisplay_GivesTheMessage()
    {
        Assert.Equal(WindowConstants.NoScreen, SettingsWindow.NoScreenMessage(true, _ => null));
        Assert.Contains("settings.yaml", WindowConstants.NoScreen);
        Assert.Contains("settings.example.yaml", WindowConstants.NoScreen);
        Assert.DoesNotContain("docs/", WindowConstants.NoScreen);
    }

    [Theory]
    [InlineData("DISPLAY")]
    [InlineData("WAYLAND_DISPLAY")]
    public void NoScreen_LinuxWithADisplay_IsFine(string variable)
    {
        Assert.Null(SettingsWindow.NoScreenMessage(true, name => name == variable ? ":0" : null));
    }

    [Fact]
    public void NoScreen_OtherSystems_AreFine()
    {
        Assert.Null(SettingsWindow.NoScreenMessage(false, _ => null));
    }
}
