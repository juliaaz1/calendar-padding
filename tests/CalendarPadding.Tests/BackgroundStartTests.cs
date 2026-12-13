using CalendarPadding.Running;

namespace CalendarPadding.Tests;

public sealed class BackgroundStartTests : IDisposable
{
    private readonly string _home = Path.Combine(Path.GetTempPath(), "pad-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_home))
        {
            Directory.Delete(_home, recursive: true);
        }
    }

    private sealed class FakeRunKey : IRunKey
    {
        public Dictionary<string, string> Values { get; } = [];
        public string? Get(string name) => Values.GetValueOrDefault(name);
        public void Set(string name, string value) => Values[name] = value;
        public void Delete(string name) => Values.Remove(name);
    }

    private sealed class FakeRunner : ICommandRunner
    {
        public List<string> Calls { get; } = [];
        public void Run(string fileName, IReadOnlyList<string> arguments)
        {
            Calls.Add(fileName + " " + string.Join(' ', arguments));
            if (FailOn is not null && arguments.Contains(FailOn))
            {
                throw new InvalidOperationException(FailOn);
            }
        }

        public string? FailOn { get; set; }
    }

    [Fact]
    public void Windows_Enable_WritesRunKeyValue()
    {
        var key = new FakeRunKey();
        var start = new WindowsBackgroundStart(key);

        Assert.False(start.IsEnabled());
        start.Enable(@"C:\Tools\calendar-padding.exe");

        Assert.Equal("\"C:\\Tools\\calendar-padding.exe\" run --hidden", key.Values["CalendarPadding"]);
        Assert.True(start.IsEnabled());
    }

    [Fact]
    public void Enable_ExePathWithSpaces_IsQuoted()
    {
        var key = new FakeRunKey();
        new WindowsBackgroundStart(key).Enable(@"C:\Program Files\Calendar Padding\calendar-padding.exe");

        Assert.Equal("\"C:\\Program Files\\Calendar Padding\\calendar-padding.exe\" run --hidden", key.Values["CalendarPadding"]);
    }

    [Fact]
    public void Windows_Disable_RemovesValue()
    {
        var key = new FakeRunKey();
        var start = new WindowsBackgroundStart(key);
        start.Enable(@"C:\a\calendar-padding.exe");

        start.Disable();

        Assert.False(start.IsEnabled());
        Assert.Empty(key.Values);
    }

    [Fact]
    public void Mac_Enable_WritesPlistAndBootstraps()
    {
        var runner = new FakeRunner();
        var start = new MacBackgroundStart(_home, () => 501, runner);

        var exe = Path.Combine(_home, "Applications", "Calendar Padding", "calendar-padding");
        start.Enable(exe);

        var plistPath = Path.Combine(_home, "Library", "LaunchAgents", "io.github.juliaaz1.calendar-padding.plist");
        var expected = $$"""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0">
            <dict>
              <key>Label</key>
              <string>io.github.juliaaz1.calendar-padding</string>
              <key>ProgramArguments</key>
              <array>
                <string>{{exe}}</string>
                <string>run</string>
              </array>
              <key>WorkingDirectory</key>
              <string>{{Path.GetDirectoryName(exe)}}</string>
              <key>RunAtLoad</key>
              <true/>
              <key>KeepAlive</key>
              <dict>
                <key>SuccessfulExit</key>
                <false/>
              </dict>
              <key>ThrottleInterval</key>
              <integer>60</integer>
            </dict>
            </plist>

            """;
        Assert.Equal(expected, File.ReadAllText(plistPath));
        Assert.Equal([$"launchctl bootout gui/501 {plistPath}", $"launchctl bootstrap gui/501 {plistPath}"], runner.Calls);
        Assert.True(start.IsEnabled());
    }

    [Fact]
    public void Mac_Enable_EscapesXmlInPath()
    {
        var start = new MacBackgroundStart(_home, () => 501, new FakeRunner());

        start.Enable("/Users/a&b/calendar-padding");

        var text = File.ReadAllText(Path.Combine(_home, "Library", "LaunchAgents", "io.github.juliaaz1.calendar-padding.plist"));
        Assert.Contains("<string>/Users/a&amp;b/calendar-padding</string>", text);
    }

    [Fact]
    public void Mac_Disable_BootsOutAndRemovesPlist()
    {
        var runner = new FakeRunner();
        var start = new MacBackgroundStart(_home, () => 501, runner);
        start.Enable("/opt/calendar-padding");
        runner.Calls.Clear();

        start.Disable();

        var plistPath = Path.Combine(_home, "Library", "LaunchAgents", "io.github.juliaaz1.calendar-padding.plist");
        Assert.Equal([$"launchctl bootout gui/501 {plistPath}"], runner.Calls);
        Assert.False(File.Exists(plistPath));
        Assert.False(start.IsEnabled());
    }

    [Fact]
    public void Linux_Enable_WritesUnitAndEnables()
    {
        var runner = new FakeRunner();
        var start = new LinuxBackgroundStart(_home, runner);

        var exe = Path.Combine(_home, "opt", "calendar padding", "calendar-padding");
        start.Enable(exe);

        var unitPath = Path.Combine(_home, ".config", "systemd", "user", "calendar-padding.service");
        var expected = $$"""
            [Unit]
            Description=Calendar padding

            [Service]
            ExecStart="{{exe.Replace("\\", "\\\\")}}" run
            WorkingDirectory={{Path.GetDirectoryName(exe)}}
            Restart=on-failure
            RestartSec=60
            RestartPreventExitStatus=1

            [Install]
            WantedBy=default.target

            """;
        Assert.Equal(expected, File.ReadAllText(unitPath));
        Assert.Equal(
            ["systemctl --user daemon-reload", "systemctl --user enable calendar-padding.service", "systemctl --user restart calendar-padding.service"],
            runner.Calls);
        Assert.True(start.IsEnabled());
    }

    [Fact]
    public void Linux_Disable_DisablesAndRemovesUnit()
    {
        var runner = new FakeRunner();
        var start = new LinuxBackgroundStart(_home, runner);
        start.Enable("/opt/calendar-padding");
        runner.Calls.Clear();

        start.Disable();

        Assert.Equal(["systemctl --user disable --now calendar-padding.service"], runner.Calls);
        Assert.False(start.IsEnabled());
    }

    [Fact]
    public void Mac_Disable_RemovesPlistEvenWhenBootoutFails()
    {
        var runner = new FakeRunner();
        var start = new MacBackgroundStart(_home, () => 501, runner);
        start.Enable("/opt/calendar-padding");
        runner.FailOn = "bootout";

        start.Disable();

        Assert.False(start.IsEnabled());
    }

    [Fact]
    public void Mac_Enable_BootsOutFirstAndIgnoresItsFailure()
    {
        var runner = new FakeRunner { FailOn = "bootout" };
        var start = new MacBackgroundStart(_home, () => 501, runner);

        start.Enable("/opt/calendar-padding");

        Assert.StartsWith("launchctl bootout gui/501 ", runner.Calls[0]);
        Assert.StartsWith("launchctl bootstrap gui/501 ", runner.Calls[1]);
        Assert.True(start.IsEnabled());
    }

    [Fact]
    public void Linux_Unit_EscapesSpecialCharacters()
    {
        var start = new LinuxBackgroundStart(_home, new FakeRunner());

        start.Enable(Path.Combine(_home, "a%b", "c$d\"e", "calendar-padding"));

        var text = File.ReadAllText(Path.Combine(_home, ".config", "systemd", "user", "calendar-padding.service"));
        Assert.Contains("a%%b", text);
        Assert.Contains("c$$d\\\"e", text);
        Assert.Contains("RestartPreventExitStatus=1", text);
    }

    [Fact]
    public void Windows_Read_GivesThePathWithSpaces()
    {
        var key = new FakeRunKey();
        var start = new WindowsBackgroundStart(key);
        const string exe = @"C:\Program Files\Calendar Padding (copy)\calendar-padding.exe";

        Assert.Null(start.Read());
        start.Enable(exe);

        Assert.Equal(exe, start.Read()!.ExePath);
        Assert.False(start.StartsAndStops);
    }

    [Fact]
    public void Windows_Read_UnquotedCommand_GivesTheFirstWord()
    {
        var key = new FakeRunKey { Values = { ["CalendarPadding"] = @"C:\Tools\calendar-padding.exe run --hidden" } };

        Assert.Equal(@"C:\Tools\calendar-padding.exe", new WindowsBackgroundStart(key).Read()!.ExePath);
    }

    [Fact]
    public void Windows_Read_EmptyCommand_IsAnEntryWithoutAPath()
    {
        var key = new FakeRunKey { Values = { ["CalendarPadding"] = "\"\" run" } };

        var entry = new WindowsBackgroundStart(key).Read();

        Assert.NotNull(entry);
        Assert.Null(entry.ExePath);
    }

    [Fact]
    public void Mac_Read_GivesThePathWithXmlCharactersAndSpaces()
    {
        var start = new MacBackgroundStart(_home, () => 501, new FakeRunner());
        var exe = Path.Combine(_home, "Apps & <Tools>", "Calendar \"Padding\" 'copy'", "calendar-padding");

        Assert.Null(start.Read());
        start.Enable(exe);

        Assert.Equal(exe, start.Read()!.ExePath);
        Assert.True(start.StartsAndStops);
    }

    [Fact]
    public void Mac_Read_PlistItCannotRead_IsAnEntryWithoutAPath()
    {
        var plist = Path.Combine(_home, "Library", "LaunchAgents", "io.github.juliaaz1.calendar-padding.plist");
        Directory.CreateDirectory(Path.GetDirectoryName(plist)!);
        File.WriteAllText(plist, "not a plist <");

        var entry = new MacBackgroundStart(_home, () => 501, new FakeRunner()).Read();

        Assert.NotNull(entry);
        Assert.Null(entry.ExePath);
    }

    [Theory]
    [InlineData("calendar padding", "calendar-padding")]
    [InlineData("a%b", "c$d\"e")]
    [InlineData(@"back\slash", "100% $HOME")]
    public void Linux_Read_GivesThePathBackThroughTheEscapes(string folder, string name)
    {
        var start = new LinuxBackgroundStart(_home, new FakeRunner());
        var exe = "/opt/" + folder + "/" + name;

        Assert.Null(start.Read());
        start.Enable(exe);

        Assert.Equal(exe, start.Read()!.ExePath);
        Assert.True(start.StartsAndStops);
    }

    [Fact]
    public void Linux_Read_UnitWithoutExecStart_IsAnEntryWithoutAPath()
    {
        var unit = Path.Combine(_home, ".config", "systemd", "user", "calendar-padding.service");
        Directory.CreateDirectory(Path.GetDirectoryName(unit)!);
        File.WriteAllText(unit, "[Service]" + Environment.NewLine);

        var entry = new LinuxBackgroundStart(_home, new FakeRunner()).Read();

        Assert.NotNull(entry);
        Assert.Null(entry.ExePath);
    }
}
