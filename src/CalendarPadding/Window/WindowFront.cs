using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using CalendarPadding.Tray;
using CalendarPadding.Tray.Mac;
using CalendarPadding.Tray.Windows;

namespace CalendarPadding.Window;

// Brings the settings window of another process to the front.
internal static unsafe class WindowFront
{
    // Returns true when the settings window of processId was brought to the front.
    public static bool Bring(int processId)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                return BringOnWindows(processId);
            }
            if (OperatingSystem.IsMacOS())
            {
                return BringOnMac(processId);
            }
            return false;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool BringOnWindows(int processId)
    {
        var search = new WindowSearch { ProcessId = (uint)processId };
        User32.EnumWindows(&OnWindow, (nint)(&search));
        if (search.Found == 0)
        {
            return false;
        }
        if (User32.IsIconic(search.Found) != 0)
        {
            User32.ShowWindow(search.Found, WindowConstants.SwRestore);
        }
        return User32.SetForegroundWindow(search.Found) != 0;
    }

    // Records the first visible top-level window of the process titled with the settings window title and ends the
    // enumeration there.
    [UnmanagedCallersOnly]
    private static int OnWindow(nint hwnd, nint param)
    {
        var search = (WindowSearch*)param;
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                return 0;
            }
            uint owner;
            User32.GetWindowThreadProcessId(hwnd, &owner);
            if (owner != search->ProcessId || User32.IsWindowVisible(hwnd) == 0)
            {
                return 1;
            }
            var title = WindowConstants.WindowTitle;
            var capacity = title.Length + WindowConstants.WindowTitleBufferExtraChars;
            var buffer = stackalloc char[capacity];
            var length = User32.GetWindowTextW(hwnd, buffer, capacity);
            if (!new ReadOnlySpan<char>(buffer, Math.Max(length, 0)).SequenceEqual(title))
            {
                return 1;
            }
            search->Found = hwnd;
            return 0;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    [SupportedOSPlatform("macos")]
    private static bool BringOnMac(int processId)
    {
        ObjC.LoadAppKit();
        var pool = ObjC.objc_autoreleasePoolPush();
        try
        {
            var app = ObjC.objc_msgSend(
                ObjC.Class(WindowConstants.NSRunningApplicationClass),
                ObjC.Sel(WindowConstants.RunningApplicationSelector),
                (long)processId);
            if (app == 0)
            {
                return false;
            }
            var activated = ObjC.objc_msgSend(
                app, ObjC.Sel(WindowConstants.ActivateWithOptionsSelector), WindowConstants.ActivateAllWindows);
            return (byte)activated != TrayConstants.ObjCNo;
        }
        finally
        {
            ObjC.objc_autoreleasePoolPop(pool);
        }
    }

    private struct WindowSearch
    {
        public uint ProcessId;
        public nint Found;
    }
}
