using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using RedMonitor.Core.Services;
using Windows.Foundation;
using Windows.UI;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace RedMonitor.App.Controls;

public sealed partial class TrafficStatsBarControl : UserControl
{
    private static readonly SolidColorBrush TrackBrush = new(Color.FromArgb(45, 128, 128, 128));
    private static readonly SolidColorBrush DownBrush = new(Color.FromArgb(255, 14, 165, 233));
    private static readonly SolidColorBrush UpBrush = new(Color.FromArgb(255, 225, 29, 72));

    private double _lastWanDown;
    private double _lastWanUp;
    private double _lastLanDown;
    private double _lastLanUp;
    private double _lastBarTrackWidth;

    public TrafficStatsBarControl()
    {
        InitializeComponent();
        DrawArcGauge(0, 0);
    }

    public void Update(
        double windowDownBytes,
        double windowUpBytes,
        double liveDownBytesPerSec,
        double liveUpBytesPerSec,
        double wanDownBytes,
        double wanUpBytes,
        double lanDownBytes,
        double lanUpBytes,
        bool maskLiveSpeeds = false)
    {
        double totalBytes = Math.Max(0, windowDownBytes) + Math.Max(0, windowUpBytes);

        WindowDownText.Text = ByteFormatter.FormatBytes((ulong)Math.Max(0, windowDownBytes));
        LiveDownText.Text = maskLiveSpeeds ? "•••" : ByteFormatter.FormatSpeed(liveDownBytesPerSec);
        WindowUpText.Text = ByteFormatter.FormatBytes((ulong)Math.Max(0, windowUpBytes));
        LiveUpText.Text = maskLiveSpeeds ? "•••" : ByteFormatter.FormatSpeed(liveUpBytesPerSec);
        WindowTotalText.Text = ByteFormatter.FormatBytes((ulong)totalBytes);

        DrawArcGauge(windowDownBytes, windowUpBytes);

        _lastWanDown = Math.Max(0, wanDownBytes);
        _lastWanUp = Math.Max(0, wanUpBytes);
        _lastLanDown = Math.Max(0, lanDownBytes);
        _lastLanUp = Math.Max(0, lanUpBytes);

        WanTotalText.Text = ByteFormatter.FormatBytes((ulong)(_lastWanDown + _lastWanUp));
        LanTotalText.Text = ByteFormatter.FormatBytes((ulong)(_lastLanDown + _lastLanUp));

        UpdateBreakdownBars();
    }

    private void BreakdownBar_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        _lastBarTrackWidth = e.NewSize.Width;
        UpdateBreakdownBars();
    }

    private void UpdateBreakdownBars()
    {
        if (_lastBarTrackWidth <= 2)
        {
            return;
        }

        double wanTotal = _lastWanDown + _lastWanUp;
        double lanTotal = _lastLanDown + _lastLanUp;
        double maxTotal = Math.Max(1.0, Math.Max(wanTotal, lanTotal));

        SetStackedBarWidths(WanDownBar, WanUpBar, _lastWanDown, _lastWanUp, maxTotal, _lastBarTrackWidth);
        SetStackedBarWidths(LanDownBar, LanUpBar, _lastLanDown, _lastLanUp, maxTotal, _lastBarTrackWidth);
    }

    private static void SetStackedBarWidths(
        Border downBar,
        Border upBar,
        double downBytes,
        double upBytes,
        double maxTotal,
        double trackWidth)
    {
        double total = downBytes + upBytes;
        if (total <= 0)
        {
            downBar.Width = 0;
            upBar.Width = 0;
            return;
        }

        double scaledWidth = Math.Max(4.0, (total / maxTotal) * trackWidth);
        double downWidth = scaledWidth * (downBytes / total);
        double upWidth = scaledWidth - downWidth;

        downBar.Width = downWidth;
        upBar.Width = upWidth;
        downBar.CornerRadius = upWidth <= 0.5 ? new CornerRadius(3) : new CornerRadius(3, 0, 0, 3);
        upBar.CornerRadius = downWidth <= 0.5 ? new CornerRadius(3) : new CornerRadius(0, 3, 3, 0);
    }

    private void DrawArcGauge(double downBytes, double upBytes)
    {
        GaugeCanvas.Children.Clear();

        const double cx = 58.0;
        const double cy = 56.0;
        const double radius = 48.0;
        const double stroke = 5.5;

        // Background semi-circle track (180 deg -> 0 deg)
        GaugeCanvas.Children.Add(CreateArcPath(cx, cy, radius, Math.PI, 0, TrackBrush, stroke));

        double total = downBytes + upBytes;
        if (total <= 0)
        {
            return;
        }

        double downRatio = Math.Clamp(downBytes / total, 0, 1);
        double splitAngle = Math.PI * (1.0 - downRatio);

        if (downRatio > 0.005)
        {
            GaugeCanvas.Children.Add(CreateArcPath(cx, cy, radius, Math.PI, splitAngle, DownBrush, stroke));
        }

        if (1.0 - downRatio > 0.005)
        {
            GaugeCanvas.Children.Add(CreateArcPath(cx, cy, radius, splitAngle, 0, UpBrush, stroke));
        }
    }

    private static Path CreateArcPath(
        double cx,
        double cy,
        double radius,
        double startAngleRad,
        double endAngleRad,
        Brush strokeBrush,
        double thickness)
    {
        Point start = new(
            cx + radius * Math.Cos(startAngleRad),
            cy - radius * Math.Sin(startAngleRad));
        Point end = new(
            cx + radius * Math.Cos(endAngleRad),
            cy - radius * Math.Sin(endAngleRad));

        PathFigure figure = new() { StartPoint = start, IsClosed = false };
        figure.Segments.Add(new ArcSegment
        {
            Point = end,
            Size = new Size(radius, radius),
            SweepDirection = SweepDirection.Clockwise,
            IsLargeArc = false
        });

        PathGeometry geometry = new();
        geometry.Figures.Add(figure);

        return new Path
        {
            Data = geometry,
            Stroke = strokeBrush,
            StrokeThickness = thickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
    }
}
