using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace CalendarPadding.Tray.Mac;

[StructLayout(LayoutKind.Sequential)]
internal struct CGSize
{
    public double Width;
    public double Height;
}

// The Objective-C runtime and the AppKit, CoreGraphics and CoreFoundation calls the menu bar item uses.
[SupportedOSPlatform("macos")]
internal static unsafe partial class ObjC
{
    // Set only on the main thread.
    private static nint s_appKit;

    [LibraryImport(TrayConstants.ObjCLibrary, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint objc_getClass(string name);

    [LibraryImport(TrayConstants.ObjCLibrary, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint sel_registerName(string name);

    [LibraryImport(TrayConstants.ObjCLibrary, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint objc_allocateClassPair(nint superclass, string name, nuint extraBytes);

    [LibraryImport(TrayConstants.ObjCLibrary)]
    public static partial void objc_registerClassPair(nint cls);

    [LibraryImport(TrayConstants.ObjCLibrary, StringMarshalling = StringMarshalling.Utf8)]
    public static partial byte class_addMethod(nint cls, nint selector, nint implementation, string types);

    [LibraryImport(TrayConstants.ObjCLibrary)]
    public static partial nint objc_autoreleasePoolPush();

    [LibraryImport(TrayConstants.ObjCLibrary)]
    public static partial void objc_autoreleasePoolPop(nint pool);

    [LibraryImport(TrayConstants.ObjCLibrary, EntryPoint = TrayConstants.MsgSendEntryPoint)]
    public static partial nint objc_msgSend(nint receiver, nint selector);

    [LibraryImport(TrayConstants.ObjCLibrary, EntryPoint = TrayConstants.MsgSendEntryPoint)]
    public static partial nint objc_msgSend(nint receiver, nint selector, nint arg);

    [LibraryImport(TrayConstants.ObjCLibrary, EntryPoint = TrayConstants.MsgSendEntryPoint)]
    public static partial nint objc_msgSend(nint receiver, nint selector, nint arg1, nint arg2);

    [LibraryImport(TrayConstants.ObjCLibrary, EntryPoint = TrayConstants.MsgSendEntryPoint)]
    public static partial nint objc_msgSend(nint receiver, nint selector, nint arg1, nint arg2, nint arg3);

    [LibraryImport(TrayConstants.ObjCLibrary, EntryPoint = TrayConstants.MsgSendEntryPoint)]
    public static partial nint objc_msgSend(nint receiver, nint selector, long arg);

    [LibraryImport(TrayConstants.ObjCLibrary, EntryPoint = TrayConstants.MsgSendEntryPoint)]
    public static partial nint objc_msgSend(nint receiver, nint selector, double arg);

    [LibraryImport(TrayConstants.ObjCLibrary, EntryPoint = TrayConstants.MsgSendEntryPoint)]
    public static partial void objc_msgSend(nint receiver, nint selector, byte arg);

    [LibraryImport(TrayConstants.ObjCLibrary, EntryPoint = TrayConstants.MsgSendEntryPoint)]
    public static partial void objc_msgSend(nint receiver, nint selector, CGSize arg);

    // nextEventMatchingMask:untilDate:inMode:dequeue:
    [LibraryImport(TrayConstants.ObjCLibrary, EntryPoint = TrayConstants.MsgSendEntryPoint)]
    public static partial nint objc_msgSend(nint receiver, nint selector, ulong mask, nint date, nint mode, byte dequeue);

    [LibraryImport(TrayConstants.SystemLibrary)]
    public static partial int pthread_main_np();

    [LibraryImport(TrayConstants.CoreGraphicsLibrary)]
    public static partial nint CGSessionCopyCurrentDictionary();

    [LibraryImport(TrayConstants.CoreFoundationLibrary)]
    public static partial void CFRelease(nint value);

    // Loads AppKit, which registers its classes with the runtime.
    public static void LoadAppKit()
    {
        if (s_appKit == 0)
        {
            s_appKit = NativeLibrary.Load(TrayConstants.AppKitLibrary);
        }
    }

    public static nint Class(string name) => objc_getClass(name);

    public static nint Sel(string name) => sel_registerName(name);

    // Returns an autoreleased NSString with value.
    public static nint String(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        var allocated = objc_msgSend(Class(TrayConstants.NSStringClass), Sel(TrayConstants.AllocSelector));
        fixed (byte* text = bytes)
        {
            var created = objc_msgSend(
                allocated, Sel(TrayConstants.InitWithBytesSelector), (nint)text, (nint)bytes.Length,
                TrayConstants.Utf8StringEncoding);
            return objc_msgSend(created, Sel(TrayConstants.AutoreleaseSelector));
        }
    }

    // Returns an autoreleased NSData with a copy of bytes.
    public static nint Data(ReadOnlySpan<byte> bytes)
    {
        fixed (byte* data = bytes)
        {
            return objc_msgSend(
                Class(TrayConstants.NSDataClass), Sel(TrayConstants.DataWithBytesSelector), (nint)data, (nint)bytes.Length);
        }
    }
}

[SupportedOSPlatform("macos")]
internal static class MacSession
{
    // True when this process runs in a window server session.
    public static bool HasDesktop()
    {
        try
        {
            var session = ObjC.CGSessionCopyCurrentDictionary();
            if (session == 0)
            {
                return false;
            }
            ObjC.CFRelease(session);
            return true;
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
}
