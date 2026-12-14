using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace CalendarPadding.Tray.Windows;

[SupportedOSPlatform("windows")]
internal static unsafe partial class User32
{
    [LibraryImport(TrayConstants.User32Library, SetLastError = true)]
    public static partial ushort RegisterClassExW(WNDCLASSEXW* windowClass);

    [LibraryImport(TrayConstants.User32Library, SetLastError = true)]
    public static partial nint CreateWindowExW(
        uint exStyle, char* className, char* windowName, uint style, int x, int y, int width, int height,
        nint parent, nint menu, nint instance, nint param);

    [LibraryImport(TrayConstants.User32Library)]
    public static partial nint DefWindowProcW(nint hwnd, uint message, nint wParam, nint lParam);

    [LibraryImport(TrayConstants.User32Library)]
    public static partial int DestroyWindow(nint hwnd);

    [LibraryImport(TrayConstants.User32Library)]
    public static partial int GetMessageW(MSG* message, nint hwnd, uint filterMin, uint filterMax);

    [LibraryImport(TrayConstants.User32Library)]
    public static partial int TranslateMessage(MSG* message);

    [LibraryImport(TrayConstants.User32Library)]
    public static partial nint DispatchMessageW(MSG* message);

    [LibraryImport(TrayConstants.User32Library)]
    public static partial int PostMessageW(nint hwnd, uint message, nint wParam, nint lParam);

    [LibraryImport(TrayConstants.User32Library)]
    public static partial void PostQuitMessage(int exitCode);

    [LibraryImport(TrayConstants.User32Library, StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint RegisterWindowMessageW(string name);

    [LibraryImport(TrayConstants.User32Library)]
    public static partial int ChangeWindowMessageFilterEx(nint hwnd, uint message, uint action, nint changeFilterStruct);

    [LibraryImport(TrayConstants.User32Library)]
    public static partial nint CreatePopupMenu();

    [LibraryImport(TrayConstants.User32Library, StringMarshalling = StringMarshalling.Utf16)]
    public static partial int AppendMenuW(nint menu, uint flags, nuint id, string? text);

    [LibraryImport(TrayConstants.User32Library)]
    public static partial int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint hwnd, nint parameters);

    [LibraryImport(TrayConstants.User32Library)]
    public static partial int DestroyMenu(nint menu);

    [LibraryImport(TrayConstants.User32Library)]
    public static partial int SetForegroundWindow(nint hwnd);

    [LibraryImport(TrayConstants.User32Library)]
    public static partial nint CreateIconFromResourceEx(byte* bits, uint length, int isIcon, uint version, int width, int height, uint flags);

    [LibraryImport(TrayConstants.User32Library)]
    public static partial int DestroyIcon(nint icon);

    [LibraryImport(TrayConstants.User32Library)]
    public static partial nint SetThreadDpiAwarenessContext(nint context);

    [LibraryImport(TrayConstants.User32Library)]
    public static partial uint GetDpiForWindow(nint hwnd);

    [LibraryImport(TrayConstants.User32Library)]
    public static partial int GetSystemMetricsForDpi(int index, uint dpi);

    [LibraryImport(TrayConstants.User32Library)]
    public static partial nuint SetTimer(nint hwnd, nuint id, uint milliseconds, nint timerProc);

    [LibraryImport(TrayConstants.User32Library)]
    public static partial int KillTimer(nint hwnd, nuint id);

    [LibraryImport(TrayConstants.User32Library, StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint FindWindowExW(nint parent, nint childAfter, string? className, string? windowName);

    [LibraryImport(TrayConstants.User32Library)]
    public static partial uint GetWindowThreadProcessId(nint hwnd, uint* processId);

    [LibraryImport(TrayConstants.User32Library)]
    public static partial int AllowSetForegroundWindow(uint processId);

    [LibraryImport(TrayConstants.User32Library)]
    public static partial int EnumWindows(delegate* unmanaged<nint, nint, int> callback, nint param);

    [LibraryImport(TrayConstants.User32Library)]
    public static partial int IsWindowVisible(nint hwnd);

    [LibraryImport(TrayConstants.User32Library)]
    public static partial int IsIconic(nint hwnd);

    [LibraryImport(TrayConstants.User32Library)]
    public static partial int ShowWindow(nint hwnd, int command);

    [LibraryImport(TrayConstants.User32Library)]
    public static partial int GetWindowTextW(nint hwnd, char* text, int maxCount);
}

[SupportedOSPlatform("windows")]
internal static unsafe partial class Shell32
{
    [LibraryImport(TrayConstants.Shell32Library)]
    public static partial int Shell_NotifyIconW(uint message, NOTIFYICONDATAW* data);
}

[SupportedOSPlatform("windows")]
internal static partial class Kernel32
{
    [LibraryImport(TrayConstants.Kernel32Library, StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint GetModuleHandleW(string? moduleName);
}

internal unsafe struct WNDCLASSEXW
{
    public uint cbSize;
    public uint style;
    public delegate* unmanaged<nint, uint, nint, nint, nint> lpfnWndProc;
    public int cbClsExtra;
    public int cbWndExtra;
    public nint hInstance;
    public nint hIcon;
    public nint hCursor;
    public nint hbrBackground;
    public char* lpszMenuName;
    public char* lpszClassName;
    public nint hIconSm;
}

internal struct MSG
{
    public nint hwnd;
    public uint message;
    public nint wParam;
    public nint lParam;
    public uint time;
    public int ptX;
    public int ptY;
    public uint lPrivate;
}

internal unsafe struct NOTIFYICONDATAW
{
    public uint cbSize;
    public nint hWnd;
    public uint uID;
    public uint uFlags;
    public uint uCallbackMessage;
    public nint hIcon;
    public fixed char szTip[TrayConstants.TipChars];
    public uint dwState;
    public uint dwStateMask;
    public fixed char szInfo[TrayConstants.InfoChars];
    // The union of uTimeout and uVersion.
    public uint uVersion;
    public fixed char szInfoTitle[TrayConstants.InfoTitleChars];
    public uint dwInfoFlags;
    public Guid guidItem;
    public nint hBalloonIcon;
}
