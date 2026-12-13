using System.Text.RegularExpressions;
using CalendarPadding.Settings;

namespace CalendarPadding.Running;

// The environment variables the background service needs from the window's process.
public static partial class BackgroundEnvironment
{
    // The variable names each extra calendar's urlEnv, usernameEnv and passwordEnv give.
    public static IReadOnlyList<string> NamedBySettings(PaddingSettings? settings) =>
        settings is null
            ? []
            : settings.ExtraCalendars
                .SelectMany(c => new[] { c.UrlEnv, c.UsernameEnv, c.PasswordEnv })
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(name => name!)
                .Distinct(StringComparer.Ordinal)
                .ToList();

    // Every PAD_ variable among processNames and every variable the settings name, sorted, without names an entry can't hold.
    public static IReadOnlyList<string> Needed(IEnumerable<string> processNames, PaddingSettings? settings) =>
        processNames
            .Where(name => name.StartsWith(BackgroundConstants.VariablePrefix, StringComparison.OrdinalIgnoreCase))
            .Concat(NamedBySettings(settings))
            .Where(name => VariableName().IsMatch(name))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

    // The variables an entry gives the service: the settings file and data folder as full paths, then each needed variable
    // that is set in processEnv.
    public static IReadOnlyDictionary<string, string> ForEntry(
        Func<string, string?> processEnv, IEnumerable<string> processNames, PaddingSettings? settings, string settingsFile, string dataFolder)
    {
        var values = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in Needed(processNames, settings))
        {
            if (processEnv(name) is { Length: > 0 } value)
            {
                values[name] = value;
            }
        }
        values[Constants.SettingsPathEnv] = Path.GetFullPath(settingsFile);
        values[Constants.DataDirEnv] = Path.GetFullPath(dataFolder);
        return values;
    }

    // The needed variables that are set in processEnv and blank in serviceEnv. The settings file and data folder variables
    // are left out.
    public static IReadOnlyList<string> OnlyInProcess(
        Func<string, string?> processEnv, IEnumerable<string> processNames, PaddingSettings? settings, Func<string, string?> serviceEnv) =>
        Needed(processNames, settings)
            .Where(name => name is not (Constants.SettingsPathEnv or Constants.DataDirEnv))
            .Where(name => !string.IsNullOrWhiteSpace(processEnv(name)) && string.IsNullOrWhiteSpace(serviceEnv(name)))
            .ToList();

    // The names of this process's environment variables.
    public static IReadOnlyCollection<string> ProcessNames() =>
        Environment.GetEnvironmentVariables().Keys.Cast<object>().Select(key => key.ToString()!).ToList();

    [GeneratedRegex(BackgroundConstants.VariableNamePattern)]
    private static partial Regex VariableName();
}
