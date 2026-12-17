using System.Windows;
using System.Windows.Media;

namespace ZCL.UI;

/// <summary>SVG 图标（路径数据来自 Electron 版 icons.js）</summary>
public static class Icons
{
    private static string Circle(double cx, double cy, double r) =>
        $"M{cx - r},{cy} A {r},{r} 0 1 1 {cx + r},{cy} A {r},{r} 0 1 1 {cx - r},{cy} Z";

    private static readonly Dictionary<string, (string? Stroke, string? Fill)> Data = new()
    {
        ["play"] = (null, "M4.2,2.6 L13.5,8 L4.2,13.4 Z"),
        ["home"] = ("M2.6,7.4 L8,2.6 L13.4,7.4 M4,6.8 L4,13.4 L12,13.4 L12,6.8", null),
        ["layers"] = ("M8,2.2 L14,5.3 L8,8.4 L2,5.3 Z M2,8.2 L8,11.3 L14,8.2 M2,11 L8,14.1 L14,11", null),
        ["download"] = ("M8,2 L8,10.2 M4.6,7.2 L8,10.6 L11.4,7.2 M2.5,13.5 L13.5,13.5", null),
        ["settings"] = (Circle(8, 8, 2.3) + " M8,1.4 L8,3.5 M8,12.5 L8,14.6 M1.4,8 L3.5,8 M12.5,8 L14.6,8 M3.4,3.4 L4.9,4.9 M11.1,11.1 L12.6,12.6 M12.6,3.4 L11.1,4.9 M4.9,11.1 L3.4,12.6", null),
        ["more"] = (null, Circle(3.2, 8, 1.15) + " " + Circle(8, 8, 1.15) + " " + Circle(12.8, 8, 1.15)),
        ["folder"] = ("M1.8,4.4 L5.9,4.4 L7.2,5.8 L14.1,5.8 L14.1,11.9 A 1,1 0 0 1 13.1,12.9 L2.8,12.9 A 1,1 0 0 1 1.8,11.9 Z M1.8,5.8 L1.8,4.2 A 1,1 0 0 1 2.8,3.2 L5.4,3.2 L6.6,4.6", null),
        ["trash"] = ("M2.6,4.4 L13.4,4.4 M5.8,4.4 L5.8,2.9 L10.2,2.9 L10.2,4.4 M3.8,4.4 L4.4,12.7 L11.6,12.7 L12.2,4.4 M6.4,6.6 L6.4,10.8 M9.6,6.6 L9.6,10.8", null),
        ["search"] = (Circle(7, 7, 4.2) + " M10.2,10.2 L13.6,13.6", null),
        ["refresh"] = ("M13,8 A 5,5 0 1 1 11.4,4.3 M13.4,2.6 L13.4,5.5 L10.5,5.5", null),
        ["stop"] = (null, "M4.4,3.2 L11.6,3.2 A 1.2,1.2 0 0 1 12.8,4.4 L12.8,11.6 A 1.2,1.2 0 0 1 11.6,12.8 L4.4,12.8 A 1.2,1.2 0 0 1 3.2,11.6 L3.2,4.4 A 1.2,1.2 0 0 1 4.4,3.2 Z"),
        ["plus"] = ("M8,2.8 L8,13.2 M2.8,8 L13.2,8", null),
        ["chevron"] = ("M6,3.6 L10.4,8 L6,12.4", null),
        ["down"] = ("M3.6,6 L8,10.4 L12.4,6", null),
        ["check"] = ("M3,8.4 L6.4,11.8 L13,5", null),
        ["warn"] = ("M8,2.2 L14,13.2 L2,13.2 Z M8,6.2 L8,9.6", Circle(8, 11.2, 0.7)),
        ["java"] = ("M3,6.2 L10.4,6.2 L10.4,9.8 A 3.2,3.2 0 0 1 7.2,13 L6.2,13 A 3.2,3.2 0 0 1 3,9.8 Z M10.4,7.2 L11.8,7.2 A 1.6,1.6 0 0 1 11.8,10.4 L10.4,10.4 M4.4,2.4 L4.4,4.4 M7.2,2.4 L7.2,4.4", null),
        ["memory"] = ("M3.8,4.4 L12.2,4.4 A 1.2,1.2 0 0 1 13.4,5.6 L13.4,10.4 A 1.2,1.2 0 0 1 12.2,11.6 L3.8,11.6 A 1.2,1.2 0 0 1 2.6,10.4 L2.6,5.6 A 1.2,1.2 0 0 1 3.8,4.4 Z M5.4,2.2 L5.4,4.4 M8,2.2 L8,4.4 M10.6,2.2 L10.6,4.4 M5.4,11.6 L5.4,13.8 M8,11.6 L8,13.8 M10.6,11.6 L10.6,13.8", null),
        ["account"] = (Circle(8, 5.4, 2.6) + " M2.8,13.4 C 3.4,10.5 5.5,9.1 8,9.1 C 10.5,9.1 12.6,10.5 13.2,13.4", null),
        ["log"] = ("M3.4,2.4 L12.6,2.4 L12.6,13.6 L3.4,13.6 Z M5.6,5.6 L10.4,5.6 M5.6,8 L10.4,8 M5.6,10.4 L8.4,10.4", null),
        ["external"] = ("M9.2,2.6 L13.4,2.6 L13.4,6.8 M13.4,2.6 L7.8,8.2 M11.6,9.6 L11.6,12.6 A 0.9,0.9 0 0 1 10.7,13.5 L3.3,13.5 A 0.9,0.9 0 0 1 2.4,12.6 L2.4,5.2 A 0.9,0.9 0 0 1 3.3,4.3 L6.3,4.3", null),
        ["globe"] = (Circle(8, 8, 5.8) + " M2.4,8 L13.6,8 M8,2.2 C 9.7,3.9 10.6,5.9 10.6,8 C 10.6,10.1 9.7,12.1 8,13.8 C 6.3,12.1 5.4,10.1 5.4,8 C 5.4,5.9 6.3,3.9 8,2.2 Z", null),
        ["user"] = (Circle(8, 5.6, 2.4) + " M3.2,13.2 C 3.7,10.6 5.6,9.3 8,9.3 C 10.4,9.3 12.3,10.6 12.8,13.2", null),
    };

    private static readonly Dictionary<string, Geometry> GeometryCache = new();

    private static Geometry Geo(string data)
    {
        lock (GeometryCache)
        {
            if (GeometryCache.TryGetValue(data, out var cached)) return cached;
        }
        var geometry = Geometry.Parse(data);
        geometry.Freeze();
        lock (GeometryCache) GeometryCache[data] = geometry;
        return geometry;
    }

    public static FrameworkElement Create(string name, double size, Brush brush)
    {
        if (!Data.TryGetValue(name, out var data)) data = Data["more"];
        var grid = new System.Windows.Controls.Grid { Width = 16, Height = 16 };
        if (data.Stroke != null)
        {
            grid.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geo(data.Stroke),
                Stroke = brush,
                StrokeThickness = 1.35,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Fill = null,
            });
        }
        if (data.Fill != null)
        {
            grid.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geo(data.Fill),
                Fill = brush,
                Stroke = null,
            });
        }
        return new System.Windows.Controls.Viewbox
        {
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            Child = grid,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
    }
}
