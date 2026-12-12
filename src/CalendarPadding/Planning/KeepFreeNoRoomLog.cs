using Microsoft.Extensions.Logging;
using NodaTime;
using NodaTime.Text;

namespace CalendarPadding.Planning;

internal sealed record KeepFreeNoRoom(LocalDate Date, int RuleIndex, string Label, int Minutes);

public sealed class KeepFreeNoRoomLog
{
    private static readonly LocalDatePattern DatePattern =
        LocalDatePattern.CreateWithInvariantCulture(Constants.DailyLimitDateFormat);

    private HashSet<KeepFreeNoRoom> _lastRun = [];

    internal void Report(IReadOnlyList<KeepFreeNoRoom> days, ILogger logger)
    {
        foreach (var day in days.Where(d => !_lastRun.Contains(d)))
        {
            logger.LogInformation(
                "No room to keep {Minutes} minutes free for {Label} on {Date}",
                day.Minutes,
                day.Label,
                DatePattern.Format(day.Date));
        }
        _lastRun = days.ToHashSet();
    }
}
