namespace CalendarPadding.Running;

public static class BackgroundConstants
{
    public const string HiddenFlag = "--hidden";
    public const int ConsoleCloseWaitMilliseconds = 4000;
    public const string AlreadyRunningMessage = "Calendar padding is already running.";
    public const string StartFailedMessage = "Calendar padding could not start. Trying again in {Minutes} min: {Reason}";
    public const string ServiceProcessName = "calendar-padding";

    public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string RunKeyValueName = "CalendarPadding";
    public const string RunKeyCommandFormat = "\"{0}\" {1} {2}";
    public const char CommandQuote = '"';
    public const char CommandSeparator = ' ';
    public const char Tab = '\t';

    public const string MutexNamePrefix = @"Local\calendar-padding-";
    public const int MutexHashChars = 16;
    public const string LockFileName = "run.lock";
    public const string PidFileName = "run.pid";
    public const string SettingsMutexNamePrefix = @"Local\calendar-padding-settings-";
    public const string SettingsFilePrefix = "calendar-padding-settings-";
    public const string SettingsLockExtension = ".lock";
    public const string SettingsPidExtension = ".pid";
    public const string StopRequestNotTaken = "its tray icon couldn't be asked to stop";
    public const string StopRequestTimedOut = "it didn't stop within {0} ms of being asked";
    public const string StopFallbackLog = "Ending the running service because {Reason}";
    public const string StopFailedLog = "The running service couldn't be ended: {Reason}";
    public const int StopWaitMilliseconds = 5000;
    public const int SigTerm = 15;
    public const string EntryNewLine = "\n";
    public const string NullDevice = "/dev/null";
    public const string VariablePrefix = "PAD_";
    public const string VariableNamePattern = "^[A-Za-z_][A-Za-z0-9_]*$";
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
    public const string LaunchctlKickstart = "kickstart";
    public const string LaunchctlServiceSeparator = "/";
    public const string LaunchctlDomainFormat = "gui/{0}";
    public const string PlistDict = "dict";
    public const string PlistKey = "key";
    public const string PlistProgramArguments = "ProgramArguments";
    public const string PlistArray = "array";
    public const string PlistString = "string";
    public const string PlistEnvironmentVariables = "EnvironmentVariables";
    public const string PlistEnvironmentStart = "  <key>EnvironmentVariables</key>\n  <dict>\n";
    public const string PlistEnvironmentItemFormat = "    <key>{0}</key>\n    <string>{1}</string>\n";
    public const string PlistEnvironmentEnd = "  </dict>\n";
    public const string CarriageReturn = "\r";
    public const string CarriageReturnReference = "&#13;";
    public const string StillRunning =
        "Calendar padding is still running and didn't stop. Stop it, then turn on Run in the background again.";
    public const string VariableNotStorable =
        "The environment variable {0} holds characters that Run in the background can't pass on. Change its value and try again.";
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
        {3}  <key>RunAtLoad</key>
          <true/>
          <key>KeepAlive</key>
          <dict>
            <key>SuccessfulExit</key>
            <false/>
          </dict>
          <key>ThrottleInterval</key>
          <integer>60</integer>
          <key>AbandonProcessGroup</key>
          <true/>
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
    public const string SystemctlStart = "start";
    public const string SystemdEnvironmentFileName = "calendar-padding.env";
    public const string SystemdEnvironmentFilePrefix = "EnvironmentFile=";
    public const char OptionalFileMark = '-';
    public const string SystemdEnvironmentFileHeader = "# Environment for calendar-padding.service, written by the calendar padding settings window.";
    public const char Assignment = '=';
    public const char CommentMark = '#';
    public const char LineFeed = '\n';
    public const string DoubleQuoteEscapes = "\\\"`$";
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
        {2}Restart=on-failure
        RestartSec=60
        RestartPreventExitStatus=1

        [Install]
        WantedBy=default.target

        """;

    public const string CommandFailedMessage = "{0} exited with code {1}.";
}
