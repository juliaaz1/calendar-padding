using System.Runtime.InteropServices;

namespace CalendarPadding.Running;

// Detaches the service from the terminal session of the window that started it, on macOS and Linux.
public static class UnixSession
{
    private static readonly int[] StandardStreams = [0, 1, 2];

    // Starts a new session with no terminal, then points standard input, output and error at /dev/null. Leaves the process
    // as it was where either step fails, as for a process that already leads its process group.
    public static void Detach()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        try
        {
            if (StartSession() < 0)
            {
                return;
            }
            using var nullDevice = File.OpenHandle(BackgroundConstants.NullDevice, FileMode.Open, FileAccess.ReadWrite);
            var handle = (int)nullDevice.DangerousGetHandle();
            foreach (var stream in StandardStreams)
            {
                _ = DuplicateTo(handle, stream);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException)
        {
        }
    }

    // Starts a new session, and with it a new process group, and leaves the standard streams as they are. Does nothing on
    // Windows or where the call fails.
    public static void StartNewSession()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        try
        {
            _ = StartSession();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
        }
    }

    [DllImport("libc", EntryPoint = "setsid", SetLastError = true)]
    private static extern int StartSession();

    [DllImport("libc", EntryPoint = "dup2", SetLastError = true)]
    private static extern int DuplicateTo(int oldHandle, int newHandle);
}
