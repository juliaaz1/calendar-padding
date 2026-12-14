using CalendarPadding.Running;
using CalendarPadding.Tray;

namespace CalendarPadding;

public static class CommandLine
{
    // The message for the first argument after the command that the command doesn't take, or null when every argument is
    // taken. sign-in takes its calendar key as the argument right after the command.
    public static string? UnknownArgument(IReadOnlyList<string> args)
    {
        if (args.Count == 0)
        {
            return null;
        }
        var command = args[0];
        var flags = command switch
        {
            Constants.CommandRun => [BackgroundConstants.HiddenFlag, TrayConstants.NoTrayFlag],
            Constants.CommandSignIn => [Constants.DeviceCodeFlag],
            Constants.CommandRemoveAll => [Constants.DryRunFlag],
            Constants.CommandSettings => [Constants.SelfTestFlag, BackgroundConstants.HiddenFlag],
            _ => Array.Empty<string>()
        };
        if (command == Constants.CommandSignIn && args.Count > 2 && IsFlag(args[1]) && !IsFlag(args[2]))
        {
            return Constants.SignInKeyFirstMessage;
        }
        var first = command == Constants.CommandSignIn && args.Count > 1 && !IsFlag(args[1]) ? 2 : 1;
        var unknown = args.Skip(first).FirstOrDefault(a => !flags.Contains(a, StringComparer.Ordinal));
        if (unknown is null)
        {
            return null;
        }
        return command == Constants.CommandOnce && unknown == Constants.DryRunFlag
            ? Constants.OnceDryRunMessage
            : string.Format(Constants.UnknownArgumentFormat, unknown, command);
    }

    // The calendar key given to sign-in, or null when none is.
    public static string? SignInKey(IReadOnlyList<string> args) => args.Count > 1 && !IsFlag(args[1]) ? args[1] : null;

    // The arguments for the run started by run --hidden: run, and --no-tray when args have it.
    public static string[] RelaunchArguments(IReadOnlyList<string> args) =>
        args.Contains(TrayConstants.NoTrayFlag, StringComparer.Ordinal)
            ? [Constants.CommandRun, TrayConstants.NoTrayFlag]
            : [Constants.CommandRun];

    // The exit code of once or dry-run: failed when the run was skipped or a calendar could not be read.
    public static int RunExitCode(RunResult result) =>
        result.Skipped || result.CalendarErrors is { Count: > 0 } ? Constants.ExitFailed : Constants.ExitOk;

    private static bool IsFlag(string arg) => arg.StartsWith(Constants.FlagPrefix, StringComparison.Ordinal);
}
