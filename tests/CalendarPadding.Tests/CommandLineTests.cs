using CalendarPadding.Running;

namespace CalendarPadding.Tests;

public sealed class CommandLineTests
{
    private static string[] Args(string line) => line.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    public static TheoryData<RunResult, int> RunExits => new()
    {
        { new RunResult(1, 0, 0, false, null), Constants.ExitOk },
        { new RunResult(0, 0, 0, true, "work failed"), Constants.ExitFailed },
        { new RunResult(1, 0, 0, false, null, [new CalendarError("personal", "HttpRequestException")]), Constants.ExitFailed },
        { new RunResult(1, 0, 0, false, null, []), Constants.ExitOk }
    };

    [Theory]
    [MemberData(nameof(RunExits))]
    public void RunExitCode_IsFailedWhenTheRunWasSkippedOrACalendarCouldNotBeRead(RunResult result, int exitCode) =>
        Assert.Equal(exitCode, CommandLine.RunExitCode(result));

    [Theory]
    [InlineData("")]
    [InlineData("run")]
    [InlineData("run --hidden")]
    [InlineData("run --no-tray")]
    [InlineData("run --hidden --no-tray")]
    [InlineData("once")]
    [InlineData("dry-run")]
    [InlineData("sign-in")]
    [InlineData("sign-in work")]
    [InlineData("sign-in work --device-code")]
    [InlineData("sign-in --device-code")]
    [InlineData("remove-all")]
    [InlineData("remove-all --dry-run")]
    [InlineData("settings")]
    [InlineData("settings --self-test")]
    [InlineData("settings --hidden")]
    public void UnknownArgument_ArgumentsTheCommandTakes_AreFine(string line)
    {
        Assert.Null(CommandLine.UnknownArgument(Args(line)));
    }

    [Theory]
    [InlineData("once --dry-run", "Unknown argument '--dry-run' for once. To see the changes without writing them, run: dry-run")]
    [InlineData("once --hidden", "Unknown argument '--hidden' for once.")]
    [InlineData("once --no-tray", "Unknown argument '--no-tray' for once.")]
    [InlineData("run --dry-run", "Unknown argument '--dry-run' for run.")]
    [InlineData("run --hidden extra", "Unknown argument 'extra' for run.")]
    [InlineData("dry-run --hidden", "Unknown argument '--hidden' for dry-run.")]
    [InlineData("once work", "Unknown argument 'work' for once.")]
    [InlineData("sign-in work home", "Unknown argument 'home' for sign-in.")]
    [InlineData("sign-in work --dry-run", "Unknown argument '--dry-run' for sign-in.")]
    [InlineData("sign-in --device-code work", "Put the calendar key first: sign-in work --device-code.")]
    [InlineData("remove-all --Dry-Run", "Unknown argument '--Dry-Run' for remove-all.")]
    [InlineData("remove-all --dry-run --hidden", "Unknown argument '--hidden' for remove-all.")]
    [InlineData("settings --dry-run", "Unknown argument '--dry-run' for settings.")]
    public void UnknownArgument_AnythingElse_IsNamed(string line, string message)
    {
        Assert.Equal(message, CommandLine.UnknownArgument(Args(line)));
    }

    [Theory]
    [InlineData("sign-in work", "work")]
    [InlineData("sign-in work --device-code", "work")]
    [InlineData("sign-in --device-code", null)]
    [InlineData("sign-in", null)]
    public void SignInKey_IsTheArgumentAfterTheCommand(string line, string? key)
    {
        Assert.Equal(key, CommandLine.SignInKey(Args(line)));
    }

    [Theory]
    [InlineData("run --hidden --no-tray", "run --no-tray")]
    [InlineData("run --hidden", "run")]
    public void RelaunchArguments_KeepNoTray(string line, string expected)
    {
        Assert.Equal(Args(expected), CommandLine.RelaunchArguments(Args(line)));
    }
}
