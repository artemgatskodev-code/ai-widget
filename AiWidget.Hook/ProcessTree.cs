using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace AiWidget.Hook;

/// <summary>
/// The hook's parent-process chain (nearest first), so the widget can find the terminal / editor window
/// that hosts the session. Windows: one Toolhelp snapshot. macOS: proc_pidinfo per ancestor (no child processes).
/// </summary>
internal static class ProcessTree
{
    public static int[] Ancestors(int maxDepth = 12)
    {
        if (OperatingSystem.IsWindows()) return Windows.Ancestors(maxDepth);
        if (OperatingSystem.IsMacOS()) return Mac.Ancestors(maxDepth);
        return [];
    }

    [SupportedOSPlatform("windows")]
    private static class Windows
    {
        // Stop before these: they own unrelated windows (desktop, Explorer) or are system processes.
        private static readonly HashSet<string> StopAt = new(StringComparer.OrdinalIgnoreCase)
        {
            "explorer.exe", "svchost.exe", "services.exe", "wininit.exe", "winlogon.exe", "System",
        };

        public static int[] Ancestors(int maxDepth)
        {
            var parents = new Dictionary<int, (int Parent, string Name)>();
            var snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
            if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return [];
            try
            {
                var e = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
                if (!Process32FirstW(snap, ref e)) return [];
                do parents[(int)e.th32ProcessID] = ((int)e.th32ParentProcessID, e.szExeFile);
                while (Process32NextW(snap, ref e));
            }
            finally
            {
                CloseHandle(snap);
            }

            var result = new List<int>();
            var pid = Environment.ProcessId;
            var seen = new HashSet<int>();
            while (result.Count < maxDepth && parents.TryGetValue(pid, out var info) && seen.Add(pid))
            {
                var parent = info.Parent;
                if (!parents.TryGetValue(parent, out var pinfo) || StopAt.Contains(pinfo.Name)) break;
                result.Add(parent);
                pid = parent;
            }
            return result.ToArray();
        }

        private const uint TH32CS_SNAPPROCESS = 0x00000002;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PROCESSENTRY32W
        {
            public uint dwSize;
            public uint cntUsage;
            public uint th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID;
            public uint cntThreads;
            public uint th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szExeFile;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern bool Process32FirstW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern bool Process32NextW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr hObject);
    }

    [SupportedOSPlatform("macos")]
    private static class Mac
    {
        // launchd (pid 1) owns every app; loginwindow owns the session. Neither hosts a session window.
        private static readonly HashSet<string> StopAt = new(StringComparer.OrdinalIgnoreCase) { "launchd", "loginwindow" };

        public static int[] Ancestors(int maxDepth)
        {
            var result = new List<int>();
            var pid = Environment.ProcessId;
            var seen = new HashSet<int>();
            while (result.Count < maxDepth && seen.Add(pid) && Info(pid) is { } me)
            {
                var parent = me.Parent;
                if (parent <= 1 || Info(parent) is not { } p || StopAt.Contains(p.Name)) break;
                result.Add(parent);
                pid = parent;
            }
            return result.ToArray();
        }

        // struct proc_bsdinfo (sys/proc_info.h): pbi_ppid at 16, pbi_comm[17] at 48, pbi_name[33] at 65; 136 bytes.
        private const int PROC_PIDTBSDINFO = 3;
        private const int BsdInfoSize = 136;

        private static (int Parent, string Name)? Info(int pid)
        {
            var buf = new byte[BsdInfoSize];
            if (proc_pidinfo(pid, PROC_PIDTBSDINFO, 0, buf, buf.Length) < BsdInfoSize) return null;
            var parent = BitConverter.ToInt32(buf, 16);
            var name = CString(buf, 65, 33);
            if (name.Length == 0) name = CString(buf, 48, 17);
            return (parent, name);
        }

        private static string CString(byte[] buf, int offset, int max)
        {
            var len = Array.IndexOf(buf, (byte)0, offset, max) is var z and >= 0 ? z - offset : max;
            return Encoding.UTF8.GetString(buf, offset, len);
        }

        [DllImport("/usr/lib/libSystem.dylib")]
        private static extern int proc_pidinfo(int pid, int flavor, ulong arg, byte[] buffer, int buffersize);
    }
}
