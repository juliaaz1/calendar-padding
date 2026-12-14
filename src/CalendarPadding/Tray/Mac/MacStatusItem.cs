using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;

namespace CalendarPadding.Tray.Mac;

// An NSStatusItem in the menu bar. Create, Dispose and the Objective-C callbacks run on the main thread.
[SupportedOSPlatform("macos")]
internal sealed unsafe class MacStatusItem : ITrayIcon
{
    // The item the callbacks act on. Used only on the main thread.
    private static MacStatusItem? s_current;

    private readonly object _gate = new();
    private readonly HashSet<string> _logged = [];
    private readonly ITrayHandler _handler;
    private readonly ILogger _logger;

    // Guarded by _gate.
    private TrayView? _view;
    private bool _refreshPending;
    private bool _closeMenu;
    private bool _disposed;
    private nint _target;

    // Used only on the main thread.
    private nint _openMenu;
    private nint _statusItem;
    private nint _button;
    private nint _image;
    private nint _warningImage;

    private MacStatusItem(ITrayHandler handler, ILogger logger)
    {
        _handler = handler;
        _logger = logger;
    }

    // Adds the item to the menu bar. Throws when it can't be made.
    public static MacStatusItem Create(ITrayHandler handler, ILogger logger)
    {
        var item = new MacStatusItem(handler, logger);
        var pool = ObjC.objc_autoreleasePoolPush();
        try
        {
            item.Build();
        }
        catch
        {
            try
            {
                item.ReleaseNative();
            }
            catch (Exception cleanup)
            {
                item.LogOnce(TrayConstants.DisposeLogKey, cleanup);
            }
            throw;
        }
        finally
        {
            ObjC.objc_autoreleasePoolPop(pool);
        }
        s_current = item;
        return item;
    }

    // Keeps the latest view and asks the main thread to show it. Ignored after Dispose.
    public void Update(TrayView view)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            _view = view;
            PostRefresh();
        }
    }

    // Asks the main thread to close the menu when one is open, and keeps a menu from opening. Ignored after Dispose. Never
    // throws.
    public void CloseMenu()
    {
        try
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }
                _closeMenu = true;
                PostRefresh();
            }
        }
        catch (Exception ex)
        {
            LogOnce(TrayConstants.CloseMenuLogKey, ex);
        }
    }

    // Removes the item from the menu bar. Off the main thread, it only stops updates.
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
        }
        try
        {
            if (ObjC.pthread_main_np() != TrayConstants.PthreadMainThread)
            {
                return;
            }
            if (s_current == this)
            {
                s_current = null;
            }
            var pool = ObjC.objc_autoreleasePoolPush();
            try
            {
                ReleaseNative();
            }
            finally
            {
                ObjC.objc_autoreleasePoolPop(pool);
            }
        }
        catch (Exception ex)
        {
            LogOnce(TrayConstants.DisposeLogKey, ex);
        }
    }

    [UnmanagedCallersOnly]
    private static void Clicked(nint self, nint selector, nint sender)
    {
        var item = s_current;
        if (item is null)
        {
            return;
        }
        try
        {
            item.OnClicked();
        }
        catch (Exception ex)
        {
            item.LogOnce(TrayConstants.ClickedLogKey, ex);
        }
    }

    [UnmanagedCallersOnly]
    private static void MenuItem(nint self, nint selector, nint sender)
    {
        var item = s_current;
        if (item is null)
        {
            return;
        }
        try
        {
            item.OnMenuItem(sender);
        }
        catch (Exception ex)
        {
            item.LogOnce(TrayConstants.MenuItemLogKey, ex);
        }
    }

    [UnmanagedCallersOnly]
    private static void Refresh(nint self, nint selector, nint sender)
    {
        var item = s_current;
        if (item is null)
        {
            return;
        }
        try
        {
            item.OnRefresh();
        }
        catch (Exception ex)
        {
            item.LogOnce(TrayConstants.RefreshLogKey, ex);
        }
    }

    // Returns the target class, registering it the first time.
    private static nint TargetClass()
    {
        var existing = ObjC.objc_getClass(TrayConstants.TargetClassName);
        if (existing != 0)
        {
            return existing;
        }
        var cls = ObjC.objc_allocateClassPair(ObjC.Class(TrayConstants.NSObjectClass), TrayConstants.TargetClassName, 0);
        if (cls == 0)
        {
            throw new InvalidOperationException(TrayConstants.NoTargetClassReason);
        }
        AddMethod(cls, TrayConstants.ClickedSelector, (nint)(delegate* unmanaged<nint, nint, nint, void>)&Clicked);
        AddMethod(cls, TrayConstants.MenuItemSelector, (nint)(delegate* unmanaged<nint, nint, nint, void>)&MenuItem);
        AddMethod(cls, TrayConstants.RefreshSelector, (nint)(delegate* unmanaged<nint, nint, nint, void>)&Refresh);
        ObjC.objc_registerClassPair(cls);
        return cls;
    }

    // Adds the method to cls. Throws when the runtime refuses it.
    private static void AddMethod(nint cls, string selector, nint implementation)
    {
        if (ObjC.class_addMethod(cls, ObjC.Sel(selector), implementation, TrayConstants.TargetMethodTypes) == 0)
        {
            throw new InvalidOperationException(TrayConstants.NoTargetMethodReason);
        }
    }

    private static nint Send(nint receiver, string selector) => ObjC.objc_msgSend(receiver, ObjC.Sel(selector));

    private static nint Send(nint receiver, string selector, nint arg) => ObjC.objc_msgSend(receiver, ObjC.Sel(selector), arg);

    private static nint SystemStatusBar() =>
        Send(ObjC.Class(TrayConstants.NSStatusBarClass), TrayConstants.SystemStatusBarSelector);

    private void Build()
    {
        var target = Send(Send(TargetClass(), TrayConstants.AllocSelector), TrayConstants.InitSelector);
        lock (_gate)
        {
            _target = target;
        }
        _image = LoadImage(TrayConstants.MenubarResource);
        if (_image == 0)
        {
            throw new InvalidOperationException(TrayConstants.MenubarImageNotLoadedReason);
        }
        _warningImage = LoadImage(TrayConstants.MenubarWarningResource);
        if (_warningImage == 0)
        {
            LogOnce(TrayConstants.WarningImageLogKey, new InvalidOperationException(TrayConstants.MenubarImageNotLoadedReason));
        }
        var statusItem = ObjC.objc_msgSend(
            SystemStatusBar(), ObjC.Sel(TrayConstants.StatusItemWithLengthSelector), TrayConstants.VariableStatusItemLength);
        _statusItem = Send(statusItem, TrayConstants.RetainSelector);
        _button = Send(_statusItem, TrayConstants.ButtonSelector);
        if (_button == 0)
        {
            throw new InvalidOperationException(TrayConstants.NoStatusButtonReason);
        }
        Send(_button, TrayConstants.SetImageSelector, _image);
        Send(_button, TrayConstants.SetToolTipSelector, ObjC.String(TrayConstants.AppName));
        Send(_button, TrayConstants.SetTargetSelector, target);
        Send(_button, TrayConstants.SetActionSelector, ObjC.Sel(TrayConstants.ClickedSelector));
        ObjC.objc_msgSend(
            _button, ObjC.Sel(TrayConstants.SendActionOnSelector),
            TrayConstants.EventMaskLeftMouseUp | TrayConstants.EventMaskRightMouseUp);
    }

    // Returns a retained template image made from the png resource, or 0 when it can't be made.
    private static nint LoadImage(string resource)
    {
        var bytes = ReadResource(resource);
        if (bytes.Length == 0)
        {
            return 0;
        }
        var image = Send(Send(ObjC.Class(TrayConstants.NSImageClass), TrayConstants.AllocSelector),
            TrayConstants.InitWithDataSelector, ObjC.Data(bytes));
        if (image == 0)
        {
            return 0;
        }
        ObjC.objc_msgSend(
            image, ObjC.Sel(TrayConstants.SetSizeSelector),
            new CGSize { Width = TrayConstants.MenubarImagePoints, Height = TrayConstants.MenubarImagePoints });
        ObjC.objc_msgSend(image, ObjC.Sel(TrayConstants.SetTemplateSelector), TrayConstants.ObjCYes);
        return image;
    }

    private static byte[] ReadResource(string resource)
    {
        using var stream = typeof(MacStatusItem).Assembly.GetManifestResourceStream(resource);
        if (stream is null)
        {
            return [];
        }
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    // Shows the menu on a right click or a Control click, and runs the handler's click otherwise.
    private void OnClicked()
    {
        var app = Send(ObjC.Class(TrayConstants.NSApplicationClass), TrayConstants.SharedApplicationSelector);
        var current = Send(app, TrayConstants.CurrentEventSelector);
        var wantsMenu = current != 0
            && ((ulong)Send(current, TrayConstants.TypeSelector) == TrayConstants.EventTypeRightMouseUp
                || ((ulong)Send(current, TrayConstants.ModifierFlagsSelector) & TrayConstants.EventModifierFlagControl) != 0);
        if (wantsMenu)
        {
            ShowMenu();
        }
        else
        {
            _handler.Click();
        }
    }

    private void ShowMenu()
    {
        nint target;
        lock (_gate)
        {
            if (_closeMenu)
            {
                return;
            }
            target = _target;
        }
        var view = _handler.View();
        var menu = Send(Send(Send(ObjC.Class(TrayConstants.NSMenuClass), TrayConstants.AllocSelector),
            TrayConstants.InitSelector), TrayConstants.AutoreleaseSelector);
        ObjC.objc_msgSend(menu, ObjC.Sel(TrayConstants.SetAutoenablesItemsSelector), TrayConstants.ObjCNo);
        foreach (var item in view.Menu)
        {
            switch (item.Kind)
            {
                case TrayItemKind.Separator:
                    Send(menu, TrayConstants.AddItemSelector,
                        Send(ObjC.Class(TrayConstants.NSMenuItemClass), TrayConstants.SeparatorItemSelector));
                    break;
                case TrayItemKind.Status:
                    AddMenuItem(menu, target, item.Text, null, false);
                    break;
                case TrayItemKind.Command when item.Command is { } command:
                    AddMenuItem(menu, target, item.Text, command, item.Enabled);
                    break;
            }
        }
        Send(_statusItem, TrayConstants.SetMenuSelector, menu);
        _openMenu = menu;
        try
        {
            Send(_button, TrayConstants.PerformClickSelector, 0);
        }
        finally
        {
            _openMenu = 0;
            Send(_statusItem, TrayConstants.SetMenuSelector, 0);
        }
    }

    private static void AddMenuItem(nint menu, nint target, string text, TrayCommand? command, bool enabled)
    {
        var action = command is null ? 0 : ObjC.Sel(TrayConstants.MenuItemSelector);
        var allocated = Send(ObjC.Class(TrayConstants.NSMenuItemClass), TrayConstants.AllocSelector);
        var menuItem = ObjC.objc_msgSend(
            allocated, ObjC.Sel(TrayConstants.InitMenuItemSelector), ObjC.String(text), action, ObjC.String(string.Empty));
        Send(menuItem, TrayConstants.AutoreleaseSelector);
        if (command is { } chosen)
        {
            Send(menuItem, TrayConstants.SetTargetSelector, target);
            ObjC.objc_msgSend(menuItem, ObjC.Sel(TrayConstants.SetTagSelector), (long)chosen);
        }
        ObjC.objc_msgSend(
            menuItem, ObjC.Sel(TrayConstants.SetEnabledSelector), enabled ? TrayConstants.ObjCYes : TrayConstants.ObjCNo);
        Send(menu, TrayConstants.AddItemSelector, menuItem);
    }

    private void OnMenuItem(nint sender)
    {
        var command = (TrayCommand)(long)Send(sender, TrayConstants.TagSelector);
        if (Enum.IsDefined(command))
        {
            _handler.Run(command);
        }
    }

    private void OnRefresh()
    {
        TrayView? view;
        bool closeMenu;
        lock (_gate)
        {
            _refreshPending = false;
            if (_disposed)
            {
                return;
            }
            view = _view;
            closeMenu = _closeMenu;
        }
        if (closeMenu && _openMenu != 0)
        {
            Send(_openMenu, TrayConstants.CancelTrackingSelector);
        }
        if (view is null || _button == 0)
        {
            return;
        }
        var image = view.NeedsAttention && _warningImage != 0 ? _warningImage : _image;
        Send(_button, TrayConstants.SetImageSelector, image);
        Send(_button, TrayConstants.SetToolTipSelector, ObjC.String(view.Tooltip));
    }

    // Sends refresh: to the main thread unless one is pending. Called with _gate held. Clears the pending flag when the send
    // throws.
    private void PostRefresh()
    {
        if (_refreshPending || _target == 0)
        {
            return;
        }
        _refreshPending = true;
        var pool = ObjC.objc_autoreleasePoolPush();
        try
        {
            ObjC.objc_msgSend(
                _target, ObjC.Sel(TrayConstants.PerformOnMainThreadSelector), ObjC.Sel(TrayConstants.RefreshSelector), 0,
                TrayConstants.ObjCNo);
        }
        catch
        {
            _refreshPending = false;
            throw;
        }
        finally
        {
            ObjC.objc_autoreleasePoolPop(pool);
        }
    }

    // Removes the item from the menu bar and releases the objects this item retains.
    private void ReleaseNative()
    {
        if (_statusItem != 0)
        {
            Send(SystemStatusBar(), TrayConstants.RemoveStatusItemSelector, _statusItem);
            Send(_statusItem, TrayConstants.ReleaseSelector);
            _statusItem = 0;
            _button = 0;
        }
        nint target;
        lock (_gate)
        {
            target = _target;
            _target = 0;
        }
        foreach (var retained in new[] { target, _image, _warningImage })
        {
            if (retained != 0)
            {
                Send(retained, TrayConstants.ReleaseSelector);
            }
        }
        _image = 0;
        _warningImage = 0;
    }

    // Logs the first failure of each exception type at each log key.
    private void LogOnce(string logKey, Exception ex)
    {
        try
        {
            bool first;
            lock (_gate)
            {
                first = _logged.Add(logKey + TrayConstants.LogKeySeparator + ex.GetType().FullName);
            }
            if (first)
            {
                _logger.LogWarning(TrayConstants.MenubarFailedLog, ex.Message);
            }
        }
        catch (Exception)
        {
            // Ignores a failing logger.
        }
    }
}
