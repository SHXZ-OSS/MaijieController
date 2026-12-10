using System.IO;
using System.Runtime.InteropServices;

namespace MaijieController;

/// <summary>
/// WinUI 3 没有内置托盘，这里用 Shell_NotifyIcon + 隐藏 Win32 窗口自己实现。
/// </summary>
public sealed class TrayService : IDisposable
{
    private const int WmApp = 0x8000;
    private const int WmTray = WmApp + 1;
    private const int WmShowMain = WmApp + 2;
    private const int WmExitApp = WmApp + 3;
    private const int WmClose = 0x0010;
    private const int WmDestroy = 0x0002;
    private const int WmLButtonDblClk = 0x0203;
    private const int WmRButtonUp = 0x0205;
    private const int WmNull = 0x0000;

    private const uint NimAdd = 0;
    private const uint NimModify = 1;
    private const uint NimDelete = 2;

    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;

    private const uint MfString = 0x00000000;
    private const uint MfSeparator = 0x00000800;
    private const uint TpmRightButton = 0x0002;
    private const uint TpmReturnCmd = 0x0100;
    private const uint TpmNoNotify = 0x0080;

    private const int IdOpen = 1001;
    private const int IdExit = 1002;

    private const uint ImageIcon = 1;
    private const uint LrLoadFromFile = 0x00000010;
    private const uint LrDefaultSize = 0x00000040;

    private const uint WsExToolWindow = 0x00000080;

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public int cbSize;
        public uint style;
        public WndProcDelegate lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpszMenuName;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Shell_NotifyIconW(uint message, ref NotifyIconData data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WndClassEx wndClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(uint exStyle, string className, string windowName,
        uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? moduleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadIconW(IntPtr instance, IntPtr iconName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadImageW(IntPtr instance, string name, uint type,
        int cx, int cy, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr icon);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetMessageW(out Msg msg, IntPtr hWnd, uint min, uint max);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref Msg msg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessageW(ref Msg msg);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int exitCode);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string? className, string? windowName);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenuW(IntPtr menu, uint flags, IntPtr id, string text);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr menu);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenu(IntPtr menu, uint flags, int x, int y, int reserved,
        IntPtr hWnd, IntPtr rect);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    private readonly WndProcDelegate _wndProc;
    private Thread? _thread;
    private IntPtr _hwnd;
    private IntPtr _icon;
    private string _status = "迈杰中控";

    public Action<string>? Log { get; set; }

    public event Action? OpenRequested;
    public event Action? ExitRequested;

    public TrayService()
    {
        _wndProc = WindowProc;
        _thread = new Thread(TrayThread) { IsBackground = true, Name = "MaijieTray" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    private void TrayThread()
    {
        IntPtr instance = GetModuleHandleW(null);
        var wndClass = new WndClassEx
        {
            cbSize = Marshal.SizeOf<WndClassEx>(),
            lpfnWndProc = _wndProc,
            hInstance = instance,
            lpszClassName = "MaijieControllerTrayWindow"
        };
        if (RegisterClassExW(ref wndClass) == 0)
        {
            Log?.Invoke($"托盘窗口类注册失败: {Marshal.GetLastWin32Error()}");
            return;
        }

        _hwnd = CreateWindowExW(WsExToolWindow, wndClass.lpszClassName, "MaijieTray", 0,
            0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
        if (_hwnd == IntPtr.Zero)
        {
            Log?.Invoke($"托盘消息窗口创建失败: {Marshal.GetLastWin32Error()}");
            return;
        }

        _icon = LoadAppIcon();
        bool added = false;
        for (int attempt = 0; attempt < 10 && !added; attempt++)
        {
            var data = CreateIconData(_icon, NifMessage | NifIcon | NifTip);
            added = Shell_NotifyIconW(NimAdd, ref data);
            if (!added) Thread.Sleep(500);
        }
        Log?.Invoke(added ? "托盘图标已添加" : $"托盘图标添加失败: {Marshal.GetLastWin32Error()}");

        while (GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
        }

        var delete = CreateIconData(IntPtr.Zero, 0);
        Shell_NotifyIconW(NimDelete, ref delete);
        DestroyWindow(_hwnd);
        _hwnd = IntPtr.Zero;
        if (_icon != IntPtr.Zero)
        {
            DestroyIcon(_icon);
            _icon = IntPtr.Zero;
        }
    }

    private static IntPtr LoadAppIcon()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "app.ico");
            if (File.Exists(path))
            {
                var icon = LoadImageW(IntPtr.Zero, path, ImageIcon, 0, 0, LrLoadFromFile | LrDefaultSize);
                if (icon != IntPtr.Zero) return icon;
            }
        }
        catch
        {
            // 回退到系统图标
        }
        return LoadIconW(IntPtr.Zero, (IntPtr)32512);
    }

    private NotifyIconData CreateIconData(IntPtr icon, uint flags)
    {
        return new NotifyIconData
        {
            cbSize = Marshal.SizeOf<NotifyIconData>(),
            hWnd = _hwnd,
            uID = 1,
            uFlags = flags,
            uCallbackMessage = WmTray,
            hIcon = icon,
            szTip = _status,
            szInfo = "",
            szInfoTitle = "",
            uTimeoutOrVersion = 5000
        };
    }

    public void Update(string status)
    {
        _status = "迈杰中控 · " + status;
        if (_status.Length > 120) _status = _status[..120];
        if (_hwnd == IntPtr.Zero) return;
        var data = CreateIconData(IntPtr.Zero, NifTip);
        data.hIcon = IntPtr.Zero;
        Shell_NotifyIconW(NimModify, ref data);
    }

    private IntPtr WindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WmTray:
                int mouse = (int)(lParam.ToInt64() & 0xFFFF);
                if (mouse == WmLButtonDblClk)
                {
                    OpenRequested?.Invoke();
                    return IntPtr.Zero;
                }
                if (mouse == WmRButtonUp)
                {
                    ShowMenu(hWnd);
                    return IntPtr.Zero;
                }
                break;

            case WmClose:
            case WmDestroy:
                PostQuitMessage(0);
                return IntPtr.Zero;

            case WmShowMain:
                OpenRequested?.Invoke();
                return IntPtr.Zero;

            case WmExitApp:
                ExitRequested?.Invoke();
                return IntPtr.Zero;
        }
        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private void ShowMenu(IntPtr hWnd)
    {
        IntPtr menu = CreatePopupMenu();
        if (menu == IntPtr.Zero) return;
        AppendMenuW(menu, MfString, IdOpen, "打开主窗口");
        AppendMenuW(menu, MfSeparator, IntPtr.Zero, "");
        AppendMenuW(menu, MfString, IdExit, "退出");

        GetCursorPos(out var point);
        SetForegroundWindow(hWnd);
        int cmd = TrackPopupMenu(menu, TpmRightButton | TpmReturnCmd | TpmNoNotify,
            point.X, point.Y, 0, hWnd, IntPtr.Zero);
        DestroyMenu(menu);
        PostMessageW(hWnd, WmNull, IntPtr.Zero, IntPtr.Zero);

        if (cmd == IdOpen) OpenRequested?.Invoke();
        else if (cmd == IdExit) ExitRequested?.Invoke();
    }

    /// <summary>第二个实例通过托盘消息窗口把 --show / --exit 转发给已运行的实例。</summary>
    public static bool TrySendCommand(bool exit)
    {
        var hwnd = FindWindowW("MaijieControllerTrayWindow", "MaijieTray");
        if (hwnd == IntPtr.Zero) return false;
        return PostMessageW(hwnd, (uint)(exit ? WmExitApp : WmShowMain), IntPtr.Zero, IntPtr.Zero);
    }

    public void Dispose()
    {
        if (_hwnd != IntPtr.Zero)
        {
            PostMessageW(_hwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
        }
        try { _thread?.Join(1000); } catch { }
        _thread = null;
    }
}
