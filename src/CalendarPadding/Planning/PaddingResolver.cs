using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using CalendarPadding.Settings;

namespace CalendarPadding.Planning;

public static class PaddingResolver
{
    private static readonly ConcurrentDictionary<string, Regex> PadCategoryPatterns = new();

    public static Padding? Resolve(CalendarEvent e, PaddingSettings s)
    {
        if (e.Tag is not null
            || HasCategory(e, s.NoPaddingCategory)
            || !s.PadShowAs.Contains(e.ShowAs))
        {
            return null;
        }

        var fromCategory = FromPadCategory(e, s);
        if (fromCategory is not null)
        {
            return NonEmpty(fromCategory);
        }

        var rule = s.Rules.FirstOrDefault(r => Matches(r.Match, e));
        if (rule is not null)
        {
            return NonEmpty(new Padding(rule.Before, rule.After, rule.LabelBefore, rule.LabelAfter));
        }

        if (e.IsAllDay)
        {
            return null;
        }
        return NonEmpty(new Padding(s.DefaultBefore, s.DefaultAfter, s.DefaultLabel, s.DefaultLabel));
    }

    private static Padding? NonEmpty(Padding padding) =>
        padding.BeforeMinutes == 0 && padding.AfterMinutes == 0 ? null : padding;

    private static bool HasCategory(CalendarEvent e, string name) =>
        e.Categories.Any(c => c.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static Padding? FromPadCategory(CalendarEvent e, PaddingSettings s)
    {
        var pattern = PadCategoryPatterns.GetOrAdd(s.PadCategoryPrefix, BuildPadCategoryPattern);
        foreach (var category in e.Categories)
        {
            var match = pattern.Match(category.Trim());
            if (!match.Success)
            {
                continue;
            }
            if (!int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var before)
                || !int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var after))
            {
                continue;
            }
            if (before <= Constants.MaxPaddingMinutes && after <= Constants.MaxPaddingMinutes)
            {
                return new Padding(before, after, s.DefaultLabel, s.DefaultLabel);
            }
        }
        return null;
    }

    internal static bool Matches(EventMatch match, CalendarEvent e)
    {
        if (match.Meetings)
        {
            return e.IsMeeting && !e.IsAllDay;
        }
        if (!string.IsNullOrWhiteSpace(match.TitleContains))
        {
            return e.Title?.Contains(match.TitleContains, StringComparison.OrdinalIgnoreCase) == true;
        }
        if (!string.IsNullOrWhiteSpace(match.CategoryEquals))
        {
            return HasCategory(e, match.CategoryEquals);
        }
        if (!string.IsNullOrWhiteSpace(match.LocationContains))
        {
            return e.Location?.Contains(match.LocationContains, StringComparison.OrdinalIgnoreCase) == true;
        }
        return false;
    }

    private static Regex BuildPadCategoryPattern(string prefix) =>
        new($@"^{Regex.Escape(prefix)}\s+([0-9]{{1,3}})/([0-9]{{1,3}})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
}
