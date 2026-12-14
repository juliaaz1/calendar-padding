using System.Diagnostics;

namespace CalendarPadding.Running;

public static class HiddenLaunch
{
    public static void Start(string exePath, string[] args) => Launch(exePath, args)?.Dispose();

    // Starts exePath without a window, in workingDirectory or else the exe's own folder. The caller disposes the process.
    public static Process? Launch(string exePath, string[] args, string? workingDirectory = null)
    {
        var info = new ProcessStartInfo(exePath)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            WorkingDirectory = workingDirectory ?? Path.GetDirectoryName(exePath) ?? string.Empty
        };
        foreach (var argument in args)
        {
            info.ArgumentList.Add(argument);
        }
        return Process.Start(info);
    }
}
