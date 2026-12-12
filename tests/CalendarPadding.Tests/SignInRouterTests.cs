using CalendarPadding.Auth;
using CalendarPadding.Settings;
using NodaTime;

namespace CalendarPadding.Tests;

public sealed class SignInRouterTests
{
    private static readonly PaddingSettings Settings = new()
    {
        Zone = DateTimeZone.Utc,
        ExtraCalendars =
        [
            new ExtraCalendarSettings("out", ExtraCalendarType.Outlook, null, null, null, null),
            new ExtraCalendarSettings("goo", ExtraCalendarType.Google, null, null, null, null),
            new ExtraCalendarSettings("dav", ExtraCalendarType.CalDav, null, "DAV_URL", "DAV_USER", "DAV_PASS"),
            new ExtraCalendarSettings("ics", ExtraCalendarType.Ics, null, "ICS_URL", null, null)
        ]
    };

    [Theory]
    [InlineData("work", SignInKind.Microsoft)]
    [InlineData("out", SignInKind.Microsoft)]
    [InlineData("goo", SignInKind.Google)]
    [InlineData("dav", SignInKind.NotNeeded)]
    [InlineData("ics", SignInKind.NotNeeded)]
    [InlineData("missing", SignInKind.UnknownKey)]
    public void Resolve_PicksSignInByCalendarType(string key, SignInKind expected)
    {
        Assert.Equal(expected, SignInRouter.Resolve(key, Settings).Kind);
    }

    [Theory]
    [InlineData("work", SignInKind.Microsoft, "work")]
    [InlineData("WORK", SignInKind.Microsoft, "work")]
    [InlineData("OUT", SignInKind.Microsoft, "out")]
    [InlineData("home", SignInKind.Google, "Home")]
    [InlineData("Home", SignInKind.Google, "Home")]
    [InlineData("Dav", SignInKind.NotNeeded, "dav")]
    [InlineData("Missing", SignInKind.UnknownKey, "Missing")]
    public void Resolve_MatchesKeysIgnoringCase_AndReturnsTheKeyAsWritten(string key, SignInKind kind, string resolvedKey)
    {
        var settings = new PaddingSettings
        {
            Zone = DateTimeZone.Utc,
            ExtraCalendars = [.. Settings.ExtraCalendars, new ExtraCalendarSettings("Home", ExtraCalendarType.Google, null, null, null, null)]
        };

        Assert.Equal(new SignInRoute(kind, resolvedKey), SignInRouter.Resolve(key, settings));
    }

    [Fact]
    public void Resolve_WorkNeedsNoSettings()
    {
        Assert.Equal(new SignInRoute(SignInKind.Microsoft, "work"), SignInRouter.Resolve("Work", null));
    }
}
