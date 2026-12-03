using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AiWidget.Platform.MacOS;

/// <summary>Minimal Objective-C runtime calls for the few AppKit APIs the widget needs on macOS.</summary>
[SupportedOSPlatform("macos")]
internal static class ObjC
{
    private const string Lib = "/usr/lib/libobjc.A.dylib";

    [DllImport(Lib)] private static extern IntPtr objc_getClass(string name);
    [DllImport(Lib)] private static extern IntPtr sel_registerName(string name);

    [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern IntPtr Msg(IntPtr receiver, IntPtr sel);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern IntPtr Msg(IntPtr receiver, IntPtr sel, IntPtr arg);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern IntPtr MsgInt(IntPtr receiver, IntPtr sel, int arg);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern IntPtr MsgULong(IntPtr receiver, IntPtr sel, ulong arg);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern long MsgLong(IntPtr receiver, IntPtr sel);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern ulong MsgRetULong(IntPtr receiver, IntPtr sel);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern int MsgRetInt(IntPtr receiver, IntPtr sel);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool MsgBoolULong(IntPtr receiver, IntPtr sel, ulong arg);

    public static IntPtr Class(string name) => objc_getClass(name);
    public static IntPtr Sel(string name) => sel_registerName(name);

    public static IntPtr Send(IntPtr receiver, string sel) => receiver == IntPtr.Zero ? IntPtr.Zero : Msg(receiver, Sel(sel));
    public static IntPtr Send(IntPtr receiver, string sel, IntPtr arg) => receiver == IntPtr.Zero ? IntPtr.Zero : Msg(receiver, Sel(sel), arg);
    public static IntPtr SendInt(IntPtr receiver, string sel, int arg) => receiver == IntPtr.Zero ? IntPtr.Zero : MsgInt(receiver, Sel(sel), arg);
    public static void SendULong(IntPtr receiver, string sel, ulong arg) { if (receiver != IntPtr.Zero) MsgULong(receiver, Sel(sel), arg); }
    public static bool SendBool(IntPtr receiver, string sel, ulong arg) => receiver != IntPtr.Zero && MsgBoolULong(receiver, Sel(sel), arg);
    public static long GetLong(IntPtr receiver, string sel) => receiver == IntPtr.Zero ? 0 : MsgLong(receiver, Sel(sel));
    public static ulong GetULong(IntPtr receiver, string sel) => receiver == IntPtr.Zero ? 0 : MsgRetULong(receiver, Sel(sel));
    public static int GetInt(IntPtr receiver, string sel) => receiver == IntPtr.Zero ? 0 : MsgRetInt(receiver, Sel(sel));

    /// <summary>A temporary NSString (autoreleased).</summary>
    public static IntPtr NSString(string s)
    {
        var utf8 = Marshal.StringToCoTaskMemUTF8(s);
        try { return Msg(Class("NSString"), Sel("stringWithUTF8String:"), utf8); }
        finally { Marshal.FreeCoTaskMem(utf8); }
    }

    public static string? ToStr(IntPtr nsString) =>
        nsString == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(Send(nsString, "UTF8String"));

    // ---- NSWorkspace / NSRunningApplication ----

    private const ulong NSApplicationActivateAllWindows = 1 << 0;
    private const long NSApplicationActivationPolicyRegular = 0;

    /// <summary>The app that owns the menu bar (the one the user is working in).</summary>
    public static int FrontmostPid()
    {
        var ws = Send(Class("NSWorkspace"), "sharedWorkspace");
        return GetInt(Send(ws, "frontmostApplication"), "processIdentifier");
    }

    /// <summary>The running app for this pid, or zero when the process is not an app (shell, helper, daemon).</summary>
    public static IntPtr AppForPid(int pid) =>
        SendInt(Class("NSRunningApplication"), "runningApplicationWithProcessIdentifier:", pid);

    /// <summary>A regular app with a Dock icon and windows (not an agent / background helper).</summary>
    public static bool IsRegularApp(IntPtr app) =>
        app != IntPtr.Zero && GetLong(app, "activationPolicy") == NSApplicationActivationPolicyRegular;

    public static string? BundleId(IntPtr app) => ToStr(Send(app, "bundleIdentifier"));

    public static string? BundlePath(IntPtr app) => ToStr(Send(Send(app, "bundleURL"), "path"));

    public static int Pid(IntPtr app) => GetInt(app, "processIdentifier");

    /// <summary>First running app with this bundle id, or zero.</summary>
    public static IntPtr AppForBundleId(string bundleId)
    {
        var list = Send(Class("NSRunningApplication"), "runningApplicationsWithBundleIdentifier:", NSString(bundleId));
        return Send(list, "firstObject");
    }

    public static bool Activate(IntPtr app) => SendBool(app, "activateWithOptions:", NSApplicationActivateAllWindows);

    // ---- NSWindow ----

    public const ulong CollectionCanJoinAllSpaces = 1 << 0;
    public const ulong CollectionStationary = 1 << 4;
    public const ulong CollectionIgnoresCycle = 1 << 6;
    public const ulong CollectionFullScreenAuxiliary = 1 << 8;

    public static void SetCollectionBehavior(IntPtr nsWindow, ulong behavior) =>
        SendULong(nsWindow, "setCollectionBehavior:", behavior);

    /// <summary>NSWindowSharingNone (0) keeps the window out of screenshots, recordings and screen sharing; ReadOnly (1) is the default.</summary>
    public static void SetSharingType(IntPtr nsWindow, bool shared) =>
        SendULong(nsWindow, "setSharingType:", shared ? 1UL : 0UL);
}
