using CalendarPadding.Running;
using CalendarPadding.Window;

namespace CalendarPadding.Tests;

public sealed class ServiceControlTests : IDisposable
{
    private const int ServicePid = 4242;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pad-" + Guid.NewGuid().ToString("N"));
    private readonly FakeService _service = new();
    private int _launches;

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private string Exe => Path.Combine(_dir, "Calendar Padding", "calendar-padding.exe");

    private ServiceControl Control(IBackgroundStart background, string? exePath = null)
    {
        var data = Path.Combine(_dir, "Calendar Padding", "data");
        var paths = new BridgePaths(Path.Combine(_dir, "settings.yaml"), data, data, exePath ?? Exe, null);
        return new ServiceControl(paths, new ServiceProcess(_service, _service, "calendar-padding"), background, (_, _) =>
        {
            _launches++;
            _service.Held = true;
            return null;
        });
    }

    private sealed class FakeService : IProcessLookup, IInstanceState
    {
        public bool Held { get; set; }
        public List<int> Terminated { get; } = [];

        public string? NameOf(int processId) => processId == ServicePid ? "calendar-padding" : null;

        public bool Terminate(int processId)
        {
            Terminated.Add(processId);
            Held = false;
            return true;
        }

        public bool IsHeld(string dataDir) => Held;

        public int? HolderProcessId(string dataDir) => Held ? ServicePid : null;
    }

    private sealed class FakeRunKey : IRunKey
    {
        public Dictionary<string, string> Values { get; } = [];
        public string? Get(string name) => Values.GetValueOrDefault(name);
        public void Set(string name, string value) => Values[name] = value;
        public void Delete(string name) => Values.Remove(name);
    }

    // A system that starts and stops the service itself when the entry is turned on or off, as launchd and systemd do.
    private sealed class SelfStartingSystem : IBackgroundStart
    {
        public string? Entry { get; private set; }
        public bool StartsAndStops => true;
        public BackgroundEntry? Read() => Entry is null ? null : new BackgroundEntry(Entry);
        public bool IsEnabled() => Entry is not null;
        public void Enable(string exePath) => Entry = exePath;
        public void Disable() => Entry = null;
    }

    [Fact]
    public void Windows_TurnOn_StartsTheServiceNow()
    {
        var key = new FakeRunKey();

        var child = Control(new WindowsBackgroundStart(key)).SetBackground(true);

        Assert.Null(child);
        Assert.Equal(1, _launches);
        Assert.True(key.Values.ContainsKey("CalendarPadding"));
    }

    [Fact]
    public void Windows_TurnOn_AlreadyRunning_StartsNoOther()
    {
        _service.Held = true;

        Control(new WindowsBackgroundStart(new FakeRunKey())).SetBackground(true);

        Assert.Equal(0, _launches);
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
        var system = new SelfStartingSystem();
        var control = Control(system);

        control.SetBackground(true);
        _service.Held = true;
        control.SetBackground(false);

        Assert.Equal(0, _launches);
        Assert.Empty(_service.Terminated);
        Assert.Null(system.Entry);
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
            new ServiceProcess(_service, _service, "calendar-padding"), system, (_, _) => null);

        Assert.Equal(new BackgroundState(true, false, Exe), control.ReadBackground());
    }
}
