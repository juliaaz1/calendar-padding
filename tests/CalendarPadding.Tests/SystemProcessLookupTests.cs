using System.Diagnostics;
using CalendarPadding.Running;
using Microsoft.Extensions.Logging.Abstractions;

namespace CalendarPadding.Tests;

public sealed class SystemProcessLookupTests
{
    private const int TimeoutMarginMilliseconds = 5000;
    private const int EarlyReturnToleranceMilliseconds = 500;

    private static Process StartPing(int count) =>
        Process.Start(new ProcessStartInfo("ping", $"-n {count} 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;

    private static void EndChild(Process child)
    {
        try
        {
            if (!child.HasExited)
            {
                child.Kill();
                child.WaitForExit();
            }
        }
        finally
        {
            child.Dispose();
        }
    }

    [WindowsFact]
    public void Terminate_AsksTheTrayToStopBeforeKilling()
    {
        var child = StartPing(30);
        try
        {
            int? asked = null;
            var lookup = new SystemProcessLookup((_, _) => -1, useSignal: false, pid =>
            {
                Assert.False(child.HasExited);
                asked = pid;
                return false;
            }, NullLogger.Instance);

            Assert.True(lookup.Terminate(child.Id));
            Assert.Equal(child.Id, asked);
            Assert.True(child.HasExited);
        }
        finally
        {
            EndChild(child);
        }
    }

    [WindowsFact]
    public void Terminate_TrayStopsTheProcess_ReturnsTrueWithoutKill()
    {
        var child = StartPing(2);
        try
        {
            var lookup = new SystemProcessLookup((_, _) => -1, useSignal: false, _ => true, NullLogger.Instance);

            Assert.True(lookup.Terminate(child.Id));
            child.WaitForExit();
            Assert.Equal(0, child.ExitCode);
        }
        finally
        {
            EndChild(child);
        }
    }

    [WindowsFact]
    public void Terminate_TrayTakesTheRequestButKeepsRunning_KillsAfterTheWait()
    {
        var child = StartPing(30);
        try
        {
            var lookup = new SystemProcessLookup((_, _) => -1, useSignal: false, _ => true, NullLogger.Instance);
            var watch = Stopwatch.StartNew();

            Assert.True(lookup.Terminate(child.Id));

            watch.Stop();
            Assert.True(child.HasExited);
            Assert.NotEqual(0, child.ExitCode);
            Assert.InRange(
                watch.ElapsedMilliseconds,
                BackgroundConstants.StopWaitMilliseconds - EarlyReturnToleranceMilliseconds,
                BackgroundConstants.StopWaitMilliseconds + TimeoutMarginMilliseconds);
        }
        finally
        {
            EndChild(child);
        }
    }

    [WindowsFact]
    public void Terminate_FallsBackTwice_LogsOnce()
    {
        var first = StartPing(30);
        try
        {
            var second = StartPing(30);
            try
            {
                var logger = new CapturingLogger<SystemProcessLookup>();
                var lookup = new SystemProcessLookup((_, _) => -1, useSignal: false, _ => false, logger);

                Assert.True(lookup.Terminate(first.Id));
                Assert.True(lookup.Terminate(second.Id));

                Assert.Single(logger.Messages, m => m.StartsWith("Ending the running service because", StringComparison.Ordinal));
            }
            finally
            {
                EndChild(second);
            }
        }
        finally
        {
            EndChild(first);
        }
    }

    [Fact]
    public void Terminate_CantEndTheProcess_LogsTheFailure()
    {
        var logger = new CapturingLogger<SystemProcessLookup>();
        var lookup = new SystemProcessLookup((_, _) => throw new DllNotFoundException("libc"), useSignal: true, _ => false, logger);

        Assert.False(lookup.Terminate(Environment.ProcessId));

        Assert.Single(logger.Warnings, m => m.StartsWith("The running service couldn't be ended:", StringComparison.Ordinal));
    }
}

// Runs only on Windows.
internal sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "Needs Windows.";
        }
    }
}
