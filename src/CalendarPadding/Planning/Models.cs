using System.Security.Cryptography;
using System.Text;
using NodaTime;

namespace CalendarPadding.Planning;

public enum ShowAs
{
    Free,
    Tentative,
    Busy,
    OutOfOffice,
    WorkingElsewhere,
    Unknown
}

public enum BlockSide
{
    Before,
    After,
    Mirror,
    DayFull,
    KeepFree
}

public sealed record BlockTag(string SourceCalendarKey, string SourceIdHash, BlockSide Side)
{
    private const int PartCount = 4;

    public static BlockTag For(string sourceCalendarKey, string sourceEventId, BlockSide side) =>
        new(sourceCalendarKey, HashSourceId(sourceEventId), side);

    public static string HashSourceId(string sourceEventId) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sourceEventId)))
            .ToLowerInvariant()[..Constants.BlockTagHashChars];

    public string Format() =>
        string.Join(
            Constants.BlockTagSeparator,
            Constants.BlockTagVersion,
            Side.ToString().ToLowerInvariant(),
            SourceCalendarKey,
            SourceIdHash);

    public static BlockTag? TryParse(string? value)
    {
        var parts = value?.Split(Constants.BlockTagSeparator, PartCount);
        if (parts is not { Length: PartCount }
            || parts[0] != Constants.BlockTagVersion
            || parts[2].Length == 0
            || parts[3].Length == 0
            || !Enum.GetNames<BlockSide>().Any(n => n.Equals(parts[1], StringComparison.OrdinalIgnoreCase))
            || !Enum.TryParse<BlockSide>(parts[1], true, out var side))
        {
            return null;
        }
        return new BlockTag(parts[2], parts[3], side);
    }
}

// OwnerId is the event ID stamped on a block by the app that created it, or null when it has none.
public sealed record CalendarEvent(
    string CalendarKey,
    string Id,
    Instant Start,
    Instant End,
    bool IsAllDay,
    ShowAs ShowAs,
    string? Title,
    IReadOnlyList<string> Categories,
    string? Location,
    BlockTag? Tag,
    bool IsMeeting = false,
    string? OwnerId = null);

public sealed record Padding(int BeforeMinutes, int AfterMinutes, string BeforeLabel, string AfterLabel);

public sealed record PlannedBlock(BlockTag Tag, Instant Start, Instant End, string Subject);
