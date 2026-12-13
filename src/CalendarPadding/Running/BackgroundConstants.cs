namespace CalendarPadding.Running;

public static class BackgroundConstants
{
    public const string HiddenFlag = "--hidden";
    public const string AlreadyRunningMessage = "Calendar padding is already running.";
    public const string StartFailedMessage = "Calendar padding could not start. Trying again in {Minutes} min: {Reason}";
    public const string ServiceProcessName = "calendar-padding";

    public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string RunKeyValueName = "CalendarPadding";
    public const string RunKeyCommandFormat = "\"{0}\" {1} {2}";
    public const char CommandQuote = '"';
    public const char CommandSeparator = ' ';

    public const string MutexNamePrefix = @"Local\calendar-padding-";
    public const int MutexHashChars = 16;
    public const string LockFileName = "run.lock";
    public const string PidFileName = "run.pid";
    public const int StopWaitMilliseconds = 5000;
    public const int SigTerm = 15;
    public const int PollSliceSeconds = 15;
    public const int ServiceLockAttempts = 5;
    public const int ServiceLockRetryMilliseconds = 200;
    public const string DataFolderUnusable =
        "The data folder {0} can't be used: {1} Check that it exists and that this user can write to it, or set {2} to another folder.";

    public const string LaunchAgentLabel = "io.github.juliaaz1.calendar-padding";
    public static readonly string[] LaunchAgentsFolder = ["Library", "LaunchAgents"];
    public const string LaunchAgentExtension = ".plist";
    public const string LaunchctlCommand = "launchctl";
    public const string LaunchctlBootstrap = "bootstrap";
    public const string LaunchctlBootout = "bootout";
    public const string LaunchctlDomainFormat = "gui/{0}";
    public const string PlistDict = "dict";
    public const string PlistKey = "key";
    public const string PlistProgramArguments = "ProgramArguments";
    public const string PlistArray = "array";
    public const string PlistString = "string";
    public const string PlistFormat = """
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
          <key>Label</key>
          <string>{0}</string>
          <key>ProgramArguments</key>
          <array>
            <string>{1}</string>
            <string>run</string>
          </array>
          <key>WorkingDirectory</key>
          <string>{2}</string>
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

    public static readonly string[] SystemdUserFolder = [".config", "systemd", "user"];
    public const string SystemdUnitName = "calendar-padding.service";
    public const string SystemctlCommand = "systemctl";
    public const string SystemctlUser = "--user";
    public const string SystemctlEnable = "enable";
    public const string SystemctlDisable = "disable";
    public const string SystemctlNow = "--now";
    public const string SystemctlDaemonReload = "daemon-reload";
    public const string SystemctlRestart = "restart";
    public const string SystemdExecStartPrefix = "ExecStart=";
    public const string Backslash = "\\";
    public const string EscapedBackslash = "\\\\";
    public const string Quote = "\"";
    public const string EscapedQuote = "\\\"";
    public const string Percent = "%";
    public const string EscapedPercent = "%%";
    public const string Dollar = "$";
    public const string EscapedDollar = "$$";
    public const char EscapeChar = '\\';
    public const char PercentChar = '%';
    public const char DollarChar = '$';
    public const string UnitFormat = """
        [Unit]
        Description=Calendar padding

        [Service]
        ExecStart="{0}" run
        WorkingDirectory={1}
        Restart=on-failure
        RestartSec=60
        RestartPreventExitStatus=1

        [Install]
        WantedBy=default.target

        """;

    public const string CommandFailedMessage = "{0} exited with code {1}.";
}
