using CalendarPadding.Window;
using NodaTime;

namespace CalendarPadding.Tests;

public sealed class TimeZoneListTests
{
    private static readonly Instant Winter = Instant.FromUtc(2026, 1, 15, 12, 0);
    private static readonly Instant Summer = Instant.FromUtc(2026, 7, 15, 12, 0);

    [Fact]
    public void Zones_HaveCityAndOffset()
    {
        var zones = TimeZoneList.All(Winter);

        var la = Assert.Single(zones, z => z.Id == "America/Los_Angeles");
        Assert.Equal("Los Angeles", la.City);
        Assert.Equal("UTC-8", la.Offset);
        Assert.Equal("UTC+5:30", Assert.Single(zones, z => z.Id == "Asia/Kolkata").Offset);
        Assert.Equal("UTC", Assert.Single(zones, z => z.Id == "Europe/London").Offset);
        Assert.Equal("UTC+1", Assert.Single(zones, z => z.Id == "Europe/Amsterdam").Offset);
        Assert.Equal("UTC-3:30", Assert.Single(zones, z => z.Id == "America/St_Johns").Offset);
        Assert.Equal("Buenos Aires", Assert.Single(zones, z => z.Id == "America/Argentina/Buenos_Aires").City);
    }

    [Fact]
    public void Offsets_FollowDaylightTime()
    {
        Assert.Equal("UTC-7", Assert.Single(TimeZoneList.All(Summer), z => z.Id == "America/Los_Angeles").Offset);
        Assert.Equal("UTC+1", Assert.Single(TimeZoneList.All(Summer), z => z.Id == "Europe/London").Offset);
    }

    [Fact]
    public void Zones_IncludeRegionLinks_AndLeaveOutOtherIds()
    {
        var zones = TimeZoneList.All(Winter);
        var ids = zones.Select(z => z.Id).ToList();

        Assert.Equal("Amsterdam", Assert.Single(zones, z => z.Id == "Europe/Amsterdam").City);
        Assert.Contains("Europe/Oslo", ids);
        Assert.Contains("Europe/Stockholm", ids);
        Assert.Equal("UTC", Assert.Single(zones, z => z.Id == "UTC").Offset);
        Assert.DoesNotContain(ids, id => id.StartsWith("Etc/", StringComparison.Ordinal));
        Assert.DoesNotContain("CST6CDT", ids);
        Assert.DoesNotContain("EST", ids);
        Assert.DoesNotContain("CET", ids);
        Assert.DoesNotContain("US/Pacific", ids);
        Assert.All(ids.Where(id => id != "UTC"), id => Assert.Contains('/', id));
    }

    [Fact]
    public void Zones_SameCityAndZone_AreListedOnce()
    {
        var zones = TimeZoneList.All(Winter);

        Assert.Equal("America/Argentina/Buenos_Aires", Assert.Single(zones, z => z.City == "Buenos Aires").Id);
        Assert.Equal(zones.Count, zones.Select(z => z.Id).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Zones_AreSortedByOffsetThenCity()
    {
        var zones = TimeZoneList.All(Winter);
        var offsets = zones.Select(z => DateTimeZoneProviders.Tzdb[z.Id].GetUtcOffset(Winter)).ToList();

        for (var i = 1; i < zones.Count; i++)
        {
            Assert.True(offsets[i - 1] <= offsets[i], $"{zones[i - 1].Id} before {zones[i].Id}");
            if (offsets[i - 1] == offsets[i])
            {
                Assert.True(string.CompareOrdinal(zones[i - 1].City, zones[i].City) <= 0, $"{zones[i - 1].City} before {zones[i].City}");
            }
        }
    }
}
