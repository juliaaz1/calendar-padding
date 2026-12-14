using System.Text.Json;
using CalendarPadding.Running;
using CalendarPadding.Security;
using CalendarPadding.Window;
using NodaTime;
using NodaTime.Testing;

namespace CalendarPadding.Tests;

public sealed class SettingsBridgeTests : IDisposable
{
    private const string ValidYaml = "timeZone: Europe/London\nrules:\n  - meetings: true\n    before: 10\n    after: 10\n";
    private const string Secret = "g-secret-value-123";
    private const string Nonce = "0123456789abcdef0123456789abcdef";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pad-" + Guid.NewGuid().ToString("N"));
    private readonly FakeClock _clock = new(Instant.FromUtc(2026, 12, 10, 15, 30));
    private readonly FakeSignIns _signIns = new();
    private readonly FakeService _service = new();
    private readonly FakeBlocks _blocks = new();
    private readonly FakeTokenStores _stores = new();
    private readonly Dictionary<string, string> _env = new() { [Constants.MsClientIdEnv] = "sample-ms-id" };

    private readonly ManualTimers _signInTimers = new();

    // The waits between start polls so far. _onStartPoll runs at each, with the count.
    private int _startPolls;
    private Action<int>? _onStartPoll;

    public SettingsBridgeTests() => Directory.CreateDirectory(_dir);

    // Counts the waits between start polls and returns at once.
    private Task StartPoll(TimeSpan wait, CancellationToken ct)
    {
        _startPolls++;
        _onStartPoll?.Invoke(_startPolls);
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private string SettingsPath => Path.Combine(_dir, "settings.yaml");

    private BridgePaths Paths(string? backgroundUnavailable = null, string? switchOnly = null) =>
        new(
            SettingsPath, Path.Combine(_dir, "data"), Path.Combine(_dir, "data"), Path.Combine(_dir, "calendar-padding.exe"),
            backgroundUnavailable, switchOnly);

    private SettingsBridge Bridge(
        string? backgroundUnavailable = null, TimeSpan? startWait = null, string? switchOnly = null) =>
        new(
            Paths(backgroundUnavailable, switchOnly),
            _clock,
            new SignInCoordinator(_signIns, TimeSpan.FromMinutes(5), _signInTimers),
            _service,
            _blocks,
            new GoogleClientSecretStore(TestTokenStores.Create(_ => null, protectionAvailable: true, _stores)),
            _env.GetValueOrDefault,
            Nonce,
            startWait ?? TimeSpan.FromMilliseconds(300),
            StartPoll);

    // Sends json with the page's nonce added when it is a JSON object.
    private static Task<JsonElement> Send(SettingsBridge bridge, string json, CancellationToken ct = default) =>
        SendRaw(bridge, WithNonce(json), ct);

    private static async Task<JsonElement> SendRaw(SettingsBridge bridge, string json, CancellationToken ct = default)
    {
        var reply = await bridge.HandleAsync(json, ct);
        using var document = JsonDocument.Parse(reply);
        return document.RootElement.Clone();
    }

    private static string WithNonce(string json)
    {
        System.Text.Json.Nodes.JsonNode? node;
        try
        {
            node = System.Text.Json.Nodes.JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return json;
        }
        if (node is not System.Text.Json.Nodes.JsonObject message)
        {
            return json;
        }
        message["nonce"] = Nonce;
        return message.ToJsonString();
    }

    private static string Text(JsonElement reply, string name) => reply.GetProperty(name).GetString()!;

    private static bool Flag(JsonElement reply, string name) => reply.GetProperty(name).GetBoolean();

    private static void AssertOk(JsonElement reply, int id)
    {
        Assert.Equal(id, reply.GetProperty("id").GetInt32());
        Assert.True(Flag(reply, "ok"), reply.ToString());
        Assert.False(reply.TryGetProperty("error", out _));
    }

    private static void AssertError(JsonElement reply, int id, string error)
    {
        Assert.Equal(id, reply.GetProperty("id").GetInt32());
        Assert.False(Flag(reply, "ok"));
        Assert.Equal(error, Text(reply, "error"));
    }

    [Fact]
    public async Task Ready_RepliesHello()
    {
        var reply = await Send(Bridge(), """{"id":1,"type":"ready"}""");

        AssertOk(reply, 1);
        Assert.Equal("hello", Text(reply, "type"));
    }

    [Fact]
    public async Task RequestWithoutTheNonce_IsRefused()
    {
        var bridge = Bridge();

        AssertError(await SendRaw(bridge, """{"id":1,"type":"open"}"""), 1, BridgeConstants.NotFromThePage);
        AssertError(await SendRaw(bridge, """{"id":2,"type":"open","nonce":"0123456789abcdef0123456789abcdee"}"""), 2,
            BridgeConstants.NotFromThePage);
        AssertError(await SendRaw(bridge, """{"id":3,"type":"open","nonce":""}"""), 3, BridgeConstants.NotFromThePage);
        AssertError(await SendRaw(bridge, """{"id":4,"type":"dirty","dirty":true}"""), 4, BridgeConstants.NotFromThePage);
        Assert.False(bridge.HasUnsavedChanges);
    }

    [Fact]
    public async Task RequestWithoutTheNonce_SavesNothing()
    {
        File.WriteAllText(SettingsPath, ValidYaml);
        var lastWrite = File.GetLastWriteTimeUtc(SettingsPath).Ticks;

        var reply = await SendRaw(Bridge(),
            $$$"""{"id":5,"type":"save","expectedLastWrite":"{{{lastWrite}}}","document":{"timeZone":"Europe/Paris"}}""");

        AssertError(reply, 5, BridgeConstants.NotFromThePage);
        Assert.Equal(ValidYaml, File.ReadAllText(SettingsPath));
    }

    [Fact]
    public void Nonce_IsLongRandomHex()
    {
        var first = BridgeNonce.Create();
        var second = BridgeNonce.Create();

        Assert.Matches("^[0-9a-f]{64}$", first);
        Assert.NotEqual(first, second);
        Assert.True(BridgeNonce.Matches(first, first));
        Assert.False(BridgeNonce.Matches(first, second));
        Assert.False(BridgeNonce.Matches(first, null));
        Assert.False(BridgeNonce.Matches(first, first[..^1]));
    }

    [Fact]
    public void Page_CarriesTheNonce()
    {
        using var stream = SettingsWindow.OpenResource(
            typeof(SettingsWindow).Assembly, "app://ui/index.html", Nonce, out var contentType);

        var html = new StreamReader(stream!).ReadToEnd();
        Assert.Equal("text/html", contentType);
        Assert.Contains($"""<meta name="bridge-nonce" content="{Nonce}">""", html);
        Assert.DoesNotContain(WindowConstants.NoncePlaceholder, html);
    }

    [Fact]
    public void OtherFiles_AreServedUnchanged()
    {
        using var stream = SettingsWindow.OpenResource(typeof(SettingsWindow).Assembly, "app://ui/bridge.js", Nonce, out var contentType);

        var script = new StreamReader(stream!).ReadToEnd();
        Assert.Equal("text/javascript", contentType);
        Assert.DoesNotContain(Nonce, script);
    }

    [Fact]
    public async Task UnknownType_IsAnError()
    {
        AssertError(await Send(Bridge(), """{"id":7,"type":"format-disk"}"""), 7, "Unknown request.");
        AssertError(await Send(Bridge(), """{"id":8}"""), 8, "Unknown request.");
    }

    [Fact]
    public async Task Dirty_IsKeptUntilClose()
    {
        var bridge = Bridge();
        Assert.False(bridge.HasUnsavedChanges);

        AssertOk(await Send(bridge, """{"id":1,"type":"dirty","dirty":true}"""), 1);
        Assert.True(bridge.HasUnsavedChanges);

        AssertError(await Send(bridge, """{"id":2,"type":"dirty"}"""), 2, "The request could not be read.");
        Assert.True(bridge.HasUnsavedChanges);

        AssertOk(await Send(bridge, """{"id":3,"type":"dirty","dirty":false}"""), 3);
        Assert.False(bridge.HasUnsavedChanges);

        AssertOk(await Send(bridge, """{"id":4,"type":"dirty","dirty":true}"""), 4);
        AssertOk(await Send(bridge, """{"id":5,"type":"close"}"""), 5);
        Assert.False(bridge.HasUnsavedChanges);
    }

    [Fact]
    public async Task UnreadableRequest_IsAnError()
    {
        var reply = await Send(Bridge(), "{not json");

        Assert.Equal(JsonValueKind.Null, reply.GetProperty("id").ValueKind);
        Assert.False(Flag(reply, "ok"));
        Assert.Equal("The request could not be read.", Text(reply, "error"));
    }

    [Fact]
    public async Task Open_ReturnsDocumentPathsAndLastWrite()
    {
        File.WriteAllText(SettingsPath, "# mine\n" + ValidYaml);
        var lastWrite = File.GetLastWriteTimeUtc(SettingsPath).Ticks;

        var reply = await Send(Bridge(), """{"id":2,"type":"open"}""");

        AssertOk(reply, 2);
        var document = reply.GetProperty("document");
        Assert.Equal("Europe/London", Text(document, "timeZone"));
        Assert.Equal(10, document.GetProperty("rules")[0].GetProperty("before").GetInt32());
        Assert.Empty(reply.GetProperty("errors").EnumerateArray());
        Assert.True(Flag(reply, "hasOwnComments"));
        Assert.True(Flag(reply, "exists"));
        Assert.Equal(lastWrite.ToString(System.Globalization.CultureInfo.InvariantCulture), Text(reply, "lastWrite"));
        Assert.Equal(SettingsPath, Text(reply.GetProperty("paths"), "settingsFile"));
        Assert.Equal(Path.Combine(_dir, "data"), Text(reply.GetProperty("paths"), "dataFolder"));
        Assert.False(Flag(reply, "googleSecretSaved"));
    }

    [Fact]
    public async Task Open_NoFile_StartsFromDefaults()
    {
        var reply = await Send(Bridge(), """{"id":3,"type":"open"}""");

        AssertOk(reply, 3);
        Assert.False(Flag(reply, "exists"));
        Assert.Equal("0", Text(reply, "lastWrite"));
        Assert.Equal(1, reply.GetProperty("document").GetProperty("pollMinutes").GetInt32());
    }

    [Fact]
    public async Task Open_ValueFailsItsCheck_ReturnsTheDocumentWithFieldErrors()
    {
        File.WriteAllText(SettingsPath, "timeZone: Europe/London\nhorizonDays: 999\n");

        var reply = await Send(Bridge(), """{"id":4,"type":"open"}""");

        AssertOk(reply, 4);
        Assert.Equal(999, reply.GetProperty("document").GetProperty("horizonDays").GetInt32());
        var error = Assert.Single(reply.GetProperty("errors").EnumerateArray());
        Assert.Equal("horizonDays", Text(error, "path"));
        Assert.Contains("999", Text(error, "message"));
    }

    [Fact]
    public async Task Open_FileThatDoesNotParse_ReturnsTheLoaderMessageWithoutADocument()
    {
        File.WriteAllText(SettingsPath, "timeZone: Europe/London\nhorizonDays: [1]\n");

        var reply = await Send(Bridge(), """{"id":4,"type":"open"}""");

        AssertOk(reply, 4);
        Assert.False(reply.TryGetProperty("document", out _));
        var error = Assert.Single(reply.GetProperty("errors").EnumerateArray());
        Assert.StartsWith("Cannot parse " + SettingsPath + " at line 2", Text(error, "message"));
    }

    [Fact]
    public async Task Validate_ReturnsErrorsPerFieldPath()
    {
        var reply = await Send(Bridge(), """
            {"id":5,"type":"validate","document":{"timeZone":"Europe/London",
              "rules":[{"meetings":true,"before":5},{"titleContains":"x","before":999}],
              "extraCalendars":[{"key":"home","type":"Google"},{"key":"bad key","type":"Ics","urlEnv":"U"}]}}
            """);

        AssertOk(reply, 5);
        var errors = reply.GetProperty("errors").EnumerateArray().ToList();
        Assert.Contains(errors, e => Text(e, "path") == "rules[1].before" && Text(e, "message").Contains("999"));
        Assert.Contains(errors, e => Text(e, "path") == "extraCalendars[1]");
    }

    [Fact]
    public async Task Validate_GoodDocument_HasNoErrors()
    {
        var reply = await Send(Bridge(), """{"id":6,"type":"validate","document":{"timeZone":"Europe/London"}}""");

        AssertOk(reply, 6);
        Assert.Empty(reply.GetProperty("errors").EnumerateArray());
    }

    [Fact]
    public async Task Validate_UnknownZone_IsTimeZoneError()
    {
        var reply = await Send(Bridge(), """{"id":6,"type":"validate","document":{"timeZone":"Mars/Base"}}""");

        var error = Assert.Single(reply.GetProperty("errors").EnumerateArray());
        Assert.Equal("timeZone", Text(error, "path"));
    }

    [Fact]
    public async Task Save_WritesFile_AndReturnsNewLastWrite()
    {
        var reply = await Send(Bridge(), """
            {"id":9,"type":"save","expectedLastWrite":"0","document":{"timeZone":"Europe/London","pollMinutes":5}}
            """);

        AssertOk(reply, 9);
        Assert.True(Flag(reply, "saved"));
        Assert.False(Flag(reply, "changedOnDisk"));
        Assert.Equal(
            File.GetLastWriteTimeUtc(SettingsPath).Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Text(reply, "lastWrite"));
        Assert.Contains("pollMinutes: 5", File.ReadAllText(SettingsPath));
    }

    [Fact]
    public async Task Save_ChangedOnDisk_IsReportedAndNothingWritten()
    {
        File.WriteAllText(SettingsPath, ValidYaml);

        var reply = await Send(Bridge(), """
            {"id":10,"type":"save","expectedLastWrite":"12345","document":{"timeZone":"Europe/London","pollMinutes":5}}
            """);

        AssertOk(reply, 10);
        Assert.False(Flag(reply, "saved"));
        Assert.True(Flag(reply, "changedOnDisk"));
        Assert.Equal(ValidYaml, File.ReadAllText(SettingsPath));
    }

    [Fact]
    public async Task Save_ChangedOnDisk_GivesTheLastWriteToOverwriteWith()
    {
        File.WriteAllText(SettingsPath, ValidYaml);
        var bridge = Bridge();
        const string document = """{"timeZone":"Europe/London","pollMinutes":5}""";
        var onDisk = File.GetLastWriteTimeUtc(SettingsPath).Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);

        var refused = await Send(bridge, $$"""{"id":11,"type":"save","expectedLastWrite":"12345","document":{{document}}}""");
        var overwritten = await Send(bridge,
            $$"""{"id":12,"type":"save","expectedLastWrite":"{{Text(refused, "lastWrite")}}","document":{{document}}}""");

        Assert.Equal(onDisk, Text(refused, "lastWrite"));
        AssertOk(overwritten, 12);
        Assert.True(Flag(overwritten, "saved"));
        Assert.Equal(5, CalendarPadding.Settings.SettingsLoader.Load(SettingsPath).PollMinutes);
    }

    [Fact]
    public async Task Save_InvalidDocument_ReturnsFieldErrors()
    {
        var reply = await Send(Bridge(), """
            {"id":11,"type":"save","expectedLastWrite":"0","document":{"timeZone":"Europe/London","pollMinutes":500}}
            """);

        AssertOk(reply, 11);
        Assert.False(Flag(reply, "saved"));
        Assert.Equal("pollMinutes", Text(Assert.Single(reply.GetProperty("errors").EnumerateArray()), "path"));
        Assert.False(File.Exists(SettingsPath));
    }

    [Fact]
    public async Task Save_WithoutDocumentOrLastWrite_IsAnError()
    {
        AssertError(await Send(Bridge(), """{"id":12,"type":"save","expectedLastWrite":"0"}"""), 12, "The request could not be read.");
        AssertError(
            await Send(Bridge(), """{"id":13,"type":"save","document":{"timeZone":"UTC"}}"""), 13, "The request could not be read.");
    }

    [Fact]
    public async Task StartFromDefaults_WritesDefaults_AndKeepsBackup()
    {
        File.WriteAllText(SettingsPath, "timeZone: [broken\n");

        var reply = await Send(Bridge(), """{"id":14,"type":"startFromDefaults"}""");

        AssertOk(reply, 14);
        Assert.True(Flag(reply, "saved"));
        Assert.Equal(1, reply.GetProperty("document").GetProperty("pollMinutes").GetInt32());
        Assert.Equal("timeZone: [broken\n", File.ReadAllText(SettingsPath + ".bak"));
        Assert.Equal(
            File.GetLastWriteTimeUtc(SettingsPath).Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Text(reply, "lastWrite"));
        Assert.Equal(0, _service.Stops);
        Assert.False(reply.TryGetProperty("stopped", out _));
    }

    [Fact]
    public async Task StartFromDefaults_StopsTheRunningServiceFirst()
    {
        File.WriteAllText(SettingsPath, "timeZone: [broken\n");
        _service.Running = true;

        var reply = await Send(Bridge(), """{"id":15,"type":"startFromDefaults"}""");

        AssertOk(reply, 15);
        Assert.True(Flag(reply, "saved"));
        Assert.Equal(1, _service.Stops);
        Assert.False(_service.Running);
        Assert.True(Flag(reply, "stopped"));
    }

    [Fact]
    public async Task StartFromDefaults_ServiceDoesNotStop_LeavesTheFile()
    {
        File.WriteAllText(SettingsPath, "timeZone: [broken\n");
        _service.Running = true;
        _service.StopWorks = false;

        var reply = await Send(Bridge(), """{"id":16,"type":"startFromDefaults"}""");

        AssertError(reply, 16, BridgeConstants.DefaultsNotWritten);
        Assert.Equal("timeZone: [broken\n", File.ReadAllText(SettingsPath));
        Assert.False(File.Exists(SettingsPath + ".bak"));
    }

    [Fact]
    public async Task Status_Running_WhenServiceHoldsLock()
    {
        _service.Running = true;
        _service.Status = new RunStatus("2026-12-10T15:28:00Z", true, 2, 1, 0, null, 2, 4242, ["home"]);

        var reply = await Send(Bridge(), """{"id":15,"type":"status"}""");

        AssertOk(reply, 15);
        Assert.Equal("running", Text(reply, "state"));
        Assert.Equal("2026-12-10T15:28:00Z", Text(reply, "lastCheckUtc"));
        Assert.True(Flag(reply, "lastCheckOk"));
        Assert.Equal(2, reply.GetProperty("created").GetInt32());
        Assert.Equal(1, reply.GetProperty("updated").GetInt32());
        Assert.Equal(0, reply.GetProperty("deleted").GetInt32());
        Assert.Equal(2, reply.GetProperty("pollMinutes").GetInt32());
        Assert.Equal("home", reply.GetProperty("needsSignIn")[0].GetString());
        Assert.False(Flag(reply, "stale"));
        Assert.False(reply.TryGetProperty("folderError", out _));
        Assert.False(reply.TryGetProperty("backgroundOn", out _));
    }

    [Fact]
    public async Task Status_BackgroundOnButNotRunning_SaysSo()
    {
        _service.BackgroundEnabled = true;
        _service.Status = new RunStatus("2026-12-10T12:28:00Z", true, 0, 0, 0, null, 2, 4242);

        var reply = await Send(Bridge(), """{"id":15,"type":"status"}""");

        Assert.Equal("stopped", Text(reply, "state"));
        Assert.True(Flag(reply, "backgroundOn"));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task Status_RunningOrBackgroundOff_LeavesBackgroundOnOut(bool running, bool backgroundEnabled)
    {
        _service.Running = running;
        _service.BackgroundEnabled = backgroundEnabled;

        var reply = await Send(Bridge(), """{"id":15,"type":"status"}""");

        Assert.False(reply.TryGetProperty("backgroundOn", out _));
    }

    [Fact]
    public async Task Status_StartStillStarting_LeavesBackgroundOnOutForAMinute()
    {
        _service.BackgroundEnabled = true;
        _service.StartRuns = false;
        _service.Launched = new FakeLaunched();
        var bridge = Bridge();

        AssertOk(await Send(bridge, """{"id":15,"type":"start"}"""), 15);
        var starting = await Send(bridge, """{"id":16,"type":"status"}""");
        _clock.Advance(Duration.FromSeconds(BridgeConstants.StartingGraceSeconds));
        var later = await Send(bridge, """{"id":17,"type":"status"}""");

        Assert.False(starting.TryGetProperty("backgroundOn", out _));
        Assert.True(Flag(later, "backgroundOn"));
    }

    [Fact]
    public async Task Status_BackgroundTurnedOnStillStarting_LeavesBackgroundOnOut()
    {
        _service.StartRuns = false;
        _service.Launched = new FakeLaunched();
        var bridge = Bridge();

        await Send(bridge, """{"id":15,"type":"setBackground","enabled":true}""");
        var reply = await Send(bridge, """{"id":16,"type":"status"}""");

        Assert.True(_service.BackgroundEnabled);
        Assert.False(reply.TryGetProperty("backgroundOn", out _));
    }

    [Fact]
    public async Task Status_BackgroundCannotBeRead_LeavesBackgroundOnOut()
    {
        _service.ReadBackgroundFailure = new IOException("no registry");

        var reply = await Send(Bridge(), """{"id":15,"type":"status"}""");

        AssertOk(reply, 15);
        Assert.False(reply.TryGetProperty("backgroundOn", out _));
    }

    [Fact]
    public async Task Status_LastCheckFailed_IsFailed()
    {
        _service.Status = new RunStatus("2026-12-10T15:29:00Z", false, 0, 0, 0, "Reading calendar 'home' failed", 2, 4242);

        var reply = await Send(Bridge(), """{"id":16,"type":"status"}""");

        Assert.Equal("failed", Text(reply, "state"));
        Assert.Equal("Reading calendar 'home' failed", Text(reply, "lastCheckError"));
        Assert.False(Flag(reply, "lastCheckOk"));
    }

    [Fact]
    public async Task Status_OlderThanFiveMinutesWithAOneMinutePoll_IsStopped()
    {
        _service.Status = new RunStatus("2026-12-10T15:24:59Z", true, 0, 0, 0, null, 1, 4242);

        var reply = await Send(Bridge(), """{"id":17,"type":"status"}""");

        Assert.Equal("stopped", Text(reply, "state"));
        Assert.True(Flag(reply, "stale"));
    }

    [Fact]
    public async Task Status_WithinFiveMinutesWithAOneMinutePoll_IsNotStale()
    {
        _service.Status = new RunStatus("2026-12-10T15:25:00Z", true, 0, 0, 0, null, 1, 4242);

        var reply = await Send(Bridge(), """{"id":18,"type":"status"}""");

        Assert.False(Flag(reply, "stale"));
    }

    [Fact]
    public async Task Status_LongPoll_IsStaleAfterTwoPolls()
    {
        _service.Status = new RunStatus("2026-12-10T15:20:00Z", true, 0, 0, 0, null, 5, 4242);
        var within = await Send(Bridge(), """{"id":17,"type":"status"}""");
        _service.Status = new RunStatus("2026-12-10T15:19:59Z", true, 0, 0, 0, null, 5, 4242);
        var beyond = await Send(Bridge(), """{"id":18,"type":"status"}""");

        Assert.False(Flag(within, "stale"));
        Assert.True(Flag(beyond, "stale"));
    }

    [Fact]
    public async Task Status_NoStatusFile_IsStoppedAndStale()
    {
        var reply = await Send(Bridge(), """{"id":19,"type":"status"}""");

        AssertOk(reply, 19);
        Assert.Equal("stopped", Text(reply, "state"));
        Assert.True(Flag(reply, "stale"));
        Assert.False(reply.TryGetProperty("lastCheckUtc", out _));
    }

    [Fact]
    public async Task Status_DataFolderUnusable_ReportsFolder()
    {
        var missingParent = Path.Combine(_dir, "nowhere", "data");
        var file = Path.Combine(_dir, "a-file");
        File.WriteAllText(file, "x");

        var missingReply = await Send(BridgeWithRealService(missingParent), """{"id":20,"type":"status"}""");
        var fileReply = await Send(BridgeWithRealService(file), """{"id":21,"type":"status"}""");

        AssertOk(missingReply, 20);
        Assert.Equal("stopped", Text(missingReply, "state"));
        Assert.Equal(
            $"The data folder {missingParent} can't be made because {Path.Combine(_dir, "nowhere")} doesn't exist.",
            Text(missingReply, "folderError"));
        Assert.Equal($"The data folder {file} is a file. Move or rename that file so the folder can be made.", Text(fileReply, "folderError"));
    }

    [Fact]
    public async Task Status_MissingDataFolderThatRunCanMake_IsNoProblem()
    {
        var missing = Path.Combine(_dir, "data-not-yet");

        var reply = await Send(BridgeWithRealService(missing), """{"id":20,"type":"status"}""");

        Assert.False(reply.TryGetProperty("folderError", out _));
        Assert.DoesNotContain(Directory.GetFiles(_dir), f => Path.GetFileName(f).StartsWith(BridgeConstants.WriteCheckFilePrefix, StringComparison.Ordinal));
        Assert.False(Directory.Exists(missing));
    }

    [Fact]
    public async Task Status_LockOrStatusUnreadable_StillReportsFolder()
    {
        _service.RunningFailure = new UnauthorizedAccessException("run.lock");
        _service.StatusFailure = new IOException("status.json");
        _service.FolderProblem = "The data folder X can't be written. Check that this user can write to it.";

        var reply = await Send(Bridge(), """{"id":20,"type":"status"}""");

        AssertOk(reply, 20);
        Assert.Equal("stopped", Text(reply, "state"));
        Assert.True(Flag(reply, "stale"));
        Assert.Equal(_service.FolderProblem, Text(reply, "folderError"));
    }

    [Fact]
    public async Task Status_WritableDataFolder_HasNoFolderError()
    {
        var data = Path.Combine(_dir, "data");
        Directory.CreateDirectory(data);

        var reply = await Send(BridgeWithRealService(data), """{"id":22,"type":"status"}""");

        Assert.False(reply.TryGetProperty("folderError", out _));
        Assert.Empty(Directory.GetFileSystemEntries(data));
    }

    private SettingsBridge BridgeWithRealService(string serviceDataFolder)
    {
        var paths = Paths() with { ServiceDataFolder = serviceDataFolder };
        var service = new ServiceControl(
            paths,
            new ServiceProcess(new NoProcesses(), new NotHeld()),
            new FakeBackgroundStart(),
            (_, _) => null);
        return new SettingsBridge(
            paths, _clock, new SignInCoordinator(_signIns, TimeSpan.FromMinutes(5)), service, _blocks,
            new GoogleClientSecretStore(TestTokenStores.Create(_ => null, protectionAvailable: true, _stores)),
            _env.GetValueOrDefault,
            Nonce,
            TimeSpan.FromMilliseconds(300),
            StartPoll);
    }

    [Fact]
    public async Task SignIn_Succeeds()
    {
        var reply = await Send(Bridge(), """{"id":23,"type":"signIn","key":"work"}""");

        AssertOk(reply, 23);
        Assert.Equal(["work"], _signIns.SignedInKeys);
    }

    [Fact]
    public async Task SignIn_Failure_IsPlainError()
    {
        _signIns.Failure = new PaddingConfigurationException("Add the Microsoft app ID under Connection, save, then sign in.");

        var reply = await Send(Bridge(), """{"id":24,"type":"signIn","key":"work"}""");

        AssertError(reply, 24, "Add the Microsoft app ID under Connection, save, then sign in.");
    }

    [Fact]
    public async Task SignIn_WithoutKey_IsAnError()
    {
        AssertError(await Send(Bridge(), """{"id":25,"type":"signIn"}"""), 25, "The request could not be read.");
    }

    [Fact]
    public async Task SignIn_Cancelled_LeavesOldSignIn()
    {
        var old = _signIns.Saved("work", [1, 2, 3]);
        _signIns.WaitForCancel = true;
        var bridge = Bridge();

        var signIn = Send(bridge, """{"id":26,"type":"signIn","key":"work"}""");
        await _signIns.Started.Task;
        var cancel = await Send(bridge, """{"id":27,"type":"cancelSignIn"}""");
        var reply = await signIn;

        AssertOk(cancel, 27);
        Assert.True(Flag(cancel, "cancelled"));
        AssertError(reply, 26, "Sign-in cancelled");
        Assert.True(Flag(reply, "cancelled"));
        Assert.Equal([1, 2, 3], old.Data);
        Assert.Equal(0, old.Writes);
        Assert.Equal(0, old.Deletes);
    }

    [Fact]
    public async Task SignIn_TimesOut_SaysSo_AndLeavesOldSignIn()
    {
        var old = _signIns.Saved("work", [4, 5]);
        _signIns.WaitForCancel = true;

        var signIn = Send(Bridge(), """{"id":28,"type":"signIn","key":"work"}""");
        await _signIns.Started.Task;
        Assert.Equal(TimeSpan.FromMinutes(5), _signInTimers.Due);
        _signInTimers.Fire();
        var reply = await signIn;

        AssertError(reply, 28, "Sign-in timed out after 5 minutes. Try again.");
        Assert.False(reply.TryGetProperty("cancelled", out _));
        Assert.Equal([4, 5], old.Data);
        Assert.Equal(0, old.Writes + old.Deletes);
    }

    [Fact]
    public async Task SignIn_WindowClosed_LeavesOldSignIn()
    {
        var old = _signIns.Saved("work", [6]);
        _signIns.WaitForCancel = true;
        using var closing = new CancellationTokenSource();

        var signIn = Send(Bridge(), """{"id":29,"type":"signIn","key":"work"}""", closing.Token);
        await _signIns.Started.Task;
        await closing.CancelAsync();
        var reply = await signIn;

        AssertError(reply, 29, "Sign-in cancelled");
        Assert.Equal([6], old.Data);
        Assert.Equal(0, old.Writes + old.Deletes);
    }

    [Fact]
    public void SignInTimeout_IsFiveMinutes() => Assert.Equal(5, BridgeConstants.SignInTimeoutMinutes);

    [Fact]
    public async Task SignIn_Second_IsRefused()
    {
        _signIns.WaitForCancel = true;
        var bridge = Bridge();

        var first = Send(bridge, """{"id":30,"type":"signIn","key":"work"}""");
        await _signIns.Started.Task;
        var second = await Send(bridge, """{"id":31,"type":"signIn","key":"home"}""");
        var signOut = await Send(bridge, """{"id":32,"type":"signOut","key":"home"}""");
        await Send(bridge, """{"id":33,"type":"cancelSignIn"}""");
        await first;

        AssertError(second, 31, "Another sign-in is still open.");
        AssertError(signOut, 32, "Another sign-in is still open.");
        Assert.Empty(_signIns.SignedOutKeys);
        AssertOk(await Send(bridge, """{"id":34,"type":"signIn","key":"home"}"""), 34);
    }

    [Fact]
    public async Task CancelSignIn_WithNothingOpen_SaysSo()
    {
        var reply = await Send(Bridge(), """{"id":35,"type":"cancelSignIn"}""");

        AssertOk(reply, 35);
        Assert.False(Flag(reply, "cancelled"));
    }

    [Fact]
    public async Task SignOut_HoldsTheSlot_SoASignInWaits()
    {
        _signIns.BlockSignOut = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var bridge = Bridge();

        var signOut = Send(bridge, """{"id":75,"type":"signOut","key":"home"}""");
        await _signIns.SignOutStarted.Task;
        var signIn = await Send(bridge, """{"id":76,"type":"signIn","key":"home"}""");
        var secondSignOut = await Send(bridge, """{"id":77,"type":"signOut","key":"work"}""");
        _signIns.BlockSignOut.SetResult();

        AssertError(signIn, 76, "Another sign-in is still open.");
        AssertError(secondSignOut, 77, "Another sign-in is still open.");
        AssertOk(await signOut, 75);
        Assert.Empty(_signIns.SignedInKeys);
        AssertOk(await Send(bridge, """{"id":78,"type":"signIn","key":"home"}"""), 78);
    }

    [Fact]
    public async Task SignOut_RemovesThatKey()
    {
        var reply = await Send(Bridge(), """{"id":36,"type":"signOut","key":"home"}""");

        AssertOk(reply, 36);
        Assert.Equal(["home"], _signIns.SignedOutKeys);
    }

    [Fact]
    public async Task SignedIn_ListsCalendarsWithState()
    {
        _signIns.Calendars =
        [
            new CalendarSignIn("work", "microsoft", "signedIn"),
            new CalendarSignIn("home", "google", "signedOut"),
            new CalendarSignIn("feed", "none", "notNeeded")
        ];

        var reply = await Send(Bridge(), """{"id":37,"type":"signedIn"}""");

        AssertOk(reply, 37);
        var calendars = reply.GetProperty("calendars").EnumerateArray().ToList();
        Assert.Equal(["work", "home", "feed"], calendars.Select(c => Text(c, "key")));
        Assert.Equal(["microsoft", "google", "none"], calendars.Select(c => Text(c, "kind")));
        Assert.Equal(["signedIn", "signedOut", "notNeeded"], calendars.Select(c => Text(c, "state")));
    }

    [Fact]
    public async Task SignedIn_TokenStoreProblem_IsPlainError()
    {
        _signIns.ListFailure = new PaddingConfigurationException(
            "The system keyring isn't available to protect saved sign-ins. Set PAD_ENCRYPTION_KEY as the setup guide describes.");

        var reply = await Send(Bridge(), """{"id":38,"type":"signedIn"}""");

        AssertError(reply, 38, "The system keyring isn't available to protect saved sign-ins. Set PAD_ENCRYPTION_KEY as the setup guide describes.");
    }

    [Fact]
    public async Task CountBlocks_ReturnsCount()
    {
        _blocks.Count = 12;

        var reply = await Send(Bridge(), """{"id":39,"type":"countBlocks"}""");

        AssertOk(reply, 39);
        Assert.Equal(12, reply.GetProperty("count").GetInt32());
        Assert.Equal(0, _blocks.Removed);
    }

    [Fact]
    public async Task CountBlocks_NotSignedIn_IsPlainError()
    {
        _blocks.Failure = new PaddingConfigurationException(BridgeConstants.WorkNotSignedIn);

        AssertError(await Send(Bridge(), """{"id":40,"type":"countBlocks"}"""), 40, BridgeConstants.WorkNotSignedIn);
    }

    [Fact]
    public async Task CountBlocks_NetworkFailure_IsTheStatusLineText()
    {
        _blocks.Failure = new HttpRequestException("No such host is known.");

        AssertError(await Send(Bridge(), """{"id":40,"type":"countBlocks"}"""), 40, BridgeConstants.CalendarUnreachable);
    }

    [Fact]
    public async Task SetBackground_NetworkFailure_IsTheStatusLineText()
    {
        _service.BackgroundFailure = new TimeoutException();
        var failed = await Send(Bridge(), """{"id":41,"type":"setBackground","enabled":false}""");
        _service.BackgroundFailure = null;
        _service.StartFailure = new TimeoutException();
        var startFailed = await Send(Bridge(), """{"id":42,"type":"setBackground","enabled":true}""");

        AssertError(failed, 41, string.Format(BridgeConstants.BackgroundOffFailed, BridgeConstants.CalendarUnreachable));
        AssertError(startFailed, 42, string.Format(BridgeConstants.BackgroundOnStartFailed, BridgeConstants.CalendarUnreachable));
    }

    [Fact]
    public async Task RemoveAll_RemovesAndReturnsCount()
    {
        _blocks.Count = 3;

        var reply = await Send(Bridge(), """{"id":41,"type":"removeAll"}""");

        AssertOk(reply, 41);
        Assert.Equal(3, reply.GetProperty("count").GetInt32());
        Assert.False(reply.GetProperty("someMayRemain").GetBoolean());
        Assert.Equal(1, _blocks.Removed);
    }

    [Fact]
    public async Task RemoveAll_IncompleteRead_SaysSomeMayRemain()
    {
        _blocks.Count = 3;
        _blocks.SomeMayRemain = true;

        var reply = await Send(Bridge(), """{"id":43,"type":"removeAll"}""");

        AssertOk(reply, 43);
        Assert.Equal(3, reply.GetProperty("count").GetInt32());
        Assert.True(reply.GetProperty("someMayRemain").GetBoolean());
    }

    [Fact]
    public async Task RemoveAll_WhileRunning_ReportsRunning()
    {
        _service.Running = true;
        _service.LockTaken = true;
        _blocks.Count = 3;

        var reply = await Send(Bridge(), """{"id":42,"type":"removeAll"}""");

        AssertError(reply, 42, BridgeConstants.StopBeforeRemoving);
        Assert.True(Flag(reply, "running"));
        Assert.Equal(0, _blocks.Removed);
    }

    [Fact]
    public async Task RemoveAll_RunStartedAfterAStatusCheck_IsNotRemoved()
    {
        _service.Running = false;
        _service.LockTaken = true;

        var reply = await Send(Bridge(), """{"id":42,"type":"removeAll"}""");

        Assert.True(Flag(reply, "running"));
        Assert.Equal(0, _blocks.Removed);
    }

    [Fact]
    public async Task RemoveAll_HoldsTheRunLocks_WhileRemoving()
    {
        var serviceData = Path.Combine(_dir, "app", "data");
        var ownData = Path.Combine(_dir, "data");
        var bridge = BridgeWithRealLocks(serviceData, ownData);
        var otherWindow = BridgeWithRealLocks(serviceData, ownData);
        JsonElement? status = null, start = null, background = null, otherStatus = null, otherRemove = null;
        var pidWritten = true;
        var serviceLockFree = true;
        var ownLockFree = true;
        _blocks.DuringRemove = async () =>
        {
            using (var service = SingleInstance.TryAcquire(serviceData))
            using (var own = SingleInstance.TryAcquire(ownData))
            {
                serviceLockFree = service is not null;
                ownLockFree = own is not null;
            }
            status = await Send(bridge, """{"id":70,"type":"status"}""");
            start = await Send(bridge, """{"id":71,"type":"start"}""");
            background = await Send(bridge, """{"id":72,"type":"setBackground","enabled":true}""");
            otherStatus = await Send(otherWindow, """{"id":80,"type":"status"}""");
            otherRemove = await Send(otherWindow, """{"id":81,"type":"removeAll"}""");
            pidWritten = File.Exists(Path.Combine(serviceData, BackgroundConstants.PidFileName))
                || File.Exists(Path.Combine(ownData, BackgroundConstants.PidFileName));
        };

        var reply = await Send(bridge, """{"id":73,"type":"removeAll"}""");

        AssertOk(reply, 73);
        Assert.Equal(1, _blocks.Removed);
        Assert.False(serviceLockFree);
        Assert.False(ownLockFree);
        Assert.Equal("stopped", Text(status!.Value, "state"));
        AssertError(start!.Value, 71, BridgeConstants.RemovingBlocks);
        AssertError(background!.Value, 72, BridgeConstants.RemovingBlocks);
        Assert.False(pidWritten);
        Assert.Equal("stopped", Text(otherStatus!.Value, "state"));
        AssertError(otherRemove!.Value, 81, BridgeConstants.StopBeforeRemoving);
        Assert.True(Flag(otherRemove.Value, "running"));
        Assert.Equal(0, _launches);
        using var after = SingleInstance.TryAcquire(serviceData);
        Assert.NotNull(after);
    }

    [Fact]
    public async Task RemoveAll_RunInTheWindowsDataFolder_ReportsRunning()
    {
        var ownData = Path.Combine(_dir, "data");
        using var run = SingleInstance.TryAcquire(ownData);

        var reply = await Send(BridgeWithRealLocks(Path.Combine(_dir, "app", "data"), ownData), """{"id":74,"type":"removeAll"}""");

        AssertError(reply, 74, BridgeConstants.StopBeforeRemoving);
        Assert.True(Flag(reply, "running"));
        Assert.Equal(0, _blocks.Removed);
    }

    [Fact]
    public async Task RemoveAll_KeepsAnExistingPidFile()
    {
        var serviceData = Path.Combine(_dir, "data");
        Directory.CreateDirectory(serviceData);
        var pidPath = Path.Combine(serviceData, BackgroundConstants.PidFileName);
        File.WriteAllText(pidPath, "12345");

        AssertOk(await Send(BridgeWithRealLocks(serviceData, serviceData), """{"id":82,"type":"removeAll"}"""), 82);

        Assert.Equal("12345", File.ReadAllText(pidPath));
    }

    [Fact]
    public async Task RemoveAll_ServiceFolderCannotBeMade_ProceedsAndLocksTheOtherFolder()
    {
        var file = Path.Combine(_dir, "a-file");
        File.WriteAllText(file, "x");
        var ownData = Path.Combine(_dir, "data");
        var ownLockFree = true;
        _blocks.DuringRemove = () =>
        {
            using var own = SingleInstance.TryAcquire(ownData);
            ownLockFree = own is not null;
            return Task.CompletedTask;
        };

        var reply = await Send(BridgeWithRealLocks(Path.Combine(file, "data"), ownData), """{"id":83,"type":"removeAll"}""");

        AssertOk(reply, 83);
        Assert.Equal(1, _blocks.Removed);
        Assert.False(ownLockFree);
    }

    [Fact]
    public async Task RemoveAll_SecondFolderFails_ReleasesTheFirstLock()
    {
        var serviceData = Path.Combine(_dir, "app", "data");

        var reply = await Send(BridgeWithRealLocks(serviceData, "bad\0folder"), """{"id":84,"type":"removeAll"}""");

        Assert.False(Flag(reply, "ok"));
        Assert.Equal(0, _blocks.Removed);
        using var after = SingleInstance.TryAcquire(serviceData);
        Assert.NotNull(after);
    }

    [Fact]
    public async Task Background_LockUnreadable_IsNotRunning()
    {
        _service.RunningFailure = new UnauthorizedAccessException("run.lock");

        var reply = await Send(Bridge(), """{"id":85,"type":"background"}""");

        AssertOk(reply, 85);
        Assert.False(Flag(reply, "running"));
    }

    private int _launches;

    private SettingsBridge BridgeWithRealLocks(string serviceDataFolder, string ownDataFolder)
    {
        var paths = Paths() with { DataFolder = ownDataFolder, ServiceDataFolder = serviceDataFolder };
        var service = new ServiceControl(paths, new ServiceProcess(Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance), new FakeBackgroundStart(), (_, _) =>
        {
            _launches++;
            return null;
        });
        return new SettingsBridge(
            paths, _clock, new SignInCoordinator(_signIns, TimeSpan.FromMinutes(5)), service, _blocks,
            new GoogleClientSecretStore(TestTokenStores.Create(_ => null, protectionAvailable: true, _stores)),
            _env.GetValueOrDefault,
            Nonce,
            TimeSpan.FromMilliseconds(300),
            StartPoll);
    }

    [Fact]
    public async Task Background_ReportsEnabledAndRunning()
    {
        _service.BackgroundEnabled = true;
        _service.Running = true;

        var reply = await Send(Bridge(), """{"id":43,"type":"background"}""");

        AssertOk(reply, 43);
        Assert.True(Flag(reply, "available"));
        Assert.True(Flag(reply, "enabled"));
        Assert.True(Flag(reply, "running"));
        Assert.False(reply.TryGetProperty("reason", out _));
    }

    [Fact]
    public async Task Background_Unavailable_GivesReason()
    {
        var reply = await Send(Bridge("Open it from C:\\Tools."), """{"id":44,"type":"background"}""");

        AssertOk(reply, 44);
        Assert.False(Flag(reply, "available"));
        Assert.Equal("Open it from C:\\Tools.", Text(reply, "reason"));
    }

    [Fact]
    public async Task SetBackground_TurnsOnAndOff()
    {
        var on = await Send(Bridge(), """{"id":45,"type":"setBackground","enabled":true}""");
        Assert.True(_service.BackgroundEnabled);
        var off = await Send(Bridge(), """{"id":46,"type":"setBackground","enabled":false}""");

        AssertOk(on, 45);
        Assert.True(Flag(on, "enabled"));
        AssertOk(off, 46);
        Assert.False(Flag(off, "enabled"));
        Assert.False(_service.BackgroundEnabled);
    }

    [Fact]
    public async Task SetBackground_SystemRestartsAServiceStartedFromTheWindow_WaitsForTheNewOne()
    {
        _service.Running = true;
        _service.RestartsOnEnable = true;

        var reply = await Send(Bridge(), """{"id":57,"type":"setBackground","enabled":true}""");

        AssertOk(reply, 57);
        Assert.Equal(1, _service.Stops);
        Assert.True(Flag(reply, "running"));
    }

    [Fact]
    public async Task SetBackground_Unavailable_IsRefused()
    {
        var reply = await Send(Bridge("Open it from C:\\Tools."), """{"id":47,"type":"setBackground","enabled":true}""");

        AssertError(reply, 47, "Open it from C:\\Tools.");
        Assert.False(_service.BackgroundEnabled);
    }

    [Fact]
    public async Task SetBackground_Failure_IsPlainError()
    {
        _service.BackgroundFailure = new InvalidOperationException("launchctl exited with code 5.");

        var on = await Send(Bridge(), """{"id":48,"type":"setBackground","enabled":true}""");
        var off = await Send(Bridge(), """{"id":49,"type":"setBackground","enabled":false}""");
        _service.BackgroundFailure = new PaddingConfigurationException(BridgeConstants.ExeUnknown);
        var curated = await Send(Bridge(), """{"id":50,"type":"setBackground","enabled":true}""");

        AssertError(on, 48, "Could not turn on running in the background: Something unexpected went wrong (InvalidOperationException). See the log file for details.");
        AssertError(off, 49, "Could not turn off running in the background: Something unexpected went wrong (InvalidOperationException). See the log file for details.");
        AssertError(curated, 50, BridgeConstants.ExeUnknown);
    }

    [Fact]
    public async Task SetBackground_WithoutValue_IsAnError()
    {
        AssertError(await Send(Bridge(), """{"id":49,"type":"setBackground"}"""), 49, "The request could not be read.");
    }

    [Fact]
    public async Task Start_StartsService()
    {
        var reply = await Send(Bridge(), """{"id":50,"type":"start"}""");

        AssertOk(reply, 50);
        Assert.Equal(1, _service.Starts);
    }

    [Fact]
    public async Task Start_AlreadyRunning_DoesNotStartAnother()
    {
        _service.Running = true;

        var reply = await Send(Bridge(), """{"id":51,"type":"start"}""");

        AssertOk(reply, 51);
        Assert.True(Flag(reply, "running"));
        Assert.Equal(0, _service.Starts);
    }

    [Fact]
    public async Task Start_Unavailable_IsRefused()
    {
        AssertError(await Send(Bridge("Open it from C:\\Tools."), """{"id":52,"type":"start"}"""), 52, "Open it from C:\\Tools.");
        Assert.Equal(0, _service.Starts);
    }

    [Fact]
    public async Task Start_SwitchOnlyUnavailable_StartsService()
    {
        var reply = await Send(Bridge(switchOnly: "Set PAD_DATA_DIR for your user."), """{"id":54,"type":"start"}""");

        AssertOk(reply, 54);
        Assert.Equal(1, _service.Starts);
    }

    [Fact]
    public async Task SetBackground_SwitchOnlyUnavailable_IsRefusedWithItsReason()
    {
        var bridge = Bridge(switchOnly: "Set PAD_DATA_DIR for your user.");

        var on = await Send(bridge, """{"id":55,"type":"setBackground","enabled":true}""");
        var state = await Send(bridge, """{"id":56,"type":"background"}""");

        AssertError(on, 55, "Set PAD_DATA_DIR for your user.");
        Assert.False(_service.BackgroundEnabled);
        Assert.False(Flag(state, "available"));
        Assert.True(Flag(state, "startAvailable"));
        Assert.Equal("Set PAD_DATA_DIR for your user.", Text(state, "reason"));
    }

    [Fact]
    public async Task Background_Unavailable_StartIsUnavailableToo()
    {
        var state = await Send(Bridge("Open it from C:\\Tools."), """{"id":57,"type":"background"}""");

        Assert.False(Flag(state, "available"));
        Assert.False(Flag(state, "startAvailable"));
    }

    [Fact]
    public async Task Stop_StopsService()
    {
        _service.Running = true;

        var reply = await Send(Bridge(), """{"id":53,"type":"stop"}""");

        AssertOk(reply, 53);
        Assert.False(Flag(reply, "running"));
        Assert.Equal(1, _service.Stops);
    }

    [Fact]
    public async Task Stop_NotRunning_IsOk()
    {
        var reply = await Send(Bridge(), """{"id":54,"type":"stop"}""");

        AssertOk(reply, 54);
        Assert.False(Flag(reply, "running"));
        Assert.Equal(0, _service.Stops);
    }

    [Fact]
    public async Task Stop_ProcessDoesNotExit_IsAnError()
    {
        _service.Running = true;
        _service.StopWorks = false;

        var reply = await Send(Bridge(), """{"id":55,"type":"stop"}""");

        AssertError(reply, 55, BridgeConstants.StopFailed);
        Assert.True(Flag(reply, "running"));
    }

    [Fact]
    public async Task Zones_HaveCityAndOffset()
    {
        var reply = await Send(Bridge(), """{"id":56,"type":"zones"}""");

        AssertOk(reply, 56);
        var la = reply.GetProperty("zones").EnumerateArray().Single(z => Text(z, "id") == "America/Los_Angeles");
        Assert.Equal("Los Angeles", Text(la, "city"));
        Assert.Equal("UTC-8", Text(la, "offset"));
    }

    [Fact]
    public async Task GoogleSecret_IsSavedAndClearedButNeverSent()
    {
        var bridge = Bridge();

        var set = await bridge.HandleAsync(WithNonce($$"""{"id":57,"type":"setGoogleSecret","secret":"{{Secret}}"}"""), default);
        var open = await bridge.HandleAsync(WithNonce("""{"id":58,"type":"open"}"""), default);
        var stored = _stores.Stores[Constants.GoogleClientSecretItem + Constants.ProtectedTokenFileExtension];
        var storedText = System.Text.Encoding.UTF8.GetString(stored.Data!);
        var clear = await bridge.HandleAsync(WithNonce("""{"id":59,"type":"clearGoogleSecret"}"""), default);
        var reopened = await Send(bridge, """{"id":60,"type":"open"}""");

        Assert.Equal(Secret, storedText);
        Assert.DoesNotContain(Secret, set);
        Assert.DoesNotContain(Secret, open);
        Assert.True(JsonDocument.Parse(set).RootElement.GetProperty("googleSecretSaved").GetBoolean());
        Assert.True(JsonDocument.Parse(open).RootElement.GetProperty("googleSecretSaved").GetBoolean());
        Assert.False(JsonDocument.Parse(clear).RootElement.GetProperty("googleSecretSaved").GetBoolean());
        Assert.False(Flag(reopened, "googleSecretSaved"));
        Assert.Null(stored.Data);
    }

    [Fact]
    public async Task GoogleSecret_Blank_IsRefused()
    {
        AssertError(await Send(Bridge(), """{"id":61,"type":"setGoogleSecret","secret":"  "}"""), 61, BridgeConstants.GoogleSecretMissing);
    }

    [Fact]
    public void Paths_InExeFolder_AllowBackground()
    {
        var exeDir = Path.Combine(_dir, "app");
        var paths = BridgePaths.Resolve(_ => null, exeDir, Path.Combine(exeDir, "calendar-padding.exe"));

        Assert.Null(paths.BackgroundUnavailableReason);
        Assert.Equal(Path.Combine(exeDir, "settings.yaml"), paths.SettingsFile);
        Assert.Equal(Path.Combine(exeDir, "data"), paths.DataFolder);
        Assert.Equal(Path.Combine(exeDir, "data"), paths.ServiceDataFolder);
    }

    [Fact]
    public void Paths_ElsewhereThanExeFolder_BlockBackground()
    {
        var exeDir = Path.Combine(_dir, "app");
        var paths = BridgePaths.Resolve(_ => null, _dir, Path.Combine(exeDir, "calendar-padding.exe"));

        Assert.Equal(Path.Combine(_dir, "data"), paths.DataFolder);
        Assert.Equal(Path.Combine(exeDir, "data"), paths.ServiceDataFolder);
        Assert.Equal(string.Format(BridgeConstants.BackgroundElsewhere, exeDir), paths.BackgroundUnavailableReason);
    }

    [Fact]
    public void Paths_AbsoluteEnvironmentPaths_AllowBackgroundFromAnyFolder()
    {
        var exeDir = Path.Combine(_dir, "app");
        var env = new Dictionary<string, string>
        {
            [Constants.SettingsPathEnv] = Path.Combine(_dir, "my.yaml"),
            [Constants.DataDirEnv] = Path.Combine(_dir, "store")
        };
        var paths = BridgePaths.Resolve(env.GetValueOrDefault, Path.Combine(_dir, "elsewhere"), Path.Combine(exeDir, "calendar-padding.exe"));

        Assert.Null(paths.BackgroundUnavailableReason);
        Assert.Equal(Path.Combine(_dir, "store"), paths.ServiceDataFolder);
    }

    private static List<JsonElement> Errors(JsonElement reply) => reply.GetProperty("errors").EnumerateArray().ToList();

    [Fact]
    public async Task Validate_NoMicrosoftAppId_IsAConnectionError()
    {
        _env.Clear();

        var reply = await Send(Bridge(), """{"id":101,"type":"validate","document":{"timeZone":"Europe/London"}}""");

        AssertOk(reply, 101);
        var error = Assert.Single(Errors(reply));
        Assert.Equal("connection.microsoftClientId", Text(error, "path"));
        Assert.Equal(BridgeConstants.MicrosoftAppIdNeeded, Text(error, "message"));
    }

    [Fact]
    public async Task Validate_MicrosoftAppIdInTheSettings_IsEnough()
    {
        _env.Clear();

        var reply = await Send(Bridge(), """
            {"id":102,"type":"validate","document":{"timeZone":"Europe/London","connection":{"microsoftClientId":"sample-id"}}}
            """);

        Assert.Empty(Errors(reply));
    }

    [Fact]
    public async Task Validate_GoogleCalendarWithoutItsAppIdOrSecret_MarksBoth()
    {
        var reply = await Send(Bridge(), """
            {"id":103,"type":"validate","document":{"timeZone":"Europe/London","extraCalendars":[{"key":"home","type":"Google"}]}}
            """);

        var errors = Errors(reply);
        Assert.Equal(2, errors.Count);
        Assert.Contains(errors, e => Text(e, "path") == "connection.googleClientId" && Text(e, "message") == BridgeConstants.GoogleAppIdNeeded);
        Assert.Contains(errors, e => Text(e, "path") == "connection.googleClientSecret" && Text(e, "message") == BridgeConstants.GoogleSecretNeeded);
    }

    [Fact]
    public async Task Validate_GoogleSecretSavedAndAppIdInTheSettings_HasNoErrors()
    {
        var bridge = Bridge();
        AssertOk(await Send(bridge, """{"id":104,"type":"setGoogleSecret","secret":"sample-secret"}"""), 104);

        var reply = await Send(bridge, """
            {"id":105,"type":"validate","document":{"timeZone":"Europe/London","connection":{"googleClientId":"sample.apps"},
              "extraCalendars":[{"key":"home","type":"Google"}]}}
            """);

        Assert.Empty(Errors(reply));
    }

    [Fact]
    public void Paths_AbsolutePathSetOnlyForTheWindow_BlocksOnlyTheSwitchNamingTheVariable()
    {
        var exeDir = Path.Combine(_dir, "app");
        var env = new Dictionary<string, string> { [Constants.SettingsPathEnv] = Path.Combine(_dir, "my.yaml") };

        var paths = BridgePaths.Resolve(env.GetValueOrDefault, exeDir, Path.Combine(exeDir, "calendar-padding.exe"), _ => null);

        Assert.Equal(Path.Combine(exeDir, "data"), paths.ServiceDataFolder);
        Assert.Null(paths.BackgroundUnavailableReason);
        Assert.Equal(EnvironmentText.PathsOnlyInWindow([Constants.SettingsPathEnv]), paths.SwitchUnavailableReason);
        Assert.Contains("setx PAD_SETTINGS", paths.SwitchUnavailableReason);
    }

    [Fact]
    public void Paths_DataFolderSetOnlyForTheWindow_TracksTheFolderAStartedServiceUses()
    {
        var exeDir = Path.Combine(_dir, "app");
        var env = new Dictionary<string, string> { [Constants.DataDirEnv] = Path.Combine(_dir, "pad") };

        var paths = BridgePaths.Resolve(env.GetValueOrDefault, Path.Combine(_dir, "elsewhere"), Path.Combine(exeDir, "calendar-padding.exe"), _ => null);

        Assert.Equal(Path.Combine(_dir, "pad"), paths.ServiceDataFolder);
        Assert.Equal(Path.Combine(_dir, "pad"), paths.DataFolder);
        Assert.Equal(string.Format(BridgeConstants.BackgroundElsewhere, exeDir), paths.BackgroundUnavailableReason);
    }

    [Fact]
    public void Paths_AbsoluteDataFolderSetOnlyForTheWindowInTheProgramsFolder_AllowsStart()
    {
        var exeDir = Path.Combine(_dir, "app");
        var env = new Dictionary<string, string> { [Constants.DataDirEnv] = Path.Combine(_dir, "pad") };

        var paths = BridgePaths.Resolve(env.GetValueOrDefault, exeDir, Path.Combine(exeDir, "calendar-padding.exe"), _ => null);

        Assert.Equal(Path.Combine(_dir, "pad"), paths.ServiceDataFolder);
        Assert.Null(paths.BackgroundUnavailableReason);
        Assert.Equal(EnvironmentText.PathsOnlyInWindow([Constants.DataDirEnv]), paths.SwitchUnavailableReason);
    }

    [Fact]
    public void Paths_AbsolutePathsSavedForTheUser_AllowBackground()
    {
        var exeDir = Path.Combine(_dir, "app");
        var env = new Dictionary<string, string>
        {
            [Constants.SettingsPathEnv] = Path.Combine(_dir, "my.yaml"),
            [Constants.DataDirEnv] = Path.Combine(_dir, "store")
        };

        var paths = BridgePaths.Resolve(env.GetValueOrDefault, Path.Combine(_dir, "elsewhere"), Path.Combine(exeDir, "calendar-padding.exe"), env.GetValueOrDefault);

        Assert.Null(paths.BackgroundUnavailableReason);
        Assert.Equal(Path.Combine(_dir, "store"), paths.ServiceDataFolder);
    }

    [Fact]
    public void Paths_SavedDataFolderDiffersFromTheWindows_BlocksOnlyTheSwitch()
    {
        var exeDir = Path.Combine(_dir, "app");
        var window = new Dictionary<string, string> { [Constants.DataDirEnv] = Path.Combine(_dir, "mine") };
        var saved = new Dictionary<string, string> { [Constants.DataDirEnv] = Path.Combine(_dir, "theirs") };

        var paths = BridgePaths.Resolve(window.GetValueOrDefault, exeDir, Path.Combine(exeDir, "calendar-padding.exe"), saved.GetValueOrDefault);

        Assert.Equal(Path.Combine(_dir, "mine"), paths.ServiceDataFolder);
        Assert.Null(paths.BackgroundUnavailableReason);
        Assert.Equal(EnvironmentText.PathsDifferFromSaved([Constants.DataDirEnv]), paths.SwitchUnavailableReason);
    }

    [Fact]
    public void Paths_SavedOnlyForTheUser_BlocksOnlyTheSwitch()
    {
        var exeDir = Path.Combine(_dir, "app");
        var saved = new Dictionary<string, string> { [Constants.DataDirEnv] = Path.Combine(_dir, "theirs") };

        var paths = BridgePaths.Resolve(_ => null, exeDir, Path.Combine(exeDir, "calendar-padding.exe"), saved.GetValueOrDefault);

        Assert.Equal(Path.Combine(exeDir, "data"), paths.ServiceDataFolder);
        Assert.Equal(EnvironmentText.PathsDifferFromSaved([Constants.DataDirEnv]), paths.SwitchUnavailableReason);
    }

    private const string CalDavDocument = """
        {"id":110,"type":"validate","document":{"timeZone":"Europe/London",
          "extraCalendars":[{"key":"home","type":"Google"},{"key":"family","type":"CalDav","urlEnv":"FAMILY_URL","usernameEnv":"FAMILY_USER","passwordEnv":"FAMILY_PASS"}]}}
        """;

    [Fact]
    public async Task Validate_CalDavVariablesNotSet_MarksEachAtItsField()
    {
        _env["PAD_GOOGLE_CLIENT_ID"] = "g.apps";
        _env["PAD_GOOGLE_CLIENT_SECRET"] = "g-secret";
        _env["FAMILY_USER"] = "me";

        var errors = Errors(await Send(Bridge(), CalDavDocument));

        Assert.Equal(2, errors.Count);
        Assert.Contains(errors, e => Text(e, "path") == "extraCalendars[1].urlEnv"
            && Text(e, "message") == string.Format(EnvironmentText.VariableNotSet, "FAMILY_URL"));
        Assert.Contains(errors, e => Text(e, "path") == "extraCalendars[1].passwordEnv"
            && Text(e, "message") == string.Format(EnvironmentText.VariableNotSet, "FAMILY_PASS"));
    }

    // The page shows an error in the slot whose path equals the error's path. The calendar editor builds the slot paths
    // of its variable fields from the editor path extraCalendars[i].
    [Theory]
    [InlineData("urlEnv")]
    [InlineData("usernameEnv")]
    [InlineData("passwordEnv")]
    public void CalendarEditor_GivesEachVariableFieldTheErrorPathTheBridgeUses(string setting)
    {
        using var stream = typeof(SettingsBridge).Assembly.GetManifestResourceStream("CalendarPadding.Ui.calendars.js")!;
        var script = new StreamReader(stream).ReadToEnd();

        var start = script.IndexOf($"'{setting}', {{", StringComparison.Ordinal);
        var options = script[start..script.IndexOf('}', start)];

        Assert.Equal(start, script.LastIndexOf($"'{setting}', {{", StringComparison.Ordinal));
        Assert.Contains($"path: path + '.{setting}'", options);
    }

    [Theory]
    [InlineData("CalDav", "http://caldav.example.com/family", "extraCalendars[0].urlEnv")]
    [InlineData("Ics", "http://example.com/school.ics", "extraCalendars[0].urlEnv")]
    public async Task Validate_CalendarAddressNotHttps_IsAnError(string type, string url, string path)
    {
        _env["CAL_URL"] = url;
        _env["CAL_USER"] = "me";
        _env["CAL_PASS"] = "secret";

        var reply = await Send(Bridge(), $$$"""
            {"id":111,"type":"validate","document":{"timeZone":"Europe/London",
              "extraCalendars":[{"key":"cal","type":"{{{type}}}","urlEnv":"CAL_URL","usernameEnv":"CAL_USER","passwordEnv":"CAL_PASS"}]}}
            """);

        var error = Assert.Single(Errors(reply));
        Assert.Equal(path, Text(error, "path"));
        Assert.Equal(string.Format(EnvironmentText.VariableNotHttps, "CAL_URL"), Text(error, "message"));
    }

    [Theory]
    [InlineData("https://example.com/school.ics")]
    [InlineData("webcal://example.com/school.ics")]
    public async Task Validate_IcsHttpsOrWebcalAddress_HasNoErrors(string url)
    {
        _env["SCHOOL_URL"] = url;

        var reply = await Send(Bridge(), """
            {"id":112,"type":"validate","document":{"timeZone":"Europe/London","extraCalendars":[{"key":"school","type":"Ics","urlEnv":"SCHOOL_URL"}]}}
            """);

        Assert.Empty(Errors(reply));
    }

    [Fact]
    public async Task Validate_CalendarAddressNotAWebAddress_IsAnError()
    {
        _env["SCHOOL_URL"] = "school calendar";

        var reply = await Send(Bridge(), """
            {"id":113,"type":"validate","document":{"timeZone":"Europe/London","extraCalendars":[{"key":"school","type":"Ics","urlEnv":"SCHOOL_URL"}]}}
            """);

        Assert.Equal(string.Format(EnvironmentText.VariableNotAUrl, "SCHOOL_URL"), Text(Assert.Single(Errors(reply)), "message"));
    }

    [Fact]
    public async Task Validate_VariableNotSavedForTheUser_SaysItIsSetOnlyForThisWindow()
    {
        _env["SCHOOL_URL"] = "https://example.com/school.ics";
        var saved = new Dictionary<string, string> { [Constants.MsClientIdEnv] = "sample-ms-id" };
        _service.ServiceEnv = new ServiceEnvironment(saved.GetValueOrDefault, ServiceEnvironmentSource.SavedForUser);

        var reply = await Send(Bridge(), """
            {"id":114,"type":"validate","document":{"timeZone":"Europe/London","extraCalendars":[{"key":"school","type":"Ics","urlEnv":"SCHOOL_URL"}]}}
            """);

        var error = Assert.Single(Errors(reply));
        Assert.Equal("extraCalendars[0].urlEnv", Text(error, "path"));
        Assert.Equal(string.Format(EnvironmentText.NotSavedForUser, "SCHOOL_URL"), Text(error, "message"));
    }

    [Fact]
    public async Task Validate_AppIdNotInTheEntry_SaysToTurnBackgroundOffAndOn()
    {
        _service.ServiceEnv = new ServiceEnvironment(_ => null, ServiceEnvironmentSource.Entry);

        var reply = await Send(Bridge(), """{"id":115,"type":"validate","document":{"timeZone":"Europe/London"}}""");

        var error = Assert.Single(Errors(reply));
        Assert.Equal("connection.microsoftClientId", Text(error, "path"));
        Assert.Equal(string.Format(EnvironmentText.NotInEntry, Constants.MsClientIdEnv), Text(error, "message"));
    }

    [Fact]
    public async Task Validate_ServiceEnvironmentUnreadable_ChecksTheWindows()
    {
        _service.ServiceEnvFailure = new IOException("unreadable");

        var reply = await Send(Bridge(), """{"id":116,"type":"validate","document":{"timeZone":"Europe/London"}}""");

        Assert.Empty(Errors(reply));
    }

    [Fact]
    public async Task Open_ConnectionEnvironment_ShowsTheServicesValues()
    {
        File.WriteAllText(SettingsPath, ValidYaml);
        var saved = new Dictionary<string, string> { [Constants.MsClientIdEnv] = "saved-ms-id" };
        _service.ServiceEnv = new ServiceEnvironment(saved.GetValueOrDefault, ServiceEnvironmentSource.SavedForUser);

        var reply = await Send(Bridge(), """{"id":117,"type":"open"}""");

        Assert.Contains("saved-ms-id", reply.GetProperty("connectionEnvironment").ToString());
        Assert.DoesNotContain("sample-ms-id", reply.GetProperty("connectionEnvironment").ToString());
    }

    [Fact]
    public async Task Validate_GoogleChecksOnlyWithAGoogleCalendar()
    {
        var reply = await Send(Bridge(), """
            {"id":106,"type":"validate","document":{"timeZone":"Europe/London","extraCalendars":[{"key":"other","type":"Outlook"}]}}
            """);

        Assert.Empty(Errors(reply));
    }

    [Fact]
    public async Task Open_SaysWhereTheMicrosoftAppIdComesFrom()
    {
        var fromEnvironment = await Send(Bridge(), """{"id":107,"type":"open"}""");
        _env.Clear();
        var missing = await Send(Bridge(), """{"id":108,"type":"open"}""");
        File.WriteAllText(SettingsPath, ValidYaml + "connection:\n  microsoftClientId: sample-id\n");
        var fromSettings = await Send(Bridge(), """{"id":109,"type":"open"}""");

        Assert.Equal("environment", Text(fromEnvironment, "microsoftAppId"));
        Assert.Equal("missing", Text(missing, "microsoftAppId"));
        Assert.Equal("settings", Text(fromSettings, "microsoftAppId"));
    }

    [Fact]
    public async Task Save_SaysWhereTheMicrosoftAppIdComesFrom()
    {
        _env.Clear();

        var reply = await Send(Bridge(), """
            {"id":110,"type":"save","expectedLastWrite":"0","document":{"timeZone":"Europe/London","connection":{"microsoftClientId":"sample-id"}}}
            """);

        Assert.True(Flag(reply, "saved"));
        Assert.Equal("settings", Text(reply, "microsoftAppId"));
    }

    [Fact]
    public async Task Status_SettingsNotInUse_IsFailedWithTheReasonInWindowWords()
    {
        _service.Status = new RunStatus(
            "2026-12-10T15:29:00Z", true, 0, 0, 0, null, 2, 4242, [],
            "Environment variable PAD_MS_CLIENT_ID is not set. Environment variable PAD_GOOGLE_CLIENT_SECRET is not set.");

        var reply = await Send(Bridge(), """{"id":111,"type":"status"}""");

        Assert.Equal("failed", Text(reply, "state"));
        Assert.Equal(
            "Add the Microsoft app ID under Calendars, Connection, then save. Save the Google client secret under Calendars, Connection.",
            Text(reply, "settingsError"));
    }

    [Fact]
    public async Task Status_SettingsNotInUseWhileRunning_StaysRunning()
    {
        _service.Running = true;
        _service.Status = new RunStatus("2026-12-10T15:29:00Z", true, 0, 0, 0, null, 2, 4242, [], "timeZone is required.");

        var reply = await Send(Bridge(), """{"id":112,"type":"status"}""");

        Assert.Equal("running", Text(reply, "state"));
        Assert.Equal("timeZone is required.", Text(reply, "settingsError"));
    }

    [Fact]
    public async Task Status_OldStatusWithoutSettingsError_HasNone()
    {
        _service.Status = new RunStatus("2026-12-10T15:29:00Z", true, 0, 0, 0, null, 2, 4242);

        var reply = await Send(Bridge(), """{"id":113,"type":"status"}""");

        Assert.Equal("stopped", Text(reply, "state"));
        Assert.False(reply.TryGetProperty("settingsError", out _));
    }

    [Theory]
    [InlineData("No cached sign-in for 'work'. Run: sign-in work", "Sign in to your work calendar under Calendars.")]
    [InlineData("The sign-in for 'personal' has expired. Run: sign-in personal", "Sign-in expired for personal. Sign in again under Calendars.")]
    [InlineData("The saved sign-in for 'work' was made for a different app or tenant. Run: sign-in work", "The saved sign-in for your work calendar was made for a different app or tenant. Sign in again under Calendars.")]
    [InlineData("The Google sign-in for 'home' has expired or was revoked. Run: sign-in home", "Sign-in expired for home. Sign in again under Calendars.")]
    [InlineData("MsalUiRequiredException", "Sign in again under Calendars.")]
    [InlineData("HttpRequestException", "Could not reach the calendar service. It will try again at the next check.")]
    [InlineData("TaskCanceledException", "Could not reach the calendar service. It will try again at the next check.")]
    [InlineData("Reading calendar 'home' failed", "Reading calendar 'home' failed")]
    [InlineData("ODataError 403 ErrorAccessDenied", "Microsoft didn't allow access to the calendar. Check the calendar ID in settings, or sign in again under Calendars.")]
    public async Task Status_LastCheckError_InWindowWords(string error, string shown)
    {
        _service.Status = new RunStatus("2026-12-10T15:29:00Z", false, 0, 0, 0, error, 2, 4242);

        var reply = await Send(Bridge(), """{"id":114,"type":"status"}""");

        Assert.Equal(shown, Text(reply, "lastCheckError"));
    }

    [Fact]
    public async Task Background_EntryForAnotherCopy_GivesItsPath()
    {
        _service.OtherPath = @"C:\Old\calendar-padding.exe";

        var reply = await Send(Bridge(), """{"id":115,"type":"background"}""");

        Assert.True(Flag(reply, "enabled"));
        Assert.False(Flag(reply, "enabledHere"));
        Assert.Equal(@"C:\Old\calendar-padding.exe", Text(reply, "otherPath"));
    }

    [Fact]
    public async Task SetBackground_On_StartsAndRepliesRunning()
    {
        _service.OtherPath = @"C:\Old\calendar-padding.exe";

        var reply = await Send(Bridge(), """{"id":116,"type":"setBackground","enabled":true}""");

        AssertOk(reply, 116);
        Assert.True(Flag(reply, "enabledHere"));
        Assert.False(reply.TryGetProperty("otherPath", out _));
        Assert.True(Flag(reply, "running"));
        Assert.Equal(1, _service.Starts);
    }

    [Fact]
    public async Task SetBackground_Off_StopsAndRepliesNotRunning()
    {
        _service.BackgroundEnabled = true;
        _service.Running = true;

        var reply = await Send(Bridge(), """{"id":117,"type":"setBackground","enabled":false}""");

        AssertOk(reply, 117);
        Assert.False(Flag(reply, "enabledHere"));
        Assert.False(Flag(reply, "running"));
    }

    [Fact]
    public async Task Start_ServiceStopsAtOnce_GivesTheSettingsReason()
    {
        _service.StartRuns = false;
        _service.Launched = new FakeLaunched { HasExited = true };
        _service.Status = new RunStatus(
            "2026-12-01T10:00:00Z", true, 0, 0, 0, null, 2, 4242, [], "Environment variable PAD_MS_CLIENT_ID is not set.", "2026-12-10T15:30:00Z");

        var reply = await Send(Bridge(), """{"id":118,"type":"start"}""");

        AssertError(reply, 118, "Calendar padding stopped right after starting. Add the Microsoft app ID under Calendars, Connection, then save.");
        Assert.False(Flag(reply, "running"));
        Assert.True(_service.Launched.Disposed);
    }

    [Fact]
    public async Task Start_ServiceRunsWithoutItsSettings_SaysTheSettingsAreNotInUse()
    {
        _service.Launched = new FakeLaunched();
        _service.Status = new RunStatus(
            "2026-12-01T10:00:00Z", true, 0, 0, 0, null, 2, 4242, [], "Environment variable PAD_MS_CLIENT_ID is not set.", "2026-12-10T15:30:00Z");

        var reply = await Send(Bridge(), """{"id":125,"type":"start"}""");

        AssertError(reply, 125, "Calendar padding is running, but your saved settings are not in use. Add the Microsoft app ID under Calendars, Connection, then save.");
        Assert.True(Flag(reply, "running"));
    }

    [Fact]
    public async Task Start_ServiceStopsAtOnce_GivesAnErrorFromACheckSinceTheStart()
    {
        _service.StartRuns = false;
        _service.Launched = new FakeLaunched { HasExited = true };
        _service.Status = new RunStatus("2026-12-10T15:30:00Z", false, 0, 0, 0, "HttpRequestException", 2, 4242);

        var reply = await Send(Bridge(), """{"id":119,"type":"start"}""");

        AssertError(reply, 119,
            "Calendar padding stopped right after starting. Could not reach the calendar service. It will try again at the next check.");
    }

    [Fact]
    public async Task Start_ServiceStopsAtOnce_IgnoresAnOldCheckError()
    {
        _service.StartRuns = false;
        _service.Launched = new FakeLaunched { HasExited = true };
        _service.Status = new RunStatus("2026-12-09T08:00:00Z", false, 0, 0, 0, "HttpRequestException", 2, 4242);

        var reply = await Send(Bridge(), """{"id":120,"type":"start"}""");

        AssertError(reply, 120, BridgeConstants.StoppedAfterStart);
    }

    [Fact]
    public async Task Start_StillStartingAfterTheWait_IsOk()
    {
        _service.StartRuns = false;
        _service.Launched = new FakeLaunched();

        var reply = await Send(Bridge(startWait: TimeSpan.FromSeconds(5)), """{"id":121,"type":"start"}""");

        AssertOk(reply, 121);
        Assert.False(reply.TryGetProperty("running", out _));
        Assert.Equal(20, _startPolls);
    }

    [Fact]
    public async Task Start_RunsSoon_RepliesRunning()
    {
        _service.StartRuns = false;
        var launched = new FakeLaunched();
        _service.Launched = launched;
        _service.Status = new RunStatus("2026-12-10T15:30:00Z", true, 0, 0, 0, null, 2, 4242);
        _onStartPoll = polls =>
        {
            if (polls == 2)
            {
                _service.Running = true;
            }
        };

        var reply = await Send(Bridge(startWait: TimeSpan.FromSeconds(30)), """{"id":122,"type":"start"}""");

        AssertOk(reply, 122);
        Assert.True(Flag(reply, "running"));
        Assert.Equal(2, _startPolls);
    }

    [Fact]
    public async Task Start_RunsThenStopsAtOnce_GivesTheSettingsReason()
    {
        var launched = new FakeLaunched();
        _service.Launched = launched;
        _service.Status = new RunStatus(
            "2026-12-10T15:30:00Z", false, 0, 0, 0, null, 2, 4242, [], "Environment variable PAD_MS_CLIENT_ID is not set.", "2026-12-10T15:30:00Z");
        _service.StopsAfterChecks = 1;

        var reply = await Send(Bridge(), """{"id":123,"type":"start"}""");

        AssertError(reply, 123, "Calendar padding stopped right after starting. Add the Microsoft app ID under Calendars, Connection, then save.");
    }

    [Fact]
    public async Task Start_RunsThenLosesTheRunLock_IsStopped()
    {
        _service.StopsAfterChecks = 1;

        var reply = await Send(Bridge(), """{"id":124,"type":"start"}""");

        AssertError(reply, 124, BridgeConstants.StoppedAfterStart);
    }

    [Fact]
    public async Task Start_CheckedSinceTheStart_RepliesRunningWithoutTheFullWait()
    {
        _service.Launched = new FakeLaunched();
        _service.Status = new RunStatus("2026-12-10T15:30:00Z", true, 0, 0, 0, null, 2, 4242);
        var bridge = Bridge(startWait: TimeSpan.FromSeconds(30));

        var reply = await Send(bridge, """{"id":125,"type":"start"}""");

        AssertOk(reply, 125);
        Assert.True(Flag(reply, "running"));
        Assert.Equal(0, _startPolls);
    }

    private static readonly DateTime BeforeTheCheck = new(2026, 12, 10, 15, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime AfterTheCheck = new(2026, 12, 10, 15, 29, 30, DateTimeKind.Utc);

    private static RunStatus FailedCheck(params CalendarError[] errors) =>
        new("2026-12-10T15:29:00Z", false, 0, 0, 0, errors[0].Error, 1, 4242, CalendarErrors: errors);

    private static CalendarError Expired(string key) =>
        new(key, $"The sign-in for '{key}' has expired. Run: sign-in {key}", Constants.SignInExpiredStatus);

    [Fact]
    public async Task Status_CalendarSignInExpired_NamesTheCalendar()
    {
        _signIns.Calendars = [new CalendarSignIn("work", "microsoft", "signedIn", BeforeTheCheck)];
        _service.Status = FailedCheck(Expired("work"));

        var reply = await Send(Bridge(), """{"id":300,"type":"status"}""");

        Assert.Equal("failed", Text(reply, "state"));
        Assert.False(Flag(reply, "lastCheckOk"));
        Assert.Equal("Sign-in expired for your work calendar. Sign in again under Calendars.", Text(reply, "lastCheckError"));
        Assert.False(reply.TryGetProperty("signedInSinceCheck", out _));
    }

    [Fact]
    public async Task Status_SignedInAgainSinceTheCheck_WaitsForTheNextCheck()
    {
        _signIns.Calendars = [new CalendarSignIn("work", "microsoft", "signedIn", AfterTheCheck)];
        _service.Status = FailedCheck(Expired("work"));

        var reply = await Send(Bridge(), """{"id":301,"type":"status"}""");

        Assert.Equal("stopped", Text(reply, "state"));
        Assert.True(Flag(reply, "signedInSinceCheck"));
        Assert.False(reply.TryGetProperty("lastCheckOk", out _));
        Assert.False(reply.TryGetProperty("lastCheckError", out _));
        Assert.Equal("2026-12-10T15:29:00Z", Text(reply, "lastCheckUtc"));
    }

    [Fact]
    public async Task Status_OneCalendarSignedInAgain_GivesTheOtherCalendarsError()
    {
        _signIns.Calendars =
        [
            new CalendarSignIn("work", "microsoft", "signedIn", AfterTheCheck),
            new CalendarSignIn("home", "google", "signedIn", BeforeTheCheck)
        ];
        _service.Status = FailedCheck(Expired("work"), new CalendarError("home", "The Google sign-in for 'home' has expired or was revoked. Run: sign-in home", "expired"));

        var reply = await Send(Bridge(), """{"id":302,"type":"status"}""");

        Assert.Equal("failed", Text(reply, "state"));
        Assert.Equal("Sign-in expired for home. Sign in again under Calendars.", Text(reply, "lastCheckError"));
        Assert.False(reply.TryGetProperty("signedInSinceCheck", out _));
    }

    [Fact]
    public async Task Status_SignedInAgainButAnotherCalendarCouldNotBeRead_GivesThatError()
    {
        _signIns.Calendars = [new CalendarSignIn("work", "microsoft", "signedIn", AfterTheCheck)];
        _service.Status = FailedCheck(Expired("work"), new CalendarError("holidays", "HttpRequestException"));

        var reply = await Send(Bridge(), """{"id":303,"type":"status"}""");

        Assert.Equal("Could not reach the calendar service. It will try again at the next check.", Text(reply, "lastCheckError"));
    }

    [Fact]
    public async Task Status_SignInsCannotBeListed_KeepsTheCheckError()
    {
        _signIns.ListFailure = new InvalidOperationException("no store");
        _service.Status = FailedCheck(Expired("work"));

        var reply = await Send(Bridge(), """{"id":304,"type":"status"}""");

        Assert.Equal("Sign-in expired for your work calendar. Sign in again under Calendars.", Text(reply, "lastCheckError"));
    }

    [Theory]
    [InlineData("expired", "expired")]
    [InlineData("mismatch", "mismatch")]
    [InlineData("missing", "unusable")]
    public async Task SignedIn_LastCheckCouldNotUseTheSignIn_SaysWhy(string signIn, string state)
    {
        _signIns.Calendars = [new CalendarSignIn("work", "microsoft", "signedIn", BeforeTheCheck), new CalendarSignIn("home", "google", "signedIn")];
        _service.Status = FailedCheck(new CalendarError("work", "x", signIn));

        var reply = await Send(Bridge(), """{"id":305,"type":"signedIn"}""");

        var calendars = reply.GetProperty("calendars").EnumerateArray().ToList();
        Assert.Equal(state, calendars[0].GetProperty("state").GetString());
        Assert.Equal("signedIn", calendars[1].GetProperty("state").GetString());
        Assert.False(calendars[0].TryGetProperty("savedAtUtc", out _));
    }

    [Theory]
    [InlineData("mismatch", "The saved sign-in for your work calendar was made for a different app or tenant. Sign in again under Calendars.")]
    [InlineData("signedOut", "Sign in to your work calendar under Calendars.")]
    public async Task Status_SignInChangedSinceTheCheck_GivesItsStateNow(string state, string shown)
    {
        _signIns.Calendars = [new CalendarSignIn("work", "microsoft", state, BeforeTheCheck)];
        _service.Status = FailedCheck(Expired("work"));

        var reply = await Send(Bridge(), """{"id":308,"type":"status"}""");

        Assert.Equal(shown, Text(reply, "lastCheckError"));
    }

    [Fact]
    public async Task SignedIn_SignedInAgainSinceTheCheck_IsSignedIn()
    {
        _signIns.Calendars = [new CalendarSignIn("work", "microsoft", "signedIn", AfterTheCheck)];
        _service.Status = FailedCheck(Expired("work"));

        var reply = await Send(Bridge(), """{"id":306,"type":"signedIn"}""");

        Assert.Equal("signedIn", reply.GetProperty("calendars")[0].GetProperty("state").GetString());
    }

    [Fact]
    public async Task SignedIn_ReadErrorThatIsNotASignIn_LeavesTheState()
    {
        _signIns.Calendars = [new CalendarSignIn("work", "microsoft", "signedIn", BeforeTheCheck)];
        _service.Status = FailedCheck(new CalendarError("work", "HttpRequestException"));

        var reply = await Send(Bridge(), """{"id":307,"type":"signedIn"}""");

        Assert.Equal("signedIn", reply.GetProperty("calendars")[0].GetProperty("state").GetString());
    }

    private RunStatus SettingsFailedAt(string at) =>
        new("2026-12-10T15:00:00Z", false, 0, 0, 0, "HttpRequestException", 1, 4242, [], "Environment variable PAD_MS_CLIENT_ID is not set.", at);

    [Fact]
    public async Task Status_SettingsSavedSinceTheSettingsError_WaitsForTheNextCheck()
    {
        File.WriteAllText(SettingsPath, ValidYaml);
        File.SetLastWriteTimeUtc(SettingsPath, new DateTime(2026, 12, 10, 15, 20, 0, DateTimeKind.Utc));
        _service.Status = SettingsFailedAt("2026-12-10T15:10:00Z");

        var reply = await Send(Bridge(), """{"id":310,"type":"status"}""");

        Assert.Equal("stopped", Text(reply, "state"));
        Assert.True(Flag(reply, "settingsSavedSinceCheck"));
        Assert.False(reply.TryGetProperty("lastCheckOk", out _));
        Assert.False(reply.TryGetProperty("lastCheckError", out _));
        Assert.False(reply.TryGetProperty("settingsError", out _));
    }

    [Fact]
    public async Task Status_SettingsSavedBeforeTheSettingsError_KeepsIt()
    {
        File.WriteAllText(SettingsPath, ValidYaml);
        File.SetLastWriteTimeUtc(SettingsPath, new DateTime(2026, 12, 10, 15, 0, 0, DateTimeKind.Utc));
        _service.Status = SettingsFailedAt("2026-12-10T15:10:00Z");

        var reply = await Send(Bridge(), """{"id":311,"type":"status"}""");

        Assert.Equal("failed", Text(reply, "state"));
        Assert.Equal("Add the Microsoft app ID under Calendars, Connection, then save.", Text(reply, "settingsError"));
        Assert.False(reply.TryGetProperty("settingsSavedSinceCheck", out _));
    }

    [Fact]
    public async Task Status_SettingsSavedSinceButStillMissingAValue_KeepsTheError()
    {
        _env.Clear();
        File.WriteAllText(SettingsPath, ValidYaml);
        File.SetLastWriteTimeUtc(SettingsPath, new DateTime(2026, 12, 10, 15, 20, 0, DateTimeKind.Utc));
        _service.Status = SettingsFailedAt("2026-12-10T15:10:00Z");

        var reply = await Send(Bridge(), """{"id":312,"type":"status"}""");

        Assert.Equal("Add the Microsoft app ID under Calendars, Connection, then save.", Text(reply, "settingsError"));
    }

    [Fact]
    public async Task Status_SettingsSavedSinceInAnotherFolder_KeepsTheError()
    {
        File.WriteAllText(SettingsPath, ValidYaml);
        File.SetLastWriteTimeUtc(SettingsPath, new DateTime(2026, 12, 10, 15, 20, 0, DateTimeKind.Utc));
        _service.Status = SettingsFailedAt("2026-12-10T15:10:00Z");

        var reply = await Send(Bridge("Open it from C:\\Tools."), """{"id":313,"type":"status"}""");

        Assert.Equal("Add the Microsoft app ID under Calendars, Connection, then save.", Text(reply, "settingsError"));
    }

    [Fact]
    public async Task Start_SettingsErrorFromBeforeTheStart_IsNotTheReason()
    {
        _service.StartRuns = false;
        _service.Launched = new FakeLaunched { HasExited = true };
        _service.Status = SettingsFailedAt("2026-12-09T08:00:00Z");

        var reply = await Send(Bridge(), """{"id":314,"type":"start"}""");

        AssertError(reply, 314, BridgeConstants.StoppedAfterStart);
    }

    [Fact]
    public async Task Start_ServiceStopsAtOnceOnAnExpiredSignIn_NamesTheCalendar()
    {
        _service.StartRuns = false;
        _service.Launched = new FakeLaunched { HasExited = true };
        _service.Status = FailedCheck(Expired("work")) with { LastCheckUtc = "2026-12-10T15:30:00Z" };

        var reply = await Send(Bridge(), """{"id":315,"type":"start"}""");

        AssertError(reply, 315, "Calendar padding stopped right after starting. Sign-in expired for your work calendar. Sign in again under Calendars.");
    }

    [Fact]
    public async Task SetBackground_OnButTheStartFails_GivesTheStateAndSaysTheStartFailed()
    {
        _service.StartFailure = new InvalidOperationException("Access is denied.");

        var reply = await Send(Bridge(), """{"id":316,"type":"setBackground","enabled":true}""");

        AssertError(reply, 316, "Run in the background is on, but calendar padding could not start: Something unexpected went wrong (InvalidOperationException). See the log file for details.");
        Assert.True(Flag(reply, "available"));
        Assert.True(Flag(reply, "enabled"));
        Assert.True(Flag(reply, "enabledHere"));
        Assert.False(Flag(reply, "running"));
    }

    [Fact]
    public async Task Open_ValuesSetByTheEnvironment_AreListedWithoutTheSecret()
    {
        _env[Constants.MsTenantEnv] = " contoso.onmicrosoft.com ";
        _env[Constants.GoogleClientSecretEnv] = Secret;
        _env[Constants.GoogleClientIdEnv] = "  ";

        var reply = await Send(Bridge(), """{"id":317,"type":"open"}""");

        var values = reply.GetProperty("connectionEnvironment").EnumerateArray().ToList();
        Assert.Equal(["microsoftClientId", "microsoftTenant", "googleClientSecret"], values.Select(v => v.GetProperty("field").GetString()));
        Assert.Equal(["PAD_MS_CLIENT_ID", "PAD_MS_TENANT", "PAD_GOOGLE_CLIENT_SECRET"], values.Select(v => v.GetProperty("variable").GetString()));
        Assert.Equal("sample-ms-id", values[0].GetProperty("value").GetString());
        Assert.Equal("contoso.onmicrosoft.com", values[1].GetProperty("value").GetString());
        Assert.False(values[2].TryGetProperty("value", out _));
        Assert.DoesNotContain(Secret, reply.ToString());
    }

    private sealed class FakeSignIns : ISignInService
    {
        private readonly Dictionary<string, FakeTokenStore> _saved = [];

        public bool WaitForCancel { get; set; }
        public Exception? Failure { get; set; }
        public Exception? ListFailure { get; set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<string> SignedInKeys { get; } = [];
        public List<string> SignedOutKeys { get; } = [];
        public IReadOnlyList<CalendarSignIn> Calendars { get; set; } = [];

        public FakeTokenStore Saved(string key, byte[] data)
        {
            var store = new FakeTokenStore(key) { Data = data };
            _saved[key] = store;
            return store;
        }

        public async Task SignInAsync(string key, CancellationToken ct)
        {
            if (Failure is not null)
            {
                throw Failure;
            }
            Started.TrySetResult();
            if (WaitForCancel)
            {
                WaitForCancel = false;
                await Task.Delay(Timeout.Infinite, ct);
            }
            if (_saved.TryGetValue(key, out var store))
            {
                store.Write([9, 9, 9]);
            }
            SignedInKeys.Add(key);
        }

        public TaskCompletionSource? BlockSignOut { get; set; }
        public TaskCompletionSource SignOutStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task SignOutAsync(string key)
        {
            SignOutStarted.TrySetResult();
            if (BlockSignOut is not null)
            {
                await BlockSignOut.Task;
            }
            SignedOutKeys.Add(key);
        }

        public IReadOnlyList<CalendarSignIn> List() => ListFailure is not null ? throw ListFailure : Calendars;
    }

    private sealed class FakeService : IServiceControl
    {
        public bool Running { get; set; }
        public bool StopWorks { get; set; } = true;
        public bool BackgroundEnabled { get; set; }
        public Exception? BackgroundFailure { get; set; }
        public Exception? StartFailure { get; set; }
        public RunStatus? Status { get; set; }
        public string? FolderProblem { get; set; }
        public int Starts { get; private set; }
        public int Stops { get; private set; }
        public bool StartRuns { get; set; } = true;
        public FakeLaunched? Launched { get; set; }
        public string? OtherPath { get; set; }
        public bool StopOnDisable { get; set; } = true;
        public ServiceEnvironment? ServiceEnv { get; set; }
        public Exception? ServiceEnvFailure { get; set; }

        public ServiceEnvironment? ReadServiceEnvironment() => ServiceEnvFailure is not null ? throw ServiceEnvFailure : ServiceEnv;

        public bool LockTaken { get; set; }
        public Exception? RunningFailure { get; set; }
        public Exception? StatusFailure { get; set; }

        // Number of running checks after which a running service stops; null keeps it running.
        public int? StopsAfterChecks { get; set; }

        // As launchd and systemd do: turning the switch on stops a running service, and the system starts its own.
        public bool RestartsOnEnable { get; set; }

        // Number of running checks after which a stopped service runs; null keeps it stopped.
        public int? StartsAfterChecks { get; set; }

        public bool IsRunning()
        {
            if (RunningFailure is not null)
            {
                throw RunningFailure;
            }
            if (Running && StopsAfterChecks is { } left)
            {
                Running = left > 0;
                StopsAfterChecks = left - 1;
            }
            else if (!Running && StartsAfterChecks is { } wait)
            {
                Running = wait <= 0;
                StartsAfterChecks = Running ? null : wait - 1;
            }
            return Running;
        }

        public bool TryStop()
        {
            Stops++;
            if (StopWorks)
            {
                Running = false;
            }
            return StopWorks;
        }

        public ILaunchedProcess? Start()
        {
            Starts++;
            Running = StartRuns;
            return Launched;
        }

        public Exception? ReadBackgroundFailure { get; set; }

        public BackgroundState ReadBackground() => ReadBackgroundFailure is not null ? throw ReadBackgroundFailure :
            new(BackgroundEnabled || OtherPath is not null, BackgroundEnabled, BackgroundEnabled ? null : OtherPath);

        public ILaunchedProcess? SetBackground(bool enabled)
        {
            if (BackgroundFailure is not null)
            {
                throw BackgroundFailure;
            }
            BackgroundEnabled = enabled;
            if (enabled && StartFailure is not null)
            {
                throw StartFailure;
            }
            if (enabled && Running && RestartsOnEnable)
            {
                Stops++;
                Running = false;
                StartsAfterChecks = 2;
                return null;
            }
            OtherPath = null;
            if (enabled)
            {
                return Running ? null : Start();
            }
            if (StopOnDisable)
            {
                Running = false;
            }
            return null;
        }

        public RunStatus? ReadStatus() => StatusFailure is not null ? throw StatusFailure : Status;

        public string? DataFolderProblem() => FolderProblem;

        public IDisposable? TryHoldRunLock() => LockTaken ? null : new MemoryStream();
    }

    private sealed class FakeBlocks : IBlockOperations
    {
        public int Count { get; set; }
        public int Removed { get; private set; }
        public Exception? Failure { get; set; }

        public Task<int> CountAsync(CancellationToken ct) => Failure is not null ? throw Failure : Task.FromResult(Count);

        public Func<Task>? DuringRemove { get; set; }

        public bool SomeMayRemain { get; set; }

        public async Task<RemovedBlocks> RemoveAllAsync(CancellationToken ct)
        {
            if (Failure is not null)
            {
                throw Failure;
            }
            if (DuringRemove is not null)
            {
                await DuringRemove();
            }
            Removed++;
            return new RemovedBlocks(Count, SomeMayRemain);
        }
    }

    private sealed class NoProcesses : IProcessLookup
    {
        public string? NameOf(int processId) => null;
        public bool Terminate(int processId) => false;
    }

    private sealed class NotHeld : IInstanceState
    {
        public bool IsHeld(string dataDir) => false;
        public int? HolderProcessId(string dataDir) => null;
    }

    private sealed class FakeLaunched : ILaunchedProcess
    {
        public bool HasExited { get; set; }
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    // Timers that fire only when Fire is called.
    private sealed class ManualTimers : TimeProvider
    {
        private readonly List<Armed> _timers = [];

        // The due time of the last timer made.
        public TimeSpan? Due { get; private set; }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            lock (_timers)
            {
                _timers.Add(new Armed(callback, state));
                Due = dueTime;
            }
            return new NoTimer();
        }

        public void Fire()
        {
            List<Armed> timers;
            lock (_timers)
            {
                timers = [.. _timers];
            }
            timers.ForEach(t => t.Callback(t.State));
        }

        private sealed record Armed(TimerCallback Callback, object? State);

        private sealed class NoTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            public void Dispose()
            {
            }
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class FakeBackgroundStart : IBackgroundStart
    {
        public bool StartsAndStops => false;
        public bool CarriesEnvironment => false;
        public BackgroundEntry? Read() => null;
        public bool IsEnabled() => false;
        public void Enable(string exePath, IReadOnlyDictionary<string, string>? environment = null)
        {
        }
        public void Disable()
        {
        }
        public void StartNow()
        {
        }
    }
}
