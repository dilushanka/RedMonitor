using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using RedMonitor.Core.Services;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;

namespace RedMonitor.App;

/// <summary>
/// Compact always-on-top floating widget displaying live download and upload speeds.
/// Supports locking/unlocking position and dragging anywhere on screen when unlocked.
/// </summary>
public sealed partial class TaskbarSpeedOverlayWindow : Window
{
    private const int OverlayWidth = 246;
    private const int OverlayHeight = 38;
    private static readonly SolidColorBrush LockedBorderBrush = new(Color.FromArgb(60, 128, 128, 128));
    private static readonly SolidColorBrush UnlockedBorderBrush = new(Color.FromArgb(200, 14, 165, 233));

    private bool _isLocked = true;
    private bool _isDragging;
    private bool _dragMoved;
    private NativePoint _dragStartCursor;
    private PointInt32 _dragStartWindowPos;
    private readonly DispatcherTimer _previewTimer;
    private DateTime _previewUntil = DateTime.MinValue;
    private double _lastDownloadBps;
    private double _lastUploadBps;

    public event EventHandler? OpenMainWindowRequested;

    public TaskbarSpeedOverlayWindow()
    {
        InitializeComponent();

        _previewTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _previewTimer.Tick += (_, _) =>
        {
            if (DateTime.UtcNow < _previewUntil)
            {
                return;
            }

            _previewTimer.Stop();
            UpdateSpeeds(_lastDownloadBps, _lastUploadBps);
        };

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
        UpdateLockVisuals();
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

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", ExactSpelling = true)]
    private static extern nint GetWindowLongPtrW(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", ExactSpelling = true)]
    private static extern nint SetWindowLongPtrW(IntPtr hWnd, int nIndex, nint dwNewLong);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool GetCursorPos(out NativePoint lpPoint);

    public void ApplySavedOrDefaultPosition()
    {
        if (App.Session.SpeedOverlayX is int x && App.Session.SpeedOverlayY is int y)
        {
            AppWindow.MoveAndResize(new RectInt32(x, y, OverlayWidth, OverlayHeight));
            return;
        }

        PositionNearTaskbarRight();
    }

    public void PositionNearTaskbarRight()
    {
        DisplayArea display = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
        RectInt32 work = display.WorkArea;
        int x = work.X + work.Width - OverlayWidth - 12;
        int y = work.Y + work.Height - OverlayHeight - 8;
        AppWindow.MoveAndResize(new RectInt32(x, y, OverlayWidth, OverlayHeight));
    }

    public void SetLocked(bool locked)
    {
        _isLocked = locked;
        if (_isLocked)
        {
            _isDragging = false;
        }

        DispatcherQueue.TryEnqueue(UpdateLockVisuals);
    }

    private void UpdateLockVisuals()
    {
        LockIcon.Glyph = _isLocked ? "\uE72E" : "\uE785";
        LockIcon.Foreground = _isLocked
            ? (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
            : (Brush)Application.Current.Resources["RedMonitorDownloadBrush"];
        RootBorder.BorderBrush = _isLocked ? LockedBorderBrush : UnlockedBorderBrush;

        ToolTipService.SetToolTip(
            LockButton,
            _isLocked
                ? "Position locked (click to unlock and drag)"
                : "Unlocked — drag widget anywhere (click to lock)");
        LockMenuItem.Text = _isLocked ? "Unlock Position (Drag to move)" : "Lock Position";
    }

    public void UpdateSpeeds(double downloadBytesPerSec, double uploadBytesPerSec)
    {
        _lastDownloadBps = downloadBytesPerSec;
        _lastUploadBps = uploadBytesPerSec;
        bool masked = App.Session.HideNetworkSpeeds && DateTime.UtcNow >= _previewUntil;

        DispatcherQueue.TryEnqueue(() =>
        {
            DownText.Text = masked ? "↓ •••" : $"↓ {ByteFormatter.FormatSpeed(downloadBytesPerSec)}";
            UpText.Text = masked ? "↑ •••" : $"↑ {ByteFormatter.FormatSpeed(uploadBytesPerSec)}";
        });
    }

    public void SetTheme(ElementTheme theme)
    {
        DispatcherQueue.TryEnqueue(() => RootBorder.RequestedTheme = theme);
    }

    private void LockButton_Click(object sender, RoutedEventArgs e)
    {
        App.Session.SetSpeedOverlayLocked(!_isLocked);
    }

    private void LockMenuItem_Click(object sender, RoutedEventArgs e)
    {
        App.Session.SetSpeedOverlayLocked(!_isLocked);
    }

    private void ResetPositionMenuItem_Click(object sender, RoutedEventArgs e)
    {
        App.Session.ResetSpeedOverlayPosition();
    }

    private void OpenMenuItem_Click(object sender, RoutedEventArgs e)
    {
        OpenMainWindowRequested?.Invoke(this, EventArgs.Empty);
    }

    private void HideMenuItem_Click(object sender, RoutedEventArgs e)
    {
        App.Session.SetTaskbarSpeedOverlay(false);
    }

    private void OverlayContextMenu_Opening(object sender, object e)
    {
        HideSpeedsMenuItem.Text = App.Session.HideNetworkSpeeds
            ? "Show Network Speeds"
            : "Hide Network Speeds";
        PreviewSpeedsMenuItem.IsEnabled = App.Session.HideNetworkSpeeds;
    }

    private void PreviewSpeedsMenuItem_Click(object sender, RoutedEventArgs e)
    {
        _previewUntil = DateTime.UtcNow.AddSeconds(10);
        _previewTimer.Start();
        UpdateSpeeds(_lastDownloadBps, _lastUploadBps);
    }

    private void HideSpeedsMenuItem_Click(object sender, RoutedEventArgs e)
    {
        App.Session.SetHideNetworkSpeeds(!App.Session.HideNetworkSpeeds);
        UpdateSpeeds(_lastDownloadBps, _lastUploadBps);
    }

    private void RootBorder_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        PointerPoint point = e.GetCurrentPoint(RootBorder);
        if (!point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (_isLocked)
        {
            OpenMainWindowRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (GetCursorPos(out _dragStartCursor))
        {
            _dragStartWindowPos = AppWindow.Position;
            _isDragging = true;
            _dragMoved = false;
            RootBorder.CapturePointer(e.Pointer);
            e.Handled = true;
        }
    }

    private void RootBorder_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDragging || _isLocked)
        {
            return;
        }

        if (GetCursorPos(out NativePoint currentCursor))
        {
            int dx = currentCursor.X - _dragStartCursor.X;
            int dy = currentCursor.Y - _dragStartCursor.Y;
            if (Math.Abs(dx) > 2 || Math.Abs(dy) > 2)
            {
                _dragMoved = true;
            }

            AppWindow.Move(new PointInt32(_dragStartWindowPos.X + dx, _dragStartWindowPos.Y + dy));
            e.Handled = true;
        }
    }

    private void RootBorder_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDragging)
        {
            return;
        }

        FinishDrag(e.Pointer);
        if (!_dragMoved)
        {
            OpenMainWindowRequested?.Invoke(this, EventArgs.Empty);
        }

        e.Handled = true;
    }

    private void RootBorder_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (_isDragging)
        {
            FinishDrag(null);
        }
    }

    private void FinishDrag(Pointer? pointer)
    {
        _isDragging = false;
        if (pointer is not null)
        {
            RootBorder.ReleasePointerCapture(pointer);
        }

        if (_dragMoved)
        {
            PointInt32 pos = AppWindow.Position;
            App.Session.SaveSpeedOverlayPosition(pos.X, pos.Y);
        }
    }
}
