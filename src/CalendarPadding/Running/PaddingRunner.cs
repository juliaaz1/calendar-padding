using System.Net;
using CalendarPadding.Calendars;
using CalendarPadding.Calendars.Graph;
using CalendarPadding.Planning;
using CalendarPadding.Reconcile;
using CalendarPadding.Settings;
using Microsoft.Extensions.Logging;
using NodaTime;
using NodaTime.Text;

namespace CalendarPadding.Running;

// CalendarErrors says why each calendar whose read failed failed, or is null when none failed.
public sealed record RunResult(
    int Created, int Updated, int Deleted, bool Skipped, string? SkipReason, IReadOnlyList<CalendarError>? CalendarErrors = null)
{
    // True when remove-all read the work calendar incompletely.
    public bool SomeMayRemain { get; init; }
}

// skippedCalendars are the keys of extra calendars that are in the settings but have no reader, such as one not signed in.
// history holds what earlier polls left; the runner starts a new one when it is null.
public sealed class PaddingRunner(
    IWorkCalendar work,
    IReadOnlyList<ICalendarReader> extras,
    PaddingSettings settings,
    IClock clock,
    ILogger<PaddingRunner> logger,
    TextWriter output,
    IReadOnlyCollection<string>? skippedCalendars = null,
    PollHistory? history = null) : IServiceRunner
{
    private static readonly Duration ReadMargin = Duration.FromDays(1);
    private static readonly Duration RemoveAllPast = Duration.FromDays(400);
    private static readonly Duration RemoveAllFuture = Duration.FromDays(730);

    private readonly ILogger<PaddingRunner> _logger = logger;
    private readonly LocalDateTimePattern _linePattern = LocalDateTimePattern.CreateWithInvariantCulture(Constants.DryRunDateTimeFormat);
    private readonly LocalTimePattern _timePattern = LocalTimePattern.CreateWithInvariantCulture(Constants.DryRunTimeFormat);
    private readonly PollHistory _history = history ?? new PollHistory();
    private readonly KeepFreeNoRoomLog _keepFreeNoRoomLog = new();

    // The reason of the last tag-lookup problem logged, or null after a lookup that worked.
    private string? _lookupProblem;

    public Task<RunResult> RunPollAsync(CancellationToken ct) => RunAsync(false, true, ct);

    public Task<RunResult> RunOnceAsync(bool dryRun, CancellationToken ct) => RunAsync(dryRun, false, ct);

    private async Task<RunResult> RunAsync(bool dryRun, bool checkRepeats, CancellationToken ct)
    {
        var now = clock.GetCurrentInstant();
        var horizon = Duration.FromDays(settings.HorizonDays);
        var startOfToday = settings.Zone.AtStartOfDay(now.InZone(settings.Zone).Date).ToInstant();
        var window = new Interval(Instant.Min(now - ReadMargin, startOfToday), now + horizon + ReadMargin);
        var scope = new Interval(now, now + horizon);

        var readers = new List<ICalendarReader>(extras.Count + 1) { work };
        readers.AddRange(extras);
        var reads = readers.Select(r => ReadOneAsync(r, window, ct)).ToList();
        var results = await Task.WhenAll(reads);
        var calendarErrors = results.Where(r => r.Failure is not null).Select(r => CalendarError.For(r.Key, r.Failure!)).ToList();
        var workRead = results.First(r => r.Key == work.Key);
        if (workRead.Events is null)
        {
            return Skip(string.Format(Constants.ReadingCalendarFailedFormat, work.Key), calendarErrors);
        }
        if (!workRead.Complete)
        {
            return Skip($"Calendar '{work.Key}' was not read completely");
        }

        CheckBlocksKeepTheirTag(workRead.Events!);
        var workEvents = OwnTagsOnly(workRead.Events!);
        var existing = ExistingBlocks(workEvents);
        var blocksBySpan = existing.ToLookup(b => new Span(b.Start, b.End));
        var all = new List<CalendarEvent>(workEvents);
        foreach (var extra in results.Where(r => r.Key != work.Key && r.Events is not null))
        {
            CheckNotSelfFeed(extra.Key, extra.Events!, blocksBySpan);
            all.AddRange(extra.Events!.Where(e => !IsCopyOfBlock(extra.Key, e, blocksBySpan)));
        }
        var planned = BlockPlanner.Plan(all, settings, window, now, _keepFreeNoRoomLog, _logger);
        var diff = Reconciler.Diff(planned, existing, scope, startOfToday, SourceGone(results));
        var plan = KeepBlocksOfIncompleteReads(diff, existing, results);
        HashSet<BlockTag> repeats = checkRepeats ? CheckRepeats(plan, existing.Count) : [];
        plan = plan with { Create = plan.Create.Where(c => !_history.NotCreatedAgain.Contains(c.Tag)).ToList() };
        var plannedOutside = Reconciler.PlannedOutside(planned, scope);
        var found = await FindBlocksToMoveAsync(plan, existing, plannedOutside, now, ct);
        var creates = plan.Create.Count;
        plan = Reconciler.MoveInstead(plan, Reconciler.MovableOutside(existing, scope).Concat(found).ToList(), plannedOutside);
        if (plan.Create.Count < creates)
        {
            _logger.LogInformation(Constants.BlocksMovedMessage, creates - plan.Create.Count);
        }

        var byId = existing.Concat(found).ToDictionary(e => e.EventId);
        var written = new Written(plan.Create.Count, plan.Update.Count, plan.Delete.Count);
        if (dryRun)
        {
            foreach (var id in plan.Delete)
            {
                WriteLine("delete", byId[id].Subject, byId[id].Start, byId[id].End);
            }
            foreach (var u in plan.Update)
            {
                WriteLine("update", u.Block.Subject, u.Block.Start, u.Block.End);
            }
            foreach (var c in plan.Create)
            {
                WriteLine("create", c.Subject, c.Start, c.End);
            }
        }
        else
        {
            written = await WriteAsync(plan, existing, byId, repeats, checkRepeats, ct);
        }

        var result = new RunResult(
            written.Created, written.Updated, written.Deleted, false, null, calendarErrors.Count > 0 ? calendarErrors : null);
        _logger.LogInformation(
            "Run finished: {Created} created, {Updated} updated, {Deleted} deleted, dry run {DryRun}",
            result.Created, result.Updated, result.Deleted, dryRun);
        return result;
    }

    private sealed record Written(int Created, int Updated, int Deleted);

    // Deletes, updates, stamps and creates the blocks of the plan, skipping each write Graph rejects for that block alone.
    private async Task<Written> WriteAsync(
        ReconcilePlan plan,
        IReadOnlyList<ExistingBlock> existing,
        IReadOnlyDictionary<string, ExistingBlock> byId,
        HashSet<BlockTag> repeats,
        bool checkRepeats,
        CancellationToken ct)
    {
        var existingIds = existing.Select(b => b.EventId).ToHashSet(StringComparer.Ordinal);
        var blocksLeft = existing.Count;
        var deleted = 0;
        var updated = 0;
        var created = new HashSet<BlockTag>();
        var completed = false;
        try
        {
            foreach (var id in plan.Delete)
            {
                if (await TryWriteAsync(Constants.WriteDelete, id, byId[id].Tag.Side, byId[id].Start, true, () => work.DeleteBlockAsync(id, ct)))
                {
                    deleted++;
                    blocksLeft -= existingIds.Contains(id) ? 1 : 0;
                }
            }
            foreach (var u in plan.Update)
            {
                if (await TryWriteAsync(Constants.WriteUpdate, u.EventId, u.Block.Tag.Side, u.Block.Start, true,
                        () => work.UpdateBlockAsync(u.EventId, u.Block, ct)))
                {
                    updated++;
                    blocksLeft += existingIds.Contains(u.EventId) ? 0 : 1;
                }
            }
            foreach (var id in KeptWithoutOwner(byId.Values, plan))
            {
                await TryWriteAsync(Constants.WriteMark, id, byId[id].Tag.Side, byId[id].Start, true, () => work.MarkOwnAsync(id, ct));
            }
            foreach (var c in plan.Create)
            {
                if (await TryWriteAsync(Constants.WriteCreate, c.Tag.Format(), c.Tag.Side, c.Start, false,
                        () => work.CreateBlockAsync(c, ct)))
                {
                    created.Add(c.Tag);
                    blocksLeft++;
                }
            }
            completed = true;
        }
        finally
        {
            if (checkRepeats)
            {
                RememberPoll(created, repeats, blocksLeft, completed);
            }
        }
        return new Written(created.Count, updated, deleted);
    }

    // Runs write and gives true, or gives false when Graph rejects it for that block alone: 400, or 403 for a write to an
    // existing block. Each rejected write is logged once per block.
    private async Task<bool> TryWriteAsync(
        string action, string blockKey, BlockSide side, Instant start, bool toExistingBlock, Func<Task> write)
    {
        try
        {
            await write();
            return true;
        }
        catch (ODataError ex) when (ex.ResponseStatusCode == (int)HttpStatusCode.BadRequest
            || (toExistingBlock && ex.ResponseStatusCode == (int)HttpStatusCode.Forbidden))
        {
            if (_history.RejectedWrites.Add(action + Constants.LogOnceKeySeparator + blockKey))
            {
                _logger.LogWarning(Constants.BlockWriteRejectedLog, action, side, start, ErrorText.Describe(ex));
            }
            return false;
        }
    }

    public async Task<RunResult> RemoveAllAsync(bool dryRun, CancellationToken ct)
    {
        var now = clock.GetCurrentInstant();
        var window = new Interval(now - RemoveAllPast, now + RemoveAllFuture);
        var read = await work.ReadAsync(window, ct);
        var blocks = ExistingBlocks(read.Events);

        foreach (var block in blocks)
        {
            if (dryRun)
            {
                WriteLine("delete", block.Subject, block.Start, block.End);
            }
            else
            {
                await work.DeleteBlockAsync(block.EventId, ct);
            }
        }

        if (!read.Complete)
        {
            _logger.LogWarning(Constants.RemoveAllIncompleteLog);
        }
        _logger.LogInformation("Remove-all finished: {Deleted} deleted, dry run {DryRun}", blocks.Count, dryRun);
        return new RunResult(0, 0, blocks.Count, false, null) { SomeMayRemain = !read.Complete };
    }

    private sealed record ReadResult(string Key, IReadOnlyList<CalendarEvent>? Events, bool Complete, Exception? Failure = null, bool Fresh = true);

    private async Task<ReadResult> ReadOneAsync(ICalendarReader reader, Interval window, CancellationToken ct)
    {
        try
        {
            var read = await reader.ReadAsync(window, ct);
            return new ReadResult(reader.Key, read.Events, read.Complete, Fresh: read.Fresh);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning(Constants.ReadingCalendarFailedLog, reader.Key, ErrorText.Describe(ex));
            return new ReadResult(reader.Key, null, false, ex);
        }
    }

    // True for a tag whose source calendar was read completely and no longer has its source event.
    private static Func<BlockTag, bool> SourceGone(IReadOnlyList<ReadResult> results)
    {
        var sources = results
            .Where(r => r.Complete && r.Events is not null)
            .ToDictionary(
                r => r.Key,
                r => r.Events!.Select(e => BlockTag.HashSourceId(e.Id)).ToHashSet(StringComparer.Ordinal),
                StringComparer.Ordinal);
        return tag => sources.TryGetValue(tag.SourceCalendarKey, out var ids) && !ids.Contains(tag.SourceIdHash);
    }

    // The blocks, other than existing, that have the tag of a before, after or mirror block to create and overlap the
    // remove-all window. Tags in plannedOutside are not looked up. Up to TagLookupLimit tags are looked up one by one; more
    // read the whole window once. A tag whose lookup was not read completely gives no blocks, and a lookup that fails gives
    // none at all. Each problem is logged once until a lookup works again.
    private async Task<List<ExistingBlock>> FindBlocksToMoveAsync(
        ReconcilePlan plan, IReadOnlyList<ExistingBlock> existing, IReadOnlySet<BlockTag> plannedOutside, Instant now, CancellationToken ct)
    {
        var tags = plan.Create.Select(c => c.Tag).Where(t => Reconciler.Movable(t) && !plannedOutside.Contains(t)).Distinct().ToList();
        if (tags.Count == 0)
        {
            return [];
        }
        var known = existing.Select(e => e.EventId).ToHashSet(StringComparer.Ordinal);
        var lookIn = new Interval(now - RemoveAllPast, now + RemoveAllFuture);
        var found = new List<ExistingBlock>();
        var complete = true;
        try
        {
            if (tags.Count > Constants.TagLookupLimit)
            {
                var read = await work.ReadAsync(lookIn, ct);
                complete = read.Complete;
                var wanted = tags.ToHashSet();
                if (complete)
                {
                    found.AddRange(ExistingBlocks(read.Events).Where(b => wanted.Contains(b.Tag) && known.Add(b.EventId)));
                }
            }
            else
            {
                foreach (var tag in tags)
                {
                    var read = await work.FindBlocksAsync(tag, lookIn, ct);
                    if (!read.Complete)
                    {
                        complete = false;
                        continue;
                    }
                    found.AddRange(ExistingBlocks(read.Events).Where(b => b.Tag == tag && known.Add(b.EventId)));
                }
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            var reason = ErrorText.Describe(ex);
            if (_lookupProblem != reason)
            {
                _lookupProblem = reason;
                _logger.LogWarning(Constants.BlockLookupFailedMessage, reason);
            }
            return [];
        }
        if (complete)
        {
            _lookupProblem = null;
        }
        else if (_lookupProblem != Constants.BlockLookupIncompleteMessage)
        {
            _lookupProblem = Constants.BlockLookupIncompleteMessage;
            _logger.LogWarning(Constants.BlockLookupIncompleteMessage);
        }
        return found;
    }

    // Keeps the blocks of each calendar that was not read completely, failed or was skipped, and every day full and keep free
    // block as it is.
    private ReconcilePlan KeepBlocksOfIncompleteReads(
        ReconcilePlan plan, IReadOnlyList<ExistingBlock> existing, IReadOnlyList<ReadResult> results)
    {
        foreach (var result in results)
        {
            if (result.Complete)
            {
                _history.IncompleteReadsInARow.Remove(result.Key);
            }
            else if (result.Fresh)
            {
                _history.IncompleteReadsInARow[result.Key] = _history.IncompleteReadsInARow.GetValueOrDefault(result.Key) + 1;
            }
        }
        var notRead = results.Where(r => !r.Complete).Select(r => r.Key).ToList();
        var incomplete = notRead.Concat(skippedCalendars ?? []).ToHashSet(StringComparer.Ordinal);
        if (incomplete.Count == 0)
        {
            return plan;
        }
        foreach (var key in notRead)
        {
            var inARow = _history.IncompleteReadsInARow.GetValueOrDefault(key);
            if (inARow >= Constants.IncompleteReadErrorPolls)
            {
                _logger.LogError(
                    "Calendar {Calendar} was not read completely for {Reads} reads in a row, so its blocks are not being removed",
                    key,
                    inARow);
            }
            else
            {
                _logger.LogWarning("Calendar {Calendar} was not read completely, so its existing blocks are kept", key);
            }
        }
        var tagById = existing.ToDictionary(b => b.EventId, b => b.Tag, StringComparer.Ordinal);
        return plan with
        {
            Update = plan.Update.Where(u => !DependsOnEveryCalendar(tagById[u.EventId])).ToList(),
            Delete = plan.Delete
                .Where(id => !incomplete.Contains(tagById[id].SourceCalendarKey) && !DependsOnEveryCalendar(tagById[id]))
                .ToList()
        };
    }

    private static bool DependsOnEveryCalendar(BlockTag tag) => tag.Side is BlockSide.DayFull or BlockSide.KeepFree;

    // Stops when every block vanished from the reads. Adds each block to create that the last poll created again to the
    // blocks not created again, and gives the other blocks to create that the last poll created.
    private HashSet<BlockTag> CheckRepeats(ReconcilePlan plan, int blocksSeen)
    {
        var collapsed = _history.BlocksSeenLastPoll >= Constants.ReadBackCollapseMinBlocks
            && blocksSeen == 0
            && plan.Create.Count >= Constants.ReadBackCollapseMinBlocks;
        if (collapsed)
        {
            throw new PaddingConfigurationException(
                "Blocks created on the last run were not found again; stopping to avoid duplicates. If you deleted them yourself, restart calendar padding (Stop, then Start in the settings window).");
        }
        foreach (var block in plan.Create.Where(c => _history.RecreatedLastPoll.Contains(c.Tag)))
        {
            if (_history.NotCreatedAgain.Add(block.Tag))
            {
                _logger.LogWarning(Constants.BlockNotCreatedAgainLog, block.Subject, block.Start);
            }
        }
        var repeats = plan.Create
            .Select(c => c.Tag)
            .Where(t => _history.CreatedLastPoll.Contains(t) && !_history.NotCreatedAgain.Contains(t))
            .ToHashSet();
        if (repeats.Count > 0)
        {
            _logger.LogWarning(
                "Creating {Count} blocks again that the last run created but did not find on this run",
                repeats.Count);
        }
        return repeats;
    }

    // blocksLeft is the number of blocks left after the writes made, including when a write stopped the run.
    private void RememberPoll(HashSet<BlockTag> created, HashSet<BlockTag> repeats, int blocksLeft, bool completed)
    {
        var recreated = created.Where(repeats.Contains).ToHashSet();
        _history.BlocksSeenLastPoll = blocksLeft;
        if (completed)
        {
            _history.CreatedLastPoll = created;
            _history.RecreatedLastPoll = recreated;
            return;
        }
        _history.CreatedLastPoll = _history.CreatedLastPoll.Union(created).ToHashSet();
        _history.RecreatedLastPoll = _history.RecreatedLastPoll.Union(recreated).ToHashSet();
    }

    private void CheckBlocksKeepTheirTag(IReadOnlyList<CalendarEvent> workEvents)
    {
        var untagged = workEvents
            .Where(e => BlockPlanner.IsUntaggedBlock(e, settings))
            .Select(e => e.Id)
            .Distinct(StringComparer.Ordinal)
            .Count();
        if (untagged >= Constants.ReadBackCollapseMinBlocks)
        {
            throw new PaddingConfigurationException(
                "Blocks were found on the work calendar without their tag; stopping to avoid duplicates.");
        }
    }

    private sealed record Span(Instant Start, Instant End);

    private void CheckNotSelfFeed(
        string key, IReadOnlyList<CalendarEvent> events, ILookup<Span, ExistingBlock> blocksBySpan)
    {
        var matches = events
            .GroupBy(e => e.Id, StringComparer.Ordinal)
            .Select(g => g.First())
            .Count(e => IsCopyOfBlock(key, e, blocksBySpan));
        if (matches >= Constants.SelfFeedMatchLimit)
        {
            throw new PaddingConfigurationException(
                $"Calendar '{key}' seems to contain this work calendar's own blocks. Remove it from extraCalendars.");
        }
    }

    private bool IsCopyOfBlock(string key, CalendarEvent e, ILookup<Span, ExistingBlock> blocksBySpan) =>
        blocksBySpan[new Span(e.Start, e.End)].Any(b => LooksLikeCopy(key, e, b));

    // True when e has the span of a block that is not its own mirror and has the block's subject. A copy of a day full block
    // may have any title, and a copy of a before or after block may also have no title or another block subject.
    private bool LooksLikeCopy(string key, CalendarEvent e, ExistingBlock block) =>
        block.Tag != BlockTag.For(key, e.Id, BlockSide.Mirror)
        && (block.Tag.Side is BlockSide.DayFull
            || string.Equals(e.Title, block.Subject, StringComparison.Ordinal)
            || (block.Tag.Side is BlockSide.Before or BlockSide.After
                && (string.IsNullOrWhiteSpace(e.Title) || BlockPlanner.IsBlockSubject(e.Title, settings))));

    private RunResult Skip(string reason, IReadOnlyList<CalendarError>? calendarErrors = null)
    {
        _logger.LogWarning("Run skipped: {Reason}", reason);
        return new RunResult(0, 0, 0, true, reason, calendarErrors);
    }

    // This app's own blocks among events.
    private List<ExistingBlock> ExistingBlocks(IReadOnlyList<CalendarEvent> events) =>
        events
            .Where(e => BlockPlanner.IsOwnBlock(e, settings))
            .GroupBy(e => e.Id, StringComparer.Ordinal)
            .Select(g => g.First())
            .Select(e => new ExistingBlock(e.Id, e.Tag!, e.Start, e.End, e.Title ?? string.Empty, e.ShowAs)
            {
                NeedsOwner = e.OwnerId is null
            })
            .ToList();

    // The events with the tag removed from each tagged event that is not this app's own block.
    private List<CalendarEvent> OwnTagsOnly(IReadOnlyList<CalendarEvent> events) =>
        events.Select(e => e.Tag is null || BlockPlanner.IsOwnBlock(e, settings) ? e : e with { Tag = null }).ToList();

    // The IDs of the blocks without an owner stamp that the plan does not delete.
    private static List<string> KeptWithoutOwner(IEnumerable<ExistingBlock> blocks, ReconcilePlan plan)
    {
        var deleted = plan.Delete.ToHashSet(StringComparer.Ordinal);
        return blocks
            .Where(b => b.NeedsOwner && !deleted.Contains(b.EventId))
            .Select(b => b.EventId)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    private void WriteLine(string action, string subject, Instant start, Instant end)
    {
        var localStart = start.InZone(settings.Zone).LocalDateTime;
        var localEnd = end.InZone(settings.Zone).LocalDateTime;
        var endText = localEnd.Date == localStart.Date
            ? _timePattern.Format(localEnd.TimeOfDay)
            : _linePattern.Format(localEnd);
        output.WriteLine($"{action} {subject} {_linePattern.Format(localStart)} to {endText}");
    }
}
