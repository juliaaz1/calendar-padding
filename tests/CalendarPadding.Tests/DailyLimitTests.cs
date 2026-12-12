using CalendarPadding.Planning;
using CalendarPadding.Settings;
using Microsoft.Extensions.Logging.Abstractions;
using NodaTime;
using NodaTime.Text;

namespace CalendarPadding.Tests;

public sealed class DailyLimitTests
{
    private static readonly DateTimeZone Chicago = DateTimeZoneProviders.Tzdb["America/Chicago"];
    private static readonly LocalDateTimePattern LocalPattern = LocalDateTimePattern.CreateWithInvariantCulture("yyyy-MM-dd HH:mm");
    private static readonly EventMatch MeetingsOnly = new(null, null, null, true);

    private static Instant Local(string value) =>
        LocalPattern.Parse(value).Value.InZoneLeniently(Chicago).ToInstant();

    private static PaddingSettings Settings(
        int max = 2, EventMatch? countWhen = null, IReadOnlyList<PaddingRule>? rules = null,
        string dayStart = "08:00", string dayEnd = "18:00") =>
        new()
        {
            Zone = Chicago,
            Rules = rules ?? [],
            DailyLimit = new DailyLimitSettings(
                max,
                LocalTimePattern.CreateWithInvariantCulture("HH:mm").Parse(dayStart).Value,
                LocalTimePattern.CreateWithInvariantCulture("HH:mm").Parse(dayEnd).Value,
                "Fully booked",
                countWhen ?? MeetingsOnly)
        };

    private static CalendarEvent Meeting(
        string id, string start, string end, string title = "Sync", ShowAs showAs = ShowAs.Busy,
        string calendar = "work", BlockTag? tag = null, bool allDay = false, bool isMeeting = true) =>
        new(calendar, id, Local(start), Local(end), allDay, showAs, title, [], null, tag, isMeeting);

    private static BlockTag DayTag(string date, int index) =>
        BlockTag.For(Constants.WorkCalendarKey, date + "|" + index, BlockSide.DayFull);

    private static List<PlannedBlock> DayFull(IReadOnlyList<PlannedBlock> blocks) =>
        blocks.Where(b => b.Tag.Side == BlockSide.DayFull).ToList();

    private static void AssertBlock(PlannedBlock block, BlockTag tag, Instant start, Instant end)
    {
        Assert.Equal(tag, block.Tag);
        Assert.Equal(start, block.Start);
        Assert.Equal(end, block.End);
        Assert.Equal("Fully booked", block.Subject);
    }

    [Fact]
    public void Plan_NoDailyLimit_PlansNoDayFullBlocks()
    {
        var events = new List<CalendarEvent>
        {
            Meeting("a", "2026-12-08 09:00", "2026-12-08 10:00"),
            Meeting("b", "2026-12-08 13:00", "2026-12-08 14:00")
        };

        Assert.Empty(BlockPlanner.Plan(events, new PaddingSettings { Zone = Chicago }));
    }

    [Fact]
    public void Plan_BelowMax_PlansNothing()
    {
        var blocks = BlockPlanner.Plan([Meeting("a", "2026-12-08 09:00", "2026-12-08 10:00")], Settings());

        Assert.Empty(blocks);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Plan_UntaggedBlock_DoesNotCountTowardLimit(bool byTitle)
    {
        var countWhen = byTitle ? new EventMatch("Padding", null, null, false) : new EventMatch(null, "Padding", null, false);
        var lostTag = Meeting("blk", "2026-12-08 13:00", "2026-12-08 14:00", "Padding", isMeeting: false) with { Categories = ["padding"] };
        var review = Meeting("a", "2026-12-08 09:00", "2026-12-08 10:00", "Padding review") with { Categories = ["Padding"] };

        var blocks = BlockPlanner.Plan([review, lostTag], Settings(countWhen: countWhen));

        Assert.Empty(DayFull(blocks));
    }

    [Fact]
    public void Plan_OwnEventsWithBlockCategory_CountTowardLimit()
    {
        var countWhen = new EventMatch(null, "Padding", null, false);
        var review = Meeting("a", "2026-12-08 09:00", "2026-12-08 10:00", "Padding review") with { Categories = ["Padding"] };
        var focus = Meeting("b", "2026-12-08 13:00", "2026-12-08 14:00", "Focus", isMeeting: false) with { Categories = ["Padding"] };

        var blocks = BlockPlanner.Plan([review, focus], Settings(countWhen: countWhen));

        Assert.NotEmpty(DayFull(blocks));
    }

    [Fact]
    public void Plan_AtMax_FillsGapsAroundMeetings()
    {
        var blocks = BlockPlanner.Plan(
            [Meeting("b", "2026-12-08 13:00", "2026-12-08 14:00"),
             Meeting("a", "2026-12-08 09:00", "2026-12-08 10:00"),
             Meeting("other-day", "2026-12-09 09:00", "2026-12-09 10:00")],
            Settings());

        Assert.Equal(3, blocks.Count);
        AssertBlock(blocks[0], DayTag("2026-12-08", 0), Local("2026-12-08 08:00"), Local("2026-12-08 09:00"));
        AssertBlock(blocks[1], DayTag("2026-12-08", 1), Local("2026-12-08 10:00"), Local("2026-12-08 13:00"));
        AssertBlock(blocks[2], DayTag("2026-12-08", 2), Local("2026-12-08 14:00"), Local("2026-12-08 18:00"));
    }

    [Fact]
    public void Plan_AboveMax_MeetingsOutsideTheDayStillCount()
    {
        var blocks = DayFull(BlockPlanner.Plan(
            [Meeting("early", "2026-12-08 07:00", "2026-12-08 07:30"),
             Meeting("late", "2026-12-08 19:00", "2026-12-08 20:00"),
             Meeting("mid", "2026-12-08 12:00", "2026-12-08 12:30")],
            Settings()));

        Assert.Equal(2, blocks.Count);
        AssertBlock(blocks[0], DayTag("2026-12-08", 0), Local("2026-12-08 08:00"), Local("2026-12-08 12:00"));
        AssertBlock(blocks[1], DayTag("2026-12-08", 1), Local("2026-12-08 12:30"), Local("2026-12-08 18:00"));
    }

    [Fact]
    public void Plan_AtMax_FillsAroundPlannedPaddingAndMirrors()
    {
        var settings = Settings(rules: [new PaddingRule("Gym", null, null, 30, 30, "Travel", "Travel")]);
        var blocks = BlockPlanner.Plan(
            [Meeting("a", "2026-12-08 09:00", "2026-12-08 10:00"),
             Meeting("b", "2026-12-08 13:00", "2026-12-08 14:00"),
             Meeting("gym", "2026-12-08 15:00", "2026-12-08 16:00", "Gym", isMeeting: false),
             Meeting("dentist", "2026-12-08 11:00", "2026-12-08 11:30", "Dentist", calendar: "home", isMeeting: false),
             Meeting("free", "2026-12-08 17:00", "2026-12-08 17:30", "Lunch", ShowAs.Free, isMeeting: false)],
            settings);

        var dayFull = DayFull(blocks);
        Assert.Equal(5, dayFull.Count);
        AssertBlock(dayFull[0], DayTag("2026-12-08", 0), Local("2026-12-08 08:00"), Local("2026-12-08 09:00"));
        AssertBlock(dayFull[1], DayTag("2026-12-08", 1), Local("2026-12-08 10:00"), Local("2026-12-08 11:00"));
        AssertBlock(dayFull[2], DayTag("2026-12-08", 2), Local("2026-12-08 11:30"), Local("2026-12-08 13:00"));
        AssertBlock(dayFull[3], DayTag("2026-12-08", 3), Local("2026-12-08 14:00"), Local("2026-12-08 14:30"));
        AssertBlock(dayFull[4], DayTag("2026-12-08", 4), Local("2026-12-08 16:30"), Local("2026-12-08 18:00"));
        Assert.Equal(3, blocks.Count(b => b.Tag.Side != BlockSide.DayFull));
        for (var i = 0; i < blocks.Count; i++)
        {
            for (var j = i + 1; j < blocks.Count; j++)
            {
                Assert.False(blocks[i].Start < blocks[j].End && blocks[j].Start < blocks[i].End);
            }
        }
    }

    [Fact]
    public void Plan_AllDayFreeTaggedAndExtraCalendarEvents_DoNotCount()
    {
        var blocks = BlockPlanner.Plan(
            [Meeting("a", "2026-12-08 09:00", "2026-12-08 10:00"),
             Meeting("allday", "2026-12-08 00:00", "2026-12-09 00:00", showAs: ShowAs.Free, allDay: true),
             Meeting("free", "2026-12-08 11:00", "2026-12-08 12:00", showAs: ShowAs.Free),
             Meeting("tentative", "2026-12-08 12:00", "2026-12-08 12:30", showAs: ShowAs.Tentative),
             Meeting("tagged", "2026-12-08 13:00", "2026-12-08 14:00", tag: DayTag("2026-12-08", 0)),
             Meeting("home", "2026-12-08 15:00", "2026-12-08 16:00", calendar: "home")],
            Settings());

        Assert.Empty(DayFull(blocks));
        Assert.Single(blocks);
    }

    [Fact]
    public void Plan_BusyAllDayEvent_DoesNotCount()
    {
        var logger = new CapturingLogger<DailyLimitTests>();

        var blocks = BlockPlanner.Plan(
            [Meeting("a", "2026-12-08 09:00", "2026-12-08 10:00"),
             Meeting("allday", "2026-12-08 00:00", "2026-12-09 00:00", allDay: true)],
            Settings(countWhen: new EventMatch("Sync", null, null, false)),
            new Interval(null, null),
            logger);

        Assert.Empty(blocks);
        Assert.Empty(logger.Messages);
    }

    [Fact]
    public void Plan_OneFullDay_LogsSingularDay()
    {
        var logger = new CapturingLogger<DailyLimitTests>();

        BlockPlanner.Plan(
            [Meeting("a", "2026-12-08 09:00", "2026-12-08 10:00"),
             Meeting("b", "2026-12-08 13:00", "2026-12-08 14:00")],
            Settings(),
            new Interval(null, null),
            logger);

        Assert.Equal(["Daily limit reached on 1 day"], logger.Messages);
    }

    [Fact]
    public void Plan_CountWhenTitleContains_NarrowsTheCount()
    {
        var settings = Settings(countWhen: new EventMatch("demo", null, null, false));

        var meetingsOnly = BlockPlanner.Plan(
            [Meeting("a", "2026-12-08 09:00", "2026-12-08 10:00"),
             Meeting("b", "2026-12-08 11:00", "2026-12-08 12:00"),
             Meeting("c", "2026-12-08 13:00", "2026-12-08 14:00", "Demo for a client")],
            settings);
        var demos = BlockPlanner.Plan(
            [Meeting("c", "2026-12-08 13:00", "2026-12-08 14:00", "Demo for a client", isMeeting: false),
             Meeting("d", "2026-12-08 15:00", "2026-12-08 16:00", "Product demo", isMeeting: false)],
            settings);

        Assert.Empty(meetingsOnly);
        Assert.Equal(3, DayFull(demos).Count);
    }

    [Fact]
    public void Plan_FallBackDay_UsesRealDayBounds()
    {
        var settings = Settings(max: 1, dayStart: "00:30", dayEnd: "03:00");
        var meetingStart = Instant.FromUtc(2026, 11, 1, 8, 0);

        var blocks = BlockPlanner.Plan(
            [new CalendarEvent("work", "m", meetingStart, meetingStart + Duration.FromMinutes(30), false, ShowAs.Busy,
                "Sync", [], null, null, true)],
            settings);

        Assert.Equal(2, blocks.Count);
        AssertBlock(blocks[0], DayTag("2026-11-01", 0), Instant.FromUtc(2026, 11, 1, 5, 30), meetingStart);
        AssertBlock(blocks[1], DayTag("2026-11-01", 1), Instant.FromUtc(2026, 11, 1, 8, 30), Instant.FromUtc(2026, 11, 1, 9, 0));
    }

    [Fact]
    public void Plan_SpringForwardDay_UsesRealDayBounds()
    {
        var settings = Settings(max: 1, dayStart: "01:00", dayEnd: "04:00");
        var meetingStart = Instant.FromUtc(2027, 3, 14, 23, 0);

        var blocks = BlockPlanner.Plan(
            [new CalendarEvent("work", "m", meetingStart, meetingStart + Duration.FromMinutes(30), false, ShowAs.Busy,
                "Sync", [], null, null, true)],
            settings);

        var block = Assert.Single(blocks);
        AssertBlock(block, DayTag("2027-03-14", 0), Instant.FromUtc(2027, 3, 14, 7, 0), Instant.FromUtc(2027, 3, 14, 9, 0));
    }

    [Fact]
    public void Plan_GapShorterThanOneMinute_Skipped()
    {
        var firstEnd = Local("2026-12-08 10:00");
        var blocks = BlockPlanner.Plan(
            [Meeting("a", "2026-12-08 08:00", "2026-12-08 10:00"),
             new CalendarEvent("work", "b", firstEnd + Duration.FromSeconds(59), Local("2026-12-08 18:00"), false,
                 ShowAs.Busy, "Sync", [], null, null, true)],
            Settings());

        Assert.Empty(blocks);
    }

    [Fact]
    public void Plan_TwoIdenticalRuns_SameTagsAndSpans()
    {
        var events = new List<CalendarEvent>
        {
            Meeting("a", "2026-12-08 09:00", "2026-12-08 10:00"),
            Meeting("b", "2026-12-08 13:00", "2026-12-08 14:00"),
            Meeting("c", "2026-12-09 09:00", "2026-12-09 10:00"),
            Meeting("d", "2026-12-09 16:00", "2026-12-09 17:00"),
            Meeting("e", "2026-12-09 12:00", "2026-12-09 12:30")
        };

        var first = BlockPlanner.Plan(events, Settings());
        var second = BlockPlanner.Plan(events.AsEnumerable().Reverse().ToList(), Settings());

        Assert.Equal(first, second);
        Assert.Equal(7, first.Count);
        Assert.Equal(
            [DayTag("2026-12-09", 0), DayTag("2026-12-09", 1), DayTag("2026-12-09", 2), DayTag("2026-12-09", 3)],
            first.Where(b => b.Start >= Local("2026-12-09 00:00")).Select(b => b.Tag));
    }

    [Fact]
    public void Plan_DayOutsideReadWindow_NotConsidered()
    {
        var events = new List<CalendarEvent>
        {
            Meeting("a", "2026-12-08 09:00", "2026-12-08 10:00"),
            Meeting("b", "2026-12-08 13:00", "2026-12-08 14:00"),
            Meeting("c", "2026-12-09 09:00", "2026-12-09 10:00"),
            Meeting("d", "2026-12-09 13:00", "2026-12-09 14:00")
        };
        var window = new Interval(Local("2026-12-08 00:00"), Local("2026-12-09 17:00"));

        var blocks = BlockPlanner.Plan(events, Settings(), window, NullLogger.Instance);

        Assert.Equal(3, blocks.Count);
        Assert.All(blocks, b => Assert.True(b.End <= Local("2026-12-08 18:00")));
    }

    [Fact]
    public void Plan_LogsDayCountOnly()
    {
        var logger = new CapturingLogger<DailyLimitTests>();
        var events = new List<CalendarEvent>
        {
            Meeting("a", "2026-12-08 09:00", "2026-12-08 10:00", "Secret review"),
            Meeting("b", "2026-12-08 13:00", "2026-12-08 14:00", "Secret review"),
            Meeting("c", "2026-12-09 09:00", "2026-12-09 10:00", "Secret review"),
            Meeting("d", "2026-12-09 13:00", "2026-12-09 14:00", "Secret review")
        };

        BlockPlanner.Plan(events, Settings(), new Interval(null, null), logger);

        Assert.Contains("Daily limit reached on 2 days", Assert.Single(logger.Messages));
        Assert.DoesNotContain(logger.Messages, m => m.Contains("Secret"));
    }
}
