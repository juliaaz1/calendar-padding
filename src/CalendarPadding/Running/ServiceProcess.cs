using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace CalendarPadding.Running;

public interface IProcessLookup
{
    string? NameOf(int processId);

    // True when the process has exited or was not running.
    bool Terminate(int processId);
}

public sealed class SystemProcessLookup : IProcessLookup
{
    private readonly Func<int, int, int> _sendSignal;
    private readonly bool _useSignal;

    public SystemProcessLookup() : this(SendSignal, !OperatingSystem.IsWindows())
    {
    }

    internal SystemProcessLookup(Func<int, int, int> sendSignal, bool useSignal)
    {
        _sendSignal = sendSignal;
        _useSignal = useSignal;
    }

    public string? NameOf(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return null;
        }
    }

    public bool Terminate(int processId)
    {
        Process process;
        try
        {
            process = Process.GetProcessById(processId);
        }
        catch (ArgumentException)
        {
            return true;
        }
        using (process)
        {
            try
            {
                if (!_useSignal)
                {
                    process.Kill();
                }
                else if (_sendSignal(processId, BackgroundConstants.SigTerm) != 0)
                {
                    return false;
                }
                return process.WaitForExit(BackgroundConstants.StopWaitMilliseconds);
            }
            catch (InvalidOperationException)
            {
                return true;
            }
            catch (Exception ex) when (ex is Win32Exception or DllNotFoundException or EntryPointNotFoundException)
            {
                return false;
            }
        }
    }

    [DllImport("libc", EntryPoint = "kill")]
    private static extern int SendSignal(int processId, int signal);
}

// serviceName is the process name of the service: by default this program's own file name.
public sealed class ServiceProcess(IProcessLookup processes, IInstanceState instance, string? serviceName = null)
{
    private readonly string _serviceName = serviceName ?? OwnExe.Current() ?? BackgroundConstants.ServiceProcessName;

    public ServiceProcess() : this(new SystemProcessLookup(), new SystemInstanceState())
    {
    }

    public bool IsRunning(string dataDir) => FindProcessId(dataDir, _serviceName) is not null;

    public bool TryStop(string dataDir) => TryStop(dataDir, _serviceName);

    // Stops the service that holds dataDir when its process is named serviceName.
    public bool TryStop(string dataDir, string serviceName)
    {
        var processId = FindProcessId(dataDir, serviceName);
        if (processId is null)
        {
            return false;
        }
        return processes.Terminate(processId.Value);
    }

    private int? FindProcessId(string dataDir, string serviceName)
    {
        if (!instance.IsHeld(dataDir))
        {
            return null;
        }
        var processId = instance.HolderProcessId(dataDir);
        if (processId is null || processId <= 0 || processId == Environment.ProcessId)
        {
            return null;
        }
        var name = processes.NameOf(processId.Value);
        return OwnExe.IsNamed(name, serviceName) ? processId : null;
    }
}
