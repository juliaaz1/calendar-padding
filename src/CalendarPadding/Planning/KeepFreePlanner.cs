using System.Globalization;
using CalendarPadding.Settings;
using Microsoft.Extensions.Logging;
using NodaTime;
using NodaTime.Text;

namespace CalendarPadding.Planning;

internal static class KeepFreePlanner
{
    private static readonly LocalDatePattern DatePattern =
        LocalDatePattern.CreateWithInvariantCulture(Constants.DailyLimitDateFormat);

    private static readonly Duration MinGap = Duration.FromMinutes(Constants.DailyLimitMinGapMinutes);

    private sealed record Window(LocalDate Date, int RuleIndex, KeepFreeRule Rule, Instant Start, Instant End);

    public static IReadOnlyList<PlannedBlock> Plan(
        IReadOnlyList<CalendarEvent> events,
        IReadOnlyList<Interval> busy,
        PaddingSettings settings,
        Interval window,
        Instant now,
        KeepFreeNoRoomLog noRoomLog,
        ILogger logger)
    {
        if (settings.KeepFree.Count == 0 || !window.HasStart || !window.HasEnd)
        {
            return [];
        }

        var existing = events
            .Where(e => e.CalendarKey == Constants.WorkCalendarKey && e.Tag?.Side == BlockSide.KeepFree)
            .GroupBy(e => e.Id, StringComparer.Ordinal)
            .Select(g => g.First())
            .OrderBy(e => e.Id, StringComparer.Ordinal)
            .ToLookup(e => e.Tag!);
        var taken = busy.ToList();
        var planned = new List<PlannedBlock>();
        var noRoom = new List<KeepFreeNoRoom>();
        var last = window.End.InZone(settings.Zone).Date;
        for (var date = window.Start.InZone(settings.Zone).Date; date <= last; date = date.PlusDays(1))
        {
            for (var i = 0; i < settings.KeepFree.Count; i++)
            {
                var rule = settings.KeepFree[i];
                var span = new Window(date, i, rule, At(date, rule.From, settings.Zone), At(date, rule.To, settings.Zone));
                if (!rule.Days.Contains(date.DayOfWeek)
                    || span.Start >= span.End
                    || span.Start < window.Start
                    || span.End > window.End
                    || span.End <= now)
                {
                    continue;
                }

                IReadOnlyList<PlannedBlock> blocks;
                if (rule.Minutes is { } minutes)
                {
                    blocks = Place(span, Duration.FromMinutes(minutes), taken, existing, now, settings.Zone);
                    if (blocks.Count == 0)
                    {
                        noRoom.Add(new KeepFreeNoRoom(date, i, rule.Label, minutes));
                    }
                }
                else
                {
                    blocks = Fill(span, taken, existing);
                }
                planned.AddRange(blocks);
                taken.AddRange(blocks.Select(b => new Interval(b.Start, b.End)));
            }
        }
        noRoomLog.Report(noRoom, logger);
        return planned;
    }

    private static IReadOnlyList<PlannedBlock> Place(
        Window span,
        Duration length,
        IReadOnlyList<Interval> taken,
        ILookup<BlockTag, CalendarEvent> existing,
        Instant now,
        DateTimeZone zone)
    {
        var tag = Tag(span, string.Empty);
        var kept = existing[tag].FirstOrDefault(e =>
            e.End - e.Start == length
            && e.Start >= span.Start
            && e.End <= span.End
            && !taken.Any(b => b.Start < e.End && b.End > e.Start));
        if (kept is not null)
        {
            return [new PlannedBlock(tag, kept.Start, kept.End, span.Rule.Label)];
        }

        var prefer = At(span.Date, span.Rule.Prefer, zone);
        Instant? best = null;
        var from = NextWholeMinute(now);
        var free = from > span.Start ? taken.Append(new Interval(span.Start, from)).ToList() : taken;
        foreach (var gap in FreeGaps(span, free).Where(g => g.Duration >= length))
        {
            var start = Instant.Max(gap.Start, Instant.Min(prefer, gap.End - length));
            if (best is null || Distance(start, prefer) < Distance(best.Value, prefer))
            {
                best = start;
            }
        }

        return best is null ? [] : [new PlannedBlock(tag, best.Value, best.Value + length, span.Rule.Label)];
    }

    private static IReadOnlyList<PlannedBlock> Fill(
        Window span, IReadOnlyList<Interval> taken, ILookup<BlockTag, CalendarEvent> existing)
    {
        var gaps = FreeGaps(span, taken).Where(g => g.Duration >= MinGap).ToList();
        var inWindow = existing.SelectMany(g => g).Count(e => e.Start >= span.Start && e.End <= span.End);
        var numbers = new int?[gaps.Count];
        var used = new HashSet<int>();
        for (var number = 0; number < inWindow + gaps.Count; number++)
        {
            foreach (var block in existing[GapTag(span, number)])
            {
                var index = gaps.FindIndex(g => g.Start == block.Start && g.End == block.End);
                if (index >= 0 && numbers[index] is null)
                {
                    numbers[index] = number;
                    used.Add(number);
                    break;
                }
            }
        }

        var blocks = new List<PlannedBlock>(gaps.Count);
        for (var i = 0; i < gaps.Count; i++)
        {
            var number = numbers[i] ?? Enumerable.Range(0, int.MaxValue).First(n => !used.Contains(n));
            used.Add(number);
            blocks.Add(new PlannedBlock(GapTag(span, number), gaps[i].Start, gaps[i].End, span.Rule.Label));
        }
        return blocks;
    }

    private static BlockTag GapTag(Window span, int number) =>
        Tag(span, Constants.DailyLimitSourceSeparator + number.ToString(CultureInfo.InvariantCulture));

    private static IEnumerable<Interval> FreeGaps(Window span, IReadOnlyList<Interval> taken)
    {
        var cursor = span.Start;
        foreach (var interval in taken.Where(b => b.Start < span.End && b.End > span.Start).OrderBy(b => b.Start))
        {
            if (interval.Start > cursor)
            {
                yield return new Interval(cursor, interval.Start);
            }
            if (interval.End > cursor)
            {
                cursor = interval.End;
            }
        }
        if (span.End > cursor)
        {
            yield return new Interval(cursor, span.End);
        }
    }

    private static Duration Distance(Instant a, Instant b) => a > b ? a - b : b - a;

    // now rounded up to a whole minute.
    private static Instant NextWholeMinute(Instant now)
    {
        var past = now.ToUnixTimeTicks() % NodaConstants.TicksPerMinute;
        if (past < 0)
        {
            past += NodaConstants.TicksPerMinute;
        }
        return past == 0 ? now : now + Duration.FromTicks(NodaConstants.TicksPerMinute - past);
    }

    private static Instant At(LocalDate date, LocalTime time, DateTimeZone zone) =>
        date.At(time).InZoneLeniently(zone).ToInstant();

    private static BlockTag Tag(Window span, string suffix) =>
        BlockTag.For(
            Constants.WorkCalendarKey,
            DatePattern.Format(span.Date)
                + Constants.DailyLimitSourceSeparator
                + span.RuleIndex.ToString(CultureInfo.InvariantCulture)
                + suffix,
            BlockSide.KeepFree);
}
