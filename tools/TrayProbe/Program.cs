using System.Runtime.InteropServices;
using System.Text;

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
struct NID
{
    public uint cbSize;
    public IntPtr hWnd;
    public uint uID;
    public uint uFlags;
    public uint uCallbackMessage;
    public IntPtr hIcon;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
    public uint dwState;
    public uint dwStateMask;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
    public uint uVersion;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
    public uint dwInfoFlags;
    public Guid guidItem;
    public IntPtr hBalloonIcon;
}

static class Probe
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool Shell_NotifyIconW(uint message, ref NID data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr FindWindowW(string? cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern ushort RegisterClassW(ref WNDCLASS cls);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateWindowExW(uint ex, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr DefWindowProcW(IntPtr hwnd, uint msg, IntPtr wparam, IntPtr lparam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr LoadIconW(IntPtr inst, IntPtr name);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandleW(string? name);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool UnregisterClassW(string cls, IntPtr inst);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool GetTokenInformation(IntPtr token, int infoClass, IntPtr info, int length, out int returnLength);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool ConvertSidToStringSidW(IntPtr sid, out IntPtr stringSid);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int processId);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr mem);
    delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wparam, IntPtr lparam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WNDCLASS
    {
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? menu;
        public string className;
    }

    static readonly WndProc Callback = (h, m, w, l) => DefWindowProcW(h, m, w, l);

    public static void Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        var logPath = @"E:\projects\ai_workspace\.tmp\tray-probe.log";
        File.WriteAllText(logPath, string.Empty);
        void Log(string value)
        {
            Console.WriteLine(value);
            File.AppendAllText(logPath, value + Environment.NewLine);
        }

        Log($"PID={Environment.ProcessId}; session={System.Diagnostics.Process.GetCurrentProcess().SessionId}; " +
            $"tray=0x{FindWindowW("Shell_TrayWnd", null).ToInt64():X}; size={Marshal.SizeOf<NID>()}; user={Environment.UserName}");
        Log("our integrity=" + GetIntegrity(GetCurrentProcess()));
        foreach (var explorer in System.Diagnostics.Process.GetProcessesByName("explorer"))
        {
            var handle = OpenProcess(0x1000, false, explorer.Id);
            Log($"explorer pid={explorer.Id} handle=0x{handle.ToInt64():X} integrity={GetIntegrity(handle)} error={Marshal.GetLastWin32Error()}");
        }
        var hInstance = GetModuleHandleW(null);
        var cls = new WNDCLASS
        {
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(Callback),
            hInstance = hInstance,
            className = "EchoClipProbeClass",
            hIcon = LoadIconW(IntPtr.Zero, (IntPtr)32512),
        };
        Log("register=" + RegisterClassW(ref cls));
        var hwnd = CreateWindowExW(0, cls.className, "EchoClip probe", 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, hInstance, IntPtr.Zero);
        Log($"hwnd=0x{hwnd.ToInt64():X} err={Marshal.GetLastPInvokeError()}");
        var data = new NID
        {
            cbSize = (uint)Marshal.SizeOf<NID>(),
            hWnd = hwnd,
            uID = 77,
            uFlags = 1 | 2 | 4,
            uCallbackMessage = 0x8000 + 77,
            hIcon = cls.hIcon,
            szTip = "EchoClip probe",
            szInfo = "",
            szInfoTitle = "",
        };
        var add = Shell_NotifyIconW(0, ref data);
        Log("add=" + add + $" err={Marshal.GetLastPInvokeError()}");
        var version = data;
        version.uVersion = 4;
        Log("version=" + Shell_NotifyIconW(4, ref version) + $" err={Marshal.GetLastPInvokeError()}");
        Thread.Sleep(200);
        Log("delete=" + Shell_NotifyIconW(2, ref data) + $" err={Marshal.GetLastPInvokeError()}");
        DestroyWindow(hwnd);
        UnregisterClassW(cls.className, hInstance);
    }

    static string GetIntegrity(IntPtr process)
    {
        if (!OpenProcessToken(process, 8, out var token))
        {
            return "OpenProcessToken failed " + Marshal.GetLastWin32Error();
        }
        try
        {
            GetTokenInformation(token, 25, IntPtr.Zero, 0, out var length);
            if (length == 0)
            {
                return "GetTokenInformation length failed " + Marshal.GetLastWin32Error();
            }
            var buffer = Marshal.AllocHGlobal(length);
            try
            {
                if (!GetTokenInformation(token, 25, buffer, length, out _))
                {
                    return "GetTokenInformation failed " + Marshal.GetLastWin32Error();
                }
                var sid = Marshal.ReadIntPtr(buffer);
                if (!ConvertSidToStringSidW(sid, out var sidText))
                {
                    return "ConvertSidToStringSid failed " + Marshal.GetLastWin32Error();
                }
                try
                {
                    return Marshal.PtrToStringUni(sidText) ?? "?";
                }
                finally
                {
                    LocalFree(sidText);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        finally
        {
            // Token handles are closed by the short-lived probe process.
        }
    }
}
