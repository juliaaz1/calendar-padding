using Ical.Net;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;
using NodaTime;
using NodaTime.TimeZones;
using NodaTime.Utility;

namespace CalendarPadding.Calendars.Ics;

public sealed class IcsDefinedZone : DateTimeZone
{
    private readonly IReadOnlyList<Transition> _transitions;
    private readonly Offset _initialOffset;

    private sealed record Transition(Instant At, Offset From, Offset To, Offset Savings);

    private IcsDefinedZone(string id, IReadOnlyList<Transition> transitions, Offset minOffset, Offset maxOffset)
        : base(id, minOffset == maxOffset, minOffset, maxOffset)
    {
        _transitions = transitions;
        _initialOffset = transitions[0].From;
    }

    public static IcsDefinedZone? TryCreate(VTimeZone definition)
    {
        if (string.IsNullOrEmpty(definition.TzId))
        {
            return null;
        }
        var transitions = new List<Transition>();
        try
        {
            foreach (var observance in definition.TimeZoneInfos)
            {
                if (!TryAddTransitions(observance, transitions))
                {
                    return null;
                }
            }
        }
        catch (ArgumentException)
        {
            return null;
        }
        if (transitions.Count == 0)
        {
            return null;
        }
        var ordered = transitions
            .OrderBy(t => t.At)
            .GroupBy(t => t.At)
            .Select(g => g.Last())
            .ToList();
        var offsets = ordered.SelectMany(t => new[] { t.From, t.To }).ToList();
        return new IcsDefinedZone(definition.TzId, ordered, offsets.Min(), offsets.Max());
    }

    public override ZoneInterval GetZoneInterval(Instant instant)
    {
        var index = LastAtOrBefore(instant);
        if (index < 0)
        {
            return new ZoneInterval(Id, null, _transitions[0].At, _initialOffset, Offset.Zero);
        }
        var current = _transitions[index];
        Instant? end = index + 1 < _transitions.Count ? _transitions[index + 1].At : null;
        return new ZoneInterval(Id, current.At, end, current.To, current.Savings);
    }

    private int LastAtOrBefore(Instant instant)
    {
        var low = 0;
        var high = _transitions.Count - 1;
        var found = -1;
        while (low <= high)
        {
            var middle = low + ((high - low) / 2);
            if (_transitions[middle].At <= instant)
            {
                found = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }
        return found;
    }

    private static bool TryAddTransitions(VTimeZoneInfo observance, List<Transition> transitions)
    {
        if (observance.DtStart is null
            || observance.OffsetFrom is null
            || observance.OffsetTo is null
            || observance.Properties.Count(p => IsNamed(p.Name, Constants.IcsRRuleProperty)) > 1
            || observance.Properties.Any(p => IsNamed(p.Name, Constants.IcsExDateProperty) || IsNamed(p.Name, Constants.IcsExRuleProperty)))
        {
            return false;
        }
        var from = Offset.FromTimeSpan(observance.OffsetFrom.Offset);
        var to = Offset.FromTimeSpan(observance.OffsetTo.Offset);
        var savings = IsNamed(observance.Name, Constants.IcsDaylightComponent) ? to - from : Offset.Zero;
        var onset = LocalDateTime.FromDateTime(observance.DtStart.Value);
        foreach (var extra in observance.RecurrenceDates.GetAllPeriods())
        {
            var extraOnset = LocalDateTime.FromDateTime(extra.StartTime.Value);
            transitions.Add(new Transition(new OffsetDateTime(extraOnset, from).ToInstant(), from, to, savings));
        }
        if (observance.RecurrenceRule is null)
        {
            transitions.Add(new Transition(new OffsetDateTime(onset, from).ToInstant(), from, to, savings));
            return true;
        }

        var rule = observance.RecurrenceRule;
        if (!IsYearlyNthWeekday(rule))
        {
            return false;
        }
        var until = Until(rule.Until, from);
        var month = rule.ByMonth[0];
        var weekday = rule.ByDay[0];
        var firstYear = Math.Max(onset.Year, Constants.IcsZoneFirstYear);
        for (var year = firstYear; year <= Constants.IcsZoneLastYear; year++)
        {
            var date = NthWeekday(year, month, weekday.Offset!.Value, weekday.DayOfWeek);
            if (date is null || date.Value + onset.TimeOfDay < onset)
            {
                continue;
            }
            var at = new OffsetDateTime(date.Value + onset.TimeOfDay, from).ToInstant();
            if (at > until)
            {
                break;
            }
            transitions.Add(new Transition(at, from, to, savings));
        }
        return true;
    }

    private static bool IsYearlyNthWeekday(RecurrenceRule rule) =>
        rule.Frequency == FrequencyType.Yearly
        && rule.Interval <= 1
        && rule.Count is null
        && rule.ByMonth.Count == 1
        && rule.ByDay.Count == 1
        && rule.ByDay[0].Offset is not null and not 0
        && rule.BySecond.Count == 0
        && rule.ByMinute.Count == 0
        && rule.ByHour.Count == 0
        && rule.ByMonthDay.Count == 0
        && rule.ByYearDay.Count == 0
        && rule.ByWeekNo.Count == 0
        && rule.BySetPosition.Count == 0;

    private static bool IsNamed(string? name, string expected) =>
        string.Equals(name, expected, StringComparison.OrdinalIgnoreCase);

    private static Instant Until(CalDateTime? until, Offset from)
    {
        if (until is null)
        {
            return Instant.MaxValue;
        }
        var local = LocalDateTime.FromDateTime(until.Value);
        return until.IsUtc ? local.InUtc().ToInstant() : new OffsetDateTime(local, from).ToInstant();
    }

    private static LocalDate? NthWeekday(int year, int month, int nth, DayOfWeek dayOfWeek)
    {
        var target = BclConversions.ToIsoDayOfWeek(dayOfWeek);
        LocalDate date;
        if (nth > 0)
        {
            var first = new LocalDate(year, month, 1);
            date = first.PlusDays((((int)target - (int)first.DayOfWeek + Constants.DaysPerWeek) % Constants.DaysPerWeek) + ((nth - 1) * Constants.DaysPerWeek));
        }
        else
        {
            var last = new LocalDate(year, month, 1).PlusMonths(1).PlusDays(-1);
            date = last.PlusDays(-((((int)last.DayOfWeek - (int)target + Constants.DaysPerWeek) % Constants.DaysPerWeek) + ((-nth - 1) * Constants.DaysPerWeek)));
        }
        return date.Month == month ? date : null;
    }
}
