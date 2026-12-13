using System.Text.Json.Serialization;
using CalendarPadding.Settings;

namespace CalendarPadding.Window;

// A message from the page. Only the fields its type uses are read.
internal sealed class BridgeRequest
{
    public long? Id { get; set; }
    public string? Type { get; set; }
    // The nonce the page was served with.
    public string? Nonce { get; set; }
    public string? Key { get; set; }
    public SettingsDocument? Document { get; set; }
    // UTC ticks as text, as the open, save and startFromDefaults replies gave them.
    public string? ExpectedLastWrite { get; set; }
    public bool? Enabled { get; set; }
    public bool? Dirty { get; set; }
    public string? Secret { get; set; }
}

// The answer to one request. Fields a type doesn't use are left out.
internal sealed class BridgeReply
{
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public long? Id { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public bool Ok { get; set; }
    public string? Error { get; set; }
    public string? Type { get; set; }

    public SettingsDocument? Document { get; set; }
    public List<FieldError>? Errors { get; set; }
    public bool? HasOwnComments { get; set; }
    public bool? Exists { get; set; }
    public string? LastWrite { get; set; }
    public FilePaths? Paths { get; set; }
    public bool? GoogleSecretSaved { get; set; }
    // Where the Microsoft app ID comes from: settings, environment or missing.
    public string? MicrosoftAppId { get; set; }
    // The connection values set by environment variables on this computer.
    public List<EnvironmentValue>? ConnectionEnvironment { get; set; }
    public bool? Saved { get; set; }
    // True when Start from the defaults stopped a running service.
    public bool? Stopped { get; set; }
    public bool? ChangedOnDisk { get; set; }

    public string? State { get; set; }
    public string? LastCheckUtc { get; set; }
    public bool? LastCheckOk { get; set; }
    public string? LastCheckError { get; set; }
    public string? SettingsError { get; set; }
    // True when the last check failed only on sign-ins that were made again after it.
    public bool? SignedInSinceCheck { get; set; }
    // True when the settings error is older than the saved settings, and the saved settings have no errors the window finds.
    // LastCheckOk, LastCheckError and SettingsError are then left out.
    public bool? SettingsSavedSinceCheck { get; set; }
    public int? Created { get; set; }
    public int? Updated { get; set; }
    public int? Deleted { get; set; }
    public int? PollMinutes { get; set; }
    public string[]? NeedsSignIn { get; set; }
    public bool? Stale { get; set; }
    // True when Run in the background is on for this copy and the service isn't running, except for a minute after a start from
    // this window replied that it was still starting.
    public bool? BackgroundOn { get; set; }
    public string? FolderError { get; set; }
    public string? DataFolder { get; set; }

    public bool? Cancelled { get; set; }
    public IReadOnlyList<CalendarSignIn>? Calendars { get; set; }
    public int? Count { get; set; }
    public bool? SomeMayRemain { get; set; }

    public bool? Available { get; set; }
    // True when Start and Stop can be used from this window.
    public bool? StartAvailable { get; set; }
    public string? Reason { get; set; }
    public bool? Enabled { get; set; }
    public bool? EnabledHere { get; set; }
    public string? OtherPath { get; set; }
    public bool? Running { get; set; }

    public IReadOnlyList<TimeZoneEntry>? Zones { get; set; }
}

internal sealed record FieldError(string Path, string Message);

internal sealed record FilePaths(string SettingsFile, string DataFolder);

// SavedAtUtc is when the saved sign-in was last renewed, when known. It is not sent to the page.
internal sealed record CalendarSignIn(string Key, string Kind, string State, [property: JsonIgnore] DateTime? SavedAtUtc = null);

// Value is left out for the Google client secret.
internal sealed record EnvironmentValue(string Field, string Variable, string? Value);

internal sealed record TimeZoneEntry(string Id, string City, string Offset);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(BridgeRequest))]
[JsonSerializable(typeof(BridgeReply))]
internal sealed partial class BridgeJsonContext : JsonSerializerContext;
