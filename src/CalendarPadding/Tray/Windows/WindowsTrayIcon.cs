using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;

namespace CalendarPadding.Tray.Windows;

// A notify icon owned by a hidden top-level window on its own STA thread.
[SupportedOSPlatform("windows")]
internal sealed unsafe class WindowsTrayIcon : ITrayIcon
{
    // The tray of the current thread, read by the window procedure.
    [ThreadStatic]
    private static WindowsTrayIcon? t_current;

    private readonly object _gate = new();
    private readonly HashSet<string> _logged = [];
    private readonly ITrayHandler _handler;
    private readonly ILogger _logger;
    private readonly Thread _thread;
    private readonly TaskCompletionSource _created = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Guarded by _gate.
    private nint _hwnd;
    private TrayView? _view;
    private bool _updatePending;
    private bool _disposed;
    private bool _shown;
    private int _addCount;

    // Used only on the tray thread.
    private uint _taskbarCreated;
    private nint _icon;
    private nint _warningIcon;
    private int _retries;
    private bool _retrying;
    private bool _notReadyLogged;
    private bool _windowDestroyed;

    private WindowsTrayIcon(ITrayHandler handler, ILogger logger)
    {
        _handler = handler;
        _logger = logger;
        _thread = new Thread(Run) { IsBackground = true, Name = TrayConstants.ThreadName };
        _thread.SetApartmentState(ApartmentState.STA);
    }

    public bool IsShown
    {
        get
        {
            lock (_gate)
            {
                return _shown;
            }
        }
    }

    public int AddCount
    {
        get
        {
            lock (_gate)
            {
                return _addCount;
            }
        }
    }

    internal bool IsThreadAlive => _thread.IsAlive;

    internal nint WindowHandle
    {
        get
        {
            lock (_gate)
            {
                return _hwnd;
            }
        }
    }

    // Returns text with each ampersand doubled.
    internal static string MenuText(string text) =>
        text.Replace(TrayConstants.MenuAmpersand, TrayConstants.MenuEscapedAmpersand, StringComparison.Ordinal);

    // Starts the tray thread and waits until its window exists. Throws when the window can't be made.
    public static WindowsTrayIcon Start(ITrayHandler handler, ILogger logger)
    {
        var tray = new WindowsTrayIcon(handler, logger);
        tray._thread.Start();
        try
        {
            tray._created.Task.GetAwaiter().GetResult();
        }
        catch
        {
            tray._thread.Join(TrayConstants.JoinMilliseconds);
            throw;
        }
        return tray;
    }

    // Posts the stop message to the tray windows of processId. Returns true when one took it.
    public static bool AskToStop(int processId)
    {
        var asked = false;
        nint hwnd = 0;
        while ((hwnd = User32.FindWindowExW(0, hwnd, TrayConstants.WindowClassName, null)) != 0)
        {
            uint owner;
            User32.GetWindowThreadProcessId(hwnd, &owner);
            if (owner == (uint)processId && User32.PostMessageW(hwnd, TrayConstants.StopMessage, 0, 0) != 0)
            {
                asked = true;
            }
        }
        return asked;
    }

    // Lets any process take the foreground from this one.
    public static void AllowAnyForeground() => User32.AllowSetForegroundWindow(TrayConstants.AsfwAny);

    // Keeps the latest view and asks the tray thread to show it. Ignored after Dispose.
    public void Update(TrayView view)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            _view = view;
            if (_updatePending || _hwnd == 0)
            {
                return;
            }
            _updatePending = User32.PostMessageW(_hwnd, TrayConstants.UpdateMessage, 0, 0) != 0;
        }
    }

    internal void SimulateTaskbarCreated()
    {
        lock (_gate)
        {
            if (_hwnd != 0)
            {
                User32.PostMessageW(_hwnd, _taskbarCreated, 0, 0);
            }
        }
    }

    // Destroys the window, which removes the icon, and waits for the tray thread to end.
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            if (_hwnd != 0)
            {
                User32.PostMessageW(_hwnd, TrayConstants.DestroyMessage, 0, 0);
            }
        }
        if (Thread.CurrentThread != _thread)
        {
            _thread.Join(TrayConstants.JoinMilliseconds);
        }
    }

    [UnmanagedCallersOnly]
    private static nint WndProc(nint hwnd, uint message, nint wParam, nint lParam)
    {
        var tray = t_current;
        if (tray is not null)
        {
            try
            {
                if (tray.Handle(hwnd, message, wParam, lParam))
                {
                    return 0;
                }
            }
            catch (Exception ex)
            {
                tray.LogOnce(TrayConstants.WindowProcedureLogKey, ex);
            }
        }
        return User32.DefWindowProcW(hwnd, message, wParam, lParam);
    }

    private void Run()
    {
        nint hwnd = 0;
        try
        {
            User32.SetThreadDpiAwarenessContext(TrayConstants.DpiAwarenessPerMonitorV2);
            hwnd = CreateWindow();
            if (hwnd == 0)
            {
                _created.TrySetException(new Win32Exception(Marshal.GetLastPInvokeError()));
                return;
            }
            _taskbarCreated = User32.RegisterWindowMessageW(TrayConstants.TaskbarCreatedMessageName);
            User32.ChangeWindowMessageFilterEx(hwnd, _taskbarCreated, TrayConstants.MsgFltAllow, 0);
            lock (_gate)
            {
                _hwnd = hwnd;
            }
            LoadIcons(hwnd);
            AddOrRetry(hwnd);
            _created.TrySetResult();
            MSG message;
            while (User32.GetMessageW(&message, 0, 0, 0) > 0)
            {
                User32.TranslateMessage(&message);
                User32.DispatchMessageW(&message);
            }
        }
        catch (Exception ex)
        {
            LogOnce(TrayConstants.ThreadLogKey, ex);
            CleanUpAfterFailure(hwnd);
            _created.TrySetException(ex);
        }
        finally
        {
            t_current = null;
            lock (_gate)
            {
                _hwnd = 0;
                _shown = false;
            }
        }
    }

    private nint CreateWindow()
    {
        var module = Kernel32.GetModuleHandleW(null);
        fixed (char* className = TrayConstants.WindowClassName)
        fixed (char* title = TrayConstants.AppName)
        {
            var windowClass = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = &WndProc,
                hInstance = module,
                lpszClassName = className
            };
            User32.RegisterClassExW(&windowClass);
            t_current = this;
            return User32.CreateWindowExW(
                TrayConstants.WsExToolWindow, className, title, TrayConstants.WsPopup, 0, 0, 0, 0, 0, 0, module, 0);
        }
    }

    private bool Handle(nint hwnd, uint message, nint wParam, nint lParam)
    {
        if (message == _taskbarCreated && message != 0)
        {
            OnTaskbarCreated(hwnd);
            return true;
        }
        switch (message)
        {
            case TrayConstants.CallbackMessage:
                OnCallback(hwnd, wParam, lParam);
                return true;
            case TrayConstants.UpdateMessage:
                OnUpdate(hwnd);
                return true;
            case TrayConstants.StopMessage:
            case TrayConstants.WmClose:
                _handler.Run(TrayCommand.Stop);
                return true;
            case TrayConstants.DestroyMessage:
                User32.DestroyWindow(hwnd);
                return true;
            case TrayConstants.WmTimer when (nuint)wParam == TrayConstants.AddRetryTimerId:
                OnRetry(hwnd);
                return true;
            case TrayConstants.WmDestroy:
                OnDestroy(hwnd);
                return true;
            default:
                return false;
        }
    }

    private void OnCallback(nint hwnd, nint wParam, nint lParam)
    {
        var notification = (uint)(lParam & TrayConstants.LowWordMask);
        switch (notification)
        {
            case TrayConstants.NinSelect:
            case TrayConstants.NinKeySelect:
                _handler.Click();
                break;
            case TrayConstants.WmContextMenu:
                var x = (short)(wParam & TrayConstants.LowWordMask);
                var y = (short)((wParam >> TrayConstants.HighWordShift) & TrayConstants.LowWordMask);
                ShowMenu(hwnd, x, y);
                break;
        }
    }

    private void ShowMenu(nint hwnd, int x, int y)
    {
        var view = _handler.View();
        var menu = User32.CreatePopupMenu();
        if (menu == 0)
        {
            return;
        }
        try
        {
            foreach (var item in view.Menu)
            {
                switch (item.Kind)
                {
                    case TrayItemKind.Separator:
                        User32.AppendMenuW(menu, TrayConstants.MfSeparator, 0, null);
                        break;
                    case TrayItemKind.Status:
                        User32.AppendMenuW(menu, TrayConstants.MfString | TrayConstants.MfGrayed, 0, MenuText(item.Text));
                        break;
                    case TrayItemKind.Command when item.Command is { } command:
                        var flags = TrayConstants.MfString | (item.Enabled ? 0 : TrayConstants.MfGrayed);
                        User32.AppendMenuW(menu, flags, (nuint)(TrayConstants.CommandIdBase + (int)command), MenuText(item.Text));
                        break;
                }
            }
            User32.SetForegroundWindow(hwnd);
            var chosen = User32.TrackPopupMenuEx(
                menu, TrayConstants.TpmRightButton | TrayConstants.TpmReturnCmd | TrayConstants.TpmNoNotify, x, y, hwnd, 0);
            User32.PostMessageW(hwnd, TrayConstants.WmNull, 0, 0);
            var chosenCommand = (TrayCommand)(chosen - TrayConstants.CommandIdBase);
            if (chosen >= TrayConstants.CommandIdBase && Enum.IsDefined(chosenCommand))
            {
                _handler.Run(chosenCommand);
            }
        }
        finally
        {
            User32.DestroyMenu(menu);
        }
    }

    private void OnUpdate(nint hwnd)
    {
        bool shown;
        lock (_gate)
        {
            _updatePending = false;
            shown = _shown;
        }
        if (shown)
        {
            var data = Data(hwnd, TrayConstants.NifIcon | TrayConstants.NifTip | TrayConstants.NifShowTip);
            Shell32.Shell_NotifyIconW(TrayConstants.NimModify, &data);
        }
    }

    // Loads the images for the current DPI and adds the icon again.
    private void OnTaskbarCreated(nint hwnd)
    {
        lock (_gate)
        {
            _shown = false;
        }
        LoadIcons(hwnd);
        StopRetrying(hwnd);
        AddOrRetry(hwnd);
    }

    private void OnRetry(nint hwnd)
    {
        _retries++;
        if (TryAdd(hwnd) || _retries >= TrayConstants.AddRetryCount)
        {
            StopRetrying(hwnd);
        }
    }

    private void OnDestroy(nint hwnd)
    {
        try
        {
            _windowDestroyed = true;
            RemoveIcon(hwnd);
            lock (_gate)
            {
                _shown = false;
                _hwnd = 0;
            }
            DestroyIcons();
            StopRetrying(hwnd);
        }
        finally
        {
            User32.PostQuitMessage(0);
        }
    }

    private void AddOrRetry(nint hwnd)
    {
        if (TryAdd(hwnd))
        {
            return;
        }
        if (!_notReadyLogged)
        {
            _notReadyLogged = true;
            _logger.LogInformation(TrayConstants.TaskbarNotReadyLog);
        }
        _retries = 0;
        _retrying = User32.SetTimer(
            hwnd, TrayConstants.AddRetryTimerId, TrayConstants.AddRetrySeconds * TrayConstants.MillisecondsPerSecond, 0) != 0;
    }

    // Removes any icon left by an earlier add, then adds it.
    private bool TryAdd(nint hwnd)
    {
        RemoveIcon(hwnd);
        var data = Data(hwnd, TrayConstants.NifMessage | TrayConstants.NifIcon | TrayConstants.NifTip | TrayConstants.NifShowTip);
        if (Shell32.Shell_NotifyIconW(TrayConstants.NimAdd, &data) == 0)
        {
            return false;
        }
        data.uVersion = TrayConstants.NotifyIconVersion4;
        Shell32.Shell_NotifyIconW(TrayConstants.NimSetVersion, &data);
        lock (_gate)
        {
            _shown = true;
            _addCount++;
        }
        return true;
    }

    private void RemoveIcon(nint hwnd)
    {
        var data = Data(hwnd, 0);
        Shell32.Shell_NotifyIconW(TrayConstants.NimDelete, &data);
    }

    // Removes the icon and destroys the window and the icon images when the window exists and wasn't destroyed.
    private void CleanUpAfterFailure(nint hwnd)
    {
        if (hwnd == 0 || _windowDestroyed)
        {
            return;
        }
        try
        {
            RemoveIcon(hwnd);
            StopRetrying(hwnd);
            User32.DestroyWindow(hwnd);
            DestroyIcons();
        }
        catch (Exception ex)
        {
            LogOnce(TrayConstants.ThreadLogKey, ex);
        }
    }

    private void StopRetrying(nint hwnd)
    {
        if (_retrying)
        {
            User32.KillTimer(hwnd, TrayConstants.AddRetryTimerId);
            _retrying = false;
        }
    }

    private NOTIFYICONDATAW Data(nint hwnd, uint flags)
    {
        TrayView? view;
        lock (_gate)
        {
            view = _view;
        }
        var data = new NOTIFYICONDATAW
        {
            cbSize = (uint)sizeof(NOTIFYICONDATAW),
            hWnd = hwnd,
            uID = TrayConstants.IconId,
            uFlags = flags,
            uCallbackMessage = TrayConstants.CallbackMessage,
            hIcon = view is { NeedsAttention: true } ? _warningIcon : _icon
        };
        var tip = view?.Tooltip ?? TrayConstants.AppName;
        var length = Math.Min(tip.Length, TrayConstants.TipChars - 1);
        tip.AsSpan(0, length).CopyTo(new Span<char>(data.szTip, TrayConstants.TipChars));
        return data;
    }

    private void LoadIcons(nint hwnd)
    {
        var size = User32.GetSystemMetricsForDpi(TrayConstants.SmCxSmIcon, User32.GetDpiForWindow(hwnd));
        var icon = LoadIcon(TrayConstants.AppIconResource, size);
        var warningIcon = LoadIcon(TrayConstants.WarningIconResource, size);
        DestroyIcons();
        _icon = icon;
        _warningIcon = warningIcon;
    }

    private nint LoadIcon(string resource, int size)
    {
        var bytes = ReadResource(resource);
        var entry = IconDirectory.Pick(IconDirectory.Read(bytes), size);
        nint icon = 0;
        if (entry is not null)
        {
            fixed (byte* image = &bytes[entry.Offset])
            {
                icon = User32.CreateIconFromResourceEx(
                    image, (uint)entry.Length, TrayConstants.IconResourceIsIcon, TrayConstants.IconFormatVersion, size, size, 0);
            }
        }
        if (icon == 0)
        {
            LogIconNotLoadedOnce(resource);
        }
        return icon;
    }

    private static byte[] ReadResource(string resource)
    {
        using var stream = typeof(WindowsTrayIcon).Assembly.GetManifestResourceStream(resource);
        if (stream is null)
        {
            return [];
        }
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    private void DestroyIcons()
    {
        if (_icon != 0)
        {
            User32.DestroyIcon(_icon);
            _icon = 0;
        }
        if (_warningIcon != 0)
        {
            User32.DestroyIcon(_warningIcon);
            _warningIcon = 0;
        }
    }

    private void LogIconNotLoadedOnce(string resource)
    {
        if (FirstTime(resource))
        {
            _logger.LogWarning(TrayConstants.IconNotLoadedLog, resource);
        }
    }

    // Logs the first failure of each exception type at each log key.
    private void LogOnce(string logKey, Exception ex)
    {
        try
        {
            if (FirstTime(logKey + TrayConstants.LogKeySeparator + ex.GetType().FullName))
            {
                _logger.LogWarning(TrayConstants.WindowFailedLog, ex.Message);
            }
        }
        catch (Exception)
        {
            // Ignores a failing logger.
        }
    }

    private bool FirstTime(string key)
    {
        lock (_gate)
        {
            return _logged.Add(key);
        }
    }
}
