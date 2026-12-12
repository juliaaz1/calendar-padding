using System.Globalization;
using CalendarPadding.Settings;
using Microsoft.Extensions.Logging;
using NodaTime;
using NodaTime.Text;

namespace CalendarPadding.Planning;

internal static class DailyLimitPlanner
{
    private static readonly LocalDatePattern DatePattern =
        LocalDatePattern.CreateWithInvariantCulture(Constants.DailyLimitDateFormat);

    private static readonly Duration MinGap = Duration.FromMinutes(Constants.DailyLimitMinGapMinutes);

    private sealed record Day(LocalDate Date, Instant Start, Instant End);

    public static IReadOnlyList<PlannedBlock> Plan(
        IReadOnlyList<CalendarEvent> untagged,
        IReadOnlyList<Interval> busy,
        PaddingSettings settings,
        Interval window,
        ILogger logger)
    {
        if (settings.DailyLimit is not { } limit)
        {
            return [];
        }

        var fullDays = untagged
            .Where(e => e.Tag is null
                && e.CalendarKey == Constants.WorkCalendarKey
                && !e.IsAllDay
                && settings.PadShowAs.Contains(e.ShowAs)
                && PaddingResolver.Matches(limit.CountWhen, e))
            .GroupBy(e => e.Start.InZone(settings.Zone).Date)
            .Where(g => g.Count() >= limit.Max)
            .Select(g => g.Key)
            .Order()
            .Select(date => new Day(date, At(date, limit.DayStart, settings.Zone), At(date, limit.DayEnd, settings.Zone)))
            .Where(d => d.Start < d.End && InWindow(d, window))
            .ToList();

        if (fullDays.Count == 1)
        {
            logger.LogInformation("Daily limit reached on 1 day");
        }
        else if (fullDays.Count > 1)
        {
            logger.LogInformation("Daily limit reached on {Days} days", fullDays.Count);
        }
        return fullDays.SelectMany(d => Gaps(d, busy, limit.Label)).ToList();
    }

    private static Instant At(LocalDate date, LocalTime time, DateTimeZone zone) =>
        date.At(time).InZoneLeniently(zone).ToInstant();

    private static bool InWindow(Day day, Interval window) =>
        (!window.HasStart || day.Start >= window.Start)
        && (!window.HasEnd || day.End <= window.End);

    private static IEnumerable<PlannedBlock> Gaps(Day day, IReadOnlyList<Interval> busy, string label)
    {
        var cursor = day.Start;
        var index = 0;
        foreach (var interval in busy.Where(b => b.Start < day.End && b.End > day.Start).OrderBy(b => b.Start))
        {
            if (interval.Start - cursor >= MinGap)
            {
                yield return Block(day.Date, index++, cursor, interval.Start, label);
            }
            if (interval.End > cursor)
            {
                cursor = interval.End;
            }
        }
        if (day.End - cursor >= MinGap)
        {
            yield return Block(day.Date, index, cursor, day.End, label);
        }
    }

    private static PlannedBlock Block(LocalDate date, int index, Instant start, Instant end, string label) =>
        new(
            BlockTag.For(
                Constants.WorkCalendarKey,
                DatePattern.Format(date) + Constants.DailyLimitSourceSeparator + index.ToString(CultureInfo.InvariantCulture),
                BlockSide.DayFull),
            start,
            end,
            label);
}
