using CalendarPadding.Planning;
using CalendarPadding.Settings;
using Microsoft.Extensions.Logging.Abstractions;
using NodaTime;
using NodaTime.Text;

namespace CalendarPadding.Tests;

public sealed class KeepFreeTests
{
    private static readonly DateTimeZone Chicago = DateTimeZoneProviders.Tzdb["America/Chicago"];
    private static readonly LocalDateTimePattern LocalPattern = LocalDateTimePattern.CreateWithInvariantCulture("yyyy-MM-dd HH:mm");
    private static readonly LocalTimePattern TimePattern = LocalTimePattern.CreateWithInvariantCulture("HH:mm");
    private static readonly IsoDayOfWeek[] Weekdays =
        [IsoDayOfWeek.Monday, IsoDayOfWeek.Tuesday, IsoDayOfWeek.Wednesday, IsoDayOfWeek.Thursday, IsoDayOfWeek.Friday];

    private static Instant Local(string value) =>
        LocalPattern.Parse(value).Value.InZoneLeniently(Chicago).ToInstant();

    private static KeepFreeRule Rule(
        string label = "Lunch", string from = "11:30", string to = "14:00", int? minutes = 60, string? prefer = "12:00",
        IsoDayOfWeek[]? days = null) =>
        new(
            label,
            (days ?? Weekdays).ToHashSet(),
            TimePattern.Parse(from).Value,
            TimePattern.Parse(to).Value,
            minutes,
            TimePattern.Parse(prefer ?? from).Value);

    private static PaddingSettings Settings(
        IReadOnlyList<KeepFreeRule>? keepFree = null, IReadOnlyList<PaddingRule>? rules = null, DailyLimitSettings? dailyLimit = null) =>
        new()
        {
            Zone = Chicago,
            Rules = rules ?? [],
            DailyLimit = dailyLimit,
            KeepFree = keepFree ?? [Rule()]
        };

    private static CalendarEvent Meeting(
        string id, string start, string end, string title = "Sync", string calendar = "work", BlockTag? tag = null,
        bool isMeeting = true) =>
        new(calendar, id, Local(start), Local(end), false, ShowAs.Busy, title, [], null, tag, isMeeting);

    private static CalendarEvent Existing(string id, string start, string end, BlockTag tag, string title = "Lunch") =>
        new("work", id, Local(start), Local(end), false, ShowAs.Busy, title, [Constants.DefaultBlockCategory], null, tag);

    private static BlockTag KeepTag(string date, int rule) =>
        BlockTag.For(Constants.WorkCalendarKey, date + "|" + rule, BlockSide.KeepFree);

    private static BlockTag GapTag(string date, int rule, int gap) =>
        BlockTag.For(Constants.WorkCalendarKey, date + "|" + rule + "|" + gap, BlockSide.KeepFree);

    private static Interval Days(string first, int count) =>
        new(Local(first + " 00:00"), Local(first + " 00:00").InZone(Chicago).Date.PlusDays(count).AtStartOfDayInZone(Chicago).ToInstant());

    private static IReadOnlyList<PlannedBlock> Plan(
        IReadOnlyList<CalendarEvent> events, PaddingSettings settings, Interval? window = null, string now = "2026-12-08 00:00",
        CapturingLogger<KeepFreeTests>? logger = null) =>
        BlockPlanner.Plan(
            events, settings, window ?? Days("2026-12-08", 1), Local(now), (Microsoft.Extensions.Logging.ILogger?)logger ?? NullLogger.Instance);

    private static List<PlannedBlock> KeepFree(IReadOnlyList<PlannedBlock> blocks) =>
        blocks.Where(b => b.Tag.Side == BlockSide.KeepFree).ToList();

    private static void AssertBlock(PlannedBlock block, BlockTag tag, string start, string end, string label = "Lunch")
    {
        Assert.Equal(tag, block.Tag);
        Assert.Equal(Local(start), block.Start);
        Assert.Equal(Local(end), block.End);
        Assert.Equal(label, block.Subject);
    }

    [Fact]
    public void Plan_NoKeepFreeRules_PlansNothing()
    {
        Assert.Empty(Plan([Meeting("a", "2026-12-08 09:00", "2026-12-08 10:00")], Settings(keepFree: [])));
    }

    [Fact]
    public void Plan_FreeWindow_PlacesBlockAtPrefer()
    {
        var block = Assert.Single(Plan([], Settings()));

        AssertBlock(block, KeepTag("2026-12-08", 0), "2026-12-08 12:00", "2026-12-08 13:00");
    }

    [Fact]
    public void Plan_NoPrefer_PlacesBlockAtFrom()
    {
        var block = Assert.Single(Plan([], Settings([Rule(prefer: null)])));

        AssertBlock(block, KeepTag("2026-12-08", 0), "2026-12-08 11:30", "2026-12-08 12:30");
    }

    [Fact]
    public void Plan_MeetingAtPrefer_PlacesBlockClosestToPrefer()
    {
        var blocks = KeepFree(Plan([Meeting("a", "2026-12-08 12:00", "2026-12-08 12:30")], Settings()));

        AssertBlock(Assert.Single(blocks), KeepTag("2026-12-08", 0), "2026-12-08 12:30", "2026-12-08 13:30");
    }

    [Fact]
    public void Plan_TwoSlotsEquallyClose_PlacesBlockInTheEarlierOne()
    {
        var settings = Settings([Rule(from: "10:00", to: "15:00")]);

        var blocks = KeepFree(Plan([Meeting("a", "2026-12-08 11:30", "2026-12-08 13:30")], settings));

        AssertBlock(Assert.Single(blocks), KeepTag("2026-12-08", 0), "2026-12-08 10:30", "2026-12-08 11:30");
    }

    [Fact]
    public void Plan_ExistingBlockStillFree_KeepsItEvenWhenPreferOpens()
    {
        var existing = Existing("blk", "2026-12-08 13:00", "2026-12-08 14:00", KeepTag("2026-12-08", 0));

        var blocks = KeepFree(Plan([existing], Settings()));

        AssertBlock(Assert.Single(blocks), KeepTag("2026-12-08", 0), "2026-12-08 13:00", "2026-12-08 14:00");
    }

    [Fact]
    public void Plan_MeetingOverlapsExistingBlock_MovesItClosestToPrefer()
    {
        var existing = Existing("blk", "2026-12-08 12:00", "2026-12-08 13:00", KeepTag("2026-12-08", 0));

        var blocks = KeepFree(Plan([existing, Meeting("a", "2026-12-08 12:30", "2026-12-08 13:00")], Settings()));

        AssertBlock(Assert.Single(blocks), KeepTag("2026-12-08", 0), "2026-12-08 11:30", "2026-12-08 12:30");
    }

    [Theory]
    [InlineData("2026-12-08 11:00", "2026-12-08 12:00")]
    [InlineData("2026-12-08 13:30", "2026-12-08 14:30")]
    [InlineData("2026-12-08 12:00", "2026-12-08 12:45")]
    public void Plan_ExistingBlockOutsideWindowOrWrongLength_MovesIt(string start, string end)
    {
        var existing = Existing("blk", start, end, KeepTag("2026-12-08", 0));

        var blocks = KeepFree(Plan([existing], Settings()));

        AssertBlock(Assert.Single(blocks), KeepTag("2026-12-08", 0), "2026-12-08 12:00", "2026-12-08 13:00");
    }

    [Fact]
    public void Plan_ExistingBlockOfAnotherRuleOrDay_IsNotKept()
    {
        var otherRule = Existing("blk1", "2026-12-08 13:00", "2026-12-08 14:00", KeepTag("2026-12-08", 1));
        var otherDay = Existing("blk2", "2026-12-08 11:30", "2026-12-08 12:30", KeepTag("2026-12-09", 0));

        var blocks = KeepFree(Plan([otherRule, otherDay], Settings()));

        AssertBlock(Assert.Single(blocks), KeepTag("2026-12-08", 0), "2026-12-08 12:00", "2026-12-08 13:00");
    }

    [Fact]
    public void Plan_NoGapLongEnough_PlansNoBlockAndLogsDateAndLabel()
    {
        var logger = new CapturingLogger<KeepFreeTests>();

        var blocks = Plan(
            [Meeting("a", "2026-12-08 12:00", "2026-12-08 13:30", "Secret review")], Settings(), logger: logger);

        Assert.Empty(KeepFree(blocks));
        var message = Assert.Single(logger.Messages);
        Assert.Contains("2026-12-08", message);
        Assert.Contains("Lunch", message);
        Assert.DoesNotContain("Secret", message);
    }

    [Fact]
    public void Plan_NoMinutes_FillsEveryFreeGapInTheWindow()
    {
        var settings = Settings([Rule("Focus", "08:00", "18:00", null, null)]);

        var blocks = KeepFree(Plan(
            [Meeting("a", "2026-12-08 09:00", "2026-12-08 10:00"),
             Meeting("b", "2026-12-08 13:00", "2026-12-08 14:00"),
             Meeting("c", "2026-12-08 17:30", "2026-12-08 19:00")],
            settings));

        Assert.Equal(3, blocks.Count);
        AssertBlock(blocks[0], GapTag("2026-12-08", 0, 0), "2026-12-08 08:00", "2026-12-08 09:00", "Focus");
        AssertBlock(blocks[1], GapTag("2026-12-08", 0, 1), "2026-12-08 10:00", "2026-12-08 13:00", "Focus");
        AssertBlock(blocks[2], GapTag("2026-12-08", 0, 2), "2026-12-08 14:00", "2026-12-08 17:30", "Focus");
    }

    [Fact]
    public void Plan_NoMinutes_EmptyWindowIsOneBlockAndShortGapsAreSkipped()
    {
        var settings = Settings([Rule("Focus", "08:00", "18:00", null, null)]);
        var firstEnd = Local("2026-12-08 10:00");

        var empty = KeepFree(Plan([], settings));
        var full = KeepFree(Plan(
            [Meeting("a", "2026-12-08 08:00", "2026-12-08 10:00"),
             new CalendarEvent("work", "b", firstEnd + Duration.FromSeconds(59), Local("2026-12-08 18:00"), false,
                 ShowAs.Busy, "Sync", [], null, null, true)],
            settings));

        AssertBlock(Assert.Single(empty), GapTag("2026-12-08", 0, 0), "2026-12-08 08:00", "2026-12-08 18:00", "Focus");
        Assert.Empty(full);
    }

    [Fact]
    public void Plan_TwoRulesOnOneDay_DoNotOverlap()
    {
        var settings = Settings([Rule(), Rule("Walk", "12:00", "14:00", 60, "12:00")]);

        var blocks = KeepFree(Plan([], settings));

        Assert.Equal(2, blocks.Count);
        AssertBlock(blocks[0], KeepTag("2026-12-08", 0), "2026-12-08 12:00", "2026-12-08 13:00");
        AssertBlock(blocks[1], KeepTag("2026-12-08", 1), "2026-12-08 13:00", "2026-12-08 14:00", "Walk");
    }

    [Fact]
    public void Plan_PaddingBlocksAndMirrors_CountAsBusy()
    {
        var settings = Settings(
            [Rule(minutes: 30), Rule("Walk", "15:00", "17:00", 30, "15:00")],
            [new PaddingRule("Gym", null, null, 30, 30, "Travel", "Travel")]);

        var blocks = KeepFree(Plan(
            [Meeting("gym", "2026-12-08 12:30", "2026-12-08 13:00", "Gym", isMeeting: false),
             Meeting("dentist", "2026-12-08 15:00", "2026-12-08 16:00", "Dentist", "home", isMeeting: false)],
            settings));

        Assert.Equal(2, blocks.Count);
        AssertBlock(blocks[0], KeepTag("2026-12-08", 0), "2026-12-08 11:30", "2026-12-08 12:00");
        AssertBlock(blocks[1], KeepTag("2026-12-08", 1), "2026-12-08 16:00", "2026-12-08 16:30", "Walk");
    }

    [Fact]
    public void Plan_FreeAndTentativeEvents_DoNotCountAsBusy()
    {
        var blocks = KeepFree(Plan(
            [Meeting("a", "2026-12-08 12:00", "2026-12-08 13:00") with { ShowAs = ShowAs.Free },
             Meeting("b", "2026-12-08 12:00", "2026-12-08 13:00") with { ShowAs = ShowAs.Tentative }],
            Settings()));

        AssertBlock(Assert.Single(blocks), KeepTag("2026-12-08", 0), "2026-12-08 12:00", "2026-12-08 13:00");
    }

    [Fact]
    public void Plan_DayFullBlocks_DoNotCountAsBusy()
    {
        var dayFull = Meeting("full", "2026-12-08 11:00", "2026-12-08 14:00", "Fully booked",
            tag: BlockTag.For(Constants.WorkCalendarKey, "2026-12-08|1", BlockSide.DayFull), isMeeting: false);

        var blocks = KeepFree(Plan([dayFull], Settings()));

        AssertBlock(Assert.Single(blocks), KeepTag("2026-12-08", 0), "2026-12-08 12:00", "2026-12-08 13:00");
    }

    [Fact]
    public void Plan_FullDay_DayFullBlocksFillAroundKeepFreeBlock()
    {
        var limit = new DailyLimitSettings(
            2, new LocalTime(8, 0), new LocalTime(18, 0), "Fully booked", new EventMatch(null, null, null, true));

        var blocks = Plan(
            [Meeting("a", "2026-12-08 09:00", "2026-12-08 10:00"),
             Meeting("b", "2026-12-08 15:00", "2026-12-08 16:00")],
            Settings(dailyLimit: limit));

        AssertBlock(Assert.Single(KeepFree(blocks)), KeepTag("2026-12-08", 0), "2026-12-08 12:00", "2026-12-08 13:00");
        Assert.Equal(
            [Local("2026-12-08 08:00"), Local("2026-12-08 10:00"), Local("2026-12-08 13:00"), Local("2026-12-08 16:00")],
            blocks.Where(b => b.Tag.Side == BlockSide.DayFull).Select(b => b.Start));
        Assert.Equal(Local("2026-12-08 12:00"), blocks.Where(b => b.Tag.Side == BlockSide.DayFull).ElementAt(1).End);
    }

    [Fact]
    public void Plan_TaggedKeepFreeBlocks_DoNotCountTowardDailyLimit()
    {
        var limit = new DailyLimitSettings(
            1, new LocalTime(8, 0), new LocalTime(18, 0), "Fully booked", new EventMatch("Lunch", null, null, false));
        var lunch = Existing("blk", "2026-12-08 12:00", "2026-12-08 13:00", KeepTag("2026-12-08", 0));
        var lostTag = Existing("lost", "2026-12-08 15:00", "2026-12-08 16:00", KeepTag("2026-12-08", 1)) with { Tag = null };

        var blocks = Plan([lunch, lostTag], Settings(dailyLimit: limit));

        Assert.DoesNotContain(blocks, b => b.Tag.Side == BlockSide.DayFull);
    }

    [Fact]
    public void Plan_PaddingRuleMatchingTheLabel_NeverPadsKeepFreeBlocks()
    {
        var settings = Settings(rules: [new PaddingRule("Lunch", null, null, 15, 15, "Travel", "Travel")]);
        var lunch = Existing("blk", "2026-12-08 12:00", "2026-12-08 13:00", KeepTag("2026-12-08", 0));
        var lostTag = Existing("lost", "2026-12-09 12:00", "2026-12-09 13:00", KeepTag("2026-12-09", 0)) with { Tag = null };

        var blocks = Plan([lunch, lostTag], settings, Days("2026-12-08", 2));

        Assert.All(blocks, b => Assert.Equal(BlockSide.KeepFree, b.Tag.Side));
    }

    [Fact]
    public void Plan_DaysFilter_PlansOnlyListedDays()
    {
        var weekdays = KeepFree(Plan([], Settings(), Days("2026-12-11", 4)));
        var saturdays = KeepFree(Plan([], Settings([Rule(days: [IsoDayOfWeek.Saturday])]), Days("2026-12-11", 4)));

        Assert.Equal([KeepTag("2026-12-11", 0), KeepTag("2026-12-14", 0)], weekdays.Select(b => b.Tag));
        AssertBlock(Assert.Single(saturdays), KeepTag("2026-12-12", 0), "2026-12-12 12:00", "2026-12-12 13:00");
    }

    [Fact]
    public void Plan_WindowOutsidePlanningWindow_NotPlanned()
    {
        var window = new Interval(Local("2026-12-08 12:00"), Local("2026-12-09 13:00"));

        var blocks = KeepFree(Plan([], Settings(), window));

        Assert.Empty(blocks);
    }

    [Fact]
    public void Plan_UnboundedWindow_PlansNoKeepFreeBlocks()
    {
        Assert.Empty(BlockPlanner.Plan([], Settings()));
    }

    [Fact]
    public void Plan_WindowAlreadyEnded_SkippedWithoutLogging()
    {
        var logger = new CapturingLogger<KeepFreeTests>();

        var blocks = Plan(
            [Meeting("a", "2026-12-08 12:00", "2026-12-08 13:30")], Settings(), Days("2026-12-08", 2), "2026-12-08 14:00", logger);

        AssertBlock(Assert.Single(KeepFree(blocks)), KeepTag("2026-12-09", 0), "2026-12-09 12:00", "2026-12-09 13:00");
        Assert.Empty(logger.Messages);
    }

    [Fact]
    public void Plan_WindowInProgress_StillPlanned()
    {
        var existing = Existing("blk", "2026-12-08 12:00", "2026-12-08 13:00", KeepTag("2026-12-08", 0));

        var blocks = KeepFree(Plan([existing], Settings(), now: "2026-12-08 12:30"));

        AssertBlock(Assert.Single(blocks), KeepTag("2026-12-08", 0), "2026-12-08 12:00", "2026-12-08 13:00");
    }

    [Fact]
    public void Plan_SpringForwardDay_UsesRealTimes()
    {
        var settings = Settings([Rule("Early", "01:00", "04:00", 60, "02:30", [IsoDayOfWeek.Sunday])]);

        var blocks = KeepFree(Plan([], settings, Days("2027-03-14", 1), "2027-03-13 00:00"));

        var block = Assert.Single(blocks);
        Assert.Equal(Instant.FromUtc(2027, 3, 14, 8, 0), block.Start);
        Assert.Equal(Instant.FromUtc(2027, 3, 14, 9, 0), block.End);
    }

    [Fact]
    public void Plan_FallBackDay_UsesRealTimes()
    {
        var settings = Settings([Rule("Early", "00:30", "03:00", null, null, [IsoDayOfWeek.Sunday])]);

        var blocks = KeepFree(Plan([], settings, Days("2026-11-01", 1), "2026-10-31 00:00"));

        var block = Assert.Single(blocks);
        Assert.Equal(Instant.FromUtc(2026, 11, 1, 5, 30), block.Start);
        Assert.Equal(Instant.FromUtc(2026, 11, 1, 9, 0), block.End);
    }

    [Fact]
    public void Plan_TwoIdenticalRuns_SameBlocks()
    {
        var events = new List<CalendarEvent>
        {
            Meeting("a", "2026-12-08 12:00", "2026-12-08 12:30"),
            Meeting("b", "2026-12-09 11:00", "2026-12-09 12:15")
        };
        var settings = Settings([Rule(), Rule("Focus", "15:00", "17:00", null, null)]);

        var first = Plan(events, settings, Days("2026-12-08", 3));
        var second = Plan(events.AsEnumerable().Reverse().ToList(), settings, Days("2026-12-08", 3));

        Assert.Equal(first, second);
        Assert.Equal(6, first.Count);
    }

    [Fact]
    public void Plan_WindowInProgress_NewPlacementSkipsTimeAlreadyPassed()
    {
        var existing = Existing("blk", "2026-12-08 12:00", "2026-12-08 13:00", KeepTag("2026-12-08", 0));

        var moved = KeepFree(Plan(
            [existing, Meeting("a", "2026-12-08 12:30", "2026-12-08 13:00")], Settings(), now: "2026-12-08 12:30"));
        var late = KeepFree(Plan([], Settings(), now: "2026-12-08 13:15"));

        AssertBlock(Assert.Single(moved), KeepTag("2026-12-08", 0), "2026-12-08 13:00", "2026-12-08 14:00");
        Assert.Empty(late);
    }

    [Fact]
    public void Plan_NoMinutes_GapThatMatchesAnExistingBlockKeepsItsTag()
    {
        var settings = Settings([Rule("Focus", "08:00", "18:00", null, null)]);
        var existing = new[]
        {
            Existing("b0", "2026-12-08 08:00", "2026-12-08 10:00", GapTag("2026-12-08", 0, 0), "Focus"),
            Existing("b1", "2026-12-08 11:00", "2026-12-08 18:00", GapTag("2026-12-08", 0, 1), "Focus")
        };

        var blocks = KeepFree(Plan(
            [.. existing,
             Meeting("a", "2026-12-08 08:30", "2026-12-08 09:00"),
             Meeting("b", "2026-12-08 10:00", "2026-12-08 11:00")],
            settings));

        Assert.Equal(3, blocks.Count);
        AssertBlock(blocks[0], GapTag("2026-12-08", 0, 0), "2026-12-08 08:00", "2026-12-08 08:30", "Focus");
        AssertBlock(blocks[1], GapTag("2026-12-08", 0, 2), "2026-12-08 09:00", "2026-12-08 10:00", "Focus");
        AssertBlock(blocks[2], GapTag("2026-12-08", 0, 1), "2026-12-08 11:00", "2026-12-08 18:00", "Focus");
    }

    [Fact]
    public void Plan_NoRoomOnLaterRuns_LogsOnceUntilItClearsAndReturns()
    {
        var logger = new CapturingLogger<KeepFreeTests>();
        var noRoom = new KeepFreeNoRoomLog();
        var blocked = new[] { Meeting("a", "2026-12-08 12:00", "2026-12-08 13:30") };
        var window = Days("2026-12-08", 1);
        var now = Local("2026-12-08 00:00");

        BlockPlanner.Plan(blocked, Settings(), window, now, noRoom, logger);
        BlockPlanner.Plan(blocked, Settings(), window, now, noRoom, logger);
        var whileBlocked = logger.Messages.Count;
        BlockPlanner.Plan([], Settings(), window, now, noRoom, logger);
        var afterClearing = logger.Messages.Count;
        BlockPlanner.Plan(blocked, Settings(), window, now, noRoom, logger);

        Assert.Equal(1, whileBlocked);
        Assert.Equal(1, afterClearing);
        Assert.Equal(2, logger.Messages.Count);
    }
}
