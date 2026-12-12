using System.Runtime.InteropServices;

namespace CalendarPadding.Window;

internal static class ConsoleWindow
{
    // True on Windows when no other process shares this process's console.
    public static bool IsAloneInConsole()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }
        try
        {
            var processes = new uint[WindowConstants.ConsoleProcessListSize];
            return GetConsoleProcessList(processes, (uint)processes.Length) == WindowConstants.ProcessesInOwnConsole;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    // Closes this process's console window and sends console output nowhere.
    public static void Release()
    {
        FreeConsole();
        Console.SetOut(TextWriter.Null);
        Console.SetError(TextWriter.Null);
    }

    public static void ShowError(string text) =>
        MessageBoxW(IntPtr.Zero, text, WindowConstants.WindowTitle, WindowConstants.MessageBoxIconError);

    [DllImport("kernel32.dll")]
    private static extern uint GetConsoleProcessList(uint[] processList, uint processCount);

    [DllImport("kernel32.dll")]
    private static extern int FreeConsole();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);
}
