using CalendarPadding.Planning;
using CalendarPadding.Settings;
using NodaTime;
using NodaTime.Text;

namespace CalendarPadding.Tests;

public sealed class BlockPlannerTests
{
    private static readonly DateTimeZone Chicago = DateTimeZoneProviders.Tzdb["America/Chicago"];
    private static readonly LocalDateTimePattern LocalPattern = LocalDateTimePattern.CreateWithInvariantCulture("yyyy-MM-dd HH:mm");

    private static Instant Local(string value) =>
        LocalPattern.Parse(value).Value.InZoneLeniently(Chicago).ToInstant();

    private static PaddingSettings Settings() =>
        new()
        {
            Zone = Chicago,
            Rules =
            [
                new PaddingRule("Gym", null, null, 30, 30, "Travel", "Travel"),
                new PaddingRule("Demo", null, null, 15, 0, "Prep", "Prep"),
                new PaddingRule("Pitch", null, null, 15, 30, "Prep", "Wrap-up"),
                new PaddingRule(null, "Travel", null, 45, 0, "Travel", "Travel")
            ]
        };

    private static CalendarEvent Event(
        string id, string start, string end, string title = "Meeting", ShowAs showAs = ShowAs.Busy,
        string calendar = "work", BlockTag? tag = null, bool allDay = false, string[]? categories = null) =>
        new(calendar, id, Local(start), Local(end), allDay, showAs, title, categories ?? [], null, tag);

    private static CalendarEvent EventUtc(string id, Instant start, Instant end, string title) =>
        new("work", id, start, end, false, ShowAs.Busy, title, [], null, null);

    private static PlannedBlock Block(IReadOnlyList<PlannedBlock> blocks, string id, BlockSide side) =>
        Assert.Single(blocks, b => b.Tag.SourceIdHash == BlockTag.HashSourceId(id) && b.Tag.Side == side);

    [Fact]
    public void Plan_GymEvent_TravelBeforeAndAfter()
    {
        var blocks = BlockPlanner.Plan([Event("gym", "2026-12-08 18:00", "2026-12-08 19:00", "Gym")], Settings());

        Assert.Equal(2, blocks.Count);
        var before = Block(blocks, "gym", BlockSide.Before);
        var after = Block(blocks, "gym", BlockSide.After);
        Assert.Equal(Local("2026-12-08 17:30"), before.Start);
        Assert.Equal(Local("2026-12-08 18:00"), before.End);
        Assert.Equal("Travel", before.Subject);
        Assert.Equal(Local("2026-12-08 19:00"), after.Start);
        Assert.Equal(Local("2026-12-08 19:30"), after.End);
        Assert.Equal("Travel", after.Subject);
    }

    [Fact]
    public void Plan_MeetingRightBefore_TrimsBeforeBlock()
    {
        var blocks = BlockPlanner.Plan(
            [Event("gym", "2026-12-08 18:00", "2026-12-08 19:00", "Gym"),
             Event("m", "2026-12-08 17:00", "2026-12-08 17:45")],
            Settings());

        var before = Block(blocks, "gym", BlockSide.Before);
        Assert.Equal(Local("2026-12-08 17:45"), before.Start);
        Assert.Equal(Local("2026-12-08 18:00"), before.End);
    }

    [Fact]
    public void Plan_MeetingCoversPaddingWindow_DropsBlock()
    {
        var blocks = BlockPlanner.Plan(
            [Event("gym", "2026-12-08 18:00", "2026-12-08 19:00", "Gym"),
             Event("m", "2026-12-08 17:15", "2026-12-08 18:30")],
            Settings());

        Assert.DoesNotContain(blocks, b => b.Tag.Side == BlockSide.Before);
    }

    [Fact]
    public void Plan_TouchingEvent_DoesNotTrim()
    {
        var blocks = BlockPlanner.Plan(
            [Event("gym", "2026-12-08 18:00", "2026-12-08 19:00", "Gym"),
             Event("m", "2026-12-08 17:00", "2026-12-08 17:30")],
            Settings());

        var before = Block(blocks, "gym", BlockSide.Before);
        Assert.Equal(Local("2026-12-08 17:30"), before.Start);
    }

    [Fact]
    public void Plan_AdjacentEventsShareGap_NoOverlap()
    {
        var blocks = BlockPlanner.Plan(
            [Event("gym", "2026-12-08 18:00", "2026-12-08 19:00", "Gym"),
             Event("demo", "2026-12-08 19:45", "2026-12-08 20:30", "Demo")],
            Settings());

        var after = Block(blocks, "gym", BlockSide.After);
        var before = Block(blocks, "demo", BlockSide.Before);
        Assert.Equal(Local("2026-12-08 19:00"), after.Start);
        Assert.Equal(Local("2026-12-08 19:30"), after.End);
        Assert.Equal(Local("2026-12-08 19:30"), before.Start);
        Assert.Equal(Local("2026-12-08 19:45"), before.End);
        Assert.Equal("Prep", before.Subject);
    }

    [Fact]
    public void Plan_LaterEventBeforeBlockTrimmedByOccupiedEvent_DropsEarlierAfterBlock()
    {
        var blocks = BlockPlanner.Plan(
            [Event("gym", "2026-12-08 18:00", "2026-12-08 19:00", "Gym"),
             Event("demo", "2026-12-08 19:15", "2026-12-08 20:00", "Demo")],
            Settings());

        var before = Block(blocks, "demo", BlockSide.Before);
        Assert.Equal(Local("2026-12-08 19:00"), before.Start);
        Assert.Equal(Local("2026-12-08 19:15"), before.End);
        Assert.DoesNotContain(blocks, b => b.Tag.SourceIdHash == BlockTag.HashSourceId("gym") && b.Tag.Side == BlockSide.After);
        for (var i = 0; i < blocks.Count; i++)
        {
            for (var j = i + 1; j < blocks.Count; j++)
            {
                Assert.False(blocks[i].Start < blocks[j].End && blocks[j].Start < blocks[i].End);
            }
        }
    }

    [Fact]
    public void Plan_FreeEventDoesNotTrim()
    {
        var blocks = BlockPlanner.Plan(
            [Event("gym", "2026-12-08 18:00", "2026-12-08 19:00", "Gym"),
             Event("f", "2026-12-08 17:00", "2026-12-08 17:50", showAs: ShowAs.Free)],
            Settings());

        var before = Block(blocks, "gym", BlockSide.Before);
        Assert.Equal(Local("2026-12-08 17:30"), before.Start);
    }

    [Fact]
    public void Plan_Tags_NeverContainSourceIds()
    {
        var blocks = BlockPlanner.Plan(
            [Event("uid-7@host.example.com", "2026-12-08 10:00", "2026-12-08 11:00", "Gym", calendar: "home"),
             Event("work-id-gym", "2026-12-09 18:00", "2026-12-09 19:00", "Gym")],
            Settings());

        Assert.Equal(5, blocks.Count);
        Assert.All(blocks, b => Assert.DoesNotContain("example.com", b.Tag.Format()));
        Assert.All(blocks, b => Assert.DoesNotContain("work-id-gym", b.Tag.Format()));
    }

    [Fact]
    public void Plan_ExtraCalendarBusyEvent_MirrorWithoutTitle()
    {
        var blocks = BlockPlanner.Plan(
            [Event("d", "2026-12-08 10:00", "2026-12-08 11:00", "Dentist", calendar: "home")],
            Settings());

        var mirror = Assert.Single(blocks);
        Assert.Equal(BlockTag.For("home", "d", BlockSide.Mirror), mirror.Tag);
        Assert.Equal("Busy", mirror.Subject);
        Assert.Equal(Local("2026-12-08 10:00"), mirror.Start);
        Assert.Equal(Local("2026-12-08 11:00"), mirror.End);
        Assert.DoesNotContain(blocks, b => b.Subject.Contains("Dentist"));
    }

    [Fact]
    public void Plan_UntaggedEventWithBlockCategory_IsNotPaddedOrMirroredButStillBlocks()
    {
        var blocks = BlockPlanner.Plan(
            [Event("gym", "2026-12-08 18:00", "2026-12-08 19:00", "Gym"),
             Event("blk", "2026-12-08 17:30", "2026-12-08 18:00", "Travel", categories: ["padding"]),
             Event("other", "2026-12-08 08:00", "2026-12-08 09:00", "Travel", categories: ["PADDING", "Travel"]),
             Event("d", "2026-12-08 10:00", "2026-12-08 11:00", "Busy", calendar: "home", categories: ["Padding"])],
            Settings());

        var after = Assert.Single(blocks);
        Assert.Equal(BlockTag.For("work", "gym", BlockSide.After), after.Tag);
    }

    [Fact]
    public void Plan_OwnEventsWithBlockCategory_ArePaddedAndMirrored()
    {
        var blocks = BlockPlanner.Plan(
            [Event("gym", "2026-12-08 18:00", "2026-12-08 19:00", "Gym", categories: ["Padding"]),
             Event("trip", "2026-12-09 12:00", "2026-12-09 13:00", "travel", categories: ["Padding", "Travel"]),
             Event("m", "2026-12-10 12:00", "2026-12-10 13:00", "Travel", categories: ["Padding", "Travel"]) with { IsMeeting = true },
             Event("d", "2026-12-08 10:00", "2026-12-08 11:00", "Dentist", calendar: "home", categories: ["Padding"])],
            Settings());

        Block(blocks, "gym", BlockSide.Before);
        Block(blocks, "gym", BlockSide.After);
        Block(blocks, "trip", BlockSide.Before);
        Block(blocks, "m", BlockSide.Before);
        Block(blocks, "d", BlockSide.Mirror);
        Assert.Equal(5, blocks.Count);
    }

    [Fact]
    public void Plan_ExtraCalendarFreeEvent_NoMirror()
    {
        var blocks = BlockPlanner.Plan(
            [Event("d", "2026-12-08 10:00", "2026-12-08 11:00", "Dentist", showAs: ShowAs.Free, calendar: "home")],
            Settings());

        Assert.Empty(blocks);
    }

    [Fact]
    public void Plan_ExtraEventSameSpanAsWorkEvent_NoMirror()
    {
        var blocks = BlockPlanner.Plan(
            [Event("m", "2026-12-08 10:00", "2026-12-08 11:00"),
             Event("copy", "2026-12-08 10:00", "2026-12-08 11:00", "Busy", calendar: "feed")],
            Settings());

        Assert.Empty(blocks);
    }

    [Fact]
    public void Plan_ExtraEventInsideTaggedWorkFreeEvent_StillMirrors()
    {
        var blocks = BlockPlanner.Plan(
            [Event("b", "2026-12-08 10:00", "2026-12-08 11:00", "Busy", showAs: ShowAs.Free,
                 tag: BlockTag.For("work", "x", BlockSide.Before)),
             Event("d", "2026-12-08 10:00", "2026-12-08 11:00", "Dentist", calendar: "home")],
            Settings());

        Assert.Equal(BlockTag.For("home", "d", BlockSide.Mirror), Assert.Single(blocks).Tag);
    }

    [Fact]
    public void Plan_ExtraEventSameSpanAsTaggedBlock_IsMirrored()
    {
        var blocks = BlockPlanner.Plan(
            [Event("gym", "2026-12-08 18:00", "2026-12-08 19:00", "Gym"),
             Event("blk", "2026-12-08 17:30", "2026-12-08 18:00", "Travel", tag: BlockTag.For("work", "gym", BlockSide.Before)),
             Event("copy", "2026-12-08 17:30", "2026-12-08 18:00", "Busy", calendar: "feed")],
            Settings());

        var mirror = Block(blocks, "copy", BlockSide.Mirror);
        Assert.Equal(Local("2026-12-08 17:30"), mirror.Start);
        Assert.Equal(Local("2026-12-08 18:00"), mirror.End);
    }

    [Fact]
    public void Plan_ExtraEventPartlyCovered_StillMirrors()
    {
        var blocks = BlockPlanner.Plan(
            [Event("m", "2026-12-08 10:00", "2026-12-08 11:00"),
             Event("blk", "2026-12-08 11:00", "2026-12-08 11:30", "Travel", tag: BlockTag.For("work", "z", BlockSide.After)),
             Event("d", "2026-12-08 10:30", "2026-12-08 11:45", "Dentist", calendar: "home")],
            Settings());

        var mirror = Assert.Single(blocks);
        Assert.Equal(BlockTag.For("home", "d", BlockSide.Mirror), mirror.Tag);
        Assert.Equal(Local("2026-12-08 10:30"), mirror.Start);
        Assert.Equal(Local("2026-12-08 11:45"), mirror.End);
    }

    [Fact]
    public void Plan_ExistingOwnMirror_KeepsMirror()
    {
        var blocks = BlockPlanner.Plan(
            [Event("d", "2026-12-08 10:00", "2026-12-08 11:00", "Dentist", calendar: "home"),
             Event("blk", "2026-12-08 10:00", "2026-12-08 11:00", "Busy", tag: BlockTag.For("home", "d", BlockSide.Mirror))],
            Settings());

        Assert.Equal(BlockTag.For("home", "d", BlockSide.Mirror), Assert.Single(blocks).Tag);
    }

    [Fact]
    public void Plan_CopyOfMirrorInAnotherCalendar_IsMirroredToo()
    {
        var blocks = BlockPlanner.Plan(
            [Event("d", "2026-12-08 10:00", "2026-12-08 11:00", "Dentist", calendar: "home"),
             Event("blk", "2026-12-08 10:00", "2026-12-08 11:00", "Busy", tag: BlockTag.For("home", "d", BlockSide.Mirror)),
             Event("copy", "2026-12-08 10:00", "2026-12-08 11:00", "Busy", calendar: "a-feed")],
            Settings());

        Assert.Equal(
            [BlockTag.For("a-feed", "copy", BlockSide.Mirror), BlockTag.For("home", "d", BlockSide.Mirror)],
            blocks.Select(b => b.Tag).OrderBy(t => t.SourceCalendarKey, StringComparer.Ordinal));
    }

    [Fact]
    public void Plan_SameEventInTwoExtraCalendars_TwoMirrorsThatStayStable()
    {
        var first = new List<CalendarEvent>
        {
            Event("d", "2026-12-08 10:00", "2026-12-08 11:00", "Dentist", calendar: "home"),
            Event("d2", "2026-12-08 10:00", "2026-12-08 11:00", "Dentist", calendar: "other")
        };

        var run1 = BlockPlanner.Plan(first, Settings());
        var run2 = BlockPlanner.Plan(
            [.. first,
             Event("blk1", "2026-12-08 10:00", "2026-12-08 11:00", "Busy", tag: BlockTag.For("home", "d", BlockSide.Mirror)),
             Event("blk2", "2026-12-08 10:00", "2026-12-08 11:00", "Busy", tag: BlockTag.For("other", "d2", BlockSide.Mirror))],
            Settings());

        Assert.Equal(2, run1.Count);
        Assert.All(run1, b => Assert.Equal(BlockSide.Mirror, b.Tag.Side));
        Assert.Equal(run1, run2);
    }

    [Fact]
    public void Plan_TaggedEvents_Ignored()
    {
        var oldBlock = new BlockTag("work", "gone", BlockSide.Before);
        var blocks = BlockPlanner.Plan(
            [Event("gym", "2026-12-08 18:00", "2026-12-08 19:00", "Gym"),
             Event("b", "2026-12-08 17:00", "2026-12-08 17:50", "Gym", tag: oldBlock),
             Event("bh", "2026-12-08 17:00", "2026-12-08 17:50", "Busy", calendar: "home",
                 tag: new BlockTag("work", "x", BlockSide.Mirror))],
            Settings());

        Assert.Equal(2, blocks.Count);
        Assert.DoesNotContain(blocks, b => b.Tag.Side == BlockSide.Mirror);
        Assert.DoesNotContain(blocks, b => b.Tag.SourceIdHash == BlockTag.HashSourceId("b"));
        Assert.Equal(Local("2026-12-08 17:30"), Block(blocks, "gym", BlockSide.Before).Start);
    }

    [Fact]
    public void Plan_AllDayRuleEvent_PadsAroundLocalMidnight()
    {
        var blocks = BlockPlanner.Plan(
            [Event("trip", "2026-12-08 00:00", "2026-12-09 00:00", "Trip", allDay: true, categories: ["Travel"])],
            Settings());

        var before = Block(blocks, "trip", BlockSide.Before);
        Assert.Equal(Local("2026-12-07 23:15"), before.Start);
        Assert.Equal(Local("2026-12-08 00:00"), before.End);
    }

    [Fact]
    public void Plan_PaddingCrossesMidnight()
    {
        var blocks = BlockPlanner.Plan([Event("gym", "2026-12-08 00:10", "2026-12-08 01:00", "Gym")], Settings());

        var before = Block(blocks, "gym", BlockSide.Before);
        Assert.Equal(Local("2026-12-07 23:40"), before.Start);
        Assert.Equal(Local("2026-12-08 00:10"), before.End);
    }

    [Fact]
    public void Plan_SpringForward_BeforeBlockIsThirtyRealMinutes()
    {
        var start = Instant.FromUtc(2027, 3, 14, 8, 15);
        var blocks = BlockPlanner.Plan([EventUtc("gym", start, start + Duration.FromHours(1), "Gym")], Settings());

        var before = Block(blocks, "gym", BlockSide.Before);
        Assert.Equal(Instant.FromUtc(2027, 3, 14, 7, 45), before.Start);
        Assert.Equal(Instant.FromUtc(2027, 3, 14, 8, 15), before.End);
    }

    [Fact]
    public void Plan_FallBack_AfterBlockIsThirtyRealMinutes()
    {
        var end = Instant.FromUtc(2026, 11, 1, 6, 30);
        var blocks = BlockPlanner.Plan([EventUtc("gym", end - Duration.FromHours(1), end, "Gym")], Settings());

        var after = Block(blocks, "gym", BlockSide.After);
        Assert.Equal(Instant.FromUtc(2026, 11, 1, 6, 30), after.Start);
        Assert.Equal(Instant.FromUtc(2026, 11, 1, 7, 0), after.End);
    }

    [Fact]
    public void Plan_IsDeterministic()
    {
        var events = new List<CalendarEvent>
        {
            Event("gym", "2026-12-08 18:00", "2026-12-08 19:00", "Gym"),
            Event("demo", "2026-12-08 19:15", "2026-12-08 20:00", "Demo"),
            Event("d", "2026-12-08 10:00", "2026-12-08 11:00", "Dentist", calendar: "home"),
            Event("m", "2026-12-08 17:00", "2026-12-08 17:45"),
            Event("gym2", "2026-12-08 20:00", "2026-12-08 21:00", "Gym")
        };
        var expected = BlockPlanner.Plan(events, Settings());

        var random = new Random(7);
        for (var i = 0; i < 20; i++)
        {
            var shuffled = events.OrderBy(_ => random.Next()).ToList();
            Assert.Equal(expected, BlockPlanner.Plan(shuffled, Settings()));
        }
    }

    [Fact]
    public void Plan_EventEndingAtOrBeforeStart_Ignored()
    {
        var blocks = BlockPlanner.Plan(
            [Event("z", "2026-12-08 10:00", "2026-12-08 10:00", calendar: "home"),
             Event("i", "2026-12-08 12:00", "2026-12-08 11:00", calendar: "home")],
            Settings());
        Assert.Empty(blocks);

        var gym = BlockPlanner.Plan(
            [Event("gym", "2026-12-08 18:00", "2026-12-08 19:00", "Gym"),
             Event("i", "2026-12-08 17:50", "2026-12-08 17:00")],
            Settings());
        Assert.Equal(Local("2026-12-08 17:30"), Block(gym, "gym", BlockSide.Before).Start);
    }

    [Fact]
    public void Plan_DuplicateEvents_PlannedOnce()
    {
        var personal = Event("d", "2026-12-08 10:00", "2026-12-08 11:00", "Dentist", calendar: "home");
        var gym = Event("gym", "2026-12-08 18:00", "2026-12-08 19:00", "Gym");

        var blocks = BlockPlanner.Plan([personal, personal, gym, gym], Settings());

        Assert.Single(blocks, b => b.Tag.Side == BlockSide.Mirror);
        Assert.Equal(2, blocks.Count(b => b.Subject == "Travel"));
        Assert.Equal(3, blocks.Count);
    }

    [Fact]
    public void Plan_AcceptedBlockTrimsLaterCandidate()
    {
        var blocks = BlockPlanner.Plan(
            [Event("gym", "2026-12-08 18:00", "2026-12-08 19:00", "Gym"),
             Event("pitch", "2026-12-08 19:20", "2026-12-08 20:00", "Pitch")],
            Settings());

        var after = Block(blocks, "gym", BlockSide.After);
        Assert.Equal(Local("2026-12-08 19:00"), after.Start);
        Assert.Equal(Local("2026-12-08 19:20"), after.End);
        Assert.DoesNotContain(blocks, b => b.Tag.SourceIdHash == BlockTag.HashSourceId("pitch") && b.Tag.Side == BlockSide.Before);
        for (var i = 0; i < blocks.Count; i++)
        {
            for (var j = i + 1; j < blocks.Count; j++)
            {
                Assert.False(blocks[i].Start < blocks[j].End && blocks[j].Start < blocks[i].End);
            }
        }
    }

    [Fact]
    public void Plan_PaddedEventOnPersonalCalendar_TitleNeverCopied()
    {
        var blocks = BlockPlanner.Plan(
            [Event("gym", "2026-12-08 18:00", "2026-12-08 19:00", "Gym", calendar: "home")],
            Settings());

        Assert.Equal(3, blocks.Count);
        var mirror = Assert.Single(blocks, b => b.Tag.Side == BlockSide.Mirror);
        Assert.Equal("Busy", mirror.Subject);
        Assert.Equal(Local("2026-12-08 18:00"), mirror.Start);
        Assert.Equal(Local("2026-12-08 19:00"), mirror.End);
        Assert.Equal(2, blocks.Count(b => b.Subject == "Travel"));
        Assert.DoesNotContain(blocks, b => b.Subject.Contains("Gym"));
    }
}
