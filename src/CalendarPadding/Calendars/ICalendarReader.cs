using CalendarPadding.Planning;
using NodaTime;

namespace CalendarPadding.Calendars;

// Fresh is false for events given again from an earlier read.
public sealed record CalendarRead(IReadOnlyList<CalendarEvent> Events, bool Complete, bool Fresh = true);

public interface ICalendarReader
{
    string Key { get; }

    Task<CalendarRead> ReadAsync(Interval window, CancellationToken ct);
}

public interface IWorkCalendar : ICalendarReader
{
    Task CreateBlockAsync(PlannedBlock block, CancellationToken ct);

    Task UpdateBlockAsync(string eventId, PlannedBlock block, CancellationToken ct);

    Task DeleteBlockAsync(string eventId, CancellationToken ct);

    // Stamps the block with its own ID as its owner.
    Task MarkOwnAsync(string eventId, CancellationToken ct);

    // The blocks with this tag that overlap window. Complete is false when some of them could not be read.
    Task<CalendarRead> FindBlocksAsync(BlockTag tag, Interval window, CancellationToken ct);
}
