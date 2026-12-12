using System.Text.Json.Serialization;
using CalendarPadding.Calendars.Graph;

namespace CalendarPadding.Calendars.Google;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    Converters = [typeof(LenientStringConverter), typeof(LenientBoolConverter)])]
[JsonSerializable(typeof(GoogleEventsPage))]
[JsonSerializable(typeof(GoogleEvent))]
[JsonSerializable(typeof(GoogleEventTime))]
[JsonSerializable(typeof(GooglePerson))]
[JsonSerializable(typeof(GoogleApiErrorBody))]
[JsonSerializable(typeof(GoogleApiErrorDetail))]
[JsonSerializable(typeof(GoogleApiErrorItem))]
[JsonSerializable(typeof(GoogleToken))]
[JsonSerializable(typeof(GoogleTokenError))]
internal sealed partial class GoogleJsonContext : JsonSerializerContext;
