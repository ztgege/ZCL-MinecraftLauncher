using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ZCL.Services;

/// <summary>
/// Win32 托盘图标（P/Invoke Shell_NotifyIconW），避免引入 WinForms SDK 与 WPF 类型冲突
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private const int NIF_ICON = 0x2;
    private const int NIF_MESSAGE = 0x1;
    private const int NIF_TIP = 0x4;
    private const int NIM_ADD = 0;
    private const int NIM_MODIFY = 1;
    private const int NIM_DELETE = 2;
    private const int WM_USER = 0x400;
    private const int WM_TRAYICON = WM_USER + 100;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_LBUTTONDBLCLK = 0x0203;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public int uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public int dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIconW(int dwMessage, ref NOTIFYICONDATAW lpData);
    [DllImport("user32.dll")] private static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr hIcon);

    private IntPtr _hWnd;
    private HwndSource? _source;
    private IntPtr _hIcon;
    private bool _installed;
    private Action? _onShow;
    private Action? _onMenu;
    private Action? _onQuit;

    public TrayIcon(Action? onShow = null, Action? onMenu = null, Action? onQuit = null)
    {
        _onShow = onShow;
        _onMenu = onMenu;
        _onQuit = onQuit;
    }

    public bool Install(string tip)
    {
        if (_installed) return true;
        try
        {
            var parameters = new HwndSourceParameters("ZCL Tray")
            {
                Height = 1, Width = 1,
                WindowStyle = 0,
            };
            _source = new HwndSource(parameters);
            _source.AddHook(WndProc);
            _hWnd = _source.Handle;

            _hIcon = LoadIconW(IntPtr.Zero, (IntPtr)32512); // IDI_APPLICATION 兜底图标
            if (_hIcon == IntPtr.Zero) return false;

            var nid = new NOTIFYICONDATAW
            {
                cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(),
                hWnd = _hWnd,
                uID = 1,
                uFlags = NIF_ICON | NIF_MESSAGE | NIF_TIP,
                uCallbackMessage = WM_TRAYICON,
                hIcon = _hIcon,
                szTip = tip.Length > 63 ? tip[..63] : tip,
                uVersion = 4,
            };
            if (!Shell_NotifyIconW(NIM_ADD, ref nid)) return false;
            _installed = true;
            return true;
        }
        catch { return false; }
    }

    public void UpdateTooltip(string tip)
    {
        if (!_installed) return;
        try
        {
            var nid = new NOTIFYICONDATAW
            {
                cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(),
                hWnd = _hWnd, uID = 1, uFlags = NIF_TIP,
                szTip = tip.Length > 63 ? tip[..63] : tip,
            };
            Shell_NotifyIconW(NIM_MODIFY, ref nid);
        }
        catch { }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_TRAYICON)
        {
            var ev = (int)lParam;
            if (ev == WM_LBUTTONDBLCLK) _source?.Dispatcher.BeginInvoke(() => _onShow?.Invoke());
            else if (ev == WM_LBUTTONUP || ev == WM_RBUTTONUP) _source?.Dispatcher.BeginInvoke(() => _onMenu?.Invoke());
            handled = true;
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_installed)
        {
            try
            {
                var nid = new NOTIFYICONDATAW { cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(), hWnd = _hWnd, uID = 1 };
                Shell_NotifyIconW(NIM_DELETE, ref nid);
            }
            catch { }
            _installed = false;
        }
        if (_hIcon != IntPtr.Zero) { try { DestroyIcon(_hIcon); } catch { } _hIcon = IntPtr.Zero; }
        _source?.Dispose();
        _source = null;
    }
}

/// <summary>开机自启：写 HKCU\Software\Microsoft\Windows\CurrentVersion\Run</summary>
public static class AutoStartService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "ZCL Launcher";

    public static bool IsEnabled
    {
        get
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey);
            if (key == null) return false;
            return key.GetValue(ValueName) is string;
        }
    }

    public static void SetEnabled(bool enabled)
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey);
        if (key == null) return;
        if (enabled)
        {
            var exe = Process.GetCurrentProcess().MainModule?.FileName ?? "";
            if (!string.IsNullOrEmpty(exe)) key.SetValue(ValueName, $"\"{exe}\"");
        }
        else
        {
            try { key.DeleteValue(ValueName, false); } catch { }
        }
    }
}
