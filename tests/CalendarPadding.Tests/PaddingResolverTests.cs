using CalendarPadding.Planning;
using CalendarPadding.Settings;
using NodaTime;

namespace CalendarPadding.Tests;

public sealed class PaddingResolverTests
{
    private static readonly Instant Start = Instant.FromUtc(2026, 3, 2, 18, 0);

    private static PaddingRule Rule(
        string? title = null, string? category = null, string? location = null,
        int before = 0, int after = 0, string labelBefore = "Padding", string labelAfter = "Padding",
        bool meetings = false) =>
        new(title, category, location, before, after, labelBefore, labelAfter, meetings);

    private static PaddingSettings Settings(
        IReadOnlyList<PaddingRule>? rules = null, int defaultBefore = 10, int defaultAfter = 10) =>
        new()
        {
            Zone = DateTimeZoneProviders.Tzdb["America/Chicago"],
            DefaultBefore = defaultBefore,
            DefaultAfter = defaultAfter,
            Rules = rules ?? []
        };

    private static CalendarEvent Event(
        string? title = "Meeting", string[]? categories = null, string? location = null,
        ShowAs showAs = ShowAs.Busy, bool allDay = false, BlockTag? tag = null, bool isMeeting = false) =>
        new("work", "e1", Start, Start + Duration.FromHours(1), allDay, showAs, title,
            categories ?? [], location, tag, isMeeting);

    private static readonly PaddingRule GymRule = Rule(title: "Gym", before: 30, after: 30, labelBefore: "Travel", labelAfter: "Travel");

    [Fact]
    public void Resolve_TitleRule_MatchesCaseInsensitive()
    {
        var result = PaddingResolver.Resolve(Event(title: "evening GYM"), Settings([GymRule]));

        Assert.Equal(new Padding(30, 30, "Travel", "Travel"), result);
    }

    [Fact]
    public void Resolve_FirstMatchingRuleWins()
    {
        var settings = Settings([
            Rule(title: "Team Demo", before: 0, after: 0),
            Rule(title: "Demo", before: 20, after: 20)
        ]);

        Assert.Null(PaddingResolver.Resolve(Event(title: "Team Demo - Acme"), settings));
    }

    [Fact]
    public void Resolve_CategoryRule_RequiresWholeName()
    {
        var settings = Settings([Rule(category: "Travel", before: 45, after: 45)]);

        var whole = PaddingResolver.Resolve(Event(categories: ["Travel"]), settings);
        var partial = PaddingResolver.Resolve(Event(categories: ["Travel plans"]), settings);

        Assert.Equal(45, whole?.BeforeMinutes);
        Assert.Equal(new Padding(10, 10, "Padding", "Padding"), partial);
    }

    [Fact]
    public void Resolve_LocationRule()
    {
        var settings = Settings([Rule(location: "Gym", before: 15, after: 25)]);

        var result = PaddingResolver.Resolve(Event(location: "Downtown Gym, 5th St"), settings);

        Assert.Equal(15, result?.BeforeMinutes);
        Assert.Equal(25, result?.AfterMinutes);
    }

    [Fact]
    public void Resolve_NoPaddingCategory_ReturnsNull()
    {
        var result = PaddingResolver.Resolve(Event(title: "Gym", categories: ["no padding"]), Settings([GymRule]));

        Assert.Null(result);
    }

    [Fact]
    public void Resolve_PadCategory_OverridesRules()
    {
        var result = PaddingResolver.Resolve(Event(title: "Gym", categories: ["Pad 15/30"]), Settings([GymRule]));

        Assert.Equal(new Padding(15, 30, "Padding", "Padding"), result);
    }

    [Fact]
    public void Resolve_PadCategoryOver720_Ignored()
    {
        var result = PaddingResolver.Resolve(Event(title: "Gym", categories: ["Pad 900/10"]), Settings([GymRule]));

        Assert.Equal(new Padding(30, 30, "Travel", "Travel"), result);
    }

    [Fact]
    public void Resolve_PadCategoryWithNonAsciiDigits_Ignored()
    {
        var result = PaddingResolver.Resolve(Event(title: "Gym", categories: ["Pad \u0661\u0665/\u0663\u0660"]), Settings([GymRule]));

        Assert.Equal(new Padding(30, 30, "Travel", "Travel"), result);
    }

    [Fact]
    public void Resolve_PadZeroZeroCategory_ReturnsNull()
    {
        Assert.Null(PaddingResolver.Resolve(Event(title: "Gym", categories: ["Pad 0/0"]), Settings([GymRule])));
    }

    [Fact]
    public void Resolve_PadCategoryOnAllDayEvent_UsesCategory()
    {
        var result = PaddingResolver.Resolve(Event(allDay: true, categories: ["Pad 5/6"]), Settings());

        Assert.Equal(new Padding(5, 6, "Padding", "Padding"), result);
    }

    [Fact]
    public void Resolve_TentativeNotInPadShowAs_ReturnsNull()
    {
        Assert.Null(PaddingResolver.Resolve(Event(showAs: ShowAs.Tentative), Settings()));
    }

    [Fact]
    public void Resolve_AllDayWithoutRule_ReturnsNull()
    {
        Assert.Null(PaddingResolver.Resolve(Event(allDay: true), Settings()));
    }

    [Fact]
    public void Resolve_AllDayWithRule_UsesRule()
    {
        var result = PaddingResolver.Resolve(Event(title: "Gym", allDay: true), Settings([GymRule]));

        Assert.Equal(30, result?.BeforeMinutes);
    }

    [Fact]
    public void Resolve_TaggedEvent_ReturnsNull()
    {
        var tag = new BlockTag("work", "e0", BlockSide.Before);

        Assert.Null(PaddingResolver.Resolve(Event(title: "Gym", tag: tag), Settings([GymRule])));
    }

    [Fact]
    public void Resolve_DefaultZero_ReturnsNull()
    {
        Assert.Null(PaddingResolver.Resolve(Event(), Settings(defaultBefore: 0, defaultAfter: 0)));
    }

    private static readonly PaddingRule MeetingsRule =
        Rule(before: 10, after: 5, labelBefore: "Prep", labelAfter: "Wrap-up", meetings: true);

    [Fact]
    public void Resolve_MeetingsRule_MatchesMeeting()
    {
        var result = PaddingResolver.Resolve(Event(isMeeting: true), Settings([MeetingsRule], 0, 0));

        Assert.Equal(new Padding(10, 5, "Prep", "Wrap-up"), result);
    }

    [Fact]
    public void Resolve_MeetingsRule_SkipsEventThatIsNotAMeeting()
    {
        var result = PaddingResolver.Resolve(Event(isMeeting: false), Settings([MeetingsRule]));

        Assert.Equal(new Padding(10, 10, "Padding", "Padding"), result);
    }

    [Fact]
    public void Resolve_MeetingsRule_SkipsAllDayInvite()
    {
        Assert.Null(PaddingResolver.Resolve(Event(isMeeting: true, allDay: true), Settings([MeetingsRule])));
    }

    [Fact]
    public void Resolve_MeetingsRule_EarlierRuleWins()
    {
        var settings = Settings([GymRule, MeetingsRule, Rule(title: "Review", before: 20, after: 20)]);

        Assert.Equal(
            new Padding(30, 30, "Travel", "Travel"),
            PaddingResolver.Resolve(Event(title: "Gym", isMeeting: true), settings));
        Assert.Equal(
            new Padding(10, 5, "Prep", "Wrap-up"),
            PaddingResolver.Resolve(Event(title: "Review", isMeeting: true), settings));
        Assert.Equal(
            new Padding(20, 20, "Padding", "Padding"),
            PaddingResolver.Resolve(Event(title: "Review"), settings));
    }
}
