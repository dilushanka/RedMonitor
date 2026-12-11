using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using RedMonitor.Core.Services;
using Windows.Foundation;
using Windows.UI;

namespace RedMonitor.App.Controls;

public sealed partial class TrafficGraphControl : UserControl
{
    private static readonly SolidColorBrush GridBrush = new(Color.FromArgb(36, 128, 128, 128));
    private static readonly SolidColorBrush DownStroke = new(Color.FromArgb(255, 14, 165, 233));
    private static readonly SolidColorBrush DownFill = new(Color.FromArgb(42, 14, 165, 233));
    private static readonly SolidColorBrush UpStroke = new(Color.FromArgb(255, 225, 29, 72));
    private static readonly SolidColorBrush UpFill = new(Color.FromArgb(42, 225, 29, 72));

    private readonly Line[] _gridLines = new Line[3];
    private readonly Polygon _downArea = new() { Fill = DownFill };
    private readonly Polygon _upArea = new() { Fill = UpFill };
    private readonly Polyline _downLine = new() { Stroke = DownStroke, StrokeThickness = 2 };
    private readonly Polyline _upLine = new() { Stroke = UpStroke, StrokeThickness = 2 };
    private bool _visualsInitialized;
    private IReadOnlyList<GraphDataPoint> _points = [];

    public TrafficGraphControl()
    {
        InitializeComponent();
    }

    public void SetData(IReadOnlyList<GraphDataPoint> points)
    {
        _points = points;
        Render();
    }

    private void ChartCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        Render();
    }

    private void EnsureVisuals()
    {
        if (_visualsInitialized)
        {
            return;
        }

        _visualsInitialized = true;
        for (int i = 0; i < _gridLines.Length; i++)
        {
            _gridLines[i] = new Line { Stroke = GridBrush, StrokeThickness = 1 };
            ChartCanvas.Children.Add(_gridLines[i]);
        }

        ChartCanvas.Children.Add(_downArea);
        ChartCanvas.Children.Add(_upArea);
        ChartCanvas.Children.Add(_downLine);
        ChartCanvas.Children.Add(_upLine);
    }

    private void Render()
    {
        double width = ChartCanvas.ActualWidth;
        double height = ChartCanvas.ActualHeight;

        if (width <= 8 || height <= 8)
        {
            return;
        }

        EnsureVisuals();

        // Update horizontal reference gridlines (25%, 50%, 75%).
        for (int i = 0; i < _gridLines.Length; i++)
        {
            double y = height * (i + 1) / 4.0;
            Line line = _gridLines[i];
            line.X1 = 0;
            line.Y1 = y;
            line.X2 = width;
            line.Y2 = y;
        }

        if (_points.Count < 2)
        {
            _downLine.Points.Clear();
            _downArea.Points.Clear();
            _upLine.Points.Clear();
            _upArea.Points.Clear();
            EmptyStateText.Visibility = Visibility.Visible;
            MaxScaleText.Text = "Peak: 0 B/s";
            StartTimeText.Text = string.Empty;
            EndTimeText.Text = string.Empty;
            return;
        }

        EmptyStateText.Visibility = Visibility.Collapsed;

        IReadOnlyList<GraphDataPoint> renderPoints = DownsampleIfNeeded(_points, Math.Max(120, (int)Math.Ceiling(width)));

        double maxSpeed = 1024.0;
        foreach (GraphDataPoint pt in _points)
        {
            maxSpeed = Math.Max(maxSpeed, Math.Max(pt.DownloadBytesPerSecond, pt.UploadBytesPerSecond));
        }

        // Add 10% headroom for visual clarity.
        double scaleMax = maxSpeed * 1.1;
        MaxScaleText.Text = $"Peak: {ByteFormatter.FormatSpeed(maxSpeed)}";
        StartTimeText.Text = _points[0].TimestampUtc.ToLocalTime().ToString("HH:mm:ss", System.Globalization.CultureInfo.CurrentCulture);
        EndTimeText.Text = _points[^1].TimestampUtc.ToLocalTime().ToString("HH:mm:ss", System.Globalization.CultureInfo.CurrentCulture);

        PointCollection downLinePts = new();
        PointCollection downAreaPts = new() { new Point(0, height) };
        PointCollection upLinePts = new();
        PointCollection upAreaPts = new() { new Point(0, height) };

        int count = renderPoints.Count;
        for (int i = 0; i < count; i++)
        {
            double x = count == 1 ? width : (i * width) / (count - 1);
            double downY = height - Math.Clamp(renderPoints[i].DownloadBytesPerSecond / scaleMax, 0, 1) * height;
            double upY = height - Math.Clamp(renderPoints[i].UploadBytesPerSecond / scaleMax, 0, 1) * height;

            Point dp = new(x, downY);
            Point up = new(x, upY);

            downLinePts.Add(dp);
            downAreaPts.Add(dp);
            upLinePts.Add(up);
            upAreaPts.Add(up);
        }

        downAreaPts.Add(new Point(width, height));
        upAreaPts.Add(new Point(width, height));

        _downLine.Points = downLinePts;
        _downArea.Points = downAreaPts;
        _upLine.Points = upLinePts;
        _upArea.Points = upAreaPts;
    }

    private static IReadOnlyList<GraphDataPoint> DownsampleIfNeeded(IReadOnlyList<GraphDataPoint> points, int maxPoints)
    {
        if (points.Count <= maxPoints)
        {
            return points;
        }

        List<GraphDataPoint> sampled = new(maxPoints);
        double bucketSize = (double)points.Count / maxPoints;
        for (int i = 0; i < maxPoints; i++)
        {
            int start = (int)(i * bucketSize);
            int end = Math.Min(points.Count, (int)((i + 1) * bucketSize));
            if (end <= start)
            {
                end = start + 1;
            }

            double maxDown = 0;
            double maxUp = 0;
            for (int j = start; j < end; j++)
            {
                maxDown = Math.Max(maxDown, points[j].DownloadBytesPerSecond);
                maxUp = Math.Max(maxUp, points[j].UploadBytesPerSecond);
            }

            sampled.Add(new GraphDataPoint(points[end - 1].TimestampUtc, maxDown, maxUp));
        }

        return sampled;
    }
}
