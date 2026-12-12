using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Win32;

namespace CalendarPadding.Running;

// The sign-in entry that starts the service. ExePath is the program it starts, or null when the entry can't be read.
public sealed record BackgroundEntry(string? ExePath);

public interface IBackgroundStart
{
    // True when turning the entry on or off also starts or stops the service.
    bool StartsAndStops { get; }

    // The entry, or null when there is none.
    BackgroundEntry? Read();

    bool IsEnabled();

    // Writes the entry for exePath, replacing an entry for another copy.
    void Enable(string exePath);

    void Disable();
}

public interface IRunKey
{
    string? Get(string name);
    void Set(string name, string value);
    void Delete(string name);
}

public interface ICommandRunner
{
    void Run(string fileName, IReadOnlyList<string> arguments);
}

public static class BackgroundStart
{
    public static IBackgroundStart ForThisSystem()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsWindows())
        {
            return new WindowsBackgroundStart(new RegistryRunKey());
        }
        return OperatingSystem.IsMacOS()
            ? new MacBackgroundStart(home, () => (int)GetUserId(), new ProcessCommandRunner())
            : new LinuxBackgroundStart(home, new ProcessCommandRunner());
    }

    [DllImport("libc", EntryPoint = "getuid")]
    private static extern uint GetUserId();
}

public sealed class WindowsBackgroundStart(IRunKey runKey) : IBackgroundStart
{
    public bool StartsAndStops => false;

    public BackgroundEntry? Read()
    {
        var command = runKey.Get(BackgroundConstants.RunKeyValueName);
        return command is null ? null : new BackgroundEntry(ExePathOf(command));
    }

    public bool IsEnabled() => Read() is not null;

    public void Enable(string exePath) =>
        runKey.Set(
            BackgroundConstants.RunKeyValueName,
            string.Format(BackgroundConstants.RunKeyCommandFormat, exePath, Constants.CommandRun, BackgroundConstants.HiddenFlag));

    public void Disable() => runKey.Delete(BackgroundConstants.RunKeyValueName);

    // The program in a Run command line: the quoted first part, or the text up to the first space.
    internal static string? ExePathOf(string command)
    {
        var text = command.Trim();
        if (text.StartsWith(BackgroundConstants.CommandQuote))
        {
            var end = text.IndexOf(BackgroundConstants.CommandQuote, 1);
            return end > 1 ? text[1..end] : null;
        }
        var space = text.IndexOf(BackgroundConstants.CommandSeparator);
        var path = space < 0 ? text : text[..space];
        return path.Length > 0 ? path : null;
    }
}

public sealed class MacBackgroundStart(string homeDir, Func<int> userId, ICommandRunner runner) : IBackgroundStart
{
    private string PlistPath =>
        Path.Combine([homeDir, .. BackgroundConstants.LaunchAgentsFolder, BackgroundConstants.LaunchAgentLabel + BackgroundConstants.LaunchAgentExtension]);

    private string Domain => string.Format(BackgroundConstants.LaunchctlDomainFormat, userId());

    public bool StartsAndStops => true;

    public BackgroundEntry? Read()
    {
        string text;
        try
        {
            text = File.ReadAllText(PlistPath);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        return new BackgroundEntry(ExePathOf(text));
    }

    public bool IsEnabled() => File.Exists(PlistPath);

    public void Enable(string exePath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PlistPath)!);
        File.WriteAllText(
            PlistPath,
            string.Format(
                BackgroundConstants.PlistFormat,
                BackgroundConstants.LaunchAgentLabel,
                SecurityElement.Escape(exePath),
                SecurityElement.Escape(Path.GetDirectoryName(exePath))));
        BootOut();
        runner.Run(BackgroundConstants.LaunchctlCommand, [BackgroundConstants.LaunchctlBootstrap, Domain, PlistPath]);
    }

    public void Disable()
    {
        if (!File.Exists(PlistPath))
        {
            return;
        }
        try
        {
            BootOut();
        }
        finally
        {
            File.Delete(PlistPath);
        }
    }

    // The first ProgramArguments entry of a LaunchAgent, or null when the text isn't such a plist.
    internal static string? ExePathOf(string plist)
    {
        XDocument document;
        try
        {
            using var reader = XmlReader.Create(
                new StringReader(plist), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            document = XDocument.Load(reader);
        }
        catch (XmlException)
        {
            return null;
        }
        var key = document.Root?.Element(BackgroundConstants.PlistDict)?.Elements(BackgroundConstants.PlistKey)
            .FirstOrDefault(k => k.Value == BackgroundConstants.PlistProgramArguments);
        var array = key?.ElementsAfterSelf().FirstOrDefault();
        return array?.Name == BackgroundConstants.PlistArray ? array.Element(BackgroundConstants.PlistString)?.Value : null;
    }

    private void BootOut()
    {
        try
        {
            runner.Run(BackgroundConstants.LaunchctlCommand, [BackgroundConstants.LaunchctlBootout, Domain, PlistPath]);
        }
        catch (InvalidOperationException)
        {
        }
    }
}

public sealed class LinuxBackgroundStart(string homeDir, ICommandRunner runner) : IBackgroundStart
{
    private string UnitPath => Path.Combine([homeDir, .. BackgroundConstants.SystemdUserFolder, BackgroundConstants.SystemdUnitName]);

    public bool StartsAndStops => true;

    public BackgroundEntry? Read()
    {
        string[] lines;
        try
        {
            lines = File.ReadAllLines(UnitPath);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        var execStart = lines.FirstOrDefault(l => l.StartsWith(BackgroundConstants.SystemdExecStartPrefix, StringComparison.Ordinal));
        return new BackgroundEntry(execStart is null ? null : ExePathOf(execStart[BackgroundConstants.SystemdExecStartPrefix.Length..]));
    }

    public bool IsEnabled() => File.Exists(UnitPath);

    public void Enable(string exePath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(UnitPath)!);
        File.WriteAllText(
            UnitPath,
            string.Format(
                BackgroundConstants.UnitFormat,
                EscapeExecStart(exePath),
                Path.GetDirectoryName(exePath)!.Replace(BackgroundConstants.Percent, BackgroundConstants.EscapedPercent)));
        Systemctl(BackgroundConstants.SystemctlDaemonReload);
        Systemctl(BackgroundConstants.SystemctlEnable, BackgroundConstants.SystemdUnitName);
        Systemctl(BackgroundConstants.SystemctlRestart, BackgroundConstants.SystemdUnitName);
    }

    public void Disable()
    {
        if (!File.Exists(UnitPath))
        {
            return;
        }
        Systemctl(BackgroundConstants.SystemctlDisable, BackgroundConstants.SystemctlNow, BackgroundConstants.SystemdUnitName);
        File.Delete(UnitPath);
    }

    private void Systemctl(params string[] arguments) =>
        runner.Run(BackgroundConstants.SystemctlCommand, [BackgroundConstants.SystemctlUser, .. arguments]);

    private static string EscapeExecStart(string value) =>
        value.Replace(BackgroundConstants.Backslash, BackgroundConstants.EscapedBackslash)
            .Replace(BackgroundConstants.Quote, BackgroundConstants.EscapedQuote)
            .Replace(BackgroundConstants.Percent, BackgroundConstants.EscapedPercent)
            .Replace(BackgroundConstants.Dollar, BackgroundConstants.EscapedDollar);

    // The program in an ExecStart value written by Enable: the quoted first word with its escapes undone.
    internal static string? ExePathOf(string execStart)
    {
        var text = execStart.TrimStart();
        if (!text.StartsWith(BackgroundConstants.CommandQuote))
        {
            var space = text.IndexOf(BackgroundConstants.CommandSeparator);
            return Unescape(space < 0 ? text : text[..space]);
        }
        var path = new StringBuilder();
        for (var i = 1; i < text.Length; i++)
        {
            var c = text[i];
            if (c == BackgroundConstants.CommandQuote)
            {
                return path.ToString();
            }
            if (c == BackgroundConstants.EscapeChar && i + 1 < text.Length)
            {
                path.Append(text[++i]);
            }
            else if (c is BackgroundConstants.PercentChar or BackgroundConstants.DollarChar && i + 1 < text.Length && text[i + 1] == c)
            {
                path.Append(c);
                i++;
            }
            else
            {
                path.Append(c);
            }
        }
        return null;
    }

    private static string Unescape(string value) =>
        value.Replace(BackgroundConstants.EscapedPercent, BackgroundConstants.Percent)
            .Replace(BackgroundConstants.EscapedDollar, BackgroundConstants.Dollar);
}

internal sealed class RegistryRunKey : IRunKey
{
    public string? Get(string name)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }
        using var key = Registry.CurrentUser.OpenSubKey(BackgroundConstants.RunKeyPath);
        return key?.GetValue(name) as string;
    }

    public void Set(string name, string value)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }
        using var key = Registry.CurrentUser.CreateSubKey(BackgroundConstants.RunKeyPath);
        key.SetValue(name, value, RegistryValueKind.String);
    }

    public void Delete(string name)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }
        using var key = Registry.CurrentUser.OpenSubKey(BackgroundConstants.RunKeyPath, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }
}

internal sealed class ProcessCommandRunner : ICommandRunner
{
    public void Run(string fileName, IReadOnlyList<string> arguments)
    {
        var info = new ProcessStartInfo(fileName) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }
        using var process = Process.Start(info) ?? throw new InvalidOperationException(fileName);
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(string.Format(BackgroundConstants.CommandFailedMessage, fileName, process.ExitCode));
        }
    }
}
