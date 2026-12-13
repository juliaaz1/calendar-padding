using CalendarPadding.Running;
using Microsoft.Extensions.Logging.Abstractions;
using NodaTime;
using Microsoft.Extensions.Logging;
using NodaTime.Testing;

namespace CalendarPadding.Tests;

public sealed class StatusFileTests : IDisposable
{
    private const string Token = "eyJ0b2tlbi1zZWNyZXQ";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pad-" + Guid.NewGuid().ToString("N"));
    private readonly FakeClock _clock = new(Instant.FromUtc(2026, 12, 10, 15, 30));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private StatusReportingRunner Reporting(IServiceRunner inner, ILogger logger, string? dir = null) =>
        new(inner, dir ?? _dir, 4, _clock, logger);

    [Fact]
    public async Task Status_WrittenAfterRun_WithCounts()
    {
        var runner = Reporting(new StubRunner(new RunResult(2, 1, 3, false, null)), NullLogger.Instance);

        await runner.RunPollAsync(CancellationToken.None);

        var status = StatusFile.Read(_dir);
        Assert.Equal(new RunStatus("2026-12-10T15:30:00Z", true, 2, 1, 3, null, 4, Environment.ProcessId), status! with { NeedsSignIn = null });
        Assert.Empty(status!.NeedsSignIn!);
    }

    [Fact]
    public async Task Status_WrittenAfterFailure_WithErrorText()
    {
        var runner = Reporting(new StubRunner(new InvalidOperationException("boom")), NullLogger.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunPollAsync(CancellationToken.None));

        var status = StatusFile.Read(_dir)!;
        Assert.False(status.Ok);
        Assert.Equal(nameof(InvalidOperationException), status.Error);
        Assert.Equal(0, status.Created);
    }

    [Fact]
    public async Task Status_SkippedRun_IsNotOkAndKeepsReason()
    {
        var runner = Reporting(new StubRunner(new RunResult(0, 0, 0, true, "Reading calendar 'home' failed")), NullLogger.Instance);

        await runner.RunPollAsync(CancellationToken.None);

        var status = StatusFile.Read(_dir)!;
        Assert.False(status.Ok);
        Assert.Equal("Reading calendar 'home' failed", status.Error);
        Assert.Null(status.CalendarErrors);
    }

    [Fact]
    public async Task Status_RunWithACalendarThatFailed_IsNotOkAndKeepsItsReason()
    {
        var errors = new[] { CalendarError.For("home", new HttpRequestException("secret title Dentist")) };
        var runner = Reporting(new StubRunner(new RunResult(2, 1, 0, false, null, errors)), NullLogger.Instance);

        await runner.RunPollAsync(CancellationToken.None);

        var status = StatusFile.Read(_dir)!;
        Assert.False(status.Ok);
        Assert.Null(status.Error);
        Assert.Equal(2, status.Created);
        Assert.Equal([new CalendarError("home", nameof(HttpRequestException))], status.CalendarErrors!);
    }

    [Fact]
    public async Task Status_SkippedRun_KeepsTheReasonOfEachCalendar()
    {
        var expired = new PaddingConfigurationException("The sign-in for 'work' has expired. Run: sign-in work") { SignIn = SignInFailure.Expired };
        var errors = new[]
        {
            CalendarError.For("work", expired),
            CalendarError.For("home", new HttpRequestException("Bearer " + Token + " Dentist"))
        };
        var runner = Reporting(new StubRunner(new RunResult(0, 0, 0, true, "Reading calendar 'work' failed", errors)), NullLogger.Instance);

        await runner.RunPollAsync(CancellationToken.None);

        var text = File.ReadAllText(Path.Combine(_dir, "status.json"));
        var status = StatusFile.Read(_dir)!;
        Assert.Equal(
            [
                new CalendarError("work", "The sign-in for 'work' has expired. Run: sign-in work", "expired"),
                new CalendarError("home", nameof(HttpRequestException))
            ],
            status.CalendarErrors!);
        Assert.DoesNotContain(Token, text);
        Assert.DoesNotContain("Dentist", text);
    }

    [Theory]
    [InlineData(SignInFailure.Missing, "missing")]
    [InlineData(SignInFailure.Expired, "expired")]
    [InlineData(SignInFailure.Mismatch, "mismatch")]
    public void CalendarError_NamesTheSignInProblem(SignInFailure failure, string expected)
    {
        var error = CalendarError.For("work", new PaddingConfigurationException("text") { SignIn = failure });

        Assert.Equal(expected, error.SignIn);
        Assert.Null(CalendarError.For("work", new PaddingConfigurationException("text")).SignIn);
    }


    [Fact]
    public async Task Status_SkippedCalendars_AreListedAndRunStaysOk()
    {
        var runner = new StatusReportingRunner(
            new StubRunner(new RunResult(1, 0, 0, false, null)), _dir, 4, _clock, NullLogger.Instance, ["goo", "out"]);

        await runner.RunPollAsync(CancellationToken.None);

        var status = StatusFile.Read(_dir)!;
        Assert.True(status.Ok);
        Assert.Equal(["goo", "out"], status.NeedsSignIn!);
    }
    [Fact]
    public async Task Status_HasNoTokenOrEventText()
    {
        var runner = Reporting(new StubRunner(new InvalidOperationException("Bearer " + Token + " Dentist")), NullLogger.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunPollAsync(CancellationToken.None));

        var text = File.ReadAllText(Path.Combine(_dir, Constants.StatusFileName));
        Assert.DoesNotContain(Token, text);
        Assert.DoesNotContain("Dentist", text);
    }

    [Fact]
    public async Task Status_UnwritableFolder_LogsWarning_RunContinues()
    {
        var blocker = Path.Combine(Path.GetTempPath(), "pad-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(blocker, "a file where the data folder should be");
        try
        {
            var logger = new CapturingLogger<StatusFileTests>();
            var runner = Reporting(new StubRunner(new RunResult(1, 0, 0, false, null)), logger, blocker);

            var result = await runner.RunPollAsync(CancellationToken.None);

            Assert.Equal(1, result.Created);
            Assert.Single(logger.Warnings);
            Assert.Null(StatusFile.Read(blocker));
        }
        finally
        {
            File.Delete(blocker);
        }
    }

    [Fact]
    public void Read_MissingOrBrokenFile_GivesNull()
    {
        Assert.Null(StatusFile.Read(_dir));
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, Constants.StatusFileName), "{ not json");

        Assert.Null(StatusFile.Read(_dir));
    }

    [Fact]
    public void FileLog_RollsAtLimit()
    {
        var path = Path.Combine(_dir, Constants.LogFileName);
        using (var provider = new FileLogProvider(path, 200))
        {
            var logger = provider.CreateLogger("Test");
            for (var i = 0; i < 10; i++)
            {
                logger.LogInformation("line number {Number} with some padding text", i);
            }
        }

        var rolled = path + Constants.LogRollSuffix;
        Assert.True(File.Exists(rolled));
        Assert.True(new FileInfo(path).Length <= 200);
        Assert.Contains("info", File.ReadAllText(path));
        Assert.Contains("line number 9", File.ReadAllText(path));
        Assert.Contains("line number", File.ReadAllText(rolled));
    }

    [Fact]
    public void FileLog_UnusablePath_NeverThrows()
    {
        using var provider = new FileLogProvider(Path.Combine(_dir, "bad\0folder", Constants.LogFileName), 200);

        provider.CreateLogger("Test").LogInformation("still fine");
    }

    [Fact]
    public void FileLog_FormatterThrows_NeverThrows()
    {
        using var provider = new FileLogProvider(Path.Combine(_dir, Constants.LogFileName), 200);

        provider.CreateLogger("Test").Log(LogLevel.Information, new EventId(1), "state", null, (_, _) => throw new InvalidOperationException());
    }

    [EncryptedFileStoreTests.UnixFact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void FileLog_NewFile_IsPrivateOnUnix()
    {
        var path = Path.Combine(_dir, Constants.LogFileName);
        using (var provider = new FileLogProvider(path, 200))
        {
            provider.CreateLogger("Test").LogInformation("hello");
        }

        Assert.Equal(Constants.PrivateFileMode, File.GetUnixFileMode(path));
    }

    [Fact]
    public void FileLog_ReplacesOldRolledFile()
    {
        var path = Path.Combine(_dir, Constants.LogFileName);
        Directory.CreateDirectory(_dir);
        File.WriteAllText(path + Constants.LogRollSuffix, "old rolled text");
        File.WriteAllText(path, new string('x', 150));
        using (var provider = new FileLogProvider(path, 200))
        {
            provider.CreateLogger("Test").LogInformation("a new line that needs more room than is left");
        }

        Assert.DoesNotContain("old rolled text", File.ReadAllText(path + Constants.LogRollSuffix));
        Assert.StartsWith("xxx", File.ReadAllText(path + Constants.LogRollSuffix));
    }

    [Fact]
    public void Read_StatusWrittenBeforeSettingsError_HasNone()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "status.json"),
            """{"lastCheckUtc":"2026-12-10T15:30:00Z","ok":true,"created":1,"updated":0,"deleted":0,"error":null,"pollMinutes":2,"processId":7,"needsSignIn":[]}""");

        var status = StatusFile.Read(_dir)!;

        Assert.True(status.Ok);
        Assert.Null(status.SettingsError);
    }

    [Fact]
    public void SettingsError_NoStatusYet_WritesANewFailedStatus()
    {
        new SettingsErrorStatus(_dir, _clock, NullLogger.Instance).Report("timeZone is required.");

        var status = StatusFile.Read(_dir)!;
        Assert.False(status.Ok);
        Assert.Equal("2026-12-10T15:30:00Z", status.LastCheckUtc);
        Assert.Equal("timeZone is required.", status.SettingsError);
        Assert.Null(status.Error);
    }

    [Fact]
    public void SettingsError_KeepsTheLastCheck_AndIsClearedOnceTheSettingsWork()
    {
        var last = new RunStatus("2026-12-09T08:00:00Z", true, 3, 1, 0, null, 5, 99, ["home"]);
        StatusFile.Write(_dir, last, NullLogger.Instance);
        var settings = new SettingsErrorStatus(_dir, _clock, NullLogger.Instance);

        settings.Report("Environment variable PAD_MS_CLIENT_ID is not set.");
        var failed = StatusFile.Read(_dir)!;
        settings.Report(null);
        var cleared = StatusFile.Read(_dir)!;

        Assert.Equal(
            last with { SettingsError = "Environment variable PAD_MS_CLIENT_ID is not set.", SettingsErrorUtc = "2026-12-10T15:30:00Z" },
            failed with { NeedsSignIn = last.NeedsSignIn });
        Assert.Null(cleared.SettingsError);
        Assert.Null(cleared.SettingsErrorUtc);
        Assert.Null(settings.Current);
    }

    [Fact]
    public async Task SettingsError_TimeMovesWithEachFailedTry()
    {
        var settings = new SettingsErrorStatus(_dir, _clock, NullLogger.Instance);
        settings.Report("timeZone is required.");
        var first = StatusFile.Read(_dir)!;
        _clock.Advance(Duration.FromMinutes(1));
        settings.Report("timeZone is required.");
        var runner = new StatusReportingRunner(
            new StubRunner(new RunResult(1, 0, 0, false, null)), _dir, 4, _clock, NullLogger.Instance, [], () => settings.Current);

        await runner.RunPollAsync(CancellationToken.None);

        Assert.Equal("2026-12-10T15:30:00Z", first.SettingsErrorUtc);
        Assert.Equal(new SettingsProblem("timeZone is required.", "2026-12-10T15:31:00Z"), settings.Current);
        Assert.Equal("2026-12-10T15:31:00Z", StatusFile.Read(_dir)!.SettingsErrorUtc);
    }

    [Fact]
    public void SettingsError_LeftByAnEarlierRun_IsClearedAtAGoodStart()
    {
        StatusFile.Write(_dir, new RunStatus("2026-12-09T08:00:00Z", false, 0, 0, 0, null, 2, 99, [], "timeZone is required."), NullLogger.Instance);

        new SettingsErrorStatus(_dir, _clock, NullLogger.Instance).Report(null);

        Assert.Null(StatusFile.Read(_dir)!.SettingsError);
    }

    [Fact]
    public async Task SettingsError_IsKeptInEachCheckStatus()
    {
        var settings = new SettingsErrorStatus(_dir, _clock, NullLogger.Instance);
        settings.Report("timeZone is required.");
        var runner = new StatusReportingRunner(
            new StubRunner(new RunResult(1, 0, 0, false, null)), _dir, 4, _clock, NullLogger.Instance, [], () => settings.Current);

        await runner.RunPollAsync(CancellationToken.None);

        var status = StatusFile.Read(_dir)!;
        Assert.True(status.Ok);
        Assert.Equal(1, status.Created);
        Assert.Equal("timeZone is required.", status.SettingsError);
    }

    [Fact]
    public async Task Status_SignInFailureOutsideARead_IsKeptAsThatCalendarsError()
    {
        var failure = new PaddingConfigurationException("The sign-in for 'work' has expired. Run: sign-in work")
        {
            SignIn = SignInFailure.Expired,
            Calendar = "work"
        };
        var runner = Reporting(new StubRunner(failure), NullLogger.Instance);

        await Assert.ThrowsAsync<PaddingConfigurationException>(() => runner.RunPollAsync(CancellationToken.None));

        var status = StatusFile.Read(_dir)!;
        Assert.False(status.Ok);
        var error = Assert.Single(status.CalendarErrors!);
        Assert.Equal(new CalendarError("work", failure.Message, Constants.SignInExpiredStatus), error);
    }

    [Fact]
    public async Task Status_OtherFailureOutsideARead_HasNoCalendarError()
    {
        var runner = Reporting(new StubRunner(new PaddingConfigurationException("Blocks were found without their tag.")), NullLogger.Instance);

        await Assert.ThrowsAsync<PaddingConfigurationException>(() => runner.RunPollAsync(CancellationToken.None));

        Assert.Null(StatusFile.Read(_dir)!.CalendarErrors);
    }

    [Fact]
    public void SettingsError_DescribesOtherFailuresWithoutTheirText()
    {
        Assert.Equal("a b", SettingsErrorStatus.Describe(new CalendarPadding.Settings.SettingsException(["a", "b"])));
        Assert.Equal("Set the key.", SettingsErrorStatus.Describe(new PaddingConfigurationException("Set the key.")));
        Assert.Equal(nameof(InvalidOperationException), SettingsErrorStatus.Describe(new InvalidOperationException("Bearer " + Token)));
    }

    private sealed class StubRunner : IServiceRunner
    {
        private readonly RunResult? _result;
        private readonly Exception? _error;

        public StubRunner(RunResult result) => _result = result;

        public StubRunner(Exception error) => _error = error;

        public Task<RunResult> RunPollAsync(CancellationToken ct) =>
            _error is not null ? throw _error : Task.FromResult(_result!);
    }
}
