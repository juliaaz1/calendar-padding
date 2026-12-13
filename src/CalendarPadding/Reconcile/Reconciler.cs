using CalendarPadding.Planning;
using NodaTime;

namespace CalendarPadding.Reconcile;

// NeedsOwner is true for a block that has no owner stamp yet.
public sealed record ExistingBlock(string EventId, BlockTag Tag, Instant Start, Instant End, string Subject, ShowAs ShowAs)
{
    public bool NeedsOwner { get; init; }
}

public sealed record BlockUpdate(string EventId, PlannedBlock Block);

public sealed record ReconcilePlan(
    IReadOnlyList<PlannedBlock> Create,
    IReadOnlyList<BlockUpdate> Update,
    IReadOnlyList<string> Delete);

public static class Reconciler
{
    public static ReconcilePlan Diff(
        IReadOnlyList<PlannedBlock> planned,
        IReadOnlyList<ExistingBlock> existing,
        Interval scope)
    {
        var plannedByTag = planned
            .Where(p => InScope(p.Start, p.End, scope))
            .GroupBy(p => p.Tag)
            .ToDictionary(g => g.Key, g => g.First());

        var existingByTag = existing
            .Where(e => InScope(e.Start, e.End, scope))
            .GroupBy(e => e.Tag)
            .ToDictionary(g => g.Key, g => g.OrderBy(e => e.EventId, StringComparer.Ordinal).ToList());

        var create = new List<PlannedBlock>();
        var update = new List<BlockUpdate>();
        var delete = new List<string>();

        foreach (var (tag, block) in plannedByTag)
        {
            if (!existingByTag.TryGetValue(tag, out var matches))
            {
                create.Add(block);
                continue;
            }

            var keep = matches[0];
            if (keep.Start != block.Start
                || keep.End != block.End
                || keep.Subject != block.Subject
                || keep.ShowAs is not (ShowAs.Busy or ShowAs.Unknown))
            {
                update.Add(new BlockUpdate(keep.EventId, block));
            }
            delete.AddRange(matches.Skip(1).Select(m => m.EventId));
        }

        foreach (var (tag, matches) in existingByTag)
        {
            if (!plannedByTag.ContainsKey(tag))
            {
                delete.AddRange(matches.Select(m => m.EventId));
            }
        }

        return Ordered(create, update, delete);
    }

    // As Diff, and also deletes each before, after or mirror block that ended at or before the start of scope, started at or
    // after startOfToday, has no block to create with its tag, and whose source is gone.
    public static ReconcilePlan Diff(
        IReadOnlyList<PlannedBlock> planned,
        IReadOnlyList<ExistingBlock> existing,
        Interval scope,
        Instant startOfToday,
        Func<BlockTag, bool> sourceGone)
    {
        var plan = Diff(planned, existing, scope);
        var creating = plan.Create.Select(c => c.Tag).ToHashSet();
        var gone = existing
            .Where(e => Movable(e.Tag)
                && e.End <= scope.Start
                && e.Start >= startOfToday
                && !creating.Contains(e.Tag)
                && sourceGone(e.Tag))
            .Select(e => e.EventId);
        return Ordered(plan.Create, plan.Update, plan.Delete.Concat(gone).ToList());
    }

    // The tags planned outside scope.
    public static HashSet<BlockTag> PlannedOutside(IReadOnlyList<PlannedBlock> planned, Interval scope) =>
        planned.Where(p => !InScope(p.Start, p.End, scope)).Select(p => p.Tag).ToHashSet();

    // The existing before, after and mirror blocks outside scope.
    public static List<ExistingBlock> MovableOutside(IReadOnlyList<ExistingBlock> existing, Interval scope) =>
        existing.Where(e => Movable(e.Tag) && !InScope(e.Start, e.End, scope)).ToList();

    // Makes each block to create whose tag a candidate has by moving the newest candidate with that tag, and deletes the
    // other candidates with that tag. Tags in plannedOutside are still created.
    public static ReconcilePlan MoveInstead(
        ReconcilePlan plan, IReadOnlyList<ExistingBlock> candidates, IReadOnlySet<BlockTag> plannedOutside)
    {
        var byTag = candidates
            .Where(c => Movable(c.Tag) && !plannedOutside.Contains(c.Tag))
            .GroupBy(c => c.Tag)
            .ToDictionary(g => g.Key, g => NewestFirst(g.DistinctBy(c => c.EventId, StringComparer.Ordinal).ToList()));
        var create = new List<PlannedBlock>();
        var update = plan.Update.ToList();
        var delete = plan.Delete.ToList();
        foreach (var block in plan.Create)
        {
            if (!byTag.TryGetValue(block.Tag, out var matches))
            {
                create.Add(block);
                continue;
            }
            update.Add(new BlockUpdate(matches[0].EventId, block));
            delete.AddRange(matches.Skip(1).Select(m => m.EventId));
        }
        return Ordered(create, update, delete);
    }

    // True for blocks that belong to one source event: before, after and mirror blocks.
    public static bool Movable(BlockTag tag) => tag.Side is BlockSide.Before or BlockSide.After or BlockSide.Mirror;

    // The blocks with the latest start first, then by event ID.
    private static List<ExistingBlock> NewestFirst(IReadOnlyList<ExistingBlock> blocks) =>
        blocks.OrderByDescending(b => b.Start).ThenBy(b => b.EventId, StringComparer.Ordinal).ToList();

    public static ReconcilePlan Ordered(
        IReadOnlyList<PlannedBlock> create, IReadOnlyList<BlockUpdate> update, IReadOnlyList<string> delete) =>
        new(
            create.OrderBy(b => b.Start).ThenBy(b => b.Tag.Format(), StringComparer.Ordinal).ToList(),
            update.OrderBy(u => u.EventId, StringComparer.Ordinal).ToList(),
            delete.Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToList());

    private static bool InScope(Instant start, Instant end, Interval scope) =>
        end > scope.Start && start < scope.End;
}
