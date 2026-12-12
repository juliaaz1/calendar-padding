using System.Globalization;
using NodaTime;
using NodaTime.TimeZones;

namespace CalendarPadding.Window;

internal static class TimeZoneList
{
    // UTC plus every tzdb zone under a region folder, links included, with its city and its UTC offset at now.
    // Ids that give the same city and zone keep one entry, the canonical id when there is one. Sorted by offset, then city.
    public static IReadOnlyList<TimeZoneEntry> All(Instant now)
    {
        var canonical = TzdbDateTimeZoneSource.Default.CanonicalIdMap;
        var regional = canonical.Keys
            .Where(id => BridgeConstants.ZoneRegions.Any(region => id.StartsWith(region, StringComparison.Ordinal)))
            .GroupBy(id => new { City = City(id), Zone = canonical[id] })
            .Select(group => group.OrderBy(id => id != canonical[id]).ThenBy(id => id, StringComparer.Ordinal).First());
        return regional
            .Append(BridgeConstants.UtcZoneId)
            .Select(id => new { Id = id, Offset = DateTimeZoneProviders.Tzdb[id].GetUtcOffset(now) })
            .OrderBy(zone => zone.Offset)
            .ThenBy(zone => City(zone.Id), StringComparer.Ordinal)
            .ThenBy(zone => zone.Id, StringComparer.Ordinal)
            .Select(zone => new TimeZoneEntry(zone.Id, City(zone.Id), OffsetText(zone.Offset)))
            .ToList();
    }

    private static string City(string id) =>
        id[(id.LastIndexOf(BridgeConstants.ZoneIdSeparator) + 1)..].Replace(BridgeConstants.ZoneIdSpaceMarker, BridgeConstants.Space);

    private static string OffsetText(Offset offset)
    {
        var seconds = offset.Seconds;
        if (seconds == 0)
        {
            return BridgeConstants.ZoneOffsetPrefix;
        }
        var sign = seconds < 0 ? BridgeConstants.ZoneOffsetMinus : BridgeConstants.ZoneOffsetPlus;
        var total = TimeSpan.FromSeconds(Math.Abs(seconds));
        var hours = (int)total.TotalHours;
        return total.Minutes == 0
            ? string.Format(CultureInfo.InvariantCulture, BridgeConstants.ZoneOffsetHoursFormat, BridgeConstants.ZoneOffsetPrefix, sign, hours)
            : string.Format(CultureInfo.InvariantCulture, BridgeConstants.ZoneOffsetMinutesFormat, BridgeConstants.ZoneOffsetPrefix, sign, hours, total.Minutes);
    }
}
