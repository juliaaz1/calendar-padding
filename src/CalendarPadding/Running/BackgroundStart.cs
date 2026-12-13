using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using CalendarPadding.Security;
using Microsoft.Win32;

namespace CalendarPadding.Running;

// The sign-in entry that starts the service. ExePath is the program it starts, or null when the entry can't be read.
// Environment holds the variables the entry gives the service, or is null when the entry gives none.
public sealed record BackgroundEntry(string? ExePath, IReadOnlyDictionary<string, string>? Environment = null);

public interface IBackgroundStart
{
    // True when turning the entry on or off also starts or stops the service.
    bool StartsAndStops { get; }

    // True when the entry gives the service the variables passed to Enable. False when the service gets the user's saved variables.
    bool CarriesEnvironment { get; }

    // The entry, or null when there is none.
    BackgroundEntry? Read();

    bool IsEnabled();

    // Writes the entry for exePath, replacing an entry for another copy. Where CarriesEnvironment is true, the entry gives
    // the service the environment variables in environment.
    void Enable(string exePath, IReadOnlyDictionary<string, string>? environment = null);

    void Disable();

    // Starts the service through the entry. Only where StartsAndStops is true.
    void StartNow();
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

// The environment variables saved for the Windows user and the computer, which a program started at sign-in gets.
public static class SavedEnvironment
{
    // The user's saved value, else the computer's. Elsewhere, this process's value.
    public static string? Get(string name) =>
        OperatingSystem.IsWindows()
            ? Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.User)
                ?? Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.Machine)
            : Environment.GetEnvironmentVariable(name);
}

public sealed class WindowsBackgroundStart(IRunKey runKey) : IBackgroundStart
{
    public bool StartsAndStops => false;

    public bool CarriesEnvironment => false;

    public BackgroundEntry? Read()
    {
        var command = runKey.Get(BackgroundConstants.RunKeyValueName);
        return command is null ? null : new BackgroundEntry(ExePathOf(command));
    }

    public bool IsEnabled() => Read() is not null;

    public void Enable(string exePath, IReadOnlyDictionary<string, string>? environment = null) =>
        runKey.Set(
            BackgroundConstants.RunKeyValueName,
            string.Format(BackgroundConstants.RunKeyCommandFormat, exePath, Constants.CommandRun, BackgroundConstants.HiddenFlag));

    public void Disable() => runKey.Delete(BackgroundConstants.RunKeyValueName);

    public void StartNow() => throw new PlatformNotSupportedException();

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

    public bool CarriesEnvironment => true;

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
        var root = RootDict(text);
        return new BackgroundEntry(ExePathOf(root), EnvironmentOf(root));
    }

    public bool IsEnabled() => File.Exists(PlistPath);

    // Writes the LaunchAgent readable only by this user, since its variables can hold passwords.
    public void Enable(string exePath, IReadOnlyDictionary<string, string>? environment = null)
    {
        var text = PlistText(exePath, environment ?? new Dictionary<string, string>());
        PrivateFiles.WriteAtomically(PlistPath, stream => stream.Write(Encoding.UTF8.GetBytes(text)));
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

    // Starts the loaded job, or loads it when launchd doesn't have it, which starts it.
    public void StartNow()
    {
        try
        {
            runner.Run(
                BackgroundConstants.LaunchctlCommand,
                [BackgroundConstants.LaunchctlKickstart, Domain + BackgroundConstants.LaunchctlServiceSeparator + BackgroundConstants.LaunchAgentLabel]);
        }
        catch (InvalidOperationException)
        {
            runner.Run(BackgroundConstants.LaunchctlCommand, [BackgroundConstants.LaunchctlBootstrap, Domain, PlistPath]);
        }
    }

    // The format's line endings become line feeds. The values are written as they are.
    internal static string PlistText(string exePath, IReadOnlyDictionary<string, string> environment) =>
        string.Format(
            BackgroundConstants.PlistFormat.ReplaceLineEndings(BackgroundConstants.EntryNewLine),
            BackgroundConstants.LaunchAgentLabel,
            XmlText(exePath),
            XmlText(Path.GetDirectoryName(exePath) ?? string.Empty),
            EnvironmentBlock(environment));

    // The first ProgramArguments entry of a LaunchAgent, or null when the text isn't such a plist.
    internal static string? ExePathOf(string plist) => ExePathOf(RootDict(plist));

    private static string? ExePathOf(XElement? root)
    {
        var array = ValueOf(root, BackgroundConstants.PlistProgramArguments);
        return array?.Name == BackgroundConstants.PlistArray ? array.Element(BackgroundConstants.PlistString)?.Value : null;
    }

    // The EnvironmentVariables of a LaunchAgent, or null when it has none.
    private static Dictionary<string, string>? EnvironmentOf(XElement? root)
    {
        var dict = ValueOf(root, BackgroundConstants.PlistEnvironmentVariables);
        if (dict?.Name != BackgroundConstants.PlistDict)
        {
            return null;
        }
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in dict.Elements(BackgroundConstants.PlistKey))
        {
            if (key.ElementsAfterSelf().FirstOrDefault() is { } value && value.Name == BackgroundConstants.PlistString)
            {
                values[key.Value] = value.Value;
            }
        }
        return values;
    }

    // The element after the key named key in the plist's top dict.
    private static XElement? ValueOf(XElement? root, string key) =>
        root?.Elements(BackgroundConstants.PlistKey).FirstOrDefault(k => k.Value == key)?.ElementsAfterSelf().FirstOrDefault();

    private static XElement? RootDict(string plist)
    {
        try
        {
            using var reader = XmlReader.Create(
                new StringReader(plist), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            return XDocument.Load(reader).Root?.Element(BackgroundConstants.PlistDict);
        }
        catch (XmlException)
        {
            return null;
        }
    }

    private static string EnvironmentBlock(IReadOnlyDictionary<string, string> environment)
    {
        if (environment.Count == 0)
        {
            return string.Empty;
        }
        var block = new StringBuilder(BackgroundConstants.PlistEnvironmentStart);
        foreach (var (name, value) in environment.OrderBy(v => v.Key, StringComparer.Ordinal))
        {
            block.Append(string.Format(BackgroundConstants.PlistEnvironmentItemFormat, XmlText(name), XmlText(value, name)));
        }
        return block.Append(BackgroundConstants.PlistEnvironmentEnd).ToString();
    }

    // Escapes text for an XML element. Carriage returns become character references so that reading keeps them.
    private static string XmlText(string text, string? variable = null)
    {
        try
        {
            XmlConvert.VerifyXmlChars(text);
        }
        catch (XmlException)
        {
            throw new PaddingConfigurationException(
                string.Format(BackgroundConstants.VariableNotStorable, variable ?? text));
        }
        return SecurityElement.Escape(text).Replace(BackgroundConstants.CarriageReturn, BackgroundConstants.CarriageReturnReference);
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
    private string UnitFolder => Path.Combine([homeDir, .. BackgroundConstants.SystemdUserFolder]);

    private string UnitPath => Path.Combine(UnitFolder, BackgroundConstants.SystemdUnitName);

    private string EnvironmentPath => Path.Combine(UnitFolder, BackgroundConstants.SystemdEnvironmentFileName);

    public bool StartsAndStops => true;

    public bool CarriesEnvironment => true;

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
        var execStart = ValueOf(lines, BackgroundConstants.SystemdExecStartPrefix);
        var environmentFile = ValueOf(lines, BackgroundConstants.SystemdEnvironmentFilePrefix);
        return new BackgroundEntry(
            execStart is null ? null : ExePathOf(execStart),
            environmentFile is null ? null : ReadEnvironmentFile(Unescape(environmentFile.TrimStart(BackgroundConstants.OptionalFileMark))));
    }

    public bool IsEnabled() => File.Exists(UnitPath);

    // Writes the variables to a file readable only by this user, since they can hold passwords, and points the unit at it.
    public void Enable(string exePath, IReadOnlyDictionary<string, string>? environment = null)
    {
        Directory.CreateDirectory(UnitFolder);
        var hasEnvironment = environment is { Count: > 0 };
        if (hasEnvironment)
        {
            var text = EnvironmentFileText(environment!);
            PrivateFiles.WriteAtomically(EnvironmentPath, stream => stream.Write(Encoding.UTF8.GetBytes(text)));
        }
        else
        {
            File.Delete(EnvironmentPath);
        }
        File.WriteAllText(UnitPath, UnitText(exePath, hasEnvironment ? EnvironmentPath : null));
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
        File.Delete(EnvironmentPath);
    }

    public void StartNow() => Systemctl(BackgroundConstants.SystemctlStart, BackgroundConstants.SystemdUnitName);

    internal static string UnitText(string exePath, string? environmentFile) =>
        string.Format(
                BackgroundConstants.UnitFormat,
                EscapeExecStart(exePath),
                EscapeSpecifiers(Path.GetDirectoryName(exePath)!),
                environmentFile is null
                    ? string.Empty
                    : BackgroundConstants.SystemdEnvironmentFilePrefix + EscapeSpecifiers(environmentFile) + BackgroundConstants.EntryNewLine)
            .ReplaceLineEndings(BackgroundConstants.EntryNewLine);

    // One NAME="value" line per variable. Inside the quotes, \, ", ` and $ are escaped with a backslash.
    internal static string EnvironmentFileText(IReadOnlyDictionary<string, string> environment)
    {
        var text = new StringBuilder(BackgroundConstants.SystemdEnvironmentFileHeader).Append(BackgroundConstants.EntryNewLine);
        foreach (var (name, value) in environment.OrderBy(v => v.Key, StringComparer.Ordinal))
        {
            text.Append(name).Append(BackgroundConstants.Assignment).Append(BackgroundConstants.CommandQuote);
            foreach (var c in value)
            {
                if (BackgroundConstants.DoubleQuoteEscapes.Contains(c))
                {
                    text.Append(BackgroundConstants.EscapeChar);
                }
                text.Append(c);
            }
            text.Append(BackgroundConstants.CommandQuote).Append(BackgroundConstants.EntryNewLine);
        }
        return text.ToString();
    }

    // Reads NAME=value lines as systemd does for the forms EnvironmentFileText writes, plain values and # comments.
    internal static Dictionary<string, string> ParseEnvironmentFile(string text)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var i = 0;
        while (i < text.Length)
        {
            var lineEnd = text.IndexOf(BackgroundConstants.LineFeed, i);
            var equals = text.IndexOf(BackgroundConstants.Assignment, i);
            if (text[i] == BackgroundConstants.CommentMark || equals < 0 || (lineEnd >= 0 && equals > lineEnd))
            {
                i = lineEnd < 0 ? text.Length : lineEnd + 1;
                continue;
            }
            var name = text[i..equals].Trim();
            var value = new StringBuilder();
            i = equals + 1;
            while (i < text.Length && text[i] is BackgroundConstants.CommandSeparator or BackgroundConstants.Tab)
            {
                i++;
            }
            var quoted = i < text.Length && text[i] == BackgroundConstants.CommandQuote;
            if (quoted)
            {
                i++;
                while (i < text.Length && text[i] != BackgroundConstants.CommandQuote)
                {
                    if (text[i] == BackgroundConstants.EscapeChar && i + 1 < text.Length)
                    {
                        var next = text[i + 1];
                        if (!BackgroundConstants.DoubleQuoteEscapes.Contains(next))
                        {
                            value.Append(text[i]);
                        }
                        value.Append(next);
                        i += 2;
                        continue;
                    }
                    value.Append(text[i++]);
                }
                lineEnd = text.IndexOf(BackgroundConstants.LineFeed, Math.Min(i, text.Length));
            }
            else
            {
                value.Append((lineEnd < 0 ? text[i..] : text[i..lineEnd]).Trim());
            }
            values[name] = value.ToString();
            i = lineEnd < 0 ? text.Length : lineEnd + 1;
        }
        return values;
    }

    private static Dictionary<string, string>? ReadEnvironmentFile(string path)
    {
        try
        {
            return ParseEnvironmentFile(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? ValueOf(string[] lines, string prefix) =>
        lines.FirstOrDefault(l => l.StartsWith(prefix, StringComparison.Ordinal))?[prefix.Length..];

    private void Systemctl(params string[] arguments) =>
        runner.Run(BackgroundConstants.SystemctlCommand, [BackgroundConstants.SystemctlUser, .. arguments]);

    private static string EscapeSpecifiers(string value) => value.Replace(BackgroundConstants.Percent, BackgroundConstants.EscapedPercent);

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
