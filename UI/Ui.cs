using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using ZCL.Services;
namespace ZCL.UI;

public enum BtnKind
{
    Normal,
    Primary,
    Small,
    SmallPrimary,
    Danger,
    Ghost
}

/// <summary>统一的控件工厂：把 Electron 版的 CSS 观感映射到 WPF 控件</summary>
public static class Ui
{
    public static ResourceDictionary Res => Application.Current.Resources;

    public static Brush B(string key) => (Brush)Res[key];

    public static Color ShadowColor => (Color)Res["ShadowColor"];

    public static Color AccentColor => ((SolidColorBrush)Res["Accent"]).Color;

    public static Color AccentStrongColor => ((SolidColorBrush)Res["AccentStrong"]).Color;

    private static readonly Dictionary<string, DropShadowEffect> ShadowCache = new();

    public static DropShadowEffect? Shadow(double blur = 20, double depth = 4, double opacity = 0.16)
    {
        var color = ShadowColor;
        var key = $"{blur}|{depth}|{opacity}|{color}";
        lock (ShadowCache)
        {
            if (ShadowCache.TryGetValue(key, out var cached)) return cached;
        }
        var effect = new DropShadowEffect
        {
            BlurRadius = blur,
            ShadowDepth = depth,
            Opacity = opacity,
            Color = color,
            Direction = 270,
        };
        effect.Freeze();
        lock (ShadowCache) ShadowCache[key] = effect;
        return effect;
    }

    public static TextBlock Text(string text, double size = 12.5, string brush = "Text", FontWeight? weight = null, bool wrap = false)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontSize = size,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        tb.SetResourceReference(TextBlock.ForegroundProperty, brush);
        if (weight.HasValue) tb.FontWeight = weight.Value;
        return tb;
    }

    public static TextBlock Mono(string text, double size = 11.5, string brush = "Text2")
    {
        var tb = Text(text, size, brush);
        tb.FontFamily = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI");
        return tb;
    }

    public static FrameworkElement Icon(string name, double size = 16, string brush = "Text3")
        => Icons.Create(name, size, B(brush));

    public static StackPanel Stack(double gap, Orientation orientation, params FrameworkElement[] items)
    {
        var sp = new StackPanel { Orientation = orientation };
        for (var i = 0; i < items.Length; i++)
        {
            var item = items[i];
            if (gap > 0)
            {
                if (orientation == Orientation.Horizontal) item.Margin = new Thickness(i == 0 ? 0 : gap, 0, 0, 0);
                else item.Margin = new Thickness(0, i == 0 ? 0 : gap, 0, 0);
            }
            sp.Children.Add(item);
        }
        return sp;
    }

    public static StackPanel VStack(double gap, params FrameworkElement[] items) => Stack(gap, Orientation.Vertical, items);

    public static StackPanel HStack(double gap, params FrameworkElement[] items) => Stack(gap, Orientation.Horizontal, items);

    public static FrameworkElement Grow() => new Border { HorizontalAlignment = HorizontalAlignment.Stretch };

    /* ---------------- 按钮 ---------------- */
    public static Button Btn(string text, string? icon = null, BtnKind kind = BtnKind.Normal, Action? onClick = null, double? width = null)
    {
        var styleKey = kind switch
        {
            BtnKind.Primary => "BtnPrimary",
            BtnKind.Small => "BtnSmall",
            BtnKind.SmallPrimary => "BtnSmallPrimary",
            BtnKind.Danger => "BtnDanger",
            BtnKind.Ghost => "BtnGhost",
            _ => "Btn",
        };
        var btn = new Button
        {
            Style = (Style)Res[styleKey],
            Content = BuildButtonContent(text, icon, kind),
            SnapsToDevicePixels = true,
        };
        if (width.HasValue) btn.Width = width.Value;
        if (onClick != null) btn.Click += (_, _) => onClick();
        return btn;
    }

    private static object BuildButtonContent(string text, string? icon, BtnKind kind)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (icon != null)
        {
            var brush = kind is BtnKind.Primary or BtnKind.SmallPrimary ? Brushes.White : B("Text3");
            var host = Icons.Create(icon, kind is BtnKind.Small or BtnKind.SmallPrimary or BtnKind.Danger ? 13 : 13, brush);
            host.Margin = new Thickness(0, 0, 6, 0);
            sp.Children.Add(host);
        }
        var tb = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        sp.Children.Add(tb);
        return sp;
    }

    public static Button IconButton(string icon, string tooltip, BtnKind kind = BtnKind.Small, Action? onClick = null)
    {
        var btn = Btn("", icon, kind, onClick);
        btn.ToolTip = tooltip;
        btn.Padding = new Thickness(9, 0, 9, 0);
        return btn;
    }

    public static Button Chip(string text, bool active, Action? onClick = null, double? height = null)
    {
        var btn = new Button
        {
            Content = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, FontSize = 12 },
            Height = height ?? 28,
            Padding = new Thickness(13, 0, 13, 0),
            FontSize = 12,
            Cursor = Cursors.Hand,
            Style = (Style)Res["Btn"],
        };
        if (active)
        {
            btn.SetResourceReference(Button.BackgroundProperty, "AccentSoft");
            btn.SetResourceReference(Button.BorderBrushProperty, "AccentBorder");
            btn.SetResourceReference(Button.ForegroundProperty, "AccentDark");
            btn.FontWeight = FontWeights.SemiBold;
        }
        else
        {
            btn.Background = Brushes.Transparent;
            btn.BorderBrush = Brushes.Transparent;
            btn.SetResourceReference(Button.ForegroundProperty, "Text3");
        }
        btn.Padding = new Thickness(13, 0, 13, 0);
        if (onClick != null) btn.Click += (_, _) => onClick();
        return btn;
    }

    /* ---------------- 标签 / 卡片 ---------------- */
    public static Border Tag(string text, string kind = "")
    {
        var tb = new TextBlock { Text = text, FontSize = 10.5, VerticalAlignment = VerticalAlignment.Center };
        var bd = new Border
        {
            Height = 20,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8, 0, 8, 0),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = tb,
        };
        switch (kind)
        {
            case "green":
                bd.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2478A057"));
                bd.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4078A057"));
                tb.SetResourceReference(TextBlock.ForegroundProperty, "Green");
                break;
            case "blue":
                bd.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#214478C8"));
                bd.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#3D4478C8"));
                tb.SetResourceReference(TextBlock.ForegroundProperty, "Blue");
                break;
            case "red":
                bd.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#24CB4A42"));
                bd.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#40CB4A42"));
                tb.SetResourceReference(TextBlock.ForegroundProperty, "Red");
                break;
            case "gray":
                bd.SetResourceReference(Border.BackgroundProperty, "Surface2");
                bd.SetResourceReference(Border.BorderBrushProperty, "Line");
                tb.SetResourceReference(TextBlock.ForegroundProperty, "Text3");
                break;
            default:
                bd.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
                bd.SetResourceReference(Border.BorderBrushProperty, "AccentBorderSoft");
                tb.SetResourceReference(TextBlock.ForegroundProperty, "AccentDark");
                break;
        }
        return bd;
    }

    public static Border Card(UIElement child, double padding = 0, double radius = 20)
    {
        var bd = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(radius),
            Padding = new Thickness(padding),
            Child = child,
            Effect = Shadow(30, 12, ThemeManager.IsDark ? 0.52 : 0.42),
            SnapsToDevicePixels = true,
        };
        bd.SetResourceReference(Border.BackgroundProperty, "Surface");
        bd.SetResourceReference(Border.BorderBrushProperty, "Line");
        return bd;
    }

    public static Border PlainCard(UIElement child, double padding = 0, double radius = 20)
    {
        var bd = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(radius),
            Padding = new Thickness(padding),
            Child = child,
        };
        bd.SetResourceReference(Border.BackgroundProperty, "Surface");
        bd.SetResourceReference(Border.BorderBrushProperty, "Line");
        return bd;
    }

    /* ---------------- 输入控件 ---------------- */
    public static TextBox Input(string text, double? width = null, bool readOnly = false, Action<string>? onChanged = null, double? height = null)
    {
        var tb = new TextBox
        {
            Style = (Style)Res["Input"],
            Text = text,
            IsReadOnly = readOnly,
            VerticalContentAlignment = VerticalAlignment.Center,
            SnapsToDevicePixels = true,
        };
        if (width.HasValue) tb.Width = width.Value;
        if (height.HasValue) tb.Height = height.Value;
        if (onChanged != null) tb.TextChanged += (_, _) => onChanged(tb.Text);
        return tb;
    }

    public static FrameworkElement SearchBox(string placeholder, string text, Action<string> onChanged, double width = 200)
    {
        var tb = Input(text, width, false, onChanged);
        tb.Padding = new Thickness(30, 0, 10, 0);
        var icon = Icons.Create("search", 14, B("Text4"));
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        icon.VerticalAlignment = VerticalAlignment.Center;
        icon.Margin = new Thickness(10, 0, 0, 0);
        icon.IsHitTestVisible = false;
        icon.Width = 14;
        icon.Height = 14;

        var tip = new TextBlock
        {
            Text = placeholder,
            FontSize = 12.5,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(31, 0, 10, 0),
            IsHitTestVisible = false,
            Visibility = string.IsNullOrEmpty(text) ? Visibility.Visible : Visibility.Collapsed,
        };
        tip.SetResourceReference(TextBlock.ForegroundProperty, "Text4");
        tb.TextChanged += (_, _) => tip.Visibility = string.IsNullOrEmpty(tb.Text) ? Visibility.Visible : Visibility.Collapsed;

        var grid = new Grid { Width = width };
        grid.Children.Add(tb);
        grid.Children.Add(icon);
        grid.Children.Add(tip);
        return grid;
    }

    public static ComboBox Select(IEnumerable<(string Label, string Value)> items, string value, Action<string>? onChanged = null, double? width = null)
    {
        var combo = new ComboBox { Style = (Style)Res["Select"], SnapsToDevicePixels = true };
        if (width.HasValue) combo.Width = width.Value;
        var guard = true;
        foreach (var (label, val) in items)
        {
            combo.Items.Add(new ComboBoxItem { Content = label, Tag = val, Padding = new Thickness(10, 7, 10, 7), FontSize = 12.5 });
        }
        foreach (ComboBoxItem item in combo.Items)
        {
            if (string.Equals(item.Tag as string, value, StringComparison.Ordinal))
            {
                combo.SelectedItem = item;
                break;
            }
        }
        if (combo.SelectedItem == null && combo.Items.Count > 0) combo.SelectedIndex = 0;
        guard = false;
        if (onChanged != null)
        {
            combo.SelectionChanged += (_, _) =>
            {
                if (guard) return;
                if (combo.SelectedItem is ComboBoxItem selected) onChanged(selected.Tag as string ?? "");
            };
        }
        return combo;
    }

    public static FrameworkElement Toggle(bool on, Action<bool> onChanged)
    {
        var border = new Border
        {
            Width = 40,
            Height = 22,
            CornerRadius = new CornerRadius(11),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            SnapsToDevicePixels = true,
        };
        var dot = new Ellipse
        {
            Width = 16,
            Height = 16,
            Fill = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Effect = new DropShadowEffect { BlurRadius = 5, ShadowDepth = 2, Opacity = 0.28, Color = Color.FromRgb(120, 60, 85), Direction = 270 },
        };
        var grid = new Grid();
        grid.Children.Add(dot);
        border.Child = grid;

        void Render(bool value)
        {
            if (value)
            {
                border.Background = (Brush)Res["PrimaryGradient"];
                border.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#59FFFFFF"));
                dot.Margin = new Thickness(21, 0, 0, 0);
            }
            else
            {
                border.SetResourceReference(Border.BackgroundProperty, "InputBg");
                border.SetResourceReference(Border.BorderBrushProperty, "Line");
                dot.Margin = new Thickness(2, 0, 0, 0);
            }
        }

        Render(on);
        var state = on;
        border.MouseLeftButtonUp += (_, _) =>
        {
            state = !state;
            Render(state);
            onChanged(state);
        };
        return border;
    }

    public static ProgressBar Bar(bool mini = false, double? width = null)
    {
        var bar = new ProgressBar { Style = (Style)Res["Bar"], Minimum = 0, Maximum = 100, Value = 0 };
        if (mini)
        {
            bar.Height = 5;
            bar.Width = width ?? 84;
        }
        else if (width.HasValue)
        {
            bar.Width = width.Value;
        }
        bar.HorizontalAlignment = HorizontalAlignment.Left;
        return bar;
    }

    /* ---------------- 头像 / 图标块 ---------------- */
    public static Border Avatar(string name, bool ms, double size = 28)
    {
        var text = string.IsNullOrEmpty(name) ? "S" : name.Substring(0, 1).ToUpperInvariant();
        var bd = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size * 0.32),
            Background = (Brush)Res[ms ? "AvatarMsGradient" : "AvatarGradient"],
            Child = new TextBlock
            {
                Text = text,
                Foreground = Brushes.White,
                FontSize = size * 0.43,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        return bd;
    }

    public static Border McIcon(bool mod = false, double size = 78)
    {
        var outer = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size >= 60 ? 14 : 10),
            ClipToBounds = true,
        };
        var grid = new Grid();
        var grass = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        if (mod)
        {
            grass.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#E89BB8"), 0));
            grass.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#C96C90"), 0.65));
        }
        else
        {
            grass.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#8FC258"), 0));
            grass.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#6D9E3D"), 0.62));
        }
        grid.Children.Add(new Rectangle { Fill = grass });

        var dirt = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        if (mod)
        {
            dirt.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#8E5F70"), 0));
            dirt.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#75505E"), 1));
        }
        else
        {
            dirt.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#8A5C31"), 0));
            dirt.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#744A26"), 1));
        }
        var dirtRect = new Rectangle
        {
            Fill = dirt,
            VerticalAlignment = VerticalAlignment.Bottom,
            Height = size * 0.36,
        };
        grid.Children.Add(dirtRect);
        grid.Children.Add(new Rectangle { Fill = StripeBrush() });
        outer.Child = grid;
        // 小尺寸图标不加阴影，避免列表中大量位图特效拖慢渲染
        if (size >= 56)
        {
            outer.Effect = new DropShadowEffect
            {
                BlurRadius = 20,
                ShadowDepth = 8,
                Opacity = 0.28,
                Color = mod ? Color.FromRgb(201, 108, 144) : Color.FromRgb(96, 143, 58),
                Direction = 270,
            };
        }
        return outer;
    }

    private static Brush StripeBrush()
    {
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(
            new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)), null, new RectangleGeometry(new Rect(0, 0, 4, 8))));
        group.Children.Add(new GeometryDrawing(
            new SolidColorBrush(Color.FromArgb(13, 0, 0, 0)), null, new RectangleGeometry(new Rect(0, 0, 8, 4))));
        return new DrawingBrush(group)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 8, 8),
            ViewportUnits = BrushMappingMode.Absolute,
            Stretch = Stretch.None,
        };
    }

    /* ---------------- 常用容器 ---------------- */
    public static Border RowHover(Border row)
    {
        row.MouseEnter += (_, _) =>
        {
            row.SetResourceReference(Border.BackgroundProperty, "HoverFill");
            row.SetResourceReference(Border.BorderBrushProperty, "LineSoft");
        };
        row.MouseLeave += (_, _) =>
        {
            row.Background = Brushes.Transparent;
            row.BorderBrush = Brushes.Transparent;
        };
        return row;
    }

    public static void MakeClickable(FrameworkElement element, Action action)
    {
        element.Cursor = Cursors.Hand;
        element.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            action();
        };
    }

    public static void MakeHoverRow(Border row, Action? onClick = null)
    {
        RowHover(row);
        if (onClick != null) MakeClickable(row, onClick);
    }

    public static Border PageTitle(string text)
    {
        var accent = AccentColor;
        var underline = new Border
        {
            Width = 26,
            Height = 3,
            CornerRadius = new CornerRadius(2),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 6, 0, 0),
            Background = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new(accent, 0),
                    new(Color.FromArgb(0, accent.R, accent.G, accent.B), 1),
                },
                new Point(0, 0.5), new Point(1, 0.5)),
        };
        var panel = VStack(0,
            Text(text, 17, "Text", FontWeights.SemiBold),
            underline);
        return new Border { Child = panel, VerticalAlignment = VerticalAlignment.Center };
    }

    public static FrameworkElement EmptyState(string big, string sub = "")
    {
        var sp = new StackPanel
        {
            Margin = new Thickness(16, 40, 16, 40),
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        var title = Text(big, 15, "Text2");
        title.HorizontalAlignment = HorizontalAlignment.Center;
        sp.Children.Add(title);
        if (!string.IsNullOrEmpty(sub))
        {
            var subText = Text(sub, 12.5, "Text3", null, true);
            subText.HorizontalAlignment = HorizontalAlignment.Center;
            subText.Margin = new Thickness(0, 4, 0, 0);
            subText.TextAlignment = TextAlignment.Center;
            sp.Children.Add(subText);
        }
        return sp;
    }

    public static Border ImageHost(System.Windows.Media.ImageSource? source, double size, double radius = 10)
    {
        var bd = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(radius),
            ClipToBounds = true,
            Background = B("Surface3"),
        };
        bd.SetResourceReference(Border.BackgroundProperty, "Surface3");
        if (source != null)
        {
            bd.Child = new Image { Source = source, Stretch = Stretch.UniformToFill };
        }
        return bd;
    }
}
