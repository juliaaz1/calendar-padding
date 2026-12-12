using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using CalendarPadding.Calendars.Graph;

namespace CalendarPadding.Calendars.Google;

public sealed class GoogleEventsPage
{
    [JsonConverter(typeof(LenientObjectListConverter<GoogleEvent>))]
    public List<GoogleEvent>? Items { get; set; }

    public string? NextPageToken { get; set; }
}

public sealed class GoogleEvent
{
    public string? Id { get; set; }
    public string? Summary { get; set; }
    public string? Location { get; set; }
    public string? Status { get; set; }
    public string? Transparency { get; set; }

    [JsonConverter(typeof(LenientObjectConverter<GoogleEventTime>))]
    public GoogleEventTime? Start { get; set; }

    [JsonConverter(typeof(LenientObjectConverter<GoogleEventTime>))]
    public GoogleEventTime? End { get; set; }

    [JsonConverter(typeof(LenientObjectConverter<GooglePerson>))]
    public GooglePerson? Organizer { get; set; }

    [JsonConverter(typeof(LenientObjectListConverter<GooglePerson>))]
    public List<GooglePerson>? Attendees { get; set; }
}

public sealed class GoogleEventTime
{
    public string? Date { get; set; }
    public string? DateTime { get; set; }
    public string? TimeZone { get; set; }
}

public sealed class GooglePerson
{
    public bool? Self { get; set; }
    public string? ResponseStatus { get; set; }
    public bool? Resource { get; set; }
}

public sealed class GoogleApiErrorBody
{
    [JsonConverter(typeof(LenientObjectConverter<GoogleApiErrorDetail>))]
    public GoogleApiErrorDetail? Error { get; set; }
}

public sealed class GoogleApiErrorDetail
{
    public string? Status { get; set; }

    [JsonConverter(typeof(LenientObjectListConverter<GoogleApiErrorItem>))]
    public List<GoogleApiErrorItem>? Errors { get; set; }
}

public sealed class GoogleApiErrorItem
{
    public string? Reason { get; set; }
}

// The saved sign-in of a Google calendar, and the token endpoint's answer. The field names are those of the saved sign-in
// files of earlier versions.
public sealed class GoogleToken
{
    [JsonPropertyName(GoogleConstants.AccessTokenField)]
    public string? AccessToken { get; set; }

    [JsonPropertyName(GoogleConstants.TokenTypeField)]
    public string? TokenType { get; set; }

    [JsonPropertyName(GoogleConstants.ExpiresInField)]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public long? ExpiresInSeconds { get; set; }

    [JsonPropertyName(GoogleConstants.RefreshTokenField)]
    public string? RefreshToken { get; set; }

    [JsonPropertyName(GoogleConstants.ScopeField)]
    public string? Scope { get; set; }

    [JsonPropertyName(GoogleConstants.IdTokenField)]
    public string? IdToken { get; set; }

    // Local time with its offset.
    [JsonPropertyName(GoogleConstants.IssuedField)]
    [JsonConverter(typeof(TokenTimeConverter))]
    public DateTime? Issued { get; set; }

    [JsonPropertyName(GoogleConstants.IssuedUtcField)]
    [JsonConverter(typeof(TokenTimeConverter))]
    public DateTime? IssuedUtc { get; set; }

    // When the token was issued in UTC: IssuedUtc, else Issued, else null. A time without an offset in IssuedUtc is read
    // as UTC and one in Issued as local time.
    public DateTime? IssuedAtUtc()
    {
        if (IssuedUtc is { } utc && utc != default)
        {
            return utc.Kind == DateTimeKind.Local ? utc.ToUniversalTime() : DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        }
        if (Issued is { } local && local != default)
        {
            return local.ToUniversalTime();
        }
        return null;
    }

    public void SetIssued(DateTime utc)
    {
        IssuedUtc = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        Issued = IssuedUtc.Value.ToLocalTime();
    }

    // True when there is no access token or it expires within TokenRefreshWindowMinutes of now.
    public bool NeedsRefresh(DateTime nowUtc) =>
        string.IsNullOrEmpty(AccessToken)
        || ExpiresInSeconds is not { } seconds
        || IssuedAtUtc() is not { } issued
        || issued.AddSeconds(seconds) - TimeSpan.FromMinutes(GoogleConstants.TokenRefreshWindowMinutes) <= nowUtc;

    public byte[] ToJson() => JsonSerializer.SerializeToUtf8Bytes(this, GoogleJsonContext.Default.GoogleToken);

    // Throws JsonException when the bytes are not a JSON object.
    public static GoogleToken FromJson(ReadOnlySpan<byte> json) =>
        JsonSerializer.Deserialize(json, GoogleJsonContext.Default.GoogleToken) ?? throw new JsonException();
}

public sealed class GoogleTokenError
{
    [JsonPropertyName(GoogleConstants.ErrorField)]
    public string? Error { get; set; }
}

// Reads an ISO 8601 time as a DateTime that keeps its kind, and any other value as null. Writes UTC times with Z and
// other times with their offset.
internal sealed class TokenTimeConverter : JsonConverter<DateTime?>
{
    public override DateTime? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            reader.Skip();
            return null;
        }
        return DateTime.TryParse(reader.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var value)
            ? value
            : null;
    }

    public override void Write(Utf8JsonWriter writer, DateTime? value, JsonSerializerOptions options)
    {
        if (value is { } time)
        {
            writer.WriteStringValue(time.ToString(GoogleConstants.TokenTimeFormat, CultureInfo.InvariantCulture));
        }
        else
        {
            writer.WriteNullValue();
        }
    }
}
