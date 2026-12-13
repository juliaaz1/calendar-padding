using CalendarPadding.Calendars.Ics;
using CalendarPadding.Planning;
using NodaTime;
using NodaTime.Text;

namespace CalendarPadding.Tests;

public sealed class IcsEventMapperTests
{
    private static readonly DateTimeZone Zone = DateTimeZoneProviders.Tzdb["America/Chicago"];

    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static IReadOnlyList<CalendarEvent> MapFixture(string name, Instant start, Instant end, string uidPrefix) =>
        IcsEventMapper.Map(Fixture(name), "ics1", new Interval(start, end), Zone).Events
            .Where(e => e.Id.StartsWith(uidPrefix, StringComparison.Ordinal))
            .OrderBy(e => e.Start)
            .ToList();

    [Fact]
    public void Map_WeeklyRecurrence_ExpandsWithinWindowOnly()
    {
        var events = MapFixture("recurring.ics", Instant.FromUtc(2026, 12, 1, 0, 0), Instant.FromUtc(2026, 12, 8, 0, 0), "weekly-1");

        var single = Assert.Single(events);
        Assert.Equal("weekly-1@example.com|2026-12-01T15:00:00Z", single.Id);
        Assert.Equal(Instant.FromUtc(2026, 12, 1, 15, 0), single.Start);
        Assert.Equal(Instant.FromUtc(2026, 12, 1, 16, 0), single.End);
        Assert.Equal("ics1", single.CalendarKey);
        Assert.Equal(ShowAs.Busy, single.ShowAs);
        Assert.Equal("Weekly sync", single.Title);
        Assert.Equal(["Work"], single.Categories);
        Assert.Equal("Room 1", single.Location);
        Assert.Null(single.Tag);
    }

    [Fact]
    public void Map_RecurrenceException_UsesMovedTime()
    {
        var events = MapFixture("recurring.ics", Instant.FromUtc(2026, 12, 7, 0, 0), Instant.FromUtc(2026, 12, 14, 0, 0), "weekly-1");

        var moved = Assert.Single(events);
        Assert.Equal(Instant.FromUtc(2026, 12, 9, 17, 0), moved.Start);
        Assert.Equal(Instant.FromUtc(2026, 12, 9, 18, 0), moved.End);
    }

    [Fact]
    public void Map_OverrideWithRecurrenceIdInAnotherZone_ReplacesTheOriginalOccurrence()
    {
        var events = MapFixture("utc-recurrence-id.ics", Instant.FromUtc(2026, 12, 7, 0, 0), Instant.FromUtc(2026, 12, 14, 0, 0), "daily-tz");

        Assert.Equal(
            [
                Instant.FromUtc(2026, 12, 7, 15, 0),
                Instant.FromUtc(2026, 12, 8, 19, 0),
                Instant.FromUtc(2026, 12, 10, 17, 0),
                Instant.FromUtc(2026, 12, 11, 15, 0),
                Instant.FromUtc(2026, 12, 12, 15, 0),
                Instant.FromUtc(2026, 12, 13, 15, 0)
            ],
            events.Select(e => e.Start).ToArray());
    }

    [Fact]
    public void Map_CancelledOverrideWithUtcRecurrenceId_LeavesTheSlotFree()
    {
        var events = MapFixture("utc-recurrence-id.ics", Instant.FromUtc(2026, 12, 9, 0, 0), Instant.FromUtc(2026, 12, 10, 0, 0), "daily-tz");

        Assert.Empty(events);
    }

    [Fact]
    public void Map_ExDate_Skipped()
    {
        var events = MapFixture("recurring.ics", Instant.FromUtc(2026, 12, 14, 0, 0), Instant.FromUtc(2026, 12, 21, 0, 0), "weekly-1");

        Assert.Empty(events);
    }

    [Fact]
    public void Map_EventStartedBeforeWindow_IsIncludedWhenOverlapping()
    {
        var events = MapFixture("recurring.ics", Instant.FromUtc(2026, 12, 1, 15, 30), Instant.FromUtc(2026, 12, 1, 18, 0), "weekly-1");

        Assert.Single(events);
    }

    [Fact]
    public void Map_Cancelled_Skipped()
    {
        var events = IcsEventMapper.Map(
            Fixture("cancelled.ics"), "ics1", new Interval(Instant.FromUtc(2026, 12, 7, 0, 0), Instant.FromUtc(2026, 12, 14, 0, 0)), Zone).Events;

        var kept = Assert.Single(events);
        Assert.Equal("kept-1@example.com", kept.Id);
    }

    [Fact]
    public void Map_Transparent_IsFree()
    {
        var events = MapFixture("recurring.ics", Instant.FromUtc(2026, 12, 7, 0, 0), Instant.FromUtc(2026, 12, 14, 0, 0), "transparent-1");

        Assert.Equal(ShowAs.Free, Assert.Single(events).ShowAs);
    }

    [Fact]
    public void Map_Tentative_IsTentative()
    {
        var events = MapFixture("recurring.ics", Instant.FromUtc(2026, 12, 7, 0, 0), Instant.FromUtc(2026, 12, 14, 0, 0), "tentative-1");

        Assert.Equal(ShowAs.Tentative, Assert.Single(events).ShowAs);
    }

    [Fact]
    public void Map_AllDay_LocalMidnight()
    {
        var events = MapFixture("allday.ics", Instant.FromUtc(2026, 12, 7, 0, 0), Instant.FromUtc(2026, 12, 14, 0, 0), "allday-1");

        var trip = Assert.Single(events);
        Assert.True(trip.IsAllDay);
        Assert.Equal(Instant.FromUtc(2026, 12, 9, 6, 0), trip.Start);
        Assert.Equal(Instant.FromUtc(2026, 12, 11, 6, 0), trip.End);
    }

    [Fact]
    public void Map_AllDayWithoutEnd_LastsOneDay()
    {
        var events = MapFixture("allday.ics", Instant.FromUtc(2026, 12, 7, 0, 0), Instant.FromUtc(2026, 12, 14, 0, 0), "allday-2");

        var holiday = Assert.Single(events);
        Assert.Equal(Instant.FromUtc(2026, 12, 12, 6, 0), holiday.Start);
        Assert.Equal(Instant.FromUtc(2026, 12, 13, 6, 0), holiday.End);
    }

    [Fact]
    public void Map_FloatingTime_UsesOwnerZone()
    {
        var events = MapFixture("allday.ics", Instant.FromUtc(2026, 12, 7, 0, 0), Instant.FromUtc(2026, 12, 14, 0, 0), "floating-1");

        var floating = Assert.Single(events);
        Assert.False(floating.IsAllDay);
        Assert.Equal(Instant.FromUtc(2026, 12, 9, 15, 0), floating.Start);
        Assert.Equal(Instant.FromUtc(2026, 12, 9, 16, 0), floating.End);
    }

    [Fact]
    public void Map_TzidAcrossDst_CorrectInstants()
    {
        var events = MapFixture("recurring.ics", Instant.FromUtc(2026, 10, 20, 0, 0), Instant.FromUtc(2026, 11, 10, 0, 0), "nyc-1");

        Assert.Equal(
            [
                Instant.FromUtc(2026, 10, 26, 22, 0),
                Instant.FromUtc(2026, 11, 2, 23, 0),
                Instant.FromUtc(2026, 11, 9, 23, 0)
            ],
            events.Select(e => e.Start));
        Assert.Equal("nyc-1@example.com|2026-11-02T23:00:00Z", events[1].Id);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Map_EmptyText_ReturnsEmpty(string? text)
    {
        var events = IcsEventMapper.Map(text, "ics1", new Interval(Instant.FromUtc(2026, 12, 7, 0, 0), Instant.FromUtc(2026, 12, 14, 0, 0)), Zone).Events;

        Assert.Empty(events);
    }

    [Fact]
    public void Map_Garbage_Throws()
    {
        Assert.ThrowsAny<Exception>(() => IcsEventMapper.Map(
            "<html>not a calendar</html>", "ics1", new Interval(Instant.FromUtc(2026, 12, 7, 0, 0), Instant.FromUtc(2026, 12, 14, 0, 0)), Zone).Events);
    }

    private static readonly Interval Week = new(Instant.FromUtc(2026, 12, 7, 0, 0), Instant.FromUtc(2026, 12, 14, 0, 0));

    internal static string Calendar(params string[] events) =>
        "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//example.com//test//EN\r\n" + string.Concat(events) + "END:VCALENDAR\r\n";

    private const string NoUidEvent = "BEGIN:VEVENT\r\nDTSTAMP:20261101T000000Z\r\nDTSTART:20261209T150000Z\r\nDTEND:20261209T160000Z\r\nEND:VEVENT\r\n";

    internal const string GoodEvent =
        "BEGIN:VEVENT\r\nUID:good-2@example.com\r\nDTSTAMP:20261101T000000Z\r\nDTSTART:20261210T150000Z\r\nDTEND:20261210T160000Z\r\nEND:VEVENT\r\n";

    private const string CancelledEvent =
        "BEGIN:VEVENT\r\nUID:gone-2@example.com\r\nDTSTAMP:20261101T000000Z\r\nDTSTART:20261211T150000Z\r\nDTEND:20261211T160000Z\r\nSTATUS:CANCELLED\r\nEND:VEVENT\r\n";

    [Fact]
    public void Map_TwoCalendarsInOneText_ReadsTheEventsOfBoth()
    {
        var read = IcsEventMapper.Map(Calendar(GoodEvent) + Calendar(CancelledEvent.Replace("STATUS:CANCELLED\r\n", "")), "ics1", Week, Zone);

        Assert.True(read.Complete);
        Assert.Equal(["gone-2@example.com", "good-2@example.com"], read.Events.Select(e => e.Id).Order().ToArray());
    }

    [Fact]
    public void Map_EveryEventHasABadLine_Throws()
    {
        var bad = GoodEvent.Replace("END:VEVENT", "DESCRIPTION:Line one\r\nline two\r\nEND:VEVENT");

        Assert.Throws<InvalidDataException>(() => IcsEventMapper.Map(Calendar(bad, bad), "ics1", Week, Zone));
    }

    [Fact]
    public void Map_EventWithoutUid_SkippedWhenOthersMap()
    {
        var events = IcsEventMapper.Map(Calendar(NoUidEvent, GoodEvent), "ics1", Week, Zone).Events;

        Assert.Equal("good-2@example.com", Assert.Single(events).Id);
    }

    [Fact]
    public void Map_BrokenCalendarLine_ReadsTheEvents()
    {
        var text = Calendar(GoodEvent).Replace("PRODID", "X-WR-CALDESC:Line one\r\nline two\r\nPRODID");

        var read = IcsEventMapper.Map(text, "ics1", Week, Zone);

        Assert.True(read.Complete);
        Assert.Equal("good-2@example.com", Assert.Single(read.Events).Id);
    }

    [Fact]
    public void Map_TextAfterTheCalendar_ReadsTheEvents()
    {
        var read = IcsEventMapper.Map(Calendar(GoodEvent) + "Thanks for subscribing\r\n", "ics1", Week, Zone);

        Assert.True(read.Complete);
        Assert.Equal("good-2@example.com", Assert.Single(read.Events).Id);
    }

    [Fact]
    public void Map_BrokenTimeZone_ReadsTheOtherEvents()
    {
        const string brokenZone =
            "BEGIN:VTIMEZONE\r\nTZID:Customized Time Zone\r\nX-NOTE:Line one\r\nline two\r\nBEGIN:STANDARD\r\nDTSTART:16010101T000000\r\n"
            + "TZOFFSETFROM:+0530\r\nTZOFFSETTO:+0530\r\nEND:STANDARD\r\nEND:VTIMEZONE\r\n";

        var read = IcsEventMapper.Map(Calendar(brokenZone, GoodEvent), "ics1", Week, Zone);

        Assert.True(read.Complete);
        Assert.Equal("good-2@example.com", Assert.Single(read.Events).Id);
    }

    [Fact]
    public void Map_NoEventReadable_Throws()
    {
        Assert.Throws<InvalidDataException>(() => IcsEventMapper.Map(Calendar(NoUidEvent, NoUidEvent), "ics1", Week, Zone).Events);
        Assert.Throws<InvalidDataException>(() => IcsEventMapper.Map(Calendar(NoUidEvent, CancelledEvent), "ics1", Week, Zone).Events);
    }

    private const string GoodEventNextYear =
        "BEGIN:VEVENT\r\nUID:later-2@example.com\r\nDTSTAMP:20261101T000000Z\r\nDTSTART:20270610T150000Z\r\nDTEND:20270610T160000Z\r\nEND:VEVENT\r\n";

    private const string GoodEventLastYear =
        "BEGIN:VEVENT\r\nUID:earlier-2@example.com\r\nDTSTAMP:20251101T000000Z\r\nDTSTART:20251110T150000Z\r\nDTEND:20251110T160000Z\r\nEND:VEVENT\r\n";

    [Fact]
    public void Map_UnreadableEventAndReadableEventOutsideWindow_ReturnsEmpty()
    {
        Assert.Empty(IcsEventMapper.Map(Calendar(NoUidEvent, GoodEventNextYear), "ics1", Week, Zone).Events);
        Assert.Empty(IcsEventMapper.Map(Calendar(NoUidEvent, GoodEventLastYear), "ics1", Week, Zone).Events);
    }

    [Fact]
    public void Map_UnreadableEventAndCancelledEventOutsideWindow_Throws()
    {
        var cancelledLater = GoodEventNextYear.Replace("END:VEVENT", "STATUS:CANCELLED\r\nEND:VEVENT");

        Assert.Throws<InvalidDataException>(() => IcsEventMapper.Map(Calendar(NoUidEvent, cancelledLater), "ics1", Week, Zone).Events);
    }

    [Fact]
    public void Map_OnlyCancelledEvents_ReturnsEmpty()
    {
        Assert.Empty(IcsEventMapper.Map(Calendar(CancelledEvent), "ics1", Week, Zone).Events);
    }

    [Fact]
    public void Map_NoEvents_ReturnsEmpty()
    {
        Assert.Empty(IcsEventMapper.Map(Calendar(), "ics1", Week, Zone).Events);
    }

    private static string MeetingEvent(string uid, params string[] people) =>
        $"BEGIN:VEVENT\r\nUID:{uid}\r\nDTSTAMP:20261101T000000Z\r\nDTSTART:20261209T150000Z\r\nDTEND:20261209T160000Z\r\n"
        + string.Concat(people.Select(p => p + "\r\n"))
        + "END:VEVENT\r\n";

    [Theory]
    [InlineData("ORGANIZER;CN=Owner:mailto:owner@example.com|ATTENDEE;CN=Guest:mailto:guest@example.com", true)]
    [InlineData("ORGANIZER:mailto:owner@example.com|ATTENDEE:mailto:OWNER@example.com|ATTENDEE;CUTYPE=ROOM:mailto:room-1@example.com", false)]
    [InlineData("ORGANIZER:mailto:owner@example.com|ATTENDEE;CUTYPE=RESOURCE:mailto:projector@example.com", false)]
    [InlineData("ORGANIZER:mailto:host@example.com|ATTENDEE;PARTSTAT=ACCEPTED:mailto:owner@example.com", true)]
    [InlineData("ORGANIZER:mailto:owner@example.com|ATTENDEE:MAILTO:Owner@Example.com", false)]
    [InlineData("ORGANIZER:mailto:owner@example.com", false)]
    [InlineData("", false)]
    [InlineData("ATTENDEE;CUTYPE=INDIVIDUAL:mailto:guest@example.com", true)]
    public void Map_IsMeeting(string people, bool expected)
    {
        var lines = people.Split('|', StringSplitOptions.RemoveEmptyEntries);

        var mapped = Assert.Single(IcsEventMapper.Map(Calendar(MeetingEvent("m-1@example.com", lines)), "ics1", Week, Zone).Events);

        Assert.Equal(expected, mapped.IsMeeting);
    }

    [Fact]
    public void Map_Meeting_KeepsNoAttendeeDetails()
    {
        var text = Calendar(MeetingEvent(
            "m-2@example.com", "ORGANIZER;CN=Host Person:mailto:host@example.com", "ATTENDEE;CN=Guest Person:mailto:guest@example.com"));

        var mapped = Assert.Single(IcsEventMapper.Map(text, "ics1", Week, Zone).Events);

        Assert.True(mapped.IsMeeting);
        Assert.DoesNotContain("Person", mapped.ToString());
        Assert.DoesNotContain("guest@", mapped.ToString());
        Assert.DoesNotContain("host@", mapped.ToString());
    }

    [Fact]
    public void Map_UnreadableEvents_AreSkippedAndGoodEventsKept()
    {
        var events = IcsEventMapper.Map(
            Fixture("odd.ics"), "ics1", new Interval(Instant.FromUtc(2026, 12, 7, 0, 0), Instant.FromUtc(2026, 12, 14, 0, 0)), Zone).Events;

        Assert.Equal("good-1@example.com", Assert.Single(events).Id);
    }

    private static string ZonedEvent(string uid, string tzid, string start = "20261209T090000", string end = "20261209T100000") =>
        $"BEGIN:VEVENT\r\nUID:{uid}\r\nDTSTAMP:20261101T000000Z\r\nDTSTART;TZID={tzid}:{start}\r\nDTEND;TZID={tzid}:{end}\r\nEND:VEVENT\r\n";

    [Theory]
    [InlineData("America/New_York", 14)]
    [InlineData("Eastern Standard Time", 14)]
    [InlineData("US/Eastern", 14)]
    [InlineData("/mozilla.org/20070129_1/America/New_York", 14)]
    [InlineData("W. Europe Standard Time", 8)]
    public void Map_KnownTzid_ResolvesExactly(string tzid, int utcHour)
    {
        var mapped = Assert.Single(IcsEventMapper.Map(Calendar(ZonedEvent("z-1@example.com", tzid)), "ics1", Week, Zone).Events);

        Assert.Equal(Instant.FromUtc(2026, 12, 9, utcHour, 0), mapped.Start);
        Assert.Equal(Instant.FromUtc(2026, 12, 9, utcHour + 1, 0), mapped.End);
    }

    [Theory]
    [InlineData("\"(UTC-05:00) Eastern Time (US & Canada)\"")]
    [InlineData("\"(UTC+01:00) Amsterdam, Berlin, Bern, Rome, Stockholm, Vienna\"")]
    [InlineData("Customized Time Zone")]
    [InlineData("Nonsense/Zone")]
    [InlineData("/mozilla.org/20070129_1/")]
    public void Map_LooselyNamedTzid_IsSkipped(string tzid)
    {
        var events = IcsEventMapper.Map(Calendar(ZonedEvent("z-1@example.com", tzid), GoodEvent), "ics1", Week, Zone).Events;

        Assert.Equal("good-2@example.com", Assert.Single(events).Id);
    }

    private const string ExchangeEastern =
        "BEGIN:VTIMEZONE\r\nTZID:Customized Time Zone\r\n"
        + "BEGIN:STANDARD\r\nDTSTART:16010101T020000\r\nTZOFFSETFROM:-0400\r\nTZOFFSETTO:-0500\r\n"
        + "RRULE:FREQ=YEARLY;INTERVAL=1;BYDAY=1SU;BYMONTH=11\r\nEND:STANDARD\r\n"
        + "BEGIN:DAYLIGHT\r\nDTSTART:16010101T020000\r\nTZOFFSETFROM:-0500\r\nTZOFFSETTO:-0400\r\n"
        + "RRULE:FREQ=YEARLY;INTERVAL=1;BYDAY=2SU;BYMONTH=3\r\nEND:DAYLIGHT\r\nEND:VTIMEZONE\r\n";

    private static readonly LocalDateTimePattern IcsLocalPattern = LocalDateTimePattern.CreateWithInvariantCulture("yyyyMMdd'T'HHmmss");

    private static Instant MapCustomZoneStart(string definition, string start, string end)
    {
        var day = IcsLocalPattern.Parse(start).Value.Date.AtStartOfDayInZone(DateTimeZone.Utc).ToInstant();
        var window = new Interval(day - Duration.FromDays(1), day + Duration.FromDays(2));
        var text = Calendar(definition, ZonedEvent("c-1@example.com", "Customized Time Zone", start, end));
        return Assert.Single(IcsEventMapper.Map(text, "ics1", window, Zone).Events).Start;
    }

    [Theory]
    [InlineData("20261209T090000", "20261209T100000", "2026-12-09T14:00:00Z")]
    [InlineData("20260715T090000", "20260715T100000", "2026-07-15T13:00:00Z")]
    [InlineData("20260308T030000", "20260308T040000", "2026-03-08T07:00:00Z")]
    [InlineData("20260307T030000", "20260307T040000", "2026-03-07T08:00:00Z")]
    [InlineData("20261101T030000", "20261101T040000", "2026-11-01T08:00:00Z")]
    [InlineData("20261031T030000", "20261031T040000", "2026-10-31T07:00:00Z")]
    public void Map_TzidDefinedByVTimeZone_UsesItsRules(string start, string end, string expected)
    {
        Assert.Equal(InstantPattern.ExtendedIso.Parse(expected).Value, MapCustomZoneStart(ExchangeEastern, start, end));
    }

    [Fact]
    public void Map_TzidDefinedByVTimeZone_RecursAcrossDst()
    {
        var weekly = ZonedEvent("c-2@example.com", "Customized Time Zone", "20261019T180000", "20261019T190000")
            .Replace("END:VEVENT", "RRULE:FREQ=WEEKLY\r\nEND:VEVENT");
        var window = new Interval(Instant.FromUtc(2026, 10, 25, 0, 0), Instant.FromUtc(2026, 11, 4, 0, 0));

        var events = IcsEventMapper.Map(Calendar(ExchangeEastern, weekly), "ics1", window, Zone).Events;

        Assert.Equal([Instant.FromUtc(2026, 10, 26, 22, 0), Instant.FromUtc(2026, 11, 2, 23, 0)], events.Select(e => e.Start).Order());
    }

    [Fact]
    public void Map_TzidDefinedByVTimeZoneWithoutDaylight_UsesFixedOffset()
    {
        const string fixedZone =
            "BEGIN:VTIMEZONE\r\nTZID:Customized Time Zone\r\nBEGIN:STANDARD\r\nDTSTART:16010101T000000\r\n"
            + "TZOFFSETFROM:+0530\r\nTZOFFSETTO:+0530\r\nEND:STANDARD\r\nEND:VTIMEZONE\r\n";

        Assert.Equal(Instant.FromUtc(2026, 12, 9, 3, 30), MapCustomZoneStart(fixedZone, "20261209T090000", "20261209T100000"));
    }

    [Fact]
    public void Map_TzidDefinedByUnsupportedVTimeZone_IsSkipped()
    {
        var monthly = ExchangeEastern.Replace("FREQ=YEARLY;INTERVAL=1;BYDAY=2SU;BYMONTH=3", "FREQ=MONTHLY;BYDAY=2SU");

        var events = IcsEventMapper.Map(
            Calendar(monthly, ZonedEvent("c-1@example.com", "Customized Time Zone"), GoodEvent), "ics1", Week, Zone).Events;

        Assert.Equal("good-2@example.com", Assert.Single(events).Id);
    }

    [Fact]
    public void Map_TzidDefinedByVTimeZone_StopsRulesAtUntil()
    {
        var ended = ExchangeEastern
            .Replace("BYDAY=1SU;BYMONTH=11", "BYDAY=1SU;BYMONTH=11;UNTIL=20101107T060000Z")
            .Replace("BYDAY=2SU;BYMONTH=3", "BYDAY=2SU;BYMONTH=3;UNTIL=20100314T070000Z");

        Assert.Equal(Instant.FromUtc(2026, 7, 15, 14, 0), MapCustomZoneStart(ended, "20260715T090000", "20260715T100000"));
    }

    [Theory]
    [InlineData("20260328T090000", "20260328T100000", "2026-03-28T08:00:00Z")]
    [InlineData("20260329T090000", "20260329T100000", "2026-03-29T07:00:00Z")]
    [InlineData("20261025T090000", "20261025T100000", "2026-10-25T08:00:00Z")]
    public void Map_TzidDefinedByVTimeZone_HandlesLastWeekdayRules(string start, string end, string expected)
    {
        const string berlin =
            "BEGIN:VTIMEZONE\r\nTZID:Customized Time Zone\r\n"
            + "BEGIN:STANDARD\r\nDTSTART:16010101T030000\r\nTZOFFSETFROM:+0200\r\nTZOFFSETTO:+0100\r\n"
            + "RRULE:FREQ=YEARLY;INTERVAL=1;BYDAY=-1SU;BYMONTH=10\r\nEND:STANDARD\r\n"
            + "BEGIN:DAYLIGHT\r\nDTSTART:16010101T020000\r\nTZOFFSETFROM:+0100\r\nTZOFFSETTO:+0200\r\n"
            + "RRULE:FREQ=YEARLY;INTERVAL=1;BYDAY=-1SU;BYMONTH=3\r\nEND:DAYLIGHT\r\nEND:VTIMEZONE\r\n";

        Assert.Equal(InstantPattern.ExtendedIso.Parse(expected).Value, MapCustomZoneStart(berlin, start, end));
    }

    [Fact]
    public void Map_ReportsWhetherEveryEventWasRead()
    {
        Assert.True(IcsEventMapper.Map(Calendar(GoodEvent, CancelledEvent), "ics1", Week, Zone).Complete);
        Assert.False(IcsEventMapper.Map(Calendar(NoUidEvent, GoodEvent), "ics1", Week, Zone).Complete);
        Assert.False(IcsEventMapper.Map(Fixture("odd.ics"), "ics1", Week, Zone).Complete);
    }

    [Theory]
    [InlineData("ATTENDEE;PARTSTAT=DECLINED:mailto:Me@Example.com", "me@example.com", ShowAs.Free)]
    [InlineData("ATTENDEE;PARTSTAT=DECLINED:MAILTO:me@example.com", "ME@example.com", ShowAs.Free)]
    [InlineData("ATTENDEE;PARTSTAT=DECLINED:mailto:me@example.com", null, ShowAs.Busy)]
    [InlineData("ATTENDEE;PARTSTAT=DECLINED:mailto:guest@example.com", "me@example.com", ShowAs.Busy)]
    [InlineData("ATTENDEE;PARTSTAT=ACCEPTED:mailto:me@example.com", "me@example.com", ShowAs.Busy)]
    public void Map_OwnerDeclined_IsFree(string attendee, string? ownerEmail, ShowAs expected)
    {
        var text = Calendar(MeetingEvent("d-1@example.com", "ORGANIZER:mailto:host@example.com", attendee));

        var mapped = Assert.Single(IcsEventMapper.Map(text, "ics1", Week, Zone, ownerEmail: ownerEmail).Events);

        Assert.Equal(expected, mapped.ShowAs);
    }

    [Fact]
    public void Map_TooManyOccurrences_Throws()
    {
        var minutely = GoodEvent.Replace("DTSTART:20261210T150000Z\r\nDTEND:20261210T160000Z", "DTSTART:20261207T000000Z\r\nDTEND:20261207T000100Z\r\nRRULE:FREQ=MINUTELY");

        var error = Assert.Throws<PaddingConfigurationException>(() => IcsEventMapper.Map(Calendar(minutely), "ics1", Week, Zone));

        Assert.Contains("5000", error.Message);
    }

    [Fact]
    public void Map_FloatingEventAfterWindow_DoesNotHideLaterSortedEventsInWindow()
    {
        const string floatingAfterWindow =
            "BEGIN:VEVENT\r\nUID:float-2@example.com\r\nDTSTAMP:20261101T000000Z\r\nDTSTART:20261213T200000\r\nDTEND:20261213T210000\r\nEND:VEVENT\r\n";
        const string utcInWindow =
            "BEGIN:VEVENT\r\nUID:late-2@example.com\r\nDTSTAMP:20261101T000000Z\r\nDTSTART:20261213T220000Z\r\nDTEND:20261213T230000Z\r\nEND:VEVENT\r\n";

        var events = IcsEventMapper.Map(Calendar(floatingAfterWindow, utcInWindow), "ics1", Week, Zone).Events;

        Assert.Equal("late-2@example.com", Assert.Single(events).Id);
    }

    [Fact]
    public void Map_FoldedUid_IsRead()
    {
        const string folded =
            "BEGIN:VEVENT\r\nUID:folded-2@exa\r\n mple.com\r\nDTSTAMP:20261101T000000Z\r\nDTSTART:20261210T150000Z\r\nDTEND:20261210T160000Z\r\nEND:VEVENT\r\n";

        var read = IcsEventMapper.Map(Calendar(folded, GoodEvent), "ics1", Week, Zone);

        Assert.Equal(["folded-2@example.com", "good-2@example.com"], read.Events.Select(e => e.Id).Order());
        Assert.True(read.Complete);
    }

    [Fact]
    public void Map_SameUidOnTwoEvents_KeepsBothWithStartInId()
    {
        var second = GoodEvent.Replace("20261210T150000Z", "20261211T150000Z").Replace("20261210T160000Z", "20261211T160000Z");

        var events = IcsEventMapper.Map(Calendar(GoodEvent, second), "ics1", Week, Zone).Events;

        Assert.Equal(
            ["good-2@example.com|2026-12-10T15:00:00Z", "good-2@example.com|2026-12-11T15:00:00Z"],
            events.Select(e => e.Id).Order());
    }

    [Fact]
    public void Map_FloatingEventInSpringForwardGap_KeepsItsLength()
    {
        const string gap =
            "BEGIN:VEVENT\r\nUID:gap-1@example.com\r\nDTSTAMP:20261101T000000Z\r\nDTSTART:20270314T023000\r\nDTEND:20270314T033000\r\nEND:VEVENT\r\n";
        var window = new Interval(Instant.FromUtc(2027, 3, 13, 0, 0), Instant.FromUtc(2027, 3, 15, 0, 0));

        var mapped = Assert.Single(IcsEventMapper.Map(Calendar(gap), "ics1", window, Zone).Events);

        Assert.Equal(Instant.FromUtc(2027, 3, 14, 8, 30), mapped.Start);
        Assert.Equal(Instant.FromUtc(2027, 3, 14, 9, 30), mapped.End);
    }

    internal const string SeriesWithUnknownZoneOverride =
        "BEGIN:VEVENT\r\nUID:series-9@example.com\r\nDTSTAMP:20261101T000000Z\r\nDTSTART:20261202T150000Z\r\nDTEND:20261202T160000Z\r\n"
        + "RRULE:FREQ=WEEKLY;COUNT=4\r\nEND:VEVENT\r\n"
        + "BEGIN:VEVENT\r\nUID:series-9@example.com\r\nDTSTAMP:20261101T000000Z\r\nRECURRENCE-ID:20261209T150000Z\r\n"
        + "DTSTART;TZID=\"(UTC-05:00) Eastern Time (US & Canada)\":20261210T090000\r\n"
        + "DTEND;TZID=\"(UTC-05:00) Eastern Time (US & Canada)\":20261210T100000\r\nEND:VEVENT\r\n";

    [Fact]
    public void Map_OverrideInUnknownTimeZone_IsSkippedAndReadIsIncomplete()
    {
        var read = IcsEventMapper.Map(Calendar(SeriesWithUnknownZoneOverride, GoodEvent), "ics1", Week, Zone);

        Assert.False(read.Complete);
        Assert.Contains(read.Events, e => e.Id == "good-2@example.com");
        Assert.Contains(read.Events, e => e.Id.StartsWith("series-9@example.com", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("BEGIN:VEVENT\r\nDTSTAMP:20261101T000000Z\r\nDTSTART:20261202T150000Z\r\nDTEND:20261202T160000Z\r\nEND:VEVENT\r\n")]
    [InlineData("BEGIN:VEVENT\r\nUID:z-2@example.com\r\nDTSTAMP:20261101T000000Z\r\nDTSTART;TZID=Nonsense/Zone:20261202T090000\r\nDTEND;TZID=Nonsense/Zone:20261202T100000\r\nEND:VEVENT\r\n")]
    public void Map_UnreadableEventBeforeWindow_KeepsReadComplete(string lastWeek)
    {
        var read = IcsEventMapper.Map(Calendar(lastWeek, GoodEvent), "ics1", Week, Zone);

        Assert.True(read.Complete);
        Assert.Equal("good-2@example.com", Assert.Single(read.Events).Id);
    }

    [Fact]
    public void Map_UnreadableEventOverlappingWindowStart_MakesReadIncomplete()
    {
        var noUid = NoUidEvent.Replace("20261209T150000Z", "20261206T230000Z").Replace("20261209T160000Z", "20261207T010000Z");

        Assert.False(IcsEventMapper.Map(Calendar(noUid, GoodEvent), "ics1", Week, Zone).Complete);
    }

    [Theory]
    [InlineData("UID:bad-1@example.com\r\nDTSTAMP:20261101T000000Z\r\nDTEND:20261210T160000Z\r\n")]
    [InlineData("UID:bad-1@example.com\r\nDTSTAMP:20261101T000000Z\r\nRRULE:FREQ=DAILY\r\n")]
    [InlineData("UID:bad-1@example.com\r\nDTSTAMP:20261101T000000Z\r\nDURATION:PT1H\r\n")]
    [InlineData("UID:bad-1@example.com\r\nDTSTAMP:20261101T000000Z\r\nDTSTART:\r\nDTEND:20261210T160000Z\r\n")]
    [InlineData("UID:bad-1@example.com\r\nDTSTAMP:20261101T000000Z\r\nDTSTART:20261210T150000Z\r\nDTEND:garbage\r\n")]
    [InlineData("UID:bad-1@example.com\r\nDTSTAMP:20261101T000000Z\r\nDTSTART:20261210T150000Z\r\nRECURRENCE-ID:\r\n")]
    [InlineData("UID:bad-1@example.com\r\nDTSTAMP:20261101T000000Z\r\nDTSTART;TZID=:20261210T150000\r\n")]
    public void Map_MalformedEvent_IsSkippedNotFatal(string body)
    {
        var read = IcsEventMapper.Map(Calendar("BEGIN:VEVENT\r\n" + body + "END:VEVENT\r\n", GoodEvent), "ics1", Week, Zone);

        Assert.Contains(read.Events, e => e.Id == "good-2@example.com");
        Assert.DoesNotContain(read.Events, e => e.Id.StartsWith("bad-1@example.com", StringComparison.Ordinal));
        Assert.False(read.Complete);
    }

    [Fact]
    public void Map_MalformedEventLongBeforeWindow_KeepsReadComplete()
    {
        var old = "BEGIN:VEVENT\r\nUID:bad-1@example.com\r\nDTSTAMP:20251101T000000Z\r\nDTSTART:20251110T150000Z\r\nDTEND:garbage\r\nEND:VEVENT\r\n";

        Assert.True(IcsEventMapper.Map(Calendar(old, GoodEvent), "ics1", Week, Zone).Complete);
    }

    [Fact]
    public void Map_RecurrenceWithUnreadableUntil_IsReadWithoutAnEnd()
    {
        var weekly = "BEGIN:VEVENT\r\nUID:bad-1@example.com\r\nDTSTAMP:20261101T000000Z\r\nDTSTART:20261203T150000Z\r\nDTEND:20261203T160000Z\r\n"
            + "RRULE:FREQ=WEEKLY;UNTIL=garbage\r\nEND:VEVENT\r\n";

        var read = IcsEventMapper.Map(Calendar(weekly, GoodEvent), "ics1", Week, Zone);

        Assert.True(read.Complete);
        Assert.Contains(read.Events, e => e.Id == "bad-1@example.com|2026-12-10T15:00:00Z");
    }
}
