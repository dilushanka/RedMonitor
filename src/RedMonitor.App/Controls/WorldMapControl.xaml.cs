using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;

namespace RedMonitor.App.Controls;

public sealed record MapEndpointPin(
    string Label,
    double Latitude,
    double Longitude,
    int ConnectionCount);

public sealed partial class WorldMapControl : UserControl
{
    private static readonly SolidColorBrush GridBrush = new(Color.FromArgb(24, 128, 128, 128));
    private static readonly SolidColorBrush LandFill = new(Color.FromArgb(70, 148, 163, 184));
    private static readonly SolidColorBrush LandStroke = new(Color.FromArgb(130, 100, 116, 139));
    private static readonly SolidColorBrush PinFill = new(Color.FromArgb(220, 225, 29, 72));
    private static readonly SolidColorBrush PinHalo = new(Color.FromArgb(65, 225, 29, 72));

    // Simplified continent outlines (lon, lat) in equirectangular projection.
    private static readonly (double Lon, double Lat)[][] Continents =
    [
        // North America
        [(-168, 66), (-140, 70), (-95, 72), (-60, 62), (-53, 47), (-75, 35), (-81, 25), (-97, 26), (-105, 20), (-84, 9), (-78, 8), (-92, 15), (-110, 24), (-125, 48), (-150, 60)],
        // South America
        [(-80, 10), (-62, 10), (-35, -6), (-38, -18), (-54, -34), (-67, -54), (-74, -52), (-71, -30), (-81, -5)],
        // Europe
        [(-10, 36), (-9, 43), (2, 51), (8, 58), (20, 70), (42, 68), (58, 55), (42, 42), (28, 41), (18, 40), (12, 44), (3, 43), (-5, 36)],
        // Africa
        [(-17, 15), (-6, 36), (11, 37), (32, 31), (43, 12), (51, 12), (40, -10), (28, -33), (18, -34), (12, -16), (9, 4), (-8, 5)],
        // Asia
        [(28, 41), (42, 42), (60, 55), (85, 73), (135, 71), (170, 66), (160, 55), (140, 42), (122, 31), (108, 16), (104, 2), (96, 16), (78, 8), (68, 23), (56, 26), (35, 30)],
        // Australia
        [(114, -22), (130, -12), (142, -11), (153, -27), (148, -38), (135, -35), (115, -34)]
    ];

    private IReadOnlyList<MapEndpointPin> _pins = [];

    public WorldMapControl()
    {
        InitializeComponent();
    }

    public void SetData(IReadOnlyList<MapEndpointPin> pins, bool isGeoIpEnabled)
    {
        _pins = pins;
        GeoIpDisabledBar.IsOpen = !isGeoIpEnabled;
        Render();
    }

    private void MapCanvas_SizeChanged(object sender, SizeChangedEventArgs e) => Render();

    private void Render()
    {
        MapCanvas.Children.Clear();
        double width = MapCanvas.ActualWidth;
        double height = MapCanvas.ActualHeight;
        if (width <= 16 || height <= 16)
        {
            return;
        }

        // Graticule gridlines
        for (int lon = -120; lon <= 120; lon += 60)
        {
            double x = ProjectLon(lon, width);
            MapCanvas.Children.Add(new Line { X1 = x, Y1 = 0, X2 = x, Y2 = height, Stroke = GridBrush, StrokeThickness = 1 });
        }

        for (int lat = -30; lat <= 60; lat += 30)
        {
            double y = ProjectLat(lat, height);
            MapCanvas.Children.Add(new Line { X1 = 0, Y1 = y, X2 = width, Y2 = y, Stroke = GridBrush, StrokeThickness = 1 });
        }

        // Continents
        foreach ((double Lon, double Lat)[] continent in Continents)
        {
            Polygon poly = new() { Fill = LandFill, Stroke = LandStroke, StrokeThickness = 1 };
            foreach ((double lon, double lat) in continent)
            {
                poly.Points.Add(new Point(ProjectLon(lon, width), ProjectLat(lat, height)));
            }

            MapCanvas.Children.Add(poly);
        }

        // Remote endpoint pins
        foreach (MapEndpointPin pin in _pins)
        {
            double x = ProjectLon(pin.Longitude, width);
            double y = ProjectLat(pin.Latitude, height);
            double radius = Math.Clamp(4 + Math.Log2(pin.ConnectionCount + 1) * 2.5, 5, 14);

            Ellipse halo = new() { Width = radius * 2.2, Height = radius * 2.2, Fill = PinHalo };
            Canvas.SetLeft(halo, x - radius * 1.1);
            Canvas.SetTop(halo, y - radius * 1.1);
            MapCanvas.Children.Add(halo);

            Ellipse dot = new() { Width = radius, Height = radius, Fill = PinFill };
            Canvas.SetLeft(dot, x - radius / 2.0);
            Canvas.SetTop(dot, y - radius / 2.0);
            ToolTipService.SetToolTip(dot, $"{pin.Label} ({pin.ConnectionCount} connections)");
            MapCanvas.Children.Add(dot);
        }
    }

    private static double ProjectLon(double lon, double width) => ((Math.Clamp(lon, -180, 180) + 180.0) / 360.0) * width;

    private static double ProjectLat(double lat, double height) => ((85.0 - Math.Clamp(lat, -60, 85)) / 145.0) * height;
}
