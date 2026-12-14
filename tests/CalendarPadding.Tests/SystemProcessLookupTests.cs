using System.Diagnostics;
using CalendarPadding.Running;
using Microsoft.Extensions.Logging.Abstractions;

namespace CalendarPadding.Tests;

public sealed class SystemProcessLookupTests
{
    private static Process StartChild() =>
        Process.Start(new ProcessStartInfo("ping", "-n 30 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;

    private static void EndChild(Process child)
    {
        if (!child.HasExited)
        {
            child.Kill();
            child.WaitForExit();
        }
        child.Dispose();
    }

    [WindowsFact]
    public void Terminate_AsksTheTrayToStopBeforeKilling()
    {
        var child = StartChild();
        try
        {
            int? asked = null;
            var lookup = new SystemProcessLookup((_, _) => -1, useSignal: false, pid =>
            {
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
        var child = StartChild();
        try
        {
            var lookup = new SystemProcessLookup((_, _) => -1, useSignal: false, _ =>
            {
                child.Kill();
                return true;
            }, NullLogger.Instance);

            Assert.True(lookup.Terminate(child.Id));
            Assert.True(child.HasExited);
        }
        finally
        {
            EndChild(child);
        }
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
