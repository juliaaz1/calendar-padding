using System.Globalization;
using CalendarPadding.Planning;
using NodaTime;

namespace CalendarPadding.Calendars.Graph;

public static class GraphEventMapper
{
    private const int NoonHour = 12;

    public static CalendarEvent? Map(Event e, string calendarKey, DateTimeZone zone)
    {
        if (e.IsCancelled == true || e.Id is null)
        {
            return null;
        }
        var start = ParseUtc(e.Start);
        var end = ParseUtc(e.End);
        if (start is null || end is null)
        {
            return null;
        }

        var isAllDay = e.IsAllDay == true;
        var startInstant = isAllDay ? ToLocalMidnight(start.Value, zone) : start.Value;
        var endInstant = isAllDay ? ToLocalMidnight(end.Value, zone) : end.Value;

        return new CalendarEvent(
            calendarKey,
            e.Id,
            startInstant,
            endInstant,
            isAllDay,
            MapShowAs(e.ShowAs),
            e.Subject,
            e.Categories?.ToList() ?? [],
            e.Location?.DisplayName,
            ReadTag(e),
            IsMeeting(e),
            Property(e, Constants.OwnerPropertyId));
    }

    private static ShowAs MapShowAs(FreeBusyStatus? status) => status switch
    {
        FreeBusyStatus.Free => ShowAs.Free,
        FreeBusyStatus.Tentative => ShowAs.Tentative,
        FreeBusyStatus.Busy => ShowAs.Busy,
        FreeBusyStatus.Oof => ShowAs.OutOfOffice,
        FreeBusyStatus.WorkingElsewhere => ShowAs.WorkingElsewhere,
        _ => ShowAs.Unknown
    };

    private static BlockTag? ReadTag(Event e)
    {
        if (e.IsOrganizer == false)
        {
            return null;
        }
        return BlockTag.TryParse(Property(e, Constants.BlockPropertyId));
    }

    private static string? Property(Event e, string id) =>
        e.SingleValueExtendedProperties?.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase))?.Value;

    private static bool IsMeeting(Event e) =>
        e.IsOrganizer == false || e.Attendees?.Any(a => a.Type != AttendeeType.Resource) == true;

    // The time, or null when it is missing, cannot be parsed or is given in a zone other than UTC.
    private static Instant? ParseUtc(DateTimeTimeZone? value)
    {
        if (value?.DateTime is null
            || (value.TimeZone is not null
                && !string.Equals(value.TimeZone, Constants.GraphUtcTimeZone, StringComparison.OrdinalIgnoreCase))
            || !DateTime.TryParse(
                value.DateTime,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var parsed))
        {
            return null;
        }
        return Instant.FromDateTimeUtc(DateTime.SpecifyKind(parsed, DateTimeKind.Utc));
    }

    private static Instant ToLocalMidnight(Instant utc, DateTimeZone zone)
    {
        var utcDateTime = utc.InUtc().LocalDateTime;
        if (utcDateTime.TimeOfDay == LocalTime.Midnight)
        {
            return utcDateTime.Date.AtStartOfDayInZone(zone).ToInstant();
        }
        var local = utc.InZone(zone).LocalDateTime;
        var date = local.Hour >= NoonHour ? local.Date.PlusDays(1) : local.Date;
        return date.AtStartOfDayInZone(zone).ToInstant();
    }
}
