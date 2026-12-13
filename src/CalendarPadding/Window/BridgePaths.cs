using CalendarPadding.Running;

namespace CalendarPadding.Window;

// Where the window reads settings and sign-ins, and where the background service keeps its data.
internal sealed record BridgePaths(
    string SettingsFile, string DataFolder, string ServiceDataFolder, string? ExePath, string? BackgroundUnavailableReason)
{
    private static readonly string[] PathVariables = [Constants.SettingsPathEnv, Constants.DataDirEnv];

    // Resolves the window's paths with getEnv against currentDirectory, and the service's paths with serviceEnv against the
    // program's folder. serviceEnv is the environment the service started at sign-in gets, getEnv when not given.
    public static BridgePaths Resolve(
        Func<string, string?> getEnv, string currentDirectory, string? exePath, Func<string, string?>? serviceEnv = null)
    {
        serviceEnv ??= getEnv;
        var settingsFile = Path.GetFullPath(getEnv(Constants.SettingsPathEnv) ?? Constants.DefaultSettingsPath, currentDirectory);
        var dataFolder = Path.GetFullPath(getEnv(Constants.DataDirEnv) ?? Constants.DefaultDataDir, currentDirectory);
        var exeDir = exePath is null ? null : Path.GetDirectoryName(Path.GetFullPath(exePath));
        if (exeDir is null)
        {
            return new BridgePaths(settingsFile, dataFolder, dataFolder, null, BridgeConstants.ExeUnknown);
        }
        var serviceSettings = Path.GetFullPath(serviceEnv(Constants.SettingsPathEnv) ?? Constants.DefaultSettingsPath, exeDir);
        var serviceData = Path.GetFullPath(serviceEnv(Constants.DataDirEnv) ?? Constants.DefaultDataDir, exeDir);
        if (SamePath(settingsFile, serviceSettings) && SamePath(dataFolder, serviceData))
        {
            return new BridgePaths(settingsFile, dataFolder, serviceData, exePath, null);
        }
        var onlyHere = PathVariables
            .Where(name => !string.IsNullOrWhiteSpace(getEnv(name)) && string.IsNullOrWhiteSpace(serviceEnv(name)))
            .ToList();
        var reason = onlyHere.Count > 0
            ? EnvironmentText.PathsOnlyInWindow(onlyHere)
            : string.Format(BridgeConstants.BackgroundElsewhere, exeDir);
        return new BridgePaths(settingsFile, dataFolder, serviceData, exePath, reason);
    }

    internal static bool SamePath(string a, string b) => OwnExe.SamePath(a, b);
}
