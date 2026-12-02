using System.Runtime.InteropServices;

namespace RedMonitor.App.Services;

/// <summary>
/// Manages a native Windows System Tray (Notification Area) icon using <c>Shell_NotifyIconW</c>
/// and <c>comctl32.dll</c> window subclassing, allowing one-click restore and context-menu actions.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private const uint WmApp = 0x8000;
    private const uint TrayCallbackMessage = WmApp + 100;
    private const uint WmLButtonUp = 0x0202;
    private const uint WmLButtonDblClk = 0x0203;
    private const uint WmRButtonUp = 0x0205;
    private const uint WmContextMenu = 0x007B;

    private const uint NimAdd = 0x00000000;
    private const uint NimModify = 0x00000001;
    private const uint NimDelete = 0x00000002;
    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;

    private const uint MfString = 0x00000000;
    private const uint MfSeparator = 0x00000800;
    private const uint TpmReturnCmd = 0x0100;
    private const uint TpmRightButton = 0x0002;

    private const int CmdOpen = 1001;
    private const int CmdToggleOverlay = 1002;
    private const int CmdCheckUpdates = 1003;
    private const int CmdExit = 1004;

    private readonly IntPtr _hwnd;
    private readonly SubclassProcDelegate _subclassProc;
    private IntPtr _iconHandle;
    private bool _disposed;

    public event EventHandler? OpenRequested;
    public event EventHandler? ToggleOverlayRequested;
    public event EventHandler? CheckUpdatesRequested;
    public event EventHandler? ExitRequested;

    public TrayIconService(IntPtr hwnd)
    {
        _hwnd = hwnd;
        _subclassProc = SubclassProc;

        SetWindowSubclass(_hwnd, _subclassProc, 1, IntPtr.Zero);

        _iconHandle = LoadApplicationIcon();
        NotifyIconData data = CreateBaseData();
        data.uFlags = NifMessage | NifIcon | NifTip;
        data.szTip = "RedMonitor";
        _ = Shell_NotifyIconW(NimAdd, ref data);
    }

    public void UpdateTooltip(string text)
    {
        if (_disposed)
        {
            return;
        }

        NotifyIconData data = CreateBaseData();
        data.uFlags = NifTip;
        data.szTip = text.Length > 127 ? text[..127] : text;
        _ = Shell_NotifyIconW(NimModify, ref data);
    }

    private IntPtr SubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass, IntPtr dwRefData)
    {
        if (uMsg == TrayCallbackMessage)
        {
            uint mouseMsg = (uint)(lParam.ToInt64() & 0xFFFF);
            if (mouseMsg is WmLButtonUp or WmLButtonDblClk)
            {
                OpenRequested?.Invoke(this, EventArgs.Empty);
            }
            else if (mouseMsg is WmRButtonUp or WmContextMenu)
            {
                ShowContextMenu();
            }
        }

        return DefSubclassProc(hWnd, uMsg, wParam, lParam);
    }

    private void ShowContextMenu()
    {
        IntPtr menu = CreatePopupMenu();
        if (menu == IntPtr.Zero)
        {
            return;
        }

        try
        {
            _ = AppendMenuW(menu, MfString, (UIntPtr)CmdOpen, "Open RedMonitor");
            _ = AppendMenuW(menu, MfString, (UIntPtr)CmdToggleOverlay, "Toggle Taskbar Speed Widget");
            _ = AppendMenuW(menu, MfString, (UIntPtr)CmdCheckUpdates, "Check for Updates");
            _ = AppendMenuW(menu, MfSeparator, UIntPtr.Zero, string.Empty);
            _ = AppendMenuW(menu, MfString, (UIntPtr)CmdExit, "Exit");

            _ = GetCursorPos(out Point pt);
            _ = SetForegroundWindow(_hwnd);
            uint cmd = TrackPopupMenuEx(menu, TpmReturnCmd | TpmRightButton, pt.X, pt.Y, _hwnd, IntPtr.Zero);

            switch ((int)cmd)
            {
                case CmdOpen:
                    OpenRequested?.Invoke(this, EventArgs.Empty);
                    break;
                case CmdToggleOverlay:
                    ToggleOverlayRequested?.Invoke(this, EventArgs.Empty);
                    break;
                case CmdCheckUpdates:
                    CheckUpdatesRequested?.Invoke(this, EventArgs.Empty);
                    break;
                case CmdExit:
                    ExitRequested?.Invoke(this, EventArgs.Empty);
                    break;
            }
        }
        finally
        {
            _ = DestroyMenu(menu);
        }
    }

    private NotifyIconData CreateBaseData() => new()
    {
        cbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
        hWnd = _hwnd,
        uID = 1,
        uCallbackMessage = TrayCallbackMessage,
        hIcon = _iconHandle,
        szTip = string.Empty
    };

    private static IntPtr LoadApplicationIcon()
    {
        string? exePath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(exePath))
        {
            IntPtr extracted = ExtractIconW(IntPtr.Zero, exePath, 0);
            if (extracted != IntPtr.Zero && extracted != new IntPtr(1))
            {
                return extracted;
            }
        }

        return LoadIconW(IntPtr.Zero, new IntPtr(32512)); // IDI_APPLICATION
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        NotifyIconData data = CreateBaseData();
        _ = Shell_NotifyIconW(NimDelete, ref data);
        _ = RemoveWindowSubclass(_hwnd, _subclassProc, 1);

        if (_iconHandle != IntPtr.Zero)
        {
            _ = DestroyIcon(_iconHandle);
            _iconHandle = IntPtr.Zero;
        }
    }

    private delegate IntPtr SubclassProcDelegate(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass, IntPtr dwRefData);

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NotifyIconData lpData);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr ExtractIconW(IntPtr hInst, string pszExeFileName, uint nIconIndex);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string lpNewItem);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out Point lpPoint);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(IntPtr hWnd, SubclassProcDelegate pfnSubclass, UIntPtr uIdSubclass, IntPtr dwRefData);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveWindowSubclass(IntPtr hWnd, SubclassProcDelegate pfnSubclass, UIntPtr uIdSubclass);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern IntPtr DefSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);
}
