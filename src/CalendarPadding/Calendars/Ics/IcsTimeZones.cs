using Ical.Net.CalendarComponents;
using NodaTime;
using NodaTime.TimeZones;

namespace CalendarPadding.Calendars.Ics;

public static class IcsTimeZones
{
    private static readonly AsyncLocal<IReadOnlyDictionary<string, DateTimeZone>?> FeedZones = new();

    public static DateTimeZone? Find(string? tzId)
    {
        if (string.IsNullOrWhiteSpace(tzId))
        {
            return null;
        }
        return FindKnown(tzId) ?? FeedZones.Value?.GetValueOrDefault(tzId);
    }

    public static DateTimeZone ResolveForOrdering(string tzId) => Find(tzId) ?? DateTimeZone.Utc;

    public static T WithFeedZones<T>(IEnumerable<VTimeZone> definitions, Func<T> read)
    {
        var zones = new Dictionary<string, DateTimeZone>(StringComparer.Ordinal);
        foreach (var definition in definitions)
        {
            if (string.IsNullOrEmpty(definition.TzId) || zones.ContainsKey(definition.TzId) || FindKnown(definition.TzId) is not null)
            {
                continue;
            }
            if (IcsDefinedZone.TryCreate(definition) is { } zone)
            {
                zones[definition.TzId] = zone;
            }
        }
        var previous = FeedZones.Value;
        FeedZones.Value = zones;
        try
        {
            return read();
        }
        finally
        {
            FeedZones.Value = previous;
        }
    }

    private static DateTimeZone? FindKnown(string tzId)
    {
        var zone = DateTimeZoneProviders.Tzdb.GetZoneOrNull(tzId);
        if (zone is not null)
        {
            return zone;
        }
        if (TzdbDateTimeZoneSource.Default.WindowsMapping.PrimaryMapping.TryGetValue(tzId, out var ianaId))
        {
            return DateTimeZoneProviders.Tzdb.GetZoneOrNull(ianaId);
        }
        return tzId.StartsWith(Constants.IcsTzidPrefixMarker) ? FindPrefixed(tzId) : null;
    }

    private static DateTimeZone? FindPrefixed(string tzId)
    {
        for (var slash = tzId.IndexOf(Constants.IcsTzidPrefixMarker); slash >= 0; slash = tzId.IndexOf(Constants.IcsTzidPrefixMarker, slash + 1))
        {
            var zone = DateTimeZoneProviders.Tzdb.GetZoneOrNull(tzId[(slash + 1)..]);
            if (zone is not null)
            {
                return zone;
            }
        }
        return null;
    }
}
