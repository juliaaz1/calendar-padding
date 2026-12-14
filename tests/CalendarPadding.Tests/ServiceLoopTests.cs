using CalendarPadding.Auth;
using CalendarPadding.Calendars;
using CalendarPadding.Calendars.Google;
using CalendarPadding.Planning;
using CalendarPadding.Running;
using CalendarPadding.Security;
using CalendarPadding.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NodaTime;
using NodaTime.Testing;
using NodaTime.Text;

namespace CalendarPadding.Tests;

public sealed class ServiceLoopTests : IDisposable
{
    private static readonly DateTimeZone Chicago = DateTimeZoneProviders.Tzdb["America/Chicago"];
    private static readonly LocalDateTimePattern LocalPattern = LocalDateTimePattern.CreateWithInvariantCulture("yyyy-MM-dd HH:mm");
    private static readonly FakeClock Clock = new(Local("2026-12-07 08:00"));
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pad-" + Guid.NewGuid().ToString("N"));
    private readonly string _path;
    private int _stamp;

    public ServiceLoopTests()
    {
        Directory.CreateDirectory(_dir);
        _path = Path.Combine(_dir, "settings.yaml");
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static Instant Local(string value) => LocalPattern.Parse(value).Value.InZoneLeniently(Chicago).ToInstant();

    private static string Yaml(int before, int poll) => $"""
        timeZone: America/Chicago
        pollMinutes: {poll}
        rules:
          - titleContains: Gym
            before: {before}
            after: {before}
        """;

    private void WriteSettings(string text)
    {
        File.WriteAllText(_path, text);
        File.SetLastWriteTimeUtc(_path, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(++_stamp));
    }

    private static CalendarEvent Gym() =>
        new("work", "gym", Local("2026-12-08 18:00"), Local("2026-12-08 19:00"), false, ShowAs.Busy, "Gym", [], null, null);

    private static ServiceLoop Loop(
        FakeWorkCalendar work, string path, ILogger logger, Func<TimeSpan, CancellationToken, Task> delay,
        List<PollHistory>? histories = null) =>
        new((s, history) =>
            {
                histories?.Add(history);
                return new PaddingRunnerSeam(new PaddingRunner(
                    work, [], s, Clock, NullLogger<PaddingRunner>.Instance, new StringWriter(), history: history));
            },
            SettingsLoader.Load, path, logger, delay);

    private sealed class PaddingRunnerSeam(PaddingRunner inner) : IServiceRunner
    {
        public Task<RunResult> RunPollAsync(CancellationToken ct) => inner.RunPollAsync(ct);
    }

    private sealed class ThrowingRunner : IServiceRunner
    {
        public Task<RunResult> RunPollAsync(CancellationToken ct) => throw new InvalidOperationException("secret title Dentist");
    }

    private sealed class Delays(Action<int>? between = null, int stopAfter = 2)
    {
        public List<TimeSpan> Seen { get; } = [];

        public Task Delay(TimeSpan span, CancellationToken ct)
        {
            Seen.Add(span);
            if (Seen.Count >= stopAfter)
            {
                throw new OperationCanceledException();
            }
            between?.Invoke(Seen.Count);
            return Task.CompletedTask;
        }
    }

    private static async Task RunUntilStopped(ServiceLoop loop)
    {
        try
        {
            await loop.RunAsync(CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static int BlockMinutes(FakeWorkCalendar work) =>
        work.Events.Where(e => e.Tag is not null).Sum(e => (int)(e.End - e.Start).TotalMinutes);

    [Fact]
    public async Task Reload_ChangedFile_UsesNewRules()
    {
        WriteSettings(Yaml(30, 2));
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        var logger = new CapturingLogger<ServiceLoopTests>();
        var delays = new Delays(n => { if (n == 1) { WriteSettings(Yaml(15, 2)); } }, stopAfter: 3);

        await RunUntilStopped(Loop(work, _path, logger, delays.Delay));

        Assert.Equal(30, BlockMinutes(work));
        Assert.Single(logger.Information, m => m.Contains("Settings reloaded"));
    }

    [Fact]
    public async Task Reload_UnchangedFile_DoesNotReload()
    {
        WriteSettings(Yaml(30, 2));
        var logger = new CapturingLogger<ServiceLoopTests>();
        var delays = new Delays(stopAfter: 3);

        await RunUntilStopped(Loop(new FakeWorkCalendar(), _path, logger, delays.Delay));

        Assert.DoesNotContain(logger.Messages, m => m.Contains("Settings reloaded"));
    }

    [Fact]
    public async Task Reload_EarlierWriteTime_StillReloads()
    {
        WriteSettings(Yaml(30, 2));
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        var delays = new Delays(_ =>
        {
            File.WriteAllText(_path, Yaml(15, 2));
            File.SetLastWriteTimeUtc(_path, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        }, stopAfter: 3);

        await RunUntilStopped(Loop(work, _path, NullLogger.Instance, delays.Delay));

        Assert.Equal(30, BlockMinutes(work));
    }

    [Fact]
    public async Task Reload_InvalidFile_KeepsOldRunner_LogsOnce()
    {
        WriteSettings(Yaml(30, 2));
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        var logger = new CapturingLogger<ServiceLoopTests>();
        var delays = new Delays(n =>
        {
            if (n == 1)
            {
                WriteSettings("timeZone: Mars/Base\n");
            }
        }, stopAfter: 4);

        await RunUntilStopped(Loop(work, _path, logger, delays.Delay));

        Assert.Equal(60, BlockMinutes(work));
        Assert.Single(logger.Errors, m => m.Contains("Mars/Base"));
        Assert.DoesNotContain(logger.Messages, m => m.Contains("Settings reloaded"));
    }


    [Fact]
    public async Task Reload_FileHeldOpen_RetriesNextPoll_LogsOnce()
    {
        WriteSettings(Yaml(30, 2));
        var logger = new CapturingLogger<ServiceLoopTests>();
        FileStream? held = null;
        var delays = new Delays(n =>
        {
            if (n == 1)
            {
                WriteSettings(Yaml(15, 2));
                held = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.None);
            }
            else if (n == 2)
            {
                held!.Dispose();
            }
        }, stopAfter: 4);

        try
        {
            await RunUntilStopped(Loop(new FakeWorkCalendar(), _path, logger, delays.Delay));
        }
        finally
        {
            held?.Dispose();
        }

        Assert.Single(logger.Errors, m => m.Contains("Cannot read settings file"));
        Assert.Single(logger.Information, m => m.Contains("Settings reloaded"));
    }
    [Fact]
    public async Task Reload_InvalidThenFixed_ReloadsAfterFix()
    {
        WriteSettings(Yaml(30, 2));
        var logger = new CapturingLogger<ServiceLoopTests>();
        var delays = new Delays(n => WriteSettings(n == 1 ? "timeZone: Mars/Base\n" : Yaml(15, 7)), stopAfter: 3);

        await RunUntilStopped(Loop(new FakeWorkCalendar(), _path, logger, delays.Delay));

        Assert.Single(logger.Information, m => m.Contains("Settings reloaded"));
        Assert.Equal([TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(7)], delays.Seen);
    }

    [Fact]
    public async Task Reload_NewPollMinutes_UsedForNextDelay()
    {
        WriteSettings(Yaml(30, 2));
        var delays = new Delays(_ => WriteSettings(Yaml(30, 9)), stopAfter: 3);

        await RunUntilStopped(Loop(new FakeWorkCalendar(), _path, NullLogger.Instance, delays.Delay));

        Assert.Equal([TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(9), TimeSpan.FromMinutes(9)], delays.Seen);
    }

    [Fact]
    public async Task Reload_MatchesRestart()
    {
        WriteSettings(Yaml(30, 2));
        var reloaded = new FakeWorkCalendar();
        reloaded.Add(Gym());
        var histories = new List<PollHistory>();
        var delays = new Delays(_ => WriteSettings(Yaml(10, 2)), stopAfter: 3);
        await RunUntilStopped(Loop(reloaded, _path, NullLogger.Instance, delays.Delay, histories));

        WriteSettings(Yaml(10, 2));
        var restarted = new FakeWorkCalendar();
        restarted.Add(Gym());
        await RunUntilStopped(Loop(restarted, _path, NullLogger.Instance, new Delays(stopAfter: 1).Delay));

        static List<string> Blocks(FakeWorkCalendar w) => w.Events
            .Where(e => e.Tag is not null).Select(e => $"{e.Start}|{e.End}|{e.Title}|{e.Tag}").Order().ToList();
        Assert.Equal(Blocks(restarted), Blocks(reloaded));
        Assert.Equal(2, Blocks(restarted).Count);
        Assert.Equal(3, histories.Count);
        Assert.All(histories, h => Assert.Same(histories[0], h));
    }

    [Fact]
    public async Task Reload_KeepsTheProtectionAgainstDuplicates()
    {
        WriteSettings(Yaml(30, 2));
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        var delays = new Delays(n =>
        {
            work.HideBlocks = true;
            WriteSettings(Yaml(30, 2));
        }, stopAfter: 5);

        await RunUntilStopped(Loop(work, _path, NullLogger.Instance, delays.Delay));

        Assert.Equal(4, Blocks(work));
    }


    private static CalendarEvent PersonalGym() =>
        new("personal", "pgym", Local("2026-12-09 18:00"), Local("2026-12-09 19:00"), false, ShowAs.Busy, "Gym", [], null, null);

    private ServiceLoop LoopWithExtra(FakeWorkCalendar work, Func<bool> signedIn, Func<TimeSpan, CancellationToken, Task> delay) =>
        new((s, history) =>
            {
                var isSignedIn = signedIn();
                return new PaddingRunnerSeam(new PaddingRunner(
                    work, isSignedIn ? [new FakeExtraCalendar("personal", [PersonalGym()])] : [], s, Clock,
                    NullLogger<PaddingRunner>.Instance, new StringWriter(), isSignedIn ? [] : ["personal"], history));
            },
            SettingsLoader.Load, _path, NullLogger.Instance, delay);

    private static int Blocks(FakeWorkCalendar work) => work.Events.Count(e => e.Tag is not null);

    [Fact]
    public async Task Extra_NotSignedIn_WorkRulesStillProduceBlocks()
    {
        WriteSettings(Yaml(30, 2));
        var work = new FakeWorkCalendar();
        work.Add(Gym());

        await RunUntilStopped(LoopWithExtra(work, () => false, new Delays(stopAfter: 1).Delay));

        Assert.Equal(2, Blocks(work));
        Assert.All(work.Events.Where(e => e.Tag is not null), e => Assert.DoesNotContain("personal", e.Tag!.SourceCalendarKey));
    }

    [Fact]
    public async Task Extra_SignOutKeepsItsBlocks_SignInUsesThemAgain()
    {
        WriteSettings(Yaml(30, 2));
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        var signedIn = true;
        var counts = new List<int>();
        var delays = new Delays(n =>
        {
            counts.Add(Blocks(work));
            signedIn = n == 2;
            WriteSettings(Yaml(30, 2));
        }, stopAfter: 4);

        await RunUntilStopped(LoopWithExtra(work, () => signedIn, delays.Delay));

        Assert.True(counts[0] > 2);
        Assert.Equal(counts[0], counts[1]);
        Assert.Equal(counts[0], counts[2]);
        Assert.Equal(counts[0], work.Calls.Count);
    }

    [Fact]
    public async Task Reload_UnsignedExtra_MatchesRestart()
    {
        WriteSettings(Yaml(30, 2));
        var reloaded = new FakeWorkCalendar();
        reloaded.Add(Gym());
        await RunUntilStopped(LoopWithExtra(reloaded, () => false, new Delays(_ => WriteSettings(Yaml(10, 2)), stopAfter: 3).Delay));

        WriteSettings(Yaml(10, 2));
        var restarted = new FakeWorkCalendar();
        restarted.Add(Gym());
        await RunUntilStopped(LoopWithExtra(restarted, () => false, new Delays(stopAfter: 1).Delay));

        static List<string> Described(FakeWorkCalendar w) => w.Events
            .Where(e => e.Tag is not null).Select(e => $"{e.Start}|{e.End}|{e.Title}|{e.Tag}").Order().ToList();
        Assert.Equal(Described(restarted), Described(reloaded));
        Assert.Equal(2, Described(restarted).Count);
    }

    [Fact]
    public async Task Extra_SignedInButReadFails_StillPadsWorkEvents()
    {
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        var settings = new PaddingSettings
        {
            Zone = Chicago,
            Rules = [new PaddingRule("Gym", null, null, 30, 30, "Padding", "Padding")]
        };
        var runner = new PaddingRunner(
            work, [new FakeExtraCalendar("personal", null, fails: true)], settings, Clock,
            NullLogger<PaddingRunner>.Instance, new StringWriter());

        var result = await runner.RunPollAsync(CancellationToken.None);

        Assert.False(result.Skipped);
        Assert.Equal(2, result.Created);
        Assert.Equal("personal", Assert.Single(result.CalendarErrors!).Calendar);
    }

    private sealed class SkippingRunner(IServiceRunner inner, List<string> skipped) : IServiceRunner
    {
        public IReadOnlyList<string> NeedsSignIn => skipped;

        public Task<RunResult> RunPollAsync(CancellationToken ct) => inner.RunPollAsync(ct);
    }

    private ServiceLoop LoopWithSkips(
        FakeWorkCalendar work, Func<bool> signedIn, List<string> builds, Func<string, bool> check, Func<TimeSpan, CancellationToken, Task> delay,
        ILogger? logger = null) =>
        new((s, history) =>
            {
                var skipped = new List<string>();
                if (!signedIn())
                {
                    skipped.Add("personal");
                }
                builds.Add(string.Join(",", skipped));
                return new SkippingRunner(new PaddingRunnerSeam(new PaddingRunner(
                    work, signedIn() ? [new FakeExtraCalendar("personal", [PersonalGym()])] : [], s, Clock,
                    NullLogger<PaddingRunner>.Instance, new StringWriter(), skipped, history)), skipped);
            },
            SettingsLoader.Load, _path, logger ?? NullLogger.Instance, delay, (_, key) => check(key));

    [Fact]
    public async Task SkippedKey_GainsToken_NextPollIncludesIt()
    {
        WriteSettings(Yaml(30, 2));
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        var signedIn = false;
        var builds = new List<string>();
        var counts = new List<int>();
        var logger = new CapturingLogger<ServiceLoopTests>();
        var delays = new Delays(n =>
        {
            counts.Add(Blocks(work));
            signedIn = true;
        }, stopAfter: 2);

        await RunUntilStopped(LoopWithSkips(work, () => signedIn, builds, _ => signedIn, delays.Delay, logger));

        Assert.Equal(["personal", ""], builds);
        Assert.Equal(2, counts[0]);
        Assert.True(Blocks(work) > 2);
        Assert.Single(logger.Information, m => m.Contains("personal is signed in"));
    }

    [Fact]
    public async Task NoSkippedKeys_PollPathDoesNotRecheckOrRebuild()
    {
        WriteSettings(Yaml(30, 2));
        var work = new FakeWorkCalendar();
        work.Add(Gym());
        var builds = new List<string>();
        var checks = 0;
        var delays = new Delays(stopAfter: 4);

        await RunUntilStopped(LoopWithSkips(work, () => true, builds, _ => { checks++; return true; }, delays.Delay));

        Assert.Single(builds);
        Assert.Equal(0, checks);
    }

    [Fact]
    public async Task SkippedKey_StillUnsigned_ChecksEachPollWithoutRebuilding()
    {
        WriteSettings(Yaml(30, 2));
        var builds = new List<string>();
        var checks = 0;
        var delays = new Delays(stopAfter: 3);

        await RunUntilStopped(LoopWithSkips(new FakeWorkCalendar(), () => false, builds, _ => { checks++; return false; }, delays.Delay));

        Assert.Single(builds);
        Assert.Equal(3, checks);
    }

    [Fact]
    public async Task SignInCheckThrows_LoopContinuesWithoutRebuild()
    {
        WriteSettings(Yaml(30, 2));
        var builds = new List<string>();
        var delays = new Delays(stopAfter: 4);

        await RunUntilStopped(LoopWithSkips(
            new FakeWorkCalendar(), () => false, builds, _ => throw new IOException("locked"), delays.Delay));

        Assert.Equal(4, delays.Seen.Count);
        Assert.Single(builds);
    }

    private sealed class FixedRunner(List<string> skipped) : IServiceRunner
    {
        public IReadOnlyList<string> NeedsSignIn => skipped;

        public Task<RunResult> RunPollAsync(CancellationToken ct) => Task.FromResult(new RunResult(0, 0, 0, false, null));
    }

    private static string YamlWithSignInExtras(int poll) => $"""
        timeZone: America/Chicago
        pollMinutes: {poll}
        extraCalendars:
          - key: out
            type: outlook
          - key: goo
            type: google
        """;

    [Fact]
    public async Task SignInReadFails_DuringRecheck_NoRebuild_ThenValidSignInIncludesIt()
    {
        WriteSettings(YamlWithSignInExtras(2));
        var env = new Dictionary<string, string>
        {
            [Constants.EncryptionKeyEnv] = Convert.ToBase64String(new byte[32]),
            [Constants.MsClientIdEnv] = "sample-ms-id",
            [Constants.GoogleClientIdEnv] = "sample-client-id",
            [Constants.GoogleClientSecretEnv] = "sample-client-secret",
            [Constants.DataDirEnv] = _dir
        };
        string? GetEnv(string name) => env.GetValueOrDefault(name);
        var stores = new FakeTokenStores();
        var tokenStores = TestTokenStores.Create(GetEnv, true, stores);
        var check = new SignInCheck(
            _ => new MicrosoftSignIn(NullLogger<MicrosoftSignIn>.Instance, GetEnv, tokenStores), tokenStores, NullLoggerFactory.Instance);
        var logger = new CapturingLogger<ServiceLoopTests>();
        var builds = new List<string>();
        var buildsBeforeSignIn = 0;
        var signedInMessagesBeforeSignIn = 0;
        var delays = new Delays(n =>
        {
            if (n == 1)
            {
                foreach (var store in stores.Stores.Values)
                {
                    store.ReadError = new IOException("locked");
                }
            }
            else if (n == 2)
            {
                buildsBeforeSignIn = builds.Count;
                signedInMessagesBeforeSignIn = logger.Information.Count(m => m.Contains("is signed in"));
                foreach (var store in stores.Stores.Values)
                {
                    store.ReadError = null;
                }
                tokenStores.Open(Constants.TokenFilePrefix + "out").Write(
                    System.Text.Encoding.UTF8.GetBytes("""{"Account":{"id-environment-realm":{"username":"sample"}}}"""));
                GoogleSignIn.CreateDataStore(tokenStores, NullLogger.Instance)
                    .Save("goo", new GoogleToken { AccessToken = "sample-access", RefreshToken = "sample-refresh" });
            }
        }, stopAfter: 4);
        var loop = new ServiceLoop(
            (s, _) =>
            {
                var skipped = new List<string>();
                var readers = ExtraCalendarFactory.Create(
                    s, new MicrosoftSignIn(NullLogger<MicrosoftSignIn>.Instance, GetEnv, tokenStores), tokenStores,
                    new HttpClient(), GetEnv, NullLoggerFactory.Instance, skipped);
                builds.Add(string.Join(",", readers.Select(r => r.Key)));
                return new FixedRunner(skipped);
            },
            SettingsLoader.Load, _path, logger, delays.Delay, check.IsSignedIn);

        await RunUntilStopped(loop);

        Assert.Equal(4, delays.Seen.Count);
        Assert.Equal(1, buildsBeforeSignIn);
        Assert.Equal(0, signedInMessagesBeforeSignIn);
        Assert.Equal(["", "out,goo"], builds);
        Assert.Single(logger.Information, m => m.Contains("out is signed in"));
        Assert.Single(logger.Information, m => m.Contains("goo is signed in"));
    }

    [Fact]
    public async Task Reload_ReadFailureThenInvalidContent_LogsBoth()
    {
        WriteSettings(Yaml(30, 2));
        var logger = new CapturingLogger<ServiceLoopTests>();
        FileStream? held = null;
        var delays = new Delays(n =>
        {
            if (n == 1)
            {
                WriteSettings("timeZone: Mars/Base\n");
                held = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.None);
            }
            else if (n == 2)
            {
                held!.Dispose();
            }
        }, stopAfter: 4);

        try
        {
            await RunUntilStopped(Loop(new FakeWorkCalendar(), _path, logger, delays.Delay));
        }
        finally
        {
            held?.Dispose();
        }

        Assert.Single(logger.Errors, m => m.Contains("Cannot read settings file"));
        Assert.Single(logger.Errors, m => m.Contains("Mars/Base"));
    }
    [Fact]
    public async Task Run_PollThrows_LogsAndKeepsGoing()
    {
        WriteSettings(Yaml(30, 2));
        var logger = new CapturingLogger<ServiceLoopTests>();
        var delays = new Delays(stopAfter: 3);

        await RunUntilStopped(new ServiceLoop((_, _) => new ThrowingRunner(), SettingsLoader.Load, _path, logger, delays.Delay));

        Assert.Equal(3, delays.Seen.Count);
        Assert.Equal(3, logger.Errors.Count(m => m.Contains("Run failed")));
        Assert.DoesNotContain(logger.Messages, m => m.Contains("Dentist"));
    }

    [Fact]
    public async Task Reload_BuildFails_RetriesEachPoll_AndPicksUpALaterFixWithoutASave()
    {
        WriteSettings(Yaml(30, 2));
        var logger = new CapturingLogger<ServiceLoopTests>();
        var secretSaved = true;
        var reports = new List<string?>();
        var delays = new Delays(n =>
        {
            if (n == 1)
            {
                WriteSettings(Yaml(15, 7));
                secretSaved = false;
            }
            else if (n == 3)
            {
                secretSaved = true;
            }
        }, stopAfter: 5);
        var loop = new ServiceLoop(
            (_, _) => secretSaved
                ? new FixedRunner([])
                : throw new SettingsException(["Environment variable PAD_GOOGLE_CLIENT_SECRET is not set."]),
            SettingsLoader.Load, _path, logger, delays.Delay, reportSettings: reports.Add);

        await RunUntilStopped(loop);

        Assert.Equal(
            [TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(7), TimeSpan.FromMinutes(7)],
            delays.Seen);
        Assert.Single(logger.Errors, m => m.Contains("PAD_GOOGLE_CLIENT_SECRET"));
        Assert.Single(logger.Information, m => m.Contains("Settings reloaded"));
        Assert.Equal(
            [null, "Environment variable PAD_GOOGLE_CLIENT_SECRET is not set.", "Environment variable PAD_GOOGLE_CLIENT_SECRET is not set.", null],
            reports);
    }

    [Fact]
    public async Task Reload_RetryFailsDifferently_LogsTheNewReason()
    {
        WriteSettings(Yaml(30, 2));
        var logger = new CapturingLogger<ServiceLoopTests>();
        var failure = string.Empty;
        var delays = new Delays(n =>
        {
            if (n == 1)
            {
                WriteSettings(Yaml(15, 2));
                failure = "Environment variable PAD_MS_CLIENT_ID is not set.";
            }
            else if (n == 2)
            {
                failure = "Environment variable PAD_GOOGLE_CLIENT_ID is not set.";
            }
        }, stopAfter: 4);
        var loop = new ServiceLoop(
            (_, _) => failure.Length == 0 ? new FixedRunner([]) : throw new SettingsException([failure]),
            SettingsLoader.Load, _path, logger, delays.Delay);

        await RunUntilStopped(loop);

        Assert.Single(logger.Errors, m => m.Contains("PAD_MS_CLIENT_ID"));
        Assert.Single(logger.Errors, m => m.Contains("PAD_GOOGLE_CLIENT_ID"));
    }

    [Fact]
    public async Task Reload_FileHeldOpen_IsNotReportedAsSettingsNotInUse()
    {
        WriteSettings(Yaml(30, 2));
        var reports = new List<string?>();
        FileStream? held = null;
        var delays = new Delays(n =>
        {
            if (n == 1)
            {
                WriteSettings(Yaml(15, 2));
                held = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.None);
            }
            else if (n == 2)
            {
                held!.Dispose();
            }
        }, stopAfter: 4);

        try
        {
            await RunUntilStopped(new ServiceLoop(
                (_, _) => new FixedRunner([]), SettingsLoader.Load, _path, NullLogger.Instance, delays.Delay, reportSettings: reports.Add));
        }
        finally
        {
            held?.Dispose();
        }

        Assert.Equal([null, null], reports);
    }

    private sealed class CountingRunner(Action ran) : IServiceRunner
    {
        public Task<RunResult> RunPollAsync(CancellationToken ct)
        {
            ran();
            return Task.FromResult(new RunResult(0, 0, 0, false, null));
        }
    }

    [Fact]
    public async Task Start_BuildFails_ReportsWaitsAPollAndTriesAgain()
    {
        WriteSettings(Yaml(30, 2));
        var reports = new List<string?>();
        var logger = new CapturingLogger<ServiceLoopTests>();
        var builds = 0;
        var runs = 0;
        var delays = new Delays(stopAfter: 3);
        var loop = new ServiceLoop(
            (_, _) => ++builds < 3
                ? throw new SettingsException(["Environment variable PAD_MS_CLIENT_ID is not set.", "Calendar 'x' is missing the name of an environment variable."])
                : new CountingRunner(() => runs++),
            SettingsLoader.Load, _path, logger, delays.Delay, reportSettings: reports.Add);

        await RunUntilStopped(loop);

        const string reason = "Environment variable PAD_MS_CLIENT_ID is not set. Calendar 'x' is missing the name of an environment variable.";
        Assert.Equal(3, builds);
        Assert.Equal(1, runs);
        Assert.Equal([TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(2)], delays.Seen);
        Assert.Equal([reason, reason, null], reports);
        Assert.Single(logger.Errors, m => m.Contains("PAD_MS_CLIENT_ID"));
    }

    [Fact]
    public async Task Start_SettingsDoNotLoad_WaitsAMinuteAndTriesAgain()
    {
        WriteSettings("timeZone: Mars/Base\n");
        var reports = new List<string?>();
        var runs = 0;
        var delays = new Delays(n => { if (n == 1) { WriteSettings(Yaml(30, 2)); } }, stopAfter: 2);
        var loop = new ServiceLoop(
            (_, _) => new CountingRunner(() => runs++), SettingsLoader.Load, _path, NullLogger.Instance, delays.Delay,
            reportSettings: reports.Add);

        await RunUntilStopped(loop);

        Assert.Equal([TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2)], delays.Seen);
        Assert.Equal(2, reports.Count);
        Assert.Contains("Mars/Base", reports[0]);
        Assert.Null(reports[1]);
        Assert.Equal(1, runs);
    }

    [Fact]
    public async Task Start_SettingsFileMissing_WaitsAndTriesAgain()
    {
        var reports = new List<string?>();
        var runs = 0;
        var delays = new Delays(n => { if (n == 2) { WriteSettings(Yaml(30, 2)); } }, stopAfter: 3);
        var loop = new ServiceLoop(
            (_, _) => new CountingRunner(() => runs++), SettingsLoader.Load, _path, NullLogger.Instance, delays.Delay,
            reportSettings: reports.Add);

        await RunUntilStopped(loop);

        Assert.Equal([TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2)], delays.Seen);
        Assert.Equal(1, runs);
        Assert.Null(reports[^1]);
    }

    [Fact]
    public async Task Start_UnexpectedBuildFailure_WaitsAndTriesAgain()
    {
        WriteSettings(Yaml(30, 2));
        var reports = new List<string?>();
        var builds = 0;
        var runs = 0;
        var delays = new Delays(stopAfter: 2);
        var loop = new ServiceLoop(
            (_, _) => ++builds == 1 ? throw new InvalidOperationException("secret title Dentist") : new CountingRunner(() => runs++),
            SettingsLoader.Load, _path, NullLogger.Instance, delays.Delay, reportSettings: reports.Add);

        await RunUntilStopped(loop);

        Assert.Equal(2, builds);
        Assert.Equal(1, runs);
        Assert.Equal(2, reports.Count);
        Assert.DoesNotContain("Dentist", reports[0]);
        Assert.Null(reports[1]);
    }

    private sealed class SignalRunner(Func<CancellationToken, Task> run) : IServiceRunner
    {
        public async Task<RunResult> RunPollAsync(CancellationToken ct)
        {
            await run(ct);
            return new RunResult(0, 0, 0, false, null);
        }
    }

    private ServiceLoop CheckNowLoop(IServiceRunner runner, Func<TimeSpan, CancellationToken, Task> delay, CheckNow checkNow) =>
        new((_, _) => runner, SettingsLoader.Load, _path, NullLogger.Instance, delay, checkNow: checkNow);

    [Fact]
    public async Task CheckNow_DuringTheWait_RunsTheNextCheckAtOnce()
    {
        WriteSettings(Yaml(30, 10));
        var checkNow = new CheckNow();
        var polls = 0;
        var firstPoll = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondPoll = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new SignalRunner(_ =>
        {
            var tcs = ++polls == 1 ? firstPoll : secondPoll;
            tcs.TrySetResult();
            return Task.CompletedTask;
        });
        var wait = new PollWait(() => DateTime.UtcNow, (_, ct) =>
        {
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            ct.Register(() => gate.TrySetCanceled(ct));
            return gate.Task;
        }, checkNow);
        using var cts = new CancellationTokenSource();
        var loop = CheckNowLoop(runner, wait.WaitAsync, checkNow).RunAsync(cts.Token);

        await firstPoll.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(await WaitUntilIdleAsync(checkNow) && checkNow.Request());
        await secondPoll.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => loop);
    }

    [Fact]
    public async Task CheckNow_WhileACheckRuns_DoesNotCancelIt()
    {
        WriteSettings(Yaml(30, 10));
        var checkNow = new CheckNow();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runnerToken = CancellationToken.None;
        var runner = new SignalRunner(ct =>
        {
            runnerToken = ct;
            started.SetResult();
            return release.Task;
        });
        using var cts = new CancellationTokenSource();
        var loop = CheckNowLoop(runner, (_, ct) => Task.Delay(Timeout.Infinite, ct), checkNow).RunAsync(cts.Token);

        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var accepted = checkNow.Request();
        var cancelled = runnerToken.IsCancellationRequested;
        var checking = checkNow.IsChecking;
        release.SetResult();
        var idle = await WaitUntilIdleAsync(checkNow);

        Assert.False(accepted);
        Assert.False(cancelled);
        Assert.True(checking);
        Assert.True(idle);
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => loop);
    }

    private static async Task<bool> WaitUntilIdleAsync(CheckNow checkNow)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (checkNow.IsChecking && DateTime.UtcNow < deadline)
        {
            await Task.Delay(5);
        }
        return !checkNow.IsChecking;
    }
}
