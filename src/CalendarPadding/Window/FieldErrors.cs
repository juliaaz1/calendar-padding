using System.Text.RegularExpressions;
using CalendarPadding.Settings;

namespace CalendarPadding.Window;

// Pairs each settings error with the setting it names, such as rules[2].before. Errors that name no setting get an empty path.
internal static partial class FieldErrors
{
    public static List<FieldError> From(IReadOnlyList<string> errors, SettingsDocument? document) =>
        errors.Select(error => new FieldError(PathOf(error, document), error)).ToList();

    private static string PathOf(string error, SettingsDocument? document)
    {
        var calendar = ExtraCalendarError().Match(error);
        if (calendar.Success)
        {
            return CalendarPath(document, c => c?.Key == calendar.Groups[BridgeConstants.KeyGroup].Value);
        }
        if (error.StartsWith(BridgeConstants.ExtraCalendarNoKeyPrefix, StringComparison.Ordinal))
        {
            return CalendarPath(document, c => string.IsNullOrWhiteSpace(c?.Key));
        }
        var field = FieldPath().Match(error);
        return field.Success ? field.Groups[BridgeConstants.PathGroup].Value : string.Empty;
    }

    private static string CalendarPath(SettingsDocument? document, Func<ExtraCalendarDto?, bool> match)
    {
        var index = document?.ExtraCalendars?.FindIndex(c => match(c));
        return index is null or < 0
            ? BridgeConstants.ExtraCalendarsField
            : string.Format(System.Globalization.CultureInfo.InvariantCulture, BridgeConstants.FieldIndexFormat, BridgeConstants.ExtraCalendarsField, index);
    }

    [GeneratedRegex(BridgeConstants.ExtraCalendarErrorPattern)]
    private static partial Regex ExtraCalendarError();

    [GeneratedRegex(BridgeConstants.FieldPathPattern)]
    private static partial Regex FieldPath();
}
