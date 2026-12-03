using System.Runtime.InteropServices;

/// <summary>Parent-process chain via a Toolhelp snapshot (fast, no WMI).</summary>
static class ProcessTree
{
    // Stop before these: they own unrelated windows (desktop, Explorer) or are system processes.
    private static readonly HashSet<string> StopAt = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer.exe", "svchost.exe", "services.exe", "wininit.exe", "winlogon.exe", "System",
    };

    public static int[] Ancestors(int maxDepth = 12)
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
