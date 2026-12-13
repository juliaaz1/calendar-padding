using CalendarPadding.Planning;
using CalendarEvent = CalendarPadding.Planning.CalendarEvent;
using IcalEvent = Ical.Net.CalendarComponents.CalendarEvent;
using IcalPeriod = Ical.Net.DataTypes.Period;
using Ical.Net.DataTypes;
using System.Text;
using Microsoft.Extensions.Logging;
using NodaTime;
using NodaTime.Text;

namespace CalendarPadding.Calendars.Ics;

public static class IcsEventMapper
{
    private const int LookbackDays = 7;
    private const string CancelledStatus = "CANCELLED";
    private const string TentativeStatus = "TENTATIVE";
    private const string TransparentValue = "TRANSPARENT";
    private static readonly NodaTime.Duration MaxUtcOffset = NodaTime.Duration.FromHours(Constants.MaxUtcOffsetHours);
    private static readonly HashSet<string> TimeProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        Constants.IcsDtStartProperty, Constants.IcsDtEndProperty, Constants.IcsRecurrenceIdProperty
    };

    static IcsEventMapper()
    {
        Ical.Net.TimeZoneResolvers.TimeZoneResolver = IcsTimeZones.ResolveForOrdering;
    }

    public static CalendarRead Map(
        string? icsText,
        string calendarKey,
        Interval window,
        DateTimeZone zone,
        ILogger? logger = null,
        string? ownerEmail = null)
    {
        if (string.IsNullOrWhiteSpace(icsText))
        {
            return new CalendarRead([], true);
        }
        var calendar = Ical.Net.Calendar.Load(icsText)
            ?? throw new FormatException("The text is not an iCalendar document.");
        return IcsTimeZones.WithFeedZones(calendar.TimeZones, () => MapCalendar(calendar, icsText, calendarKey, window, zone, logger, ownerEmail));
    }

    private static CalendarRead MapCalendar(
        Ical.Net.Calendar calendar,
        string icsText,
        string calendarKey,
        Interval window,
        DateTimeZone zone,
        ILogger? logger,
        string? ownerEmail)
    {
        var events = new List<CalendarEvent>();
        var skipped = 0;
        var readableEvents = 0;
        var declaredUids = DeclaredUids(icsText);
        var sharedUids = SharedUids(calendar);
        var occurrences = 0;
        var searchStart = new CalDateTime((window.Start - NodaTime.Duration.FromDays(LookbackDays)).ToDateTimeUtc(), Constants.UtcTimeZoneId);
        var scanEnd = window.End + MaxUtcOffset;
        foreach (var candidate in calendar.Events.ToList())
        {
            if (!IsReadable(candidate, searchStart, scanEnd, window, zone))
            {
                RemoveThisEventOnly(calendar, candidate);
                skipped++;
            }
            else if (!IsCancelled(candidate) && HasIdentity(candidate, declaredUids, zone))
            {
                readableEvents++;
            }
        }
        var replaced = ReplacedOccurrences(calendar, zone);
        foreach (var occurrence in calendar.GetOccurrences(searchStart))
        {
            if (RawInstant(occurrence.Period.StartTime) >= scanEnd)
            {
                break;
            }
            if (++occurrences > Constants.MaxOccurrencesPerRead)
            {
                throw ReadLimits.TooManyEvents();
            }
            Instant start;
            try
            {
                start = ToInstant(occurrence.Period.StartTime, zone);
            }
            catch (Exception e) when (IsReadError(e))
            {
                if (MayReachWindow(occurrence.Period, window))
                {
                    skipped++;
                }
                continue;
            }
            if (start >= window.End)
            {
                continue;
            }
            if (occurrence.Source is not IcalEvent source)
            {
                continue;
            }
            if (source.RecurrenceIdentifier is null && replaced.Contains(new OccurrenceKey(source.Uid ?? string.Empty, start)))
            {
                continue;
            }
            if (IsCancelled(source))
            {
                continue;
            }
            var mapped = IsDeclared(source.Uid, declaredUids) ? TryMap(source, occurrence.Period, calendarKey, zone, ownerEmail, sharedUids) : null;
            if (mapped is null)
            {
                if (MayReachWindow(occurrence.Period, window))
                {
                    skipped++;
                }
            }
            else if (mapped.End > window.Start && mapped.Start < window.End)
            {
                events.Add(mapped);
            }
        }
        if (skipped > 0 && readableEvents == 0)
        {
            throw new InvalidDataException($"None of the {skipped} ICS events could be read.");
        }
        if (skipped > 0)
        {
            logger?.LogWarning("Skipped {Count} ICS events that could not be read", skipped);
        }
        return new CalendarRead(events, skipped == 0);
    }

    private readonly record struct OccurrenceKey(string Uid, Instant Start);

    // The UID and start of each occurrence that an override with a RECURRENCE-ID replaces, compared as instants.
    private static HashSet<OccurrenceKey> ReplacedOccurrences(Ical.Net.Calendar calendar, DateTimeZone zone)
    {
        var replaced = new HashSet<OccurrenceKey>();
        foreach (var candidate in calendar.Events)
        {
            if (candidate.RecurrenceIdentifier?.StartTime is not { } id || string.IsNullOrEmpty(candidate.Uid))
            {
                continue;
            }
            try
            {
                replaced.Add(new OccurrenceKey(candidate.Uid, ToInstant(id, zone)));
            }
            catch (Exception e) when (IsReadError(e))
            {
            }
        }
        return replaced;
    }

    private static bool IsCancelled(IcalEvent source) =>
        string.Equals(source.Status, CancelledStatus, StringComparison.OrdinalIgnoreCase);

    private static bool IsReadable(IcalEvent candidate, CalDateTime searchStart, Instant scanEnd, Interval window, DateTimeZone zone)
    {
        try
        {
            if (!HasReadableTimes(candidate))
            {
                return candidate.DtStart is { } start && !Recurs(candidate) && !MayReachWindow(new IcalPeriod(start), window);
            }
            var occurrences = 0;
            foreach (var occurrence in candidate.GetOccurrences(searchStart))
            {
                if (RawInstant(occurrence.Period.StartTime) >= scanEnd)
                {
                    break;
                }
                if (++occurrences > Constants.MaxOccurrencesPerRead)
                {
                    throw ReadLimits.TooManyEvents();
                }
                if (!CanConvert(occurrence.Period, zone) && MayReachWindow(occurrence.Period, window))
                {
                    return false;
                }
            }
            return true;
        }
        catch (Exception e) when (IsReadError(e))
        {
            return false;
        }
    }

    private static bool HasReadableTimes(IcalEvent candidate) =>
        candidate.DtStart is not null
        && candidate.RecurrenceIdentifier?.StartTime.Value != DateTime.MinValue
        && candidate.Properties
            .Where(p => TimeProperties.Contains(p.Name))
            .All(p => p.Value is not null && !p.Parameters.Any(IsEmptyTzid));

    private static bool IsEmptyTzid(Ical.Net.CalendarParameter parameter) =>
        string.Equals(parameter.Name, Constants.IcsTzidParameter, StringComparison.OrdinalIgnoreCase)
        && string.IsNullOrWhiteSpace(parameter.Value);

    private static bool Recurs(IcalEvent candidate) =>
        candidate.RecurrenceRule is not null || candidate.RecurrenceDates.GetAllPeriods().Any();

    private static bool CanConvert(IcalPeriod period, DateTimeZone zone)
    {
        try
        {
            ToInstant(period.StartTime, zone);
            ToInstant(period.EndTime ?? period.StartTime, zone);
            return true;
        }
        catch (Exception e) when (IsReadError(e))
        {
            return false;
        }
    }

    private static bool MayReachWindow(IcalPeriod period, Interval window)
    {
        try
        {
            var start = RawInstant(period.StartTime);
            var end = period.EffectiveEndTime is { } effectiveEnd ? RawInstant(effectiveEnd) : start + NodaTime.Duration.FromDays(1);
            return start < window.End + MaxUtcOffset && end > window.Start - MaxUtcOffset;
        }
        catch (Exception e) when (IsReadError(e))
        {
            return true;
        }
    }

    private static void RemoveThisEventOnly(Ical.Net.Calendar calendar, IcalEvent candidate)
    {
        var equal = calendar.Events.Where(e => e.Equals(candidate)).ToList();
        foreach (var e in equal)
        {
            calendar.Events.Remove(e);
        }
        foreach (var e in equal.Where(e => !ReferenceEquals(e, candidate)))
        {
            calendar.Events.Add(e);
        }
    }

    private static bool IsReadError(Exception e) =>
        e is ArgumentException or InvalidOperationException or FormatException;

    private static bool HasIdentity(IcalEvent candidate, HashSet<string> declaredUids, DateTimeZone zone)
    {
        if (!IsDeclared(candidate.Uid, declaredUids) || candidate.DtStart is null)
        {
            return false;
        }
        try
        {
            ToInstant(candidate.DtStart, zone);
            return true;
        }
        catch (Exception e) when (IsReadError(e))
        {
            return false;
        }
    }

    private static HashSet<string> SharedUids(Ical.Net.Calendar calendar) =>
        calendar.Events
            .Where(e => e.RecurrenceIdentifier is null && !string.IsNullOrEmpty(e.Uid))
            .GroupBy(e => e.Uid!, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToHashSet(StringComparer.Ordinal);

    private static bool IsDeclared(string? uid, HashSet<string> declaredUids) =>
        !string.IsNullOrWhiteSpace(uid) && declaredUids.Contains(uid.Trim());

    private static HashSet<string> DeclaredUids(string icsText)
    {
        var uids = new HashSet<string>(StringComparer.Ordinal);
        using var reader = new StringReader(icsText);
        StringBuilder? uidLine = null;
        for (var line = reader.ReadLine(); line is not null; line = reader.ReadLine())
        {
            if (line.Length > 0 && char.IsWhiteSpace(line[0]))
            {
                uidLine?.Append(line, 1, line.Length - 1);
                continue;
            }
            AddUid(uidLine, uids);
            uidLine = IsUidLine(line) ? new StringBuilder(line) : null;
        }
        AddUid(uidLine, uids);
        return uids;
    }

    private static bool IsUidLine(string line) =>
        line.Length > Constants.IcsUidProperty.Length
        && line.StartsWith(Constants.IcsUidProperty, StringComparison.OrdinalIgnoreCase)
        && line[Constants.IcsUidProperty.Length] is Constants.IcsValueSeparator or Constants.IcsParameterSeparator;

    private static void AddUid(StringBuilder? uidLine, HashSet<string> uids)
    {
        var text = uidLine?.ToString() ?? string.Empty;
        var separator = text.IndexOf(Constants.IcsValueSeparator);
        if (separator >= 0)
        {
            uids.Add(text[(separator + 1)..].Trim());
        }
    }

    private static CalendarEvent? TryMap(
        IcalEvent source, IcalPeriod period, string calendarKey, DateTimeZone zone, string? ownerEmail, HashSet<string> sharedUids)
    {
        try
        {
            if (string.IsNullOrEmpty(source.Uid) || source.DtStart is null)
            {
                return null;
            }
            var isAllDay = !period.StartTime.HasTime;
            var start = ToInstant(period.StartTime, zone);
            var end = ResolveEnd(period, start, isAllDay, zone);
            var isRecurring = source.RecurrenceRule is not null
                || ToInstant(source.DtStart, zone) != start
                || source.RecurrenceIdentifier is not null
                || sharedUids.Contains(source.Uid);
            var id = isRecurring
                ? string.Join(Constants.CalendarKeySeparator, source.Uid, InstantPattern.ExtendedIso.Format(start))
                : source.Uid;

            return new CalendarEvent(
                calendarKey,
                id,
                start,
                end,
                isAllDay,
                MapShowAs(source, source.Status, ownerEmail),
                source.Summary,
                source.Categories.ToList(),
                source.Location,
                null,
                IsMeeting(source));
        }
        catch (Exception e) when (IsReadError(e))
        {
            return null;
        }
    }

    private static bool IsMeeting(IcalEvent source)
    {
        var organizer = Address(source.Organizer?.Value);
        return source.Attendees.Any(a =>
            !string.Equals(a.Type, Constants.IcsCuTypeRoom, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(a.Type, Constants.IcsCuTypeResource, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(Address(a.Value), organizer, StringComparison.OrdinalIgnoreCase));
    }

    private static bool OwnerDeclined(IcalEvent source, string? ownerEmail)
    {
        if (string.IsNullOrWhiteSpace(ownerEmail))
        {
            return false;
        }
        var owner = Address(ownerEmail);
        return source.Attendees.Any(a =>
            string.Equals(Address(a.Value), owner, StringComparison.OrdinalIgnoreCase)
            && string.Equals(a.ParticipationStatus, Constants.IcsPartStatDeclined, StringComparison.OrdinalIgnoreCase));
    }

    private static string Address(Uri? value) => Address(value?.OriginalString);

    private static string Address(string? value)
    {
        var text = value?.Trim() ?? string.Empty;
        return text.StartsWith(Constants.MailtoPrefix, StringComparison.OrdinalIgnoreCase)
            ? text[Constants.MailtoPrefix.Length..]
            : text;
    }

    private static Instant ResolveEnd(IcalPeriod period, Instant start, bool isAllDay, DateTimeZone zone)
    {
        var end = period.EffectiveEndTime is { } effectiveEnd ? ToInstant(effectiveEnd, zone) : start;
        if (end > start)
        {
            return end;
        }
        if (isAllDay)
        {
            return start.InZone(zone).Date.PlusDays(1).AtStartOfDayInZone(zone).ToInstant();
        }
        var wallLength = period.EffectiveEndTime is { } wallEnd ? wallEnd.Value - period.StartTime.Value : TimeSpan.Zero;
        return wallLength > TimeSpan.Zero ? start + NodaTime.Duration.FromTimeSpan(wallLength) : start;
    }

    private static ShowAs MapShowAs(IcalEvent source, string? status, string? ownerEmail)
    {
        if (string.Equals(source.Transparency, TransparentValue, StringComparison.OrdinalIgnoreCase) || OwnerDeclined(source, ownerEmail))
        {
            return ShowAs.Free;
        }
        return string.Equals(status, TentativeStatus, StringComparison.OrdinalIgnoreCase) ? ShowAs.Tentative : ShowAs.Busy;
    }

    private static Instant RawInstant(CalDateTime value) =>
        Instant.FromDateTimeUtc(DateTime.SpecifyKind(value.AsUtc, DateTimeKind.Utc));

    private static Instant ToInstant(CalDateTime value, DateTimeZone zone)
    {
        if (!value.HasTime)
        {
            return LocalDate.FromDateTime(value.Value).AtStartOfDayInZone(zone).ToInstant();
        }
        if (value.IsUtc)
        {
            return Instant.FromDateTimeUtc(DateTime.SpecifyKind(value.Value, DateTimeKind.Utc));
        }
        if (value.TzId is not null)
        {
            var tz = IcsTimeZones.Find(value.TzId) ?? throw new ArgumentException("The event uses an unknown time zone.");
            return LocalDateTime.FromDateTime(value.Value).InZoneLeniently(tz).ToInstant();
        }
        return LocalDateTime.FromDateTime(value.Value).InZoneLeniently(zone).ToInstant();
    }
}
