using CalendarPadding.Running;
using CalendarPadding.Settings;
using CalendarPadding.Window;
using NodaTime;

namespace CalendarPadding.Tests;

public sealed class ServiceControlTests : IDisposable
{
    private const int ServicePid = 4242;
    private const int OtherPid = 4343;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pad-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _log = [];
    private readonly FakeService _service;
    private readonly List<string[]> _launches = [];
    private PaddingSettings? _settings;

    public ServiceControlTests()
    {
        _service = new FakeService(_log);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private string Exe => Path.Combine(_dir, "Calendar Padding", "calendar-padding.exe");

    private string DataFolder => Path.Combine(_dir, "Calendar Padding", "data");

    private string SettingsFile => Path.Combine(_dir, "settings.yaml");

    private static WindowEnvironment Env(
        Dictionary<string, string>? process = null, Dictionary<string, string>? saved = null, bool unix = false)
    {
        process ??= [];
        saved ??= [];
        return new WindowEnvironment(process.GetValueOrDefault, () => process.Keys, saved.GetValueOrDefault, unix);
    }

    private ServiceControl Control(IBackgroundStart background, string? exePath = null, WindowEnvironment? env = null)
    {
        var paths = new BridgePaths(SettingsFile, DataFolder, DataFolder, exePath ?? Exe, null);
        return new ServiceControl(
            paths,
            new ServiceProcess(_service, _service, "calendar-padding"),
            background,
            (_, args) =>
            {
                _launches.Add(args);
                _service.Held = true;
                return null;
            },
            env ?? Env(),
            () => _settings);
    }

    private static PaddingSettings FamilyCalendarSettings() => new()
    {
        Zone = DateTimeZone.Utc,
        ExtraCalendars = [new ExtraCalendarSettings("family", ExtraCalendarType.CalDav, null, "FAMILY_URL", "FAMILY_USER", "FAMILY_PASS")]
    };

    private sealed class FakeService(List<string> log) : IProcessLookup, IInstanceState
    {
        public bool Held { get; set; }
        public string? OtherFolder { get; set; }
        public bool OtherHeld { get; set; }
        public List<int> Terminated { get; } = [];
        public bool StopFails { get; set; }

        public string? NameOf(int processId) => processId is ServicePid or OtherPid ? "calendar-padding" : null;

        public bool Terminate(int processId)
        {
            Terminated.Add(processId);
            log.Add("stop " + processId);
            if (StopFails)
            {
                return false;
            }
            if (processId == ServicePid)
            {
                Held = false;
            }
            else
            {
                OtherHeld = false;
            }
            return true;
        }

        public bool IsHeld(string dataDir) => IsOther(dataDir) ? OtherHeld : Held;

        public int? HolderProcessId(string dataDir) => IsOther(dataDir) ? (OtherHeld ? OtherPid : null) : (Held ? ServicePid : null);

        private bool IsOther(string dataDir) => OtherFolder is not null && BridgePaths.SamePath(Path.GetFullPath(dataDir), OtherFolder);
    }

    private sealed class FakeRunKey : IRunKey
    {
        public Dictionary<string, string> Values { get; } = [];
        public string? Get(string name) => Values.GetValueOrDefault(name);
        public void Set(string name, string value) => Values[name] = value;
        public void Delete(string name) => Values.Remove(name);
    }

    // A system that starts and stops the service itself when the entry is turned on or off, as launchd and systemd do.
    private sealed class SelfStartingSystem(List<string>? log = null) : IBackgroundStart
    {
        public BackgroundEntry? Entry { get; set; }
        public Action? OnDisable { get; init; }
        public int StartNows { get; private set; }
        public bool StartsAndStops => true;
        public bool CarriesEnvironment => true;
        public BackgroundEntry? Read() => Entry;
        public bool IsEnabled() => Entry is not null;

        public void Enable(string exePath, IReadOnlyDictionary<string, string>? environment = null)
        {
            log?.Add("enable");
            Entry = new BackgroundEntry(exePath, environment);
        }

        public void Disable()
        {
            Entry = null;
            OnDisable?.Invoke();
        }

        public void StartNow() => StartNows++;
    }

    [Fact]
    public void Windows_TurnOn_StartsTheServiceNow()
    {
        var key = new FakeRunKey();

        var child = Control(new WindowsBackgroundStart(key)).SetBackground(true);

        Assert.Null(child);
        Assert.Single(_launches);
        Assert.True(key.Values.ContainsKey("CalendarPadding"));
    }

    [Fact]
    public void Windows_TurnOn_AlreadyRunning_StartsNoOther()
    {
        _service.Held = true;

        Control(new WindowsBackgroundStart(new FakeRunKey())).SetBackground(true);

        Assert.Empty(_launches);
    }

    [Fact]
    public void Windows_TurnOff_StopsTheServiceNow()
    {
        var key = new FakeRunKey();
        var control = Control(new WindowsBackgroundStart(key));
        control.SetBackground(true);

        control.SetBackground(false);

        Assert.Equal([ServicePid], _service.Terminated);
        Assert.Empty(key.Values);
        Assert.False(control.IsRunning());
    }

    [Fact]
    public void Windows_TurnOff_NotRunning_StopsNothing()
    {
        Control(new WindowsBackgroundStart(new FakeRunKey())).SetBackground(false);

        Assert.Empty(_service.Terminated);
    }

    [Fact]
    public void SelfStartingSystem_TurnOnAndOff_LeavesStartAndStopToTheSystem()
    {
        var system = new SelfStartingSystem { OnDisable = () => _service.Held = false };
        var control = Control(system);

        control.SetBackground(true);
        _service.Held = true;
        control.SetBackground(false);

        Assert.Empty(_launches);
        Assert.Empty(_service.Terminated);
        Assert.Null(system.Entry);
    }

    [Fact]
    public void SelfStartingSystem_TurnOn_StopsAServiceStartedFromTheWindowFirst()
    {
        _service.Held = true;
        var system = new SelfStartingSystem(_log);

        Control(system).SetBackground(true);

        Assert.Equal(["stop 4242", "enable"], _log);
        Assert.Empty(_launches);
    }

    [Fact]
    public void SelfStartingSystem_TurnOn_ServiceFromTheWindowDoesNotStop_RefusesAndLeavesTheEntryOff()
    {
        _service.Held = true;
        _service.StopFails = true;
        var system = new SelfStartingSystem(_log);

        var ex = Assert.Throws<PaddingConfigurationException>(() => Control(system).SetBackground(true));

        Assert.Equal(BackgroundConstants.StillRunning, ex.Message);
        Assert.Null(system.Entry);
        Assert.Equal(["stop 4242"], _log);
    }

    [Fact]
    public void SelfStartingSystem_TurnOff_StopsAServiceTheSystemDidNotStart()
    {
        var system = new SelfStartingSystem();
        var control = Control(system);
        control.SetBackground(true);
        _service.Held = true;

        control.SetBackground(false);

        Assert.Equal([ServicePid], _service.Terminated);
    }

    [Fact]
    public void SelfStartingSystem_TurnOn_GivesTheEntryTheVariablesTheServiceNeeds()
    {
        _settings = FamilyCalendarSettings();
        var system = new SelfStartingSystem();
        var env = Env(
            new()
            {
                ["PAD_MS_CLIENT_ID"] = "app-id",
                ["PAD_SETTINGS"] = "settings.yaml",
                ["FAMILY_URL"] = "https://caldav.example.com/family",
                ["FAMILY_USER"] = "me",
                ["FAMILY_PASS"] = "secret",
                ["OTHER_THING"] = "left out",
                ["PAD_EMPTY"] = ""
            },
            unix: true);

        Control(system, env: env).SetBackground(true);

        Assert.Equal(
            new Dictionary<string, string>
            {
                ["FAMILY_PASS"] = "secret",
                ["FAMILY_URL"] = "https://caldav.example.com/family",
                ["FAMILY_USER"] = "me",
                ["PAD_DATA_DIR"] = DataFolder,
                ["PAD_MS_CLIENT_ID"] = "app-id",
                ["PAD_SETTINGS"] = SettingsFile
            },
            system.Entry!.Environment);
    }

    [Fact]
    public void Windows_TurnOn_VariableSetOnlyForTheWindow_RefusesNamingIt()
    {
        var key = new FakeRunKey();
        var env = Env(new() { ["PAD_MS_CLIENT_ID"] = "app-id" });

        var ex = Assert.Throws<PaddingConfigurationException>(() => Control(new WindowsBackgroundStart(key), env: env).SetBackground(true));

        Assert.Contains("PAD_MS_CLIENT_ID", ex.Message);
        Assert.Contains("setx PAD_MS_CLIENT_ID", ex.Message);
        Assert.Contains("Environment Variables", ex.Message);
        Assert.Empty(key.Values);
        Assert.Empty(_launches);
    }

    [Fact]
    public void Windows_TurnOn_CalendarVariableSetOnlyForTheWindow_Refuses()
    {
        _settings = FamilyCalendarSettings();
        var saved = new Dictionary<string, string> { ["FAMILY_USER"] = "me", ["FAMILY_PASS"] = "secret" };
        var env = Env(new() { ["FAMILY_URL"] = "https://x.example.com", ["FAMILY_USER"] = "me", ["FAMILY_PASS"] = "secret" }, saved);

        var ex = Assert.Throws<PaddingConfigurationException>(
            () => Control(new WindowsBackgroundStart(new FakeRunKey()), env: env).SetBackground(true));

        Assert.Contains("FAMILY_URL", ex.Message);
        Assert.DoesNotContain("FAMILY_USER", ex.Message);
    }

    [Fact]
    public void Windows_TurnOn_VariablesSavedForTheUser_TurnsOn()
    {
        var key = new FakeRunKey();
        var env = Env(new() { ["PAD_MS_CLIENT_ID"] = "app-id" }, new() { ["PAD_MS_CLIENT_ID"] = "app-id" });

        Control(new WindowsBackgroundStart(key), env: env).SetBackground(true);

        Assert.True(key.Values.ContainsKey("CalendarPadding"));
    }

    [Fact]
    public void Windows_TurnOn_EntryForAnotherCopy_StopsThatCopysService()
    {
        var key = new FakeRunKey();
        new WindowsBackgroundStart(key).Enable(Path.Combine(_dir, "Old Copy", "calendar-padding.exe"));
        _service.OtherFolder = Path.Combine(_dir, "Old Copy", "data");
        _service.OtherHeld = true;

        Control(new WindowsBackgroundStart(key)).SetBackground(true);

        Assert.Equal([OtherPid], _service.Terminated);
        Assert.Single(_launches);
    }

    [Fact]
    public void Windows_TurnOn_EntryForAnotherCopy_UsesTheSavedDataFolder()
    {
        var key = new FakeRunKey();
        new WindowsBackgroundStart(key).Enable(Path.Combine(_dir, "Old Copy", "calendar-padding.exe"));
        _service.OtherFolder = Path.Combine(_dir, "Old Copy", "store");
        _service.OtherHeld = true;

        Control(new WindowsBackgroundStart(key), env: Env(saved: new() { ["PAD_DATA_DIR"] = "store" })).SetBackground(true);

        Assert.Equal([OtherPid], _service.Terminated);
    }

    [Fact]
    public void Start_UnixEntryOnHere_StartsThroughTheSystem()
    {
        var system = new SelfStartingSystem { Entry = new BackgroundEntry(Exe) };

        var child = Control(system, env: Env(unix: true)).Start();

        Assert.Null(child);
        Assert.Equal(1, system.StartNows);
        Assert.Empty(_launches);
    }

    [Fact]
    public void Start_UnixNoEntry_StartsDetachedFromTheWindow()
    {
        var system = new SelfStartingSystem();

        Control(system, env: Env(unix: true)).Start();

        Assert.Equal(0, system.StartNows);
        Assert.Equal(["run", "--hidden"], Assert.Single(_launches));
    }

    [Fact]
    public void Start_UnixEntryForAnotherCopy_StartsDetachedFromTheWindow()
    {
        var system = new SelfStartingSystem { Entry = new BackgroundEntry(Path.Combine(_dir, "Old Copy", "calendar-padding")) };

        Control(system, env: Env(unix: true)).Start();

        Assert.Equal(0, system.StartNows);
        Assert.Single(_launches);
    }

    [Fact]
    public void Start_Windows_StartsTheProgramWithRun()
    {
        Control(new WindowsBackgroundStart(new FakeRunKey())).Start();

        Assert.Equal(["run"], Assert.Single(_launches));
    }

    [Fact]
    public void ReadServiceEnvironment_NoEntry_IsTheWindows()
    {
        var env = Env(new() { ["PAD_MS_CLIENT_ID"] = "window" }, new() { ["PAD_MS_CLIENT_ID"] = "saved" });

        var service = Control(new WindowsBackgroundStart(new FakeRunKey()), env: env).ReadServiceEnvironment();

        Assert.Equal(ServiceEnvironmentSource.Window, service.Source);
        Assert.Equal("window", service.Get("PAD_MS_CLIENT_ID"));
    }

    [Fact]
    public void ReadServiceEnvironment_WindowsEntryHere_IsTheSavedVariables()
    {
        var key = new FakeRunKey();
        new WindowsBackgroundStart(key).Enable(Exe);
        var env = Env(new() { ["PAD_MS_CLIENT_ID"] = "window" }, new() { ["PAD_MS_CLIENT_ID"] = "saved" });

        var service = Control(new WindowsBackgroundStart(key), env: env).ReadServiceEnvironment();

        Assert.Equal(ServiceEnvironmentSource.SavedForUser, service.Source);
        Assert.Equal("saved", service.Get("PAD_MS_CLIENT_ID"));
    }

    [Fact]
    public void ReadServiceEnvironment_UnixEntryHere_IsTheEntrysVariables()
    {
        var system = new SelfStartingSystem
        {
            Entry = new BackgroundEntry(Exe, new Dictionary<string, string> { ["PAD_MS_CLIENT_ID"] = "entry" })
        };

        var service = Control(system, env: Env(new() { ["PAD_MS_CLIENT_ID"] = "window", ["FAMILY_URL"] = "x" }, unix: true))
            .ReadServiceEnvironment();

        Assert.Equal(ServiceEnvironmentSource.Entry, service.Source);
        Assert.Equal("entry", service.Get("PAD_MS_CLIENT_ID"));
        Assert.Null(service.Get("FAMILY_URL"));
    }

    [Fact]
    public void ReadBackground_NoEntry_IsOff()
    {
        Assert.Equal(new BackgroundState(false, false, null), Control(new SelfStartingSystem()).ReadBackground());
    }

    [Fact]
    public void ReadBackground_EntryForThisCopy_IsHere()
    {
        var system = new SelfStartingSystem();
        system.Enable(Path.Combine(_dir, "Calendar Padding", "..", "Calendar Padding", "calendar-padding.exe"));

        Assert.Equal(new BackgroundState(true, true, null), Control(system).ReadBackground());
    }

    [Fact]
    public void ReadBackground_EntryForThisProgramWithOtherFiles_GivesItsSettingsFile()
    {
        var other = Path.Combine(_dir, "elsewhere", "settings.yaml");
        var system = new SelfStartingSystem
        {
            Entry = new BackgroundEntry(Exe, new Dictionary<string, string> { ["PAD_SETTINGS"] = other, ["PAD_DATA_DIR"] = DataFolder })
        };

        Assert.Equal(new BackgroundState(true, false, other), Control(system).ReadBackground());
    }

    [Fact]
    public void ReadBackground_EntryWithThisWindowsFiles_IsHere()
    {
        var system = new SelfStartingSystem
        {
            Entry = new BackgroundEntry(Exe, new Dictionary<string, string> { ["PAD_SETTINGS"] = SettingsFile, ["PAD_DATA_DIR"] = DataFolder })
        };

        Assert.True(Control(system).ReadBackground().EnabledHere);
    }

    [Fact]
    public void ReadBackground_WindowsPathInOtherCase_IsHere()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }
        var key = new FakeRunKey();
        new WindowsBackgroundStart(key).Enable(Exe.ToUpperInvariant());

        Assert.True(Control(new WindowsBackgroundStart(key)).ReadBackground().EnabledHere);
    }

    [Fact]
    public void ReadBackground_EntryForAnotherCopy_GivesItsPath()
    {
        var key = new FakeRunKey();
        var other = Path.Combine(_dir, "Old Copy", "calendar-padding.exe");
        new WindowsBackgroundStart(key).Enable(other);

        Assert.Equal(new BackgroundState(true, false, other), Control(new WindowsBackgroundStart(key)).ReadBackground());
    }

    [Fact]
    public void TurnOn_EntryForAnotherCopy_RewritesItForThisCopy()
    {
        var key = new FakeRunKey();
        new WindowsBackgroundStart(key).Enable(Path.Combine(_dir, "Old Copy", "calendar-padding.exe"));
        var control = Control(new WindowsBackgroundStart(key));

        control.SetBackground(true);

        Assert.Equal(new BackgroundState(true, true, null), control.ReadBackground());
        Assert.Equal($"\"{Exe}\" run --hidden", key.Values["CalendarPadding"]);
    }

    [Fact]
    public void ReadBackground_UnknownProgramLocation_IsNotHere()
    {
        var system = new SelfStartingSystem();
        system.Enable(Exe);
        var data = Path.Combine(_dir, "data");
        var control = new ServiceControl(
            new BridgePaths(Path.Combine(_dir, "settings.yaml"), data, data, null, BridgeConstants.ExeUnknown),
            new ServiceProcess(_service, _service, "calendar-padding"), system, (_, _) => null, Env());

        Assert.Equal(new BackgroundState(true, false, Exe), control.ReadBackground());
    }
}
