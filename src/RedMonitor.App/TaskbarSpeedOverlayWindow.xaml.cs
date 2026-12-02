using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using RedMonitor.Core.Services;
using Windows.Graphics;
using WinRT.Interop;

namespace RedMonitor.App;

/// <summary>
/// Compact always-on-top floating widget anchored at the bottom-right corner near the Windows taskbar,
/// displaying live download and upload speeds.
/// </summary>
public sealed partial class TaskbarSpeedOverlayWindow : Window
{
    private const int OverlayWidth = 210;
    private const int OverlayHeight = 36;

    public event EventHandler? OpenMainWindowRequested;

    public TaskbarSpeedOverlayWindow()
    {
        InitializeComponent();

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = true;
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.SetBorderAndTitleBar(false, false);
        }

        ApplyToolWindowStyle();
        PositionNearTaskbarRight();
    }

    private void ApplyToolWindowStyle()
    {
        const int gwlExStyle = -20;
        const nint wsExToolWindow = 0x00000080;
        const nint wsExAppWindow = 0x00040000;

        IntPtr hwnd = WindowNative.GetWindowHandle(this);
        nint style = GetWindowLongPtrW(hwnd, gwlExStyle);
        style = (style | wsExToolWindow) & ~wsExAppWindow;
        _ = SetWindowLongPtrW(hwnd, gwlExStyle, style);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", ExactSpelling = true)]
    private static extern nint GetWindowLongPtrW(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", ExactSpelling = true)]
    private static extern nint SetWindowLongPtrW(IntPtr hWnd, int nIndex, nint dwNewLong);

    public void PositionNearTaskbarRight()
    {
        DisplayArea display = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
        RectInt32 work = display.WorkArea;
        int x = work.X + work.Width - OverlayWidth - 12;
        int y = work.Y + work.Height - OverlayHeight - 8;
        AppWindow.MoveAndResize(new RectInt32(x, y, OverlayWidth, OverlayHeight));
    }

    public void UpdateSpeeds(double downloadBytesPerSec, double uploadBytesPerSec)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            DownText.Text = $"↓ {ByteFormatter.FormatSpeed(downloadBytesPerSec)}";
            UpText.Text = $"↑ {ByteFormatter.FormatSpeed(uploadBytesPerSec)}";
        });
    }

    public void SetTheme(ElementTheme theme)
    {
        DispatcherQueue.TryEnqueue(() => RootBorder.RequestedTheme = theme);
    }

    private void RootBorder_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        OpenMainWindowRequested?.Invoke(this, EventArgs.Empty);
    }
}
