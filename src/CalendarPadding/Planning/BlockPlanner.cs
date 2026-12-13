using CalendarPadding.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NodaTime;

namespace CalendarPadding.Planning;

public static class BlockPlanner
{
    private sealed record Occupied(string CalendarKey, string EventId, Instant Start, Instant End);

    private sealed record Candidate(CalendarEvent Source, BlockSide Side, Instant Start, Instant End, string Subject)
    {
        public BlockTag Tag { get; } = BlockTag.For(Source.CalendarKey, Source.Id, Side);
    }

    public static IReadOnlyList<PlannedBlock> Plan(IReadOnlyList<CalendarEvent> events, PaddingSettings settings) =>
        Plan(events, settings, new Interval(null, null), NullLogger.Instance);

    public static IReadOnlyList<PlannedBlock> Plan(
        IReadOnlyList<CalendarEvent> events, PaddingSettings settings, Interval window, ILogger logger) =>
        Plan(events, settings, window, Instant.MinValue, logger);

    public static IReadOnlyList<PlannedBlock> Plan(
        IReadOnlyList<CalendarEvent> events, PaddingSettings settings, Interval window, Instant now, ILogger logger) =>
        Plan(events, settings, window, now, new KeepFreeNoRoomLog(), logger);

    public static IReadOnlyList<PlannedBlock> Plan(
        IReadOnlyList<CalendarEvent> events,
        PaddingSettings settings,
        Interval window,
        Instant now,
        KeepFreeNoRoomLog noRoomLog,
        ILogger logger)
    {
        var untagged = events
            .Where(e => e.Tag is null && e.End > e.Start)
            .GroupBy(e => (e.CalendarKey, e.Id))
            .Select(g => g.First())
            .ToList();
        var occupiedEvents = untagged.Where(e => IsOccupied(e, settings)).ToList();
        var occupied = occupiedEvents.Select(e => new Occupied(e.CalendarKey, e.Id, e.Start, e.End)).ToList();
        var workEvents = occupiedEvents.Where(e => e.CalendarKey == Constants.WorkCalendarKey).ToList();
        var sources = untagged.Where(e => !IsUntaggedBlock(e, settings)).ToList();

        var mirrors = occupiedEvents
            .Where(e => e.CalendarKey != Constants.WorkCalendarKey
                && !IsUntaggedBlock(e, settings)
                && !workEvents.Any(w => Covers(w, e)))
            .Select(e => new PlannedBlock(
                BlockTag.For(e.CalendarKey, e.Id, BlockSide.Mirror), e.Start, e.End, settings.MirrorSubject))
            .ToList();

        var accepted = new List<PlannedBlock>();
        foreach (var candidate in Candidates(sources, settings)
                     .OrderBy(c => c.Start)
                     .ThenBy(c => c.End)
                     .ThenBy(c => c.Tag.Format(), StringComparer.Ordinal))
        {
            var block = Trim(candidate, occupied, accepted);
            if (block is not null)
            {
                accepted.Add(block);
            }
        }

        var busy = workEvents
            .Select(e => new Interval(e.Start, e.End))
            .Concat(mirrors.Concat(accepted).Select(b => new Interval(b.Start, b.End)))
            .ToList();
        var keepFree = KeepFreePlanner.Plan(events, busy, settings, window, now, noRoomLog, logger);

        IReadOnlyList<PlannedBlock> dayFull = [];
        if (settings.DailyLimit is not null)
        {
            var busyOrKept = busy.Concat(keepFree.Select(b => new Interval(b.Start, b.End))).ToList();
            dayFull = DailyLimitPlanner.Plan(sources, busyOrKept, settings, window, logger);
        }

        return mirrors
            .Concat(accepted)
            .Concat(keepFree)
            .Concat(dayFull)
            .OrderBy(b => b.Start)
            .ThenBy(b => b.End)
            .ThenBy(b => b.Tag.Format(), StringComparer.Ordinal)
            .ToList();
    }

    internal static bool IsUntaggedBlock(CalendarEvent e, PaddingSettings settings) =>
        e.Tag is null
        && !e.IsMeeting
        && IsBlockSubject(e.Title, settings)
        && HasBlockCategory(e, settings);

    // True for a tagged event that is not a meeting and whose owner is its own ID, or that has no owner, a block subject and
    // the block category.
    internal static bool IsOwnBlock(CalendarEvent e, PaddingSettings settings) =>
        e.Tag is not null
        && !e.IsMeeting
        && (e.OwnerId is null
            ? IsBlockSubject(e.Title, settings) && HasBlockCategory(e, settings)
            : string.Equals(e.OwnerId, e.Id, StringComparison.Ordinal));

    private static bool HasBlockCategory(CalendarEvent e, PaddingSettings settings) =>
        e.Categories.Any(c => c.Equals(settings.BlockCategory, StringComparison.OrdinalIgnoreCase));

    internal static bool IsBlockSubject(string? title, PaddingSettings settings) =>
        title is not null
        && (title == settings.DefaultLabel
            || title == settings.MirrorSubject
            || title == settings.DailyLimit?.Label
            || settings.KeepFree.Any(k => title == k.Label)
            || settings.Rules.Any(r => title == r.LabelBefore || title == r.LabelAfter));

    private static bool Covers(CalendarEvent outer, CalendarEvent inner) =>
        outer.Start <= inner.Start && outer.End >= inner.End;

    private static bool IsOccupied(CalendarEvent e, PaddingSettings settings) =>
        e.ShowAs is ShowAs.Busy or ShowAs.OutOfOffice || settings.PadShowAs.Contains(e.ShowAs);

    private static IEnumerable<Candidate> Candidates(IEnumerable<CalendarEvent> events, PaddingSettings settings)
    {
        foreach (var e in events)
        {
            var padding = PaddingResolver.Resolve(e, settings);
            if (padding is null)
            {
                continue;
            }
            if (padding.BeforeMinutes > 0)
            {
                yield return new Candidate(
                    e, BlockSide.Before, e.Start - Duration.FromMinutes(padding.BeforeMinutes), e.Start, padding.BeforeLabel);
            }
            if (padding.AfterMinutes > 0)
            {
                yield return new Candidate(
                    e, BlockSide.After, e.End, e.End + Duration.FromMinutes(padding.AfterMinutes), padding.AfterLabel);
            }
        }
    }

    private static PlannedBlock? Trim(Candidate c, List<Occupied> occupied, List<PlannedBlock> accepted)
    {
        var blocking = occupied
            .Where(o => o.CalendarKey != c.Source.CalendarKey || o.EventId != c.Source.Id)
            .Select(o => (o.Start, o.End))
            .Concat(accepted.Select(b => (b.Start, b.End)))
            .Where(i => i.Start < c.End && i.End > c.Start)
            .ToList();

        var start = c.Start;
        var end = c.End;
        if (c.Side == BlockSide.Before && blocking.Count > 0)
        {
            start = Instant.Min(blocking.Max(i => i.End), c.End);
        }
        else if (c.Side == BlockSide.After && blocking.Count > 0)
        {
            end = Instant.Max(blocking.Min(i => i.Start), c.Start);
        }

        return start < end ? new PlannedBlock(c.Tag, start, end, c.Subject) : null;
    }
}
