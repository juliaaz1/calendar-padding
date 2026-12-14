using CalendarPadding.Settings;
using NodaTime;

namespace CalendarPadding.Tests;

public sealed class SettingsFileTests : IDisposable
{
    private const string Valid = "timeZone: America/Chicago\nhorizonDays: 30\n";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pad-" + Guid.NewGuid().ToString("N"));
    private readonly string _path;

    public SettingsFileTests()
    {
        Directory.CreateDirectory(_dir);
        _path = Path.Combine(_dir, "settings.yaml");
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string BakPath => _path + ".bak";

    [Fact]
    public void Open_MissingFile_GivesDefaultsWithSystemZone()
    {
        var result = SettingsFile.Open(_path);

        Assert.False(result.Exists);
        Assert.Equal(0, result.LastWrite);
        Assert.Empty(result.Errors);
        Assert.False(result.HasOwnComments);
        var doc = Assert.IsType<SettingsDocument>(result.Document);
        Assert.Equal(DateTimeZoneProviders.Tzdb.GetSystemDefault().Id, doc.TimeZone);
        Assert.Equal(60, doc.HorizonDays);
        Assert.Equal(1, doc.PollMinutes);
        Assert.Equal(["Busy", "OutOfOffice"], doc.PadShowAs);
        Assert.Equal(0, doc.DefaultPadding?.Before);
        Assert.Equal(0, doc.DefaultPadding?.After);
        Assert.Equal("Padding", doc.DefaultPadding?.Label);
        Assert.Equal("Padding", doc.BlockCategory);
        Assert.Equal("No padding", doc.NoPaddingCategory);
        Assert.Equal("Pad", doc.PadCategoryPrefix);
        Assert.Equal("Busy", doc.MirrorSubject);
        Assert.Null(doc.DailyLimit);
        Assert.False(File.Exists(_path));
        SettingsWriterTests.LoadText(SettingsWriter.ToYaml(doc));
    }

    [Fact]
    public void Defaults_MatchWhatTheLoaderUsesForMissingKeys()
    {
        var defaults = SettingsFile.Defaults();

        var expected = SettingsWriterTests.LoadText($"timeZone: {defaults.TimeZone}\n");

        SettingsWriterTests.AssertSameSettings(expected, SettingsWriterTests.LoadText(SettingsWriter.ToYaml(defaults)));
    }

    [Fact]
    public async Task Save_WhileServiceReads_ReaderSeesOnlyWholeFiles()
    {
        File.WriteAllText(_path, Valid);
        var done = false;
        var reads = 0;
        var badReads = new List<string>();
        var firstRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reader = Task.Factory.StartNew(() =>
        {
            while (!Volatile.Read(ref done))
            {
                try
                {
                    var text = File.ReadAllText(_path);
                    SettingsLoader.Load(_path, text);
                    reads++;
                    firstRead.TrySetResult();
                }
                catch (SettingsException ex)
                {
                    badReads.AddRange(ex.Errors);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }, TaskCreationOptions.LongRunning);
        await firstRead.Task.WaitAsync(TimeSpan.FromSeconds(30));

        var saved = 0;
        for (var i = 0; i < 40; i++)
        {
            var opened = SettingsFile.Open(_path);
            if (opened.Document is null)
            {
                continue;
            }
            opened.Document.PollMinutes = i % 2 + 1;
            opened.Document.Rules = [.. Enumerable.Range(0, 200).Select(n => new RuleDto { TitleContains = $"Meeting {n}", Before = n % 60 })];
            if (SettingsFile.Save(_path, opened.Document, opened.LastWrite).Saved)
            {
                saved++;
            }
        }
        Volatile.Write(ref done, true);
        await reader;

        Assert.Empty(badReads);
        Assert.True(saved > 0);
        Assert.True(reads > 0);
    }

    [Fact]
    public void Open_ExistingFile_GivesDocumentAndLastWrite()
    {
        File.WriteAllText(_path, Valid);

        var result = SettingsFile.Open(_path);

        Assert.True(result.Exists);
        Assert.Empty(result.Errors);
        Assert.Equal(File.GetLastWriteTimeUtc(_path).Ticks, result.LastWrite);
        Assert.Equal("America/Chicago", result.Document?.TimeZone);
        Assert.Equal(30, result.Document?.HorizonDays);
        Assert.Null(result.Document?.PollMinutes);
    }

    [Fact]
    public void Open_ValuesFailTheirChecks_GivesDocumentAndErrors_AndChangesNothing()
    {
        const string bad = "timeZone: Mars/Base\nhorizonDays: 999\n";
        File.WriteAllText(_path, bad);
        var lastWrite = File.GetLastWriteTimeUtc(_path);

        var result = SettingsFile.Open(_path);

        Assert.True(result.Exists);
        Assert.Equal("Mars/Base", result.Document?.TimeZone);
        Assert.Equal(999, result.Document?.HorizonDays);
        Assert.Equal(2, result.Errors.Count);
        Assert.Contains(result.Errors, e => e.Contains("Mars/Base"));
        Assert.Contains(result.Errors, e => e.Contains("horizonDays"));
        Assert.Equal(lastWrite.Ticks, result.LastWrite);
        Assert.Equal(bad, File.ReadAllText(_path));
        Assert.Equal(lastWrite, File.GetLastWriteTimeUtc(_path));
        Assert.Equal([_path], Directory.GetFiles(_dir));
    }

    [Fact]
    public void Open_UnparsableFile_GivesErrors()
    {
        File.WriteAllText(_path, "timeZone: [America/Chicago\n");

        var result = SettingsFile.Open(_path);

        Assert.Null(result.Document);
        Assert.StartsWith("Cannot parse ", Assert.Single(result.Errors));
    }

    [Fact]
    public void Open_ValueOfTheWrongType_GivesErrorsAndNoDocument()
    {
        File.WriteAllText(_path, "timeZone: America/Chicago\npollMinutes: [5]\n");

        var result = SettingsFile.Open(_path);

        Assert.Null(result.Document);
        Assert.StartsWith("Cannot parse ", Assert.Single(result.Errors));
    }

    [Theory]
    [InlineData("timeZone: America/Chicago\nkeepFree:\n  -\n")]
    [InlineData("timeZone: America/Chicago\nkeepFree:\n  - from: \"11:00\"\n    to: \"12:00\"\n    days: [Mon, ~]\n")]
    [InlineData("timeZone: America/Chicago\npadShowAs: [Busy, ~]\n")]
    public void Open_EmptyListItem_GivesErrorsAndNoDocument(string text)
    {
        File.WriteAllText(_path, text);

        var result = SettingsFile.Open(_path);

        Assert.Null(result.Document);
        Assert.NotEmpty(result.Errors);
    }

    [Theory]
    [InlineData("timeZone: America/Chicago\n", false)]
    [InlineData("timeZone: America/Chicago\nrules:\n  - titleContains: Gym\n    labelBefore: \"# not a comment\"\n", false)]
    [InlineData("timeZone: America/Chicago\nrules:\n  - titleContains: Gym\n    labelBefore: '# not a comment'\n", false)]
    [InlineData("timeZone: America/Chicago\nrules:\n  - titleContains: \"a #b\"\n", false)]
    [InlineData("# mine\ntimeZone: America/Chicago\n", true)]
    [InlineData("timeZone: America/Chicago # mine\n", true)]
    [InlineData("timeZone: America/Chicago\n#rules:\n", true)]
    [InlineData("# Written by the calendar padding settings window.\ntimeZone: America/Chicago\n", false)]
    [InlineData("# Written by the calendar padding settings window.\ntimeZone: America/Chicago\n# mine\n", true)]
    [InlineData("timeZone: America/Chicago\n# Written by the calendar padding settings window.\n", true)]
    public void Open_DetectsOwnComments(string text, bool expected)
    {
        File.WriteAllText(_path, text);

        Assert.Equal(expected, SettingsFile.Open(_path).HasOwnComments);
    }

    [Fact]
    public void Open_DetectsOwnComments_IgnoresWriterHeader()
    {
        File.WriteAllText(_path, SettingsWriter.ToYaml(SettingsLoader.ReadDto(SettingsWriterTests.UncommentedExample())));
        Assert.False(SettingsFile.Open(_path).HasOwnComments);

        File.Copy(SettingsWriterTests.ExamplePath(), _path, overwrite: true);
        Assert.True(SettingsFile.Open(_path).HasOwnComments);
    }

    [Fact]
    public void Save_WritesFile_AndReportsNewLastWrite()
    {
        File.WriteAllText(_path, Valid);
        var opened = SettingsFile.Open(_path);
        opened.Document!.PollMinutes = 5;

        var result = SettingsFile.Save(_path, opened.Document, opened.LastWrite);

        Assert.True(result.Saved);
        Assert.Empty(result.Errors);
        Assert.False(result.ChangedOnDisk);
        Assert.Equal(File.GetLastWriteTimeUtc(_path).Ticks, result.NewLastWrite);
        Assert.Equal(SettingsWriter.ToYaml(opened.Document), File.ReadAllText(_path));
        Assert.Equal(5, SettingsLoader.Load(_path).PollMinutes);
        Assert.Equal(result.NewLastWrite, SettingsFile.Open(_path).LastWrite);
    }

    [Fact]
    public void Save_NoFileYet_WritesFile_WithoutBak()
    {
        var opened = SettingsFile.Open(_path);

        var result = SettingsFile.Save(_path, opened.Document!, opened.LastWrite);

        Assert.True(result.Saved);
        Assert.True(File.Exists(_path));
        Assert.False(File.Exists(BakPath));
    }

    [Fact]
    public void Save_InvalidDocument_LeavesFileUntouched_AndReportsErrors()
    {
        File.WriteAllText(_path, Valid);
        var lastWrite = File.GetLastWriteTimeUtc(_path);
        var opened = SettingsFile.Open(_path);
        opened.Document!.HorizonDays = 999;
        opened.Document.Rules = [new RuleDto { Before = 5 }];

        var result = SettingsFile.Save(_path, opened.Document, opened.LastWrite);

        Assert.False(result.Saved);
        Assert.False(result.ChangedOnDisk);
        Assert.Equal(2, result.Errors.Count);
        Assert.Contains(result.Errors, e => e.Contains("horizonDays"));
        Assert.Contains(result.Errors, e => e.Contains("rules[0]"));
        Assert.Equal(lastWrite.Ticks, result.NewLastWrite);
        Assert.Equal(Valid, File.ReadAllText(_path));
        Assert.Equal(lastWrite, File.GetLastWriteTimeUtc(_path));
        Assert.Equal([_path], Directory.GetFiles(_dir));
    }

    [Fact]
    public void Save_FileChangedOnDisk_Refuses()
    {
        File.WriteAllText(_path, Valid);
        var opened = SettingsFile.Open(_path);
        const string edited = "timeZone: Europe/Paris\n";
        File.WriteAllText(_path, edited);
        File.SetLastWriteTimeUtc(_path, new DateTime(opened.LastWrite, DateTimeKind.Utc).AddSeconds(1));
        opened.Document!.PollMinutes = 5;

        var result = SettingsFile.Save(_path, opened.Document, opened.LastWrite);

        Assert.False(result.Saved);
        Assert.True(result.ChangedOnDisk);
        Assert.Empty(result.Errors);
        Assert.Equal(edited, File.ReadAllText(_path));
        Assert.Equal([_path], Directory.GetFiles(_dir));
        Assert.Equal(File.GetLastWriteTimeUtc(_path).Ticks, result.NewLastWrite);
    }

    [Fact]
    public void Save_WithTheLastWriteOfTheChangedFile_Overwrites()
    {
        File.WriteAllText(_path, Valid);
        var opened = SettingsFile.Open(_path);
        File.WriteAllText(_path, "timeZone: Europe/Paris\n");
        File.SetLastWriteTimeUtc(_path, new DateTime(opened.LastWrite, DateTimeKind.Utc).AddSeconds(1));
        opened.Document!.PollMinutes = 5;
        var refused = SettingsFile.Save(_path, opened.Document, opened.LastWrite);

        var result = SettingsFile.Save(_path, opened.Document, refused.NewLastWrite);

        Assert.True(result.Saved);
        Assert.Equal(5, SettingsLoader.Load(_path).PollMinutes);
        Assert.Equal("America/Chicago", SettingsLoader.Load(_path).Zone.Id);
    }

    [Fact]
    public void Save_FileCreatedAfterOpen_Refuses()
    {
        var opened = SettingsFile.Open(_path);
        File.WriteAllText(_path, Valid);

        var result = SettingsFile.Save(_path, opened.Document!, opened.LastWrite);

        Assert.False(result.Saved);
        Assert.True(result.ChangedOnDisk);
        Assert.Equal(Valid, File.ReadAllText(_path));
    }

    [Fact]
    public void Save_FileDeletedAfterOpen_Refuses()
    {
        File.WriteAllText(_path, Valid);
        var opened = SettingsFile.Open(_path);
        File.Delete(_path);

        var result = SettingsFile.Save(_path, opened.Document!, opened.LastWrite);

        Assert.False(result.Saved);
        Assert.True(result.ChangedOnDisk);
        Assert.False(File.Exists(_path));
    }

    [Fact]
    public void Save_FirstTime_WritesBak_Once()
    {
        File.WriteAllText(_path, Valid);
        var opened = SettingsFile.Open(_path);
        opened.Document!.PollMinutes = 5;

        var first = SettingsFile.Save(_path, opened.Document, opened.LastWrite);
        opened.Document.PollMinutes = 7;
        var second = SettingsFile.Save(_path, opened.Document, first.NewLastWrite);

        Assert.True(first.Saved);
        Assert.True(second.Saved);
        Assert.Equal(Valid, File.ReadAllText(BakPath));
        Assert.Equal(7, SettingsLoader.Load(_path).PollMinutes);
        Assert.Equal([_path, BakPath], Directory.GetFiles(_dir).Order());
    }

    [Fact]
    public void Save_BakFromBefore_IsLeftUnchanged()
    {
        File.WriteAllText(_path, Valid);
        File.WriteAllText(BakPath, "older backup");
        var bakWrite = File.GetLastWriteTimeUtc(BakPath);
        var opened = SettingsFile.Open(_path);
        opened.Document!.PollMinutes = 5;

        var result = SettingsFile.Save(_path, opened.Document, opened.LastWrite);

        Assert.True(result.Saved);
        Assert.Equal("older backup", File.ReadAllText(BakPath));
        Assert.Equal(bakWrite, File.GetLastWriteTimeUtc(BakPath));
    }

    [Fact]
    public void Save_FileHeldOpenBriefly_RetriesAndSaves()
    {
        File.WriteAllText(_path, Valid);
        var opened = SettingsFile.Open(_path);
        opened.Document!.PollMinutes = 5;
        var held = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var waits = 0;

        var result = SettingsFile.Save(_path, opened.Document, opened.LastWrite, (stream, bytes) => stream.Write(bytes), _ =>
        {
            waits++;
            held.Dispose();
        });
        held.Dispose();

        Assert.True(result.Saved, string.Join("; ", result.Errors));
        Assert.Equal(OperatingSystem.IsWindows() ? 1 : 0, waits);
        Assert.Equal(SettingsWriter.ToYaml(opened.Document), File.ReadAllText(_path));
        Assert.Equal([_path, BakPath], Directory.GetFiles(_dir).Order());
    }

    [WindowsFact]
    public void Save_FileHeldOpenThroughout_ReportsError_AndLeavesNoTempFile()
    {
        File.WriteAllText(_path, Valid);
        var opened = SettingsFile.Open(_path);
        opened.Document!.PollMinutes = 5;

        SettingsSaveResult result;
        using (new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            result = SettingsFile.Save(_path, opened.Document, opened.LastWrite);
        }

        Assert.False(result.Saved);
        Assert.StartsWith("The settings could not be saved. ", Assert.Single(result.Errors));
        Assert.Equal(Valid, File.ReadAllText(_path));
        Assert.DoesNotContain(Directory.GetFiles(_dir), f => f.EndsWith(".tmp"));
    }

    [Fact]
    public void Save_IsAtomic()
    {
        File.WriteAllText(_path, Valid);
        var opened = SettingsFile.Open(_path);
        opened.Document!.PollMinutes = 5;

        var result = SettingsFile.Save(_path, opened.Document, opened.LastWrite, (stream, bytes) =>
        {
            stream.Write(bytes, 0, bytes.Length / 2);
            stream.Flush();
            throw new IOException("The disk is full.");
        });

        Assert.False(result.Saved);
        Assert.False(result.ChangedOnDisk);
        Assert.Contains("The disk is full.", Assert.Single(result.Errors));
        Assert.Equal(Valid, File.ReadAllText(_path));
        Assert.Equal([_path], Directory.GetFiles(_dir));
    }

    [Fact]
    public void Save_ErrorsNameTheSettingsFile_NotTheTempFile()
    {
        File.WriteAllText(_path, Valid);
        var opened = SettingsFile.Open(_path);

        var result = SettingsFile.Save(_path, opened.Document!, opened.LastWrite, (stream, _) =>
            stream.Write("timeZone: [x\n"u8));

        Assert.False(result.Saved);
        var error = Assert.Single(result.Errors);
        Assert.Contains(_path, error);
        Assert.DoesNotContain(".tmp", error);
        Assert.Equal(Valid, File.ReadAllText(_path));
        Assert.Equal([_path], Directory.GetFiles(_dir));
    }

    [Fact]
    public void StartFromDefaults_KeepsOldAsBak()
    {
        const string bad = "timeZone: Mars/Base\n";
        File.WriteAllText(_path, bad);
        File.WriteAllText(BakPath, "older backup");

        var result = SettingsFile.StartFromDefaults(_path);

        Assert.True(result.Saved);
        Assert.Equal(bad, File.ReadAllText(BakPath));
        Assert.Equal(File.GetLastWriteTimeUtc(_path).Ticks, result.NewLastWrite);
        var opened = SettingsFile.Open(_path);
        Assert.Empty(opened.Errors);
        Assert.False(opened.HasOwnComments);
        Assert.Equal(DateTimeZoneProviders.Tzdb.GetSystemDefault().Id, opened.Document?.TimeZone);
    }

    [Fact]
    public void StartFromDefaults_NoFile_WritesDefaultsWithoutBak()
    {
        var result = SettingsFile.StartFromDefaults(_path);

        Assert.True(result.Saved);
        Assert.False(File.Exists(BakPath));
        Assert.Empty(SettingsFile.Open(_path).Errors);
    }

    [Theory]
    [InlineData("timeZone: Mars/Base\nrules:\n  - titleContains: Gym\n")]
    [InlineData("timeZone: America/Chicago\nhorizonDays: [1]\nrules:\n  - titleContains: Gym\n")]
    [InlineData("timeZone: !!int America/Chicago\nrules:\n  - titleContains: Gym\n")]
    public void StartFromDefaults_KeepsTheConnection_AndDropsTheRest(string start)
    {
        File.WriteAllText(_path, start
            + "connection:\n  microsoftClientId: ms-app\n  microsoftTenant: consumers\n  googleClientId: google-app\n");

        var result = SettingsFile.StartFromDefaults(_path);

        Assert.True(result.Saved);
        var document = SettingsFile.Open(_path).Document!;
        Assert.Equal("ms-app", document.Connection?.MicrosoftClientId);
        Assert.Equal("consumers", document.Connection?.MicrosoftTenant);
        Assert.Equal("google-app", document.Connection?.GoogleClientId);
        Assert.Null(document.Rules);
        Assert.Equal(DateTimeZoneProviders.Tzdb.GetSystemDefault().Id, document.TimeZone);
    }

    [Theory]
    [InlineData("timeZone: [America/Chicago\nconnection:\n  microsoftClientId: ms-app\n")]
    [InlineData("timeZone: America/Chicago\nconnection: ms-app\n")]
    [InlineData("- a list\n")]
    public void StartFromDefaults_ConnectionCannotBeRead_WritesNone(string start)
    {
        File.WriteAllText(_path, start);

        var result = SettingsFile.StartFromDefaults(_path);

        Assert.True(result.Saved);
        Assert.Null(SettingsFile.Open(_path).Document!.Connection);
    }

    [SymbolicLinkFact]
    public void Save_ThroughASymbolicLink_WritesTheTargetAndKeepsTheLink()
    {
        var real = Path.Combine(_dir, "real", "settings.yaml");
        Directory.CreateDirectory(Path.GetDirectoryName(real)!);
        File.WriteAllText(real, Valid);
        File.CreateSymbolicLink(_path, real);
        var opened = SettingsFile.Open(_path);
        opened.Document!.PollMinutes = 5;

        var result = SettingsFile.Save(_path, opened.Document, opened.LastWrite);

        Assert.True(result.Saved, string.Join("; ", result.Errors));
        Assert.Equal(real, new FileInfo(_path).LinkTarget);
        Assert.Equal(5, SettingsLoader.Load(real).PollMinutes);
        Assert.Equal(Valid, File.ReadAllText(BakPath));
        Assert.Equal(File.GetLastWriteTimeUtc(real).Ticks, result.NewLastWrite);
        Assert.Equal(result.NewLastWrite, SettingsFile.Open(_path).LastWrite);
    }

    // Skips where this user can't make symbolic links, such as Windows without Developer Mode.
    private sealed class SymbolicLinkFactAttribute : FactAttribute
    {
        public SymbolicLinkFactAttribute()
        {
            var probe = Path.Combine(Path.GetTempPath(), "pad-link-" + Guid.NewGuid().ToString("N"));
            try
            {
                File.CreateSymbolicLink(probe, Path.GetTempPath());
                File.Delete(probe);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Skip = "This user can't make symbolic links.";
            }
        }
    }

    private sealed class WindowsFactAttribute : FactAttribute
    {
        public WindowsFactAttribute()
        {
            if (!OperatingSystem.IsWindows())
            {
                Skip = "Only Windows refuses to replace a file that another program holds open.";
            }
        }
    }
}
