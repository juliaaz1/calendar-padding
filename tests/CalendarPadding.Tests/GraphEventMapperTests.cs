using System.Text.Json;
using CalendarPadding.Calendars.Graph;
using CalendarPadding.Planning;
using NodaTime;

namespace CalendarPadding.Tests;

public sealed class GraphEventMapperTests
{
    private static readonly DateTimeZone Chicago = DateTimeZoneProviders.Tzdb["America/Chicago"];
    private static readonly DateTimeZone Berlin = DateTimeZoneProviders.Tzdb["Europe/Berlin"];

    private static DateTimeTimeZone Utc(string value) => new() { DateTime = value, TimeZone = "UTC" };

    private static Event Timed(string showAs = "busy") => new()
    {
        Id = "e1",
        Subject = "Sample",
        Start = Utc("2026-12-08T15:00:00.0000000"),
        End = Utc("2026-12-08T16:30:00.0000000"),
        IsAllDay = false,
        IsCancelled = false,
        ShowAs = Enum.Parse<FreeBusyStatus>(showAs, true),
        Categories = ["One", "Two"],
        Location = new Location { DisplayName = "Room" }
    };

    [Fact]
    public void Map_TimedEvent_UsesUtcInstants()
    {
        var mapped = GraphEventMapper.Map(Timed(), "work", Chicago)!;

        Assert.Equal(Instant.FromUtc(2026, 12, 8, 15, 0), mapped.Start);
        Assert.Equal(Instant.FromUtc(2026, 12, 8, 16, 30), mapped.End);
        Assert.False(mapped.IsAllDay);
        Assert.Equal("work", mapped.CalendarKey);
        Assert.Equal("e1", mapped.Id);
        Assert.Equal("Sample", mapped.Title);
        Assert.Equal("Room", mapped.Location);
        Assert.Equal(["One", "Two"], mapped.Categories);
        Assert.Null(mapped.Tag);
    }

    [Theory]
    [InlineData("free", ShowAs.Free)]
    [InlineData("tentative", ShowAs.Tentative)]
    [InlineData("busy", ShowAs.Busy)]
    [InlineData("oof", ShowAs.OutOfOffice)]
    [InlineData("workingElsewhere", ShowAs.WorkingElsewhere)]
    [InlineData("unknown", ShowAs.Unknown)]
    public void Map_ShowAsValues_AllMapped(string graph, ShowAs expected)
    {
        Assert.Equal(expected, GraphEventMapper.Map(Timed(graph), "work", Chicago)!.ShowAs);
    }

    [Fact]
    public void Map_MissingShowAs_IsUnknown()
    {
        var e = Timed();
        e.ShowAs = null;

        Assert.Equal(ShowAs.Unknown, GraphEventMapper.Map(e, "work", Chicago)!.ShowAs);
    }

    [Fact]
    public void Read_CancelledEvent_IsSkipped()
    {
        var e = Timed();
        e.IsCancelled = true;

        Assert.Null(GraphEventMapper.Map(e, "work", Chicago));
    }

    [Fact]
    public void Map_MissingStartOrEnd_ReturnsNull()
    {
        var noStart = Timed();
        noStart.Start = null;
        var badEnd = Timed();
        badEnd.End = Utc("not a date");

        Assert.Null(GraphEventMapper.Map(noStart, "work", Chicago));
        Assert.Null(GraphEventMapper.Map(badEnd, "work", Chicago));
    }

    [Theory]
    [InlineData("Pacific Standard Time", "UTC")]
    [InlineData("UTC", "W. Europe Standard Time")]
    public void Map_TimeInAnotherZone_ReturnsNull(string startZone, string endZone)
    {
        var e = Timed();
        e.Start = new DateTimeTimeZone { DateTime = "2026-12-08T07:00:00.0000000", TimeZone = startZone };
        e.End = new DateTimeTimeZone { DateTime = "2026-12-08T16:30:00.0000000", TimeZone = endZone };

        Assert.Null(GraphEventMapper.Map(e, "work", Chicago));
    }

    [Theory]
    [InlineData("utc")]
    [InlineData(null)]
    public void Map_UtcOrNoZone_IsReadAsUtc(string? zone)
    {
        var e = Timed();
        e.Start = new DateTimeTimeZone { DateTime = "2026-12-08T15:00:00.0000000", TimeZone = zone };

        Assert.Equal(Instant.FromUtc(2026, 12, 8, 15, 0), GraphEventMapper.Map(e, "work", Chicago)!.Start);
    }

    [Fact]
    public void Map_TaggedBlock_HasTag()
    {
        var e = Timed();
        e.SingleValueExtendedProperties =
        [
            new SingleValueLegacyExtendedProperty { Id = Constants.BlockPropertyId, Value = "v1|after|work|src-9" }
        ];

        var tag = GraphEventMapper.Map(e, "work", Chicago)!.Tag;

        Assert.Equal(new BlockTag("work", "src-9", BlockSide.After), tag);
    }

    [Fact]
    public void Map_OwnerProperty_IsRead()
    {
        var e = Timed();
        e.SingleValueExtendedProperties =
        [
            new SingleValueLegacyExtendedProperty { Id = Constants.BlockPropertyId, Value = "v1|after|work|src-9" },
            new SingleValueLegacyExtendedProperty { Id = Constants.OwnerPropertyId.ToLowerInvariant(), Value = "e1" }
        ];

        var mapped = GraphEventMapper.Map(e, "work", Chicago)!;

        Assert.Equal("e1", mapped.OwnerId);
        Assert.Null(GraphEventMapper.Map(Timed(), "work", Chicago)!.OwnerId);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(null, true)]
    [InlineData(false, false)]
    public void Map_TaggedEventNotOrganizedByOwner_IsForeign(bool? isOrganizer, bool hasTag)
    {
        var e = Timed();
        e.IsOrganizer = isOrganizer;
        e.SingleValueExtendedProperties =
        [
            new SingleValueLegacyExtendedProperty { Id = Constants.BlockPropertyId, Value = "v1|after|work|src-9" }
        ];

        var mapped = GraphEventMapper.Map(e, "work", Chicago)!;

        Assert.Equal(hasTag, mapped.Tag is not null);
    }

    private static Attendee Attendee(AttendeeType? type) => new() { Type = type };

    [Theory]
    [InlineData(true, new[] { AttendeeType.Required }, true)]
    [InlineData(true, new[] { AttendeeType.Optional }, true)]
    [InlineData(true, new[] { AttendeeType.Resource }, false)]
    [InlineData(true, new[] { AttendeeType.Resource, AttendeeType.Optional }, true)]
    [InlineData(true, new AttendeeType[0], false)]
    [InlineData(null, new[] { AttendeeType.Required }, true)]
    [InlineData(null, new AttendeeType[0], false)]
    [InlineData(false, new AttendeeType[0], true)]
    [InlineData(false, new[] { AttendeeType.Resource }, true)]
    public void Map_IsMeeting(bool? isOrganizer, AttendeeType[] types, bool expected)
    {
        var e = Timed();
        e.IsOrganizer = isOrganizer;
        e.Attendees = types.Select(t => Attendee(t)).ToList();

        Assert.Equal(expected, GraphEventMapper.Map(e, "work", Chicago)!.IsMeeting);
    }

    [Fact]
    public void Map_OrganizerWithoutAttendeeList_IsNotMeeting()
    {
        var e = Timed();
        e.IsOrganizer = true;
        e.Attendees = null;

        Assert.False(GraphEventMapper.Map(e, "work", Chicago)!.IsMeeting);
    }

    [Fact]
    public void Map_AttendeeWithoutType_CountsAsPerson()
    {
        var e = Timed();
        e.IsOrganizer = true;
        e.Attendees = [Attendee(null)];

        Assert.True(GraphEventMapper.Map(e, "work", Chicago)!.IsMeeting);
    }

    [Fact]
    public void Map_Meeting_KeepsNoAttendeeDetails()
    {
        var e = JsonSerializer.Deserialize(
            """
            {
              "id": "e1",
              "start": { "dateTime": "2026-12-08T15:00:00", "timeZone": "UTC" },
              "end": { "dateTime": "2026-12-08T16:00:00", "timeZone": "UTC" },
              "isOrganizer": true,
              "attendees": [ { "type": "required", "emailAddress": { "name": "Sample Person", "address": "person@example.com" } } ]
            }
            """,
            GraphJsonContext.Default.Event)!;

        var mapped = GraphEventMapper.Map(e, "work", Chicago)!;
        var text = mapped.ToString();

        Assert.True(mapped.IsMeeting);
        Assert.DoesNotContain("Sample Person", text);
        Assert.DoesNotContain("person@example.com", text);
    }

    [Fact]
    public void Map_UnparseableTag_IsNull()
    {
        var e = Timed();
        e.SingleValueExtendedProperties =
        [
            new SingleValueLegacyExtendedProperty { Id = Constants.BlockPropertyId, Value = "garbage" }
        ];

        Assert.Null(GraphEventMapper.Map(e, "work", Chicago)!.Tag);
    }

    [Fact]
    public void Map_AllDayEventWestOfUtc_MapsToLocalDate()
    {
        var e = Timed();
        e.IsAllDay = true;
        e.Start = Utc("2026-12-08T06:00:00.0000000");
        e.End = Utc("2026-12-09T06:00:00.0000000");

        var mapped = GraphEventMapper.Map(e, "work", Chicago)!;

        Assert.True(mapped.IsAllDay);
        Assert.Equal(new LocalDate(2026, 12, 8).AtStartOfDayInZone(Chicago).ToInstant(), mapped.Start);
        Assert.Equal(new LocalDate(2026, 12, 9).AtStartOfDayInZone(Chicago).ToInstant(), mapped.End);
    }

    [Fact]
    public void Read_AllDayEventEastOfUtc_MapsToLocalDate()
    {
        var e = Timed();
        e.IsAllDay = true;
        e.Start = Utc("2026-12-07T23:00:00.0000000");
        e.End = Utc("2026-12-08T23:00:00.0000000");

        var mapped = GraphEventMapper.Map(e, "work", Berlin)!;

        Assert.Equal(new LocalDate(2026, 12, 8).AtStartOfDayInZone(Berlin).ToInstant(), mapped.Start);
        Assert.Equal(new LocalDate(2026, 12, 9).AtStartOfDayInZone(Berlin).ToInstant(), mapped.End);
    }

    [Theory]
    [InlineData("Pacific/Auckland", "2026-12-08T00:00:00.0000000", "2026-12-09T00:00:00.0000000")]
    [InlineData("Pacific/Auckland", "2026-12-07T11:00:00.0000000", "2026-12-08T11:00:00.0000000")]
    [InlineData("Pacific/Fiji", "2026-12-08T00:00:00.0000000", "2026-12-09T00:00:00.0000000")]
    [InlineData("Pacific/Fiji", "2026-12-07T12:00:00.0000000", "2026-12-08T12:00:00.0000000")]
    [InlineData("America/Chicago", "2026-12-08T00:00:00.0000000", "2026-12-09T00:00:00.0000000")]
    [InlineData("Europe/Berlin", "2026-12-08T00:00:00.0000000", "2026-12-09T00:00:00.0000000")]
    public void Map_AllDayEvent_MidnightUtcOrLocalMidnight_MapsToLocalDate(string zoneId, string start, string end)
    {
        var zone = DateTimeZoneProviders.Tzdb[zoneId];
        var e = Timed();
        e.IsAllDay = true;
        e.Start = Utc(start);
        e.End = Utc(end);

        var mapped = GraphEventMapper.Map(e, "work", zone)!;

        Assert.Equal(new LocalDate(2026, 12, 8).AtStartOfDayInZone(zone).ToInstant(), mapped.Start);
        Assert.Equal(new LocalDate(2026, 12, 9).AtStartOfDayInZone(zone).ToInstant(), mapped.End);
    }
}
