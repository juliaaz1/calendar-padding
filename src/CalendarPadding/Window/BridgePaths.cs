using CalendarPadding.Running;

namespace CalendarPadding.Window;

// Where the window reads settings and sign-ins, and where the background service keeps its data.
internal sealed record BridgePaths(
    string SettingsFile, string DataFolder, string ServiceDataFolder, string? ExePath, string? BackgroundUnavailableReason)
{
    // Resolves the window's paths against currentDirectory and the service's paths against the program's folder.
    public static BridgePaths Resolve(Func<string, string?> getEnv, string currentDirectory, string? exePath)
    {
        var settingsSetting = getEnv(Constants.SettingsPathEnv) ?? Constants.DefaultSettingsPath;
        var dataSetting = getEnv(Constants.DataDirEnv) ?? Constants.DefaultDataDir;
        var settingsFile = Path.GetFullPath(settingsSetting, currentDirectory);
        var dataFolder = Path.GetFullPath(dataSetting, currentDirectory);
        var exeDir = exePath is null ? null : Path.GetDirectoryName(Path.GetFullPath(exePath));
        if (exeDir is null)
        {
            return new BridgePaths(settingsFile, dataFolder, dataFolder, null, BridgeConstants.ExeUnknown);
        }
        var serviceSettings = Path.GetFullPath(settingsSetting, exeDir);
        var serviceData = Path.GetFullPath(dataSetting, exeDir);
        var reason = SamePath(settingsFile, serviceSettings) && SamePath(dataFolder, serviceData)
            ? null
            : string.Format(BridgeConstants.BackgroundElsewhere, exeDir);
        return new BridgePaths(settingsFile, dataFolder, serviceData, exePath, reason);
    }

    internal static bool SamePath(string a, string b) => OwnExe.SamePath(a, b);
}
