using System.Text.Json;
using CalendarPadding.Calendars.Graph;

namespace CalendarPadding.Tests;

public sealed class GraphJsonTests
{
    private static Event ReadEvent(string json) => JsonSerializer.Deserialize(json, GraphJsonContext.Default.Event)!;

    private static EventCollectionResponse ReadPage(string json) =>
        JsonSerializer.Deserialize(json, GraphJsonContext.Default.EventCollectionResponse)!;

    [Theory]
    [InlineData("busy", FreeBusyStatus.Busy)]
    [InlineData("BUSY", FreeBusyStatus.Busy)]
    [InlineData("workingelsewhere", FreeBusyStatus.WorkingElsewhere)]
    [InlineData("oof", FreeBusyStatus.Oof)]
    [InlineData("unknown", FreeBusyStatus.Unknown)]
    public void Enum_ReadsDefinedNamesInAnyCase(string value, FreeBusyStatus expected)
    {
        Assert.Equal(expected, ReadEvent($$"""{ "showAs": "{{value}}" }""").ShowAs);
    }

    [Theory]
    [InlineData("\"1\"")]
    [InlineData("\"3\"")]
    [InlineData("\"free, busy\"")]
    [InlineData("\"free,busy\"")]
    [InlineData("\"unknownFutureValue\"")]
    [InlineData("\"\"")]
    [InlineData("\" busy\"")]
    [InlineData("3")]
    [InlineData("true")]
    [InlineData("null")]
    public void Enum_NumbersListsAndUnknownValues_AreNullAndTheRestIsRead(string value)
    {
        var e = ReadEvent($$"""{ "id": "evt-1", "showAs": {{value}}, "attendees": [ { "type": {{value}} } ] }""");

        Assert.Equal("evt-1", e.Id);
        Assert.Null(e.ShowAs);
        Assert.Null(Assert.Single(e.Attendees!).Type);
    }

    [Fact]
    public void Scalars_OfTheWrongKind_AreNullAndTheRestIsRead()
    {
        var e = ReadEvent("""
            {
              "id": "evt-1",
              "subject": 5,
              "isAllDay": "yes",
              "isOrganizer": { "value": true },
              "isCancelled": 1,
              "start": { "dateTime": 7, "timeZone": "UTC" },
              "location": { "displayName": ["Room"] },
              "categories": ["a", 1, null, true, {}]
            }
            """);

        Assert.Equal("evt-1", e.Id);
        Assert.Null(e.Subject);
        Assert.Null(e.IsAllDay);
        Assert.Null(e.IsOrganizer);
        Assert.Null(e.IsCancelled);
        Assert.Null(e.Start?.DateTime);
        Assert.Equal("UTC", e.Start?.TimeZone);
        Assert.Null(e.Location?.DisplayName);
        Assert.Equal(["a", null!, null!, null!, null!], e.Categories);
    }

    [Theory]
    [InlineData("5")]
    [InlineData("\"2026-12-08T15:00:00\"")]
    [InlineData("[]")]
    [InlineData("true")]
    public void Objects_OfTheWrongKind_AreMissingAndTheRestIsRead(string value)
    {
        var e = ReadEvent($$"""
            {
              "id": "evt-1",
              "start": {{value}},
              "end": {{value}},
              "location": {{value}},
              "attendees": {{value}},
              "categories": {{(value == "[]" ? "5" : value)}},
              "singleValueExtendedProperties": {{(value == "[]" ? "5" : value)}},
              "organizer": "x",
              "subject": "Planning"
            }
            """);

        Assert.Equal("evt-1", e.Id);
        Assert.Equal("Planning", e.Subject);
        Assert.Null(e.Start);
        Assert.Null(e.End);
        Assert.Null(e.Location);
        Assert.Null(e.Categories);
        Assert.Null(e.SingleValueExtendedProperties);
        Assert.True(e.Attendees is null || e.Attendees.Count == 0);
    }

    [Fact]
    public void AttendeesThatAreNotObjects_AreReadAsAttendeesWithoutAType()
    {
        var e = ReadEvent("""{ "attendees": [ 1, null, "x", { "type": "resource" } ] }""");

        Assert.Equal([null, null, null, AttendeeType.Resource], e.Attendees!.Select(a => a.Type));
    }

    [Fact]
    public void Page_ReadsItemsThatAreNotObjectsAsEmptyEvents()
    {
        var page = ReadPage("""{ "value": [ null, { "id": "evt-1" }, 5, "x" ] }""");

        Assert.Equal([null, "evt-1", null, null], page.Value!.Select(e => e.Id));
    }

    [Theory]
    [InlineData("""{ "value": null }""")]
    [InlineData("""{ "value": "x" }""")]
    [InlineData("""{ "value": {} }""")]
    [InlineData("{}")]
    public void Page_WithoutAnEventList_HasNoEvents(string json)
    {
        Assert.Null(ReadPage(json).Value);
    }

    [Fact]
    public void Page_ReadsNextLinkAndSkipsUnknownFields()
    {
        var page = ReadPage("""
            {
              "@odata.context": "https://graph.microsoft.com/v1.0/$metadata#Collection(event)",
              "@odata.nextLink": "https://graph.microsoft.com/v1.0/me/calendarView?$skiptoken=p2",
              "value": [ { "id": "evt-1", "body": { "contentType": "html", "content": "<p>x</p>" }, "@odata.etag": "W/x" } ]
            }
            """);

        Assert.Equal("https://graph.microsoft.com/v1.0/me/calendarView?$skiptoken=p2", page.OdataNextLink?.GetString());
        Assert.Equal("evt-1", Assert.Single(page.Value!).Id);
    }

    [Fact]
    public void Page_NextLinkOfTheWrongKind_IsKeptAsItIs()
    {
        Assert.Equal(JsonValueKind.Number, ReadPage("""{ "@odata.nextLink": 5, "value": [] }""").OdataNextLink?.ValueKind);
    }

    [Fact]
    public void PropertyNames_AreCaseSensitive()
    {
        var e = ReadEvent("""{ "Id": "evt-1", "IsAllDay": true }""");

        Assert.Null(e.Id);
        Assert.Null(e.IsAllDay);
    }

    [Fact]
    public void Body_EscapesTheSubjectLikeTheGraphSdk()
    {
        var json = JsonSerializer.Serialize(
            new BlockChangeBody { Subject = "Out \"x\" é <b>'&" }, GraphJsonContext.Default.BlockChangeBody);

        Assert.Equal("""{"subject":"Out \u0022x\u0022 \u00E9 \u003Cb\u003E\u0027\u0026"}""", json);
    }
}
