using System.Text;
using CalendarPadding.Planning;
using CalendarPadding.Security;
using NodaTime;
using NodaTime.TimeZones;
using YamlDotNet.Core;
using YamlDotNet.Core.Tokens;
using YamlDotNet.RepresentationModel;

namespace CalendarPadding.Settings;

internal sealed class SettingsOpenResult
{
    // Null when the file can't be read into a document. A document whose values fail their checks comes with Errors.
    public required SettingsDocument? Document { get; init; }
    public required IReadOnlyList<string> Errors { get; init; }
    public required bool HasOwnComments { get; init; }
    // UTC ticks of the file's last write, or 0 when the file doesn't exist.
    public required long LastWrite { get; init; }
    public required bool Exists { get; init; }
}

internal sealed class SettingsSaveResult
{
    public required bool Saved { get; init; }
    public IReadOnlyList<string> Errors { get; init; } = [];
    public bool ChangedOnDisk { get; init; }
    // The file's last write after saving. When the file changed on disk, its last write now, which a save can pass to
    // overwrite it. Otherwise when nothing was saved, the last write the caller expected.
    public required long NewLastWrite { get; init; }
}

internal static class SettingsFile
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    public static SettingsOpenResult Open(string path)
    {
        var lastWrite = LastWriteOf(path);
        if (lastWrite == 0)
        {
            return new SettingsOpenResult
            {
                Document = Defaults(), Errors = [], HasOwnComments = false, LastWrite = 0, Exists = false
            };
        }

        string text;
        try
        {
            text = SettingsLoader.ReadText(path);
        }
        catch (SettingsException ex)
        {
            return new SettingsOpenResult
            {
                Document = null, Errors = ex.Errors, HasOwnComments = false, LastWrite = lastWrite, Exists = true
            };
        }

        var hasOwnComments = HasOwnComments(text);
        try
        {
            SettingsLoader.Load(path, text);
        }
        catch (SettingsException ex)
        {
            return new SettingsOpenResult
            {
                Document = EditableOrNull(text), Errors = ex.Errors, HasOwnComments = hasOwnComments, LastWrite = lastWrite, Exists = true
            };
        }
        return new SettingsOpenResult
        {
            Document = SettingsLoader.ReadDto(text), Errors = [], HasOwnComments = hasOwnComments, LastWrite = lastWrite, Exists = true
        };
    }

    // The document the text reads into, or null when it doesn't read or a list in it has an empty item.
    private static SettingsDocument? EditableOrNull(string text)
    {
        SettingsDocument document;
        try
        {
            document = SettingsLoader.ReadDto(text);
        }
        catch (YamlException)
        {
            return null;
        }
        var lists = new System.Collections.IList?[] { document.PadShowAs, document.Rules, document.KeepFree, document.ExtraCalendars }
            .Concat(document.KeepFree?.Select(k => (System.Collections.IList?)k?.Days) ?? []);
        return lists.Any(list => list is not null && list.Contains(null)) ? null : document;
    }

    // Saves only when the file's last write still equals expectedLastWrite (0 when it didn't exist) and the written file loads.
    public static SettingsSaveResult Save(string path, SettingsDocument doc, long expectedLastWrite) =>
        Save(path, doc, expectedLastWrite, WriteAll);

    // waitBeforeRetry waits before each new try to replace a file another program holds open.
    internal static SettingsSaveResult Save(
        string path, SettingsDocument doc, long expectedLastWrite, Action<Stream, byte[]> write, Action<TimeSpan>? waitBeforeRetry = null) =>
        Write(path, doc, expectedLastWrite, replaceBackup: false, write, waitBeforeRetry ?? Thread.Sleep);

    // Writes the defaults whatever the file holds now, keeping the current file as the backup. The connection settings are
    // kept when they can still be read.
    public static SettingsSaveResult StartFromDefaults(string path)
    {
        var defaults = Defaults();
        defaults.Connection = ConnectionOrNull(path);
        return Write(path, defaults, expectedLastWrite: null, replaceBackup: true, WriteAll, Thread.Sleep);
    }

    // The connection settings of the file at path, read as a document or, when that fails, from the YAML tree.
    private static ConnectionDto? ConnectionOrNull(string path)
    {
        string text;
        try
        {
            text = SettingsLoader.ReadText(path);
        }
        catch (SettingsException)
        {
            return null;
        }
        try
        {
            return SettingsLoader.ReadDto(text).Connection;
        }
        catch (Exception ex) when (ex is YamlException or InvalidOperationException)
        {
        }
        var stream = new YamlStream();
        try
        {
            stream.Load(new StringReader(text));
        }
        catch (Exception ex) when (ex is YamlException or InvalidOperationException)
        {
            return null;
        }
        if (stream.Documents.FirstOrDefault()?.RootNode is not YamlMappingNode root
            || !root.Children.TryGetValue(new YamlScalarNode(Constants.ConnectionSetting), out var node)
            || node is not YamlMappingNode connection)
        {
            return null;
        }
        return new ConnectionDto
        {
            MicrosoftClientId = ScalarOrNull(connection, Constants.MicrosoftClientIdSetting),
            MicrosoftTenant = ScalarOrNull(connection, Constants.MicrosoftTenantSetting),
            GoogleClientId = ScalarOrNull(connection, Constants.GoogleClientIdSetting)
        };
    }

    private static string? ScalarOrNull(YamlMappingNode mapping, string key) =>
        mapping.Children.TryGetValue(new YamlScalarNode(key), out var value) && value is YamlScalarNode { Value: { Length: > 0 } text }
            ? text
            : null;

    // The last write of the file at path, or of the file it links to.
    internal static long LastWriteOf(string path)
    {
        var target = LinkTargetOf(path);
        return File.Exists(target) ? File.GetLastWriteTimeUtc(target).Ticks : 0;
    }

    // The file a symbolic link at path finally points to, or path when it is not a link.
    private static string LinkTargetOf(string path)
    {
        try
        {
            return new FileInfo(path).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? path;
        }
        catch (IOException)
        {
            return path;
        }
    }

    // The values the loader uses for keys that are left out, with the computer's time zone.
    internal static SettingsDocument Defaults() => new()
    {
        TimeZone = SystemZoneId(),
        HorizonDays = Constants.DefaultHorizonDays,
        PollMinutes = Constants.DefaultPollMinutes,
        PadShowAs = [nameof(ShowAs.Busy), nameof(ShowAs.OutOfOffice)],
        DefaultPadding = new DefaultPaddingDto
        {
            Before = Constants.DefaultPaddingMinutes, After = Constants.DefaultPaddingMinutes, Label = Constants.DefaultLabel
        },
        BlockCategory = Constants.DefaultBlockCategory,
        NoPaddingCategory = Constants.DefaultNoPaddingCategory,
        PadCategoryPrefix = Constants.DefaultPadCategoryPrefix,
        MirrorSubject = Constants.DefaultMirrorSubject
    };

    // True when the text has a comment other than the writer's header on the first line. A # inside quotes is not a comment.
    // Scanning stops at a syntax error, so comments after it are not counted.
    internal static bool HasOwnComments(string text)
    {
        var firstLine = text.Split(Constants.LineFeed, Constants.FirstLineSplitParts)[0].TrimEnd(Constants.CarriageReturn);
        var scanner = new Scanner(new StringReader(text), skipComments: false);
        try
        {
            while (scanner.MoveNext())
            {
                if (scanner.Current is Comment comment
                    && !(comment.Start.Line == 1 && firstLine == Constants.SettingsWriterHeader))
                {
                    return true;
                }
            }
        }
        catch (YamlException)
        {
        }
        return false;
    }

    // Writes the file a symbolic link at path points to, so the link stays. The backup goes next to path.
    private static SettingsSaveResult Write(
        string path, SettingsDocument doc, long? expectedLastWrite, bool replaceBackup, Action<Stream, byte[]> write,
        Action<TimeSpan> waitBeforeRetry)
    {
        var bytes = Utf8.GetBytes(SettingsWriter.ToYaml(doc));
        IReadOnlyList<string> errors = [];
        var changedOnDisk = false;
        try
        {
            var target = LinkTargetOf(path);
            var saved = PrivateFiles.WriteAtomically(target, stream => write(stream, bytes), temp =>
            {
                errors = Check(path, temp);
                if (errors.Count > 0)
                {
                    return false;
                }
                if (expectedLastWrite is { } expected && LastWriteOf(path) != expected)
                {
                    changedOnDisk = true;
                    return false;
                }
                KeepMode(target, temp);
                KeepBackup(path, replaceBackup);
                return true;
            }, waitBeforeRetry);
            return new SettingsSaveResult
            {
                Saved = saved,
                Errors = errors,
                ChangedOnDisk = changedOnDisk,
                NewLastWrite = saved || changedOnDisk ? LastWriteOf(path) : expectedLastWrite ?? LastWriteOf(path)
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new SettingsSaveResult
            {
                Saved = false,
                Errors = [Constants.SettingsSaveFailed + ex.Message],
                NewLastWrite = expectedLastWrite ?? LastWriteOf(path)
            };
        }
    }

    private static void WriteAll(Stream stream, byte[] bytes) => stream.Write(bytes);

    // Loads the temp file as the service would. Errors name the settings file.
    private static IReadOnlyList<string> Check(string path, string temp)
    {
        try
        {
            SettingsLoader.Load(path, SettingsLoader.ReadText(temp));
            return [];
        }
        catch (SettingsException ex)
        {
            return [.. ex.Errors.Select(e => e.Replace(temp, path, StringComparison.Ordinal))];
        }
    }

    // Gives the temp file the permissions of the file it replaces.
    private static void KeepMode(string path, string temp)
    {
        if (!OperatingSystem.IsWindows() && File.Exists(path))
        {
            File.SetUnixFileMode(temp, File.GetUnixFileMode(path));
        }
    }

    // Copies the current file to the backup. An existing backup is kept unless replace is true.
    private static void KeepBackup(string path, bool replace)
    {
        var backup = path + Constants.SettingsBackupExtension;
        if (!File.Exists(path) || (!replace && File.Exists(backup)))
        {
            return;
        }
        var old = File.ReadAllBytes(path);
        PrivateFiles.WriteAtomically(backup, stream => stream.Write(old));
    }

    private static string SystemZoneId()
    {
        try
        {
            return DateTimeZoneProviders.Tzdb.GetSystemDefault().Id;
        }
        catch (DateTimeZoneNotFoundException)
        {
            return Constants.UtcTimeZoneId;
        }
    }
}
