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

    private void Render()
    {
        ChartCanvas.Children.Clear();
        double width = ChartCanvas.ActualWidth;
        double height = ChartCanvas.ActualHeight;

        if (width <= 8 || height <= 8)
        {
            return;
        }

        // Draw horizontal reference gridlines (25%, 50%, 75%, 100%).
        for (int i = 1; i <= 3; i++)
        {
            double y = height * i / 4.0;
            ChartCanvas.Children.Add(new Line
            {
                X1 = 0,
                Y1 = y,
                X2 = width,
                Y2 = y,
                Stroke = GridBrush,
                StrokeThickness = 1
            });
        }

        if (_points.Count < 2)
        {
            EmptyStateText.Visibility = Visibility.Visible;
            MaxScaleText.Text = "Peak: 0 B/s";
            StartTimeText.Text = string.Empty;
            EndTimeText.Text = string.Empty;
            return;
        }

        EmptyStateText.Visibility = Visibility.Collapsed;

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

        Polyline downLine = new() { Stroke = DownStroke, StrokeThickness = 2 };
        Polygon downArea = new() { Fill = DownFill };
        Polyline upLine = new() { Stroke = UpStroke, StrokeThickness = 2 };
        Polygon upArea = new() { Fill = UpFill };

        downArea.Points.Add(new Point(0, height));
        upArea.Points.Add(new Point(0, height));

        int count = _points.Count;
        for (int i = 0; i < count; i++)
        {
            double x = count == 1 ? width : (i * width) / (count - 1);
            double downY = height - Math.Clamp(_points[i].DownloadBytesPerSecond / scaleMax, 0, 1) * height;
            double upY = height - Math.Clamp(_points[i].UploadBytesPerSecond / scaleMax, 0, 1) * height;

            Point dp = new(x, downY);
            Point up = new(x, upY);

            downLine.Points.Add(dp);
            downArea.Points.Add(dp);
            upLine.Points.Add(up);
            upArea.Points.Add(up);
        }

        downArea.Points.Add(new Point(width, height));
        upArea.Points.Add(new Point(width, height));

        ChartCanvas.Children.Add(downArea);
        ChartCanvas.Children.Add(upArea);
        ChartCanvas.Children.Add(downLine);
        ChartCanvas.Children.Add(upLine);
    }
}
