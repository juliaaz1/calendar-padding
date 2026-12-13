using CalendarPadding.Running;

namespace CalendarPadding.Window;

// Where the window reads settings and sign-ins, and where the background service keeps its data. ServiceDataFolder is the
// folder a service started from the window uses. BackgroundUnavailableReason stops Start and the Run in the background
// switch. SwitchOnlyReason stops only the switch.
internal sealed record BridgePaths(
    string SettingsFile,
    string DataFolder,
    string ServiceDataFolder,
    string? ExePath,
    string? BackgroundUnavailableReason,
    string? SwitchOnlyReason = null)
{
    // Why the Run in the background switch can't be used, or null when it can.
    public string? SwitchUnavailableReason => BackgroundUnavailableReason ?? SwitchOnlyReason;

    // Resolves the window's paths with getEnv against currentDirectory, and the paths of a service started from the window
    // with getEnv against the program's folder. serviceEnv is the environment the service started at sign-in gets. When it
    // is given and gives other paths, the switch is unavailable.
    public static BridgePaths Resolve(
        Func<string, string?> getEnv, string currentDirectory, string? exePath, Func<string, string?>? serviceEnv = null)
    {
        var settingsFile = Path.GetFullPath(getEnv(Constants.SettingsPathEnv) ?? Constants.DefaultSettingsPath, currentDirectory);
        var dataFolder = Path.GetFullPath(getEnv(Constants.DataDirEnv) ?? Constants.DefaultDataDir, currentDirectory);
        var exeDir = exePath is null ? null : Path.GetDirectoryName(Path.GetFullPath(exePath));
        if (exeDir is null)
        {
            return new BridgePaths(settingsFile, dataFolder, dataFolder, null, BridgeConstants.ExeUnknown);
        }
        var startedSettings = Path.GetFullPath(getEnv(Constants.SettingsPathEnv) ?? Constants.DefaultSettingsPath, exeDir);
        var startedData = Path.GetFullPath(getEnv(Constants.DataDirEnv) ?? Constants.DefaultDataDir, exeDir);
        if (!SamePath(settingsFile, startedSettings) || !SamePath(dataFolder, startedData))
        {
            return new BridgePaths(settingsFile, dataFolder, startedData, exePath, string.Format(BridgeConstants.BackgroundElsewhere, exeDir));
        }
        return new BridgePaths(
            settingsFile, dataFolder, startedData, exePath, null, serviceEnv is null ? null : SwitchReason(getEnv, serviceEnv, exeDir));
    }

    internal static bool SamePath(string a, string b) => OwnExe.SamePath(a, b);

    // Null when serviceEnv gives the same settings file and data folder as getEnv. Else names the variables that differ,
    // as set only for the window when serviceEnv has none of them.
    private static string? SwitchReason(Func<string, string?> getEnv, Func<string, string?> serviceEnv, string exeDir)
    {
        var differ = new List<string>();
        AddWhenDifferent(differ, Constants.SettingsPathEnv, Constants.DefaultSettingsPath, getEnv, serviceEnv, exeDir);
        AddWhenDifferent(differ, Constants.DataDirEnv, Constants.DefaultDataDir, getEnv, serviceEnv, exeDir);
        if (differ.Count == 0)
        {
            return null;
        }
        return differ.All(name => string.IsNullOrWhiteSpace(serviceEnv(name)))
            ? EnvironmentText.PathsOnlyInWindow(differ)
            : EnvironmentText.PathsDifferFromSaved(differ);
    }

    private static void AddWhenDifferent(
        List<string> differ, string name, string fallback, Func<string, string?> getEnv, Func<string, string?> serviceEnv, string exeDir)
    {
        if (!SamePath(Path.GetFullPath(getEnv(name) ?? fallback, exeDir), Path.GetFullPath(serviceEnv(name) ?? fallback, exeDir)))
        {
            differ.Add(name);
        }
    }
}
