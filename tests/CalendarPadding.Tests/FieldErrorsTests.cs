using CalendarPadding.Settings;
using CalendarPadding.Window;

namespace CalendarPadding.Tests;

public sealed class FieldErrorsTests
{
    private static readonly SettingsDocument Document = new()
    {
        ExtraCalendars =
        [
            new ExtraCalendarDto { Key = "home", Type = "Google" },
            new ExtraCalendarDto { Key = null, Type = "Ics" },
            new ExtraCalendarDto { Key = "bad key", Type = "Ics" },
            new ExtraCalendarDto { Key = "-x", Type = "Ics" }
        ]
    };

    [Theory]
    [InlineData("timeZone is required.", "timeZone")]
    [InlineData("timeZone 'Mars/Base' is not a known IANA time zone.", "timeZone")]
    [InlineData("horizonDays is 999 but must be between 1 and 365.", "horizonDays")]
    [InlineData("pollMinutes is 0 but must be between 1 and 60.", "pollMinutes")]
    [InlineData("padShowAs must list at least one status.", "padShowAs")]
    [InlineData("padShowAs value 'Maybe' is not one of: Free, Tentative, Busy, OutOfOffice, WorkingElsewhere.", "padShowAs")]
    [InlineData("defaultPadding.before is -1 but must be between 0 and 720.", "defaultPadding.before")]
    [InlineData("defaultPadding.label must not be empty.", "defaultPadding.label")]
    [InlineData("blockCategory must not be empty.", "blockCategory")]
    [InlineData("mirrorSubject must not be empty.", "mirrorSubject")]
    [InlineData("rules[0] needs one of titleContains, categoryEquals, locationContains or meetings: true.", "rules[0]")]
    [InlineData("rules[1] must use only one of titleContains, categoryEquals, locationContains or meetings: true.", "rules[1]")]
    [InlineData("rules[2].meetings can only be true. Leave it out to match by title, category or location.", "rules[2].meetings")]
    [InlineData("rules[2].before is 999 but must be between 0 and 720.", "rules[2].before")]
    [InlineData("rules[3].labelAfter must not be empty.", "rules[3].labelAfter")]
    [InlineData("An extra calendar has no key.", "extraCalendars[1]")]
    [InlineData("extraCalendars 'bad key' may only use letters, digits, '-' and '_'.", "extraCalendars[2]")]
    [InlineData("extraCalendars '-x' must not start with '-'.", "extraCalendars[3]")]
    [InlineData("extraCalendars 'work' uses the reserved key 'work'.", "extraCalendars")]
    [InlineData("extraCalendars 'home' is listed more than once.", "extraCalendars[0]")]
    [InlineData("extraCalendars 'home' type 'Exchange' is not one of: Outlook, Google, CalDav, Ics.", "extraCalendars[0]")]
    [InlineData("extraCalendars 'home' of type CalDav needs urlEnv.", "extraCalendars[0]")]
    [InlineData("extraCalendars 'home' of type CalDav needs usernameEnv and passwordEnv.", "extraCalendars[0]")]
    [InlineData("extraCalendars 'home' of type Google cannot use email. Only CalDav and Ics calendars read it.", "extraCalendars[0]")]
    [InlineData("dailyLimit.max is required.", "dailyLimit.max")]
    [InlineData("dailyLimit.max is 99 but must be between 1 and 50.", "dailyLimit.max")]
    [InlineData("dailyLimit.dayStart '25:00' is not a time in HH:mm form.", "dailyLimit.dayStart")]
    [InlineData("dailyLimit.dayEnd must be after dailyLimit.dayStart.", "dailyLimit.dayEnd")]
    [InlineData("dailyLimit.label must not be empty.", "dailyLimit.label")]
    [InlineData("dailyLimit.countWhen needs one of titleContains, categoryEquals, locationContains or meetings: true.", "dailyLimit.countWhen")]
    [InlineData("dailyLimit.countWhen.meetings can only be true. Leave it out to match by title, category or location.", "dailyLimit.countWhen.meetings")]
    [InlineData("keepFree lists 11 rules but allows at most 10.", "keepFree")]
    [InlineData("keepFree[0].label is required.", "keepFree[0].label")]
    [InlineData("keepFree[0].days must list at least one day.", "keepFree[0].days")]
    [InlineData("keepFree[0].days value 'Xyz' is not one of: Mon, Tue, Wed, Thu, Fri, Sat, Sun.", "keepFree[0].days")]
    [InlineData("keepFree[0].days lists 'Mon' more than once.", "keepFree[0].days")]
    [InlineData("keepFree[1].from is required.", "keepFree[1].from")]
    [InlineData("keepFree[1].to '9am' is not a time in HH:mm form.", "keepFree[1].to")]
    [InlineData("keepFree[1].to must be after keepFree[1].from.", "keepFree[1].to")]
    [InlineData("keepFree[1].minutes is 2 but must be between 5 and 60.", "keepFree[1].minutes")]
    [InlineData("keepFree[1].prefer must be between 09:00 and 11:00.", "keepFree[1].prefer")]
    [InlineData("keepFree[1].prefer needs minutes.", "keepFree[1].prefer")]
    [InlineData("Cannot parse /x/settings.yaml at line 3, column 1: Unknown setting 'colour'.", "")]
    [InlineData("Cannot parse /x/settings.yaml at line 2, column 3: rules[0].before has a YAML tag that doesn't match its type. Remove the tag.", "")]
    [InlineData("Cannot read settings file /x/settings.yaml: Access denied.", "")]
    [InlineData("The settings could not be saved. Disk full.", "")]
    public void LoaderMessage_MapsToItsField(string message, string path)
    {
        var error = Assert.Single(FieldErrors.From([message], Document));

        Assert.Equal(path, error.Path);
        Assert.Equal(message, error.Message);
    }

    [Fact]
    public void ExtraCalendarError_WithoutDocument_NamesTheList() =>
        Assert.Equal("extraCalendars", Assert.Single(FieldErrors.From(["extraCalendars 'home' is listed more than once."], null)).Path);
}
