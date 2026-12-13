using System.Text;

namespace CalendarPadding.Calendars.Ics;

// Header holds the first calendar's own property lines. Zones and Events hold each VTIMEZONE and VEVENT block as text.
internal sealed record IcsParts(IReadOnlyList<string> Header, IReadOnlyList<string> Zones, IReadOnlyList<string> Events);

// Splits iCalendar text into its calendar property lines, VTIMEZONE blocks and VEVENT blocks, and joins them back. Other
// components are left out. A VEVENT block ends at the next END:VEVENT line, or where the next VEVENT begins.
internal static class IcsComponentSplitter
{
    private static readonly string[] LineBreaks = ["\r\n", "\n", "\r"];

    public static IcsParts Split(string text)
    {
        var header = new List<string>();
        var zones = new List<string>();
        var events = new List<string>();
        var calendars = 0;
        StringBuilder? block = null;
        string? blockName = null;
        foreach (var line in text.Split(LineBreaks, StringSplitOptions.None))
        {
            if (block is not null)
            {
                if (blockName == Constants.VEventComponent && IsLine(line, Constants.IcsBeginPrefix, Constants.VEventComponent))
                {
                    events.Add(block.ToString());
                    block = new StringBuilder(line).Append(Constants.IcsLineEnd);
                    continue;
                }
                block.Append(line).Append(Constants.IcsLineEnd);
                if (IsLine(line, Constants.IcsEndPrefix, blockName!))
                {
                    AddBlock(blockName!, block.ToString(), zones, events);
                    block = null;
                }
                continue;
            }
            if (IsLine(line, Constants.IcsBeginPrefix, Constants.VCalendarComponent))
            {
                calendars++;
            }
            else if (line.StartsWith(Constants.IcsBeginPrefix, StringComparison.OrdinalIgnoreCase))
            {
                blockName = line[Constants.IcsBeginPrefix.Length..].Trim().ToUpperInvariant();
                block = new StringBuilder(line).Append(Constants.IcsLineEnd);
            }
            else if (calendars == 1 && line.Length > 0 && !IsLine(line, Constants.IcsEndPrefix, Constants.VCalendarComponent))
            {
                header.Add(line);
            }
        }
        if (block is not null)
        {
            AddBlock(blockName!, block.ToString(), zones, events);
        }
        return new IcsParts(header, zones, events);
    }

    public static string Join(IEnumerable<string> header, IEnumerable<string> zones, IEnumerable<string> events)
    {
        var text = new StringBuilder(Constants.IcsCalendarStart).Append(Constants.IcsLineEnd);
        foreach (var line in header)
        {
            text.Append(line).Append(Constants.IcsLineEnd);
        }
        foreach (var block in zones.Concat(events))
        {
            text.Append(block);
        }
        return text.Append(Constants.IcsEndPrefix).Append(Constants.VCalendarComponent).Append(Constants.IcsLineEnd).ToString();
    }

    // The block's content lines, with each folded line joined to the line before it.
    public static IReadOnlyList<string> UnfoldedLines(string block)
    {
        var lines = new List<string>();
        foreach (var line in block.Split(LineBreaks, StringSplitOptions.None))
        {
            if (line.Length > 0 && line[0] is ' ' or '\t' && lines.Count > 0)
            {
                lines[^1] += line[1..];
            }
            else if (line.Length > 0)
            {
                lines.Add(line);
            }
        }
        return lines;
    }

    private static void AddBlock(string name, string block, List<string> zones, List<string> events)
    {
        if (name == Constants.VEventComponent)
        {
            events.Add(block);
        }
        else if (name == Constants.VTimeZoneComponent)
        {
            zones.Add(block);
        }
    }

    private static bool IsLine(string line, string prefix, string name) =>
        line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
        && line.AsSpan(prefix.Length).Trim().Equals(name, StringComparison.OrdinalIgnoreCase);
}
