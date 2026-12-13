using System.Text.Json;
using System.Text.Json.Serialization;

namespace CalendarPadding.Calendars.Graph;

public enum FreeBusyStatus
{
    Unknown,
    Free,
    Tentative,
    Busy,
    Oof,
    WorkingElsewhere
}

public enum AttendeeType
{
    Required,
    Optional,
    Resource
}

public sealed class Event
{
    public string? Id { get; set; }
    public string? Subject { get; set; }

    [JsonConverter(typeof(LenientObjectConverter<DateTimeTimeZone>))]
    public DateTimeTimeZone? Start { get; set; }

    [JsonConverter(typeof(LenientObjectConverter<DateTimeTimeZone>))]
    public DateTimeTimeZone? End { get; set; }

    public bool? IsAllDay { get; set; }
    public FreeBusyStatus? ShowAs { get; set; }

    [JsonConverter(typeof(LenientStringListConverter))]
    public List<string>? Categories { get; set; }

    [JsonConverter(typeof(LenientObjectConverter<Location>))]
    public Location? Location { get; set; }

    public bool? IsCancelled { get; set; }
    public bool? IsOrganizer { get; set; }

    [JsonConverter(typeof(LenientObjectListConverter<Attendee>))]
    public List<Attendee>? Attendees { get; set; }

    [JsonConverter(typeof(LenientObjectListConverter<SingleValueLegacyExtendedProperty>))]
    public List<SingleValueLegacyExtendedProperty>? SingleValueExtendedProperties { get; set; }
}

public sealed class DateTimeTimeZone
{
    public string? DateTime { get; set; }
    public string? TimeZone { get; set; }
}

public sealed class Location
{
    public string? DisplayName { get; set; }
}

public sealed class Attendee
{
    public AttendeeType? Type { get; set; }
}

public sealed class SingleValueLegacyExtendedProperty
{
    public string? Id { get; set; }
    public string? Value { get; set; }
}

public sealed class EventCollectionResponse
{
    [JsonPropertyName(Constants.GraphNextLinkField)]
    public JsonElement? OdataNextLink { get; set; }

    [JsonConverter(typeof(LenientObjectListConverter<Event>))]
    public List<Event>? Value { get; set; }
}

// The body of a new block. Fields are declared in the order they are written.
public sealed class NewBlockBody
{
    [JsonPropertyName(Constants.GraphODataTypeField)]
    public string ODataType { get; set; } = Constants.GraphEventODataType;

    public List<string>? Categories { get; set; }
    public DateTimeTimeZone? End { get; set; }
    public bool IsReminderOn { get; set; }
    public string? Sensitivity { get; set; }
    public string? ShowAs { get; set; }
    public List<SingleValueLegacyExtendedProperty>? SingleValueExtendedProperties { get; set; }
    public DateTimeTimeZone? Start { get; set; }
    public string? Subject { get; set; }
}

// The PATCH body for a moved or renamed block.
public sealed class BlockChangeBody
{
    public DateTimeTimeZone? End { get; set; }
    public string? ShowAs { get; set; }
    public DateTimeTimeZone? Start { get; set; }
    public string? Subject { get; set; }
}

// The PATCH body that stamps a block with its owner.
public sealed class OwnerStampBody
{
    public List<SingleValueLegacyExtendedProperty>? SingleValueExtendedProperties { get; set; }
}

public sealed class ODataErrorBody
{
    [JsonConverter(typeof(LenientObjectConverter<MainError>))]
    public MainError? Error { get; set; }
}

public sealed class MainError
{
    public string? Code { get; set; }
    public string? Message { get; set; }
}
