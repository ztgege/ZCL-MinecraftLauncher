using System.Windows;
using System.Windows.Media;

namespace ZCL;

/// <summary>主题配色：与 Electron 版 style.css 的六套变量一致</summary>
public sealed record Palette(
    string Text, string Text2, string Text3, string Text4,
    string Accent, string AccentStrong, string AccentDark, string AccentSoft,
    string Surface, string Surface2, string Surface3,
    string Line, string LineSoft, string HoverFill, string InputBg,
    string Green, string Red, string Blue,
    string Bg1, string Bg2, string Bg3, string Bg4, string Bg5,
    string Glow1, string Glow2, string Scroll, string ScrollHover, string Shadow, bool Dark);

public static class ThemeManager
{
    public static readonly string[] Names = { "pink", "dark", "blue", "green", "purple", "azure", "ocean" };
    public static readonly string[] DarkNames = { "dark", "ocean" };

    public static string Current { get; private set; } = "pink";

    private static readonly Dictionary<string, Palette> Palettes = new()
    {
        ["pink"] = new(
            "#43333C", "#6E5865", "#997F8D", "#B9A3AE",
            "#EC6E9C", "#E0517F", "#C23C69", "#24EC6E9C",
            "#E6FFFFFF", "#F7FFFFFF", "#FFFFFFFF",
            "#40B86A8E", "#26B86A8E", "#24B86A8E", "#B8FFFFFF",
            "#4E9A57", "#CB4A42", "#4478C8",
            "#FFE0EB", "#EBD9F2", "#F7DFED", "#F0CFDF", "#EDD5E5",
            "#8CFFAFCD", "#80CDAFF0", "#59B47896", "#8CB47896", "#A85C7C", false),
        ["dark"] = new(
            "#F2E7ED", "#C4AFB9", "#9A838F", "#7E6A74",
            "#F07FA8", "#E35E8A", "#C94372", "#29F07FA8",
            "#753E2E37", "#A34C3A45", "#D15A4652",
            "#2EFFFFFF", "#1FFFFFFF", "#1CFFFFFF", "#731C1419",
            "#6BB373", "#E07068", "#6E9FE0",
            "#8096375F", "#735A1278", "#2C2027", "#251A20", "#2E222A",
            "#5296467F", "#4D7850B4", "#2EFFFFFF", "#4DFFFFFF", "#000000", true),
        ["blue"] = new(
            "#2F3D55", "#526283", "#7889A8", "#A2B0C7",
            "#4C8DF6", "#3574E0", "#275FC2", "#244C8DF6",
            "#E6FFFFFF", "#F7FFFFFF", "#FFFFFFFF",
            "#404C78BE", "#264C78BE", "#244C78BE", "#B8FFFFFF",
            "#3F9A6B", "#C45154", "#3F7BD8",
            "#DCEBFF", "#E6E0FA", "#EAF2FF", "#DCE7F9", "#E6E1F7",
            "#8C96BEFF", "#80B9AAFA", "#596E96D2", "#8C6E96D2", "#4670B4", false),
        ["green"] = new(
            "#2D4239", "#4E6B5E", "#759183", "#9FB6AA",
            "#2FA97C", "#229268", "#187A55", "#242FA97C",
            "#E6FFFFFF", "#F7FFFFFF", "#FFFFFFFF",
            "#40469673", "#26469673", "#24469673", "#B8FFFFFF",
            "#3F9A6B", "#C45154", "#4478C8",
            "#DDF6EC", "#DFF1E4", "#E9F7F0", "#DCF1E5", "#E7F5ED",
            "#8096EBBE", "#73AADCF0", "#596EAF91", "#8C6EAF91", "#3F8A6B", false),
        ["purple"] = new(
            "#3A3352", "#5E5480", "#857BA6", "#ADA5C4",
            "#8A6BE0", "#7455CE", "#5F41B4", "#248A6BE0",
            "#E6FFFFFF", "#F7FFFFFF", "#FFFFFFFF",
            "#408264C8", "#268264C8", "#248264C8", "#B8FFFFFF",
            "#4E9A57", "#CB4A42", "#4C7BD8",
            "#EDE4FF", "#E4E0FA", "#F2ECFF", "#E8E1F9", "#EEE7FA",
            "#80C8AAFF", "#73DCA9F0", "#59967DD2", "#8C967DD2", "#7860BC", false),
        ["azure"] = new(
            "#2B3846", "#556479", "#8494A8", "#A9B7C7",
            "#116ECC", "#0E5CB4", "#0A4A93", "#24116ECC",
            "#E6FFFFFF", "#F7FFFFFF", "#FFFFFFFF",
            "#40116ECC", "#26116ECC", "#24116ECC", "#B8FFFFFF",
            "#3F9A6B", "#C45154", "#116ECC",
            "#E9F1FD", "#DCE7F8", "#EAF2FE", "#DFE9F8", "#E7EDF9",
            "#8C9FC4FF", "#8093BEF0", "#594C78BE", "#8C4C78BE", "#3E6EA8", false),
        ["ocean"] = new(
            "#E6EEF8", "#B3C4DA", "#8B9DB6", "#6E819A",
            "#5AA9F0", "#3E92DF", "#2A79C4", "#295AA9F0",
            "#75202C3E", "#A328374C", "#D130425A",
            "#2EFFFFFF", "#1FFFFFFF", "#1CFFFFFF", "#730E1622",
            "#6BB373", "#E07068", "#6E9FE0",
            "#805A9AA0", "#732E4682", "#16202E", "#141C28", "#182430",
            "#523C82D2", "#4D3C5AB4", "#2EFFFFFF", "#4DFFFFFF", "#000000", true),
    };

    public static string Normalize(string? value)
    {
        var name = value == "light" ? "pink" : value;
        return name != null && Palettes.ContainsKey(name) ? name : "pink";
    }

    public static void Apply(string? theme)
    {
        var name = Normalize(theme);
        Current = name;
        var p = Palettes[name];
        var res = Application.Current.Resources;

        res["Text"] = Solid(p.Text);
        res["Text2"] = Solid(p.Text2);
        res["Text3"] = Solid(p.Text3);
        res["Text4"] = Solid(p.Text4);
        res["Accent"] = Solid(p.Accent);
        res["AccentStrong"] = Solid(p.AccentStrong);
        res["AccentDark"] = Solid(p.AccentDark);
        res["AccentSoft"] = Solid(p.AccentSoft);
        res["Surface"] = Solid(p.Surface);
        res["Surface2"] = Solid(p.Surface2);
        res["Surface3"] = Solid(p.Surface3);
        res["Line"] = Solid(p.Line);
        res["LineSoft"] = Solid(p.LineSoft);
        res["HoverFill"] = Solid(p.HoverFill);
        res["InputBg"] = Solid(p.InputBg);
        res["Green"] = Solid(p.Green);
        res["Red"] = Solid(p.Red);
        res["Blue"] = Solid(p.Blue);
        res["ScrollThumb"] = Solid(p.Scroll);
        res["ScrollThumbHover"] = Solid(p.ScrollHover);
        res["ShadowColor"] = (Color)ColorConverter.ConvertFromString(p.Shadow);

        var bg = new LinearGradientBrush
        {
            StartPoint = new Point(0.1, 0),
            EndPoint = new Point(0.9, 1),
        };
        bg.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(p.Bg3), 0));
        bg.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(p.Bg4), 0.52));
        bg.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(p.Bg5), 1));
        res["AppBackground"] = bg;

        res["Glow1"] = Radial(p.Bg1);
        res["Glow2"] = Radial(p.Bg2);
        res["Glow1Soft"] = Radial(p.Glow1);
        res["Glow2Soft"] = Radial(p.Glow2);

        // 主色相关的渐变与描边：跟随主题，避免换主题后按钮还是粉色
        var accent = (Color)ColorConverter.ConvertFromString(p.Accent);
        var accentStrong = (Color)ColorConverter.ConvertFromString(p.AccentStrong);
        res["PrimaryGradient"] = Linear(accent, accentStrong, new Point(0, 0), new Point(0.7, 1));
        res["LaunchGradient"] = Linear(Lighten(accent, 0.18), accentStrong, new Point(0, 0), new Point(0.6, 1));
        res["AvatarGradient"] = Linear(Lighten(accent, 0.24), accent, new Point(0, 0), new Point(0.7, 1));
        res["LogoTile"] = Linear(Lighten(accent, 0.18), accentStrong, new Point(0, 0), new Point(0.7, 1));
        res["ProgressFill"] = Linear(accent, accentStrong, new Point(0, 0), new Point(1, 0));
        res["AccentBorder"] = Solid(WithAlpha(accent, 0x59));
        res["AccentBorderStrong"] = Solid(WithAlpha(accent, 0x8C));
        res["AccentBorderSoft"] = Solid(WithAlpha(accent, 0x33));
    }

    private static string WithAlpha(Color color, byte alpha) => $"#{alpha:X2}{color.R:X2}{color.G:X2}{color.B:X2}";

    private static Color Lighten(Color color, double amount) => Color.FromRgb(
        (byte)(color.R + (255 - color.R) * amount),
        (byte)(color.G + (255 - color.G) * amount),
        (byte)(color.B + (255 - color.B) * amount));

    private static LinearGradientBrush Linear(Color from, Color to, Point start, Point end)
    {
        var brush = new LinearGradientBrush { StartPoint = start, EndPoint = end };
        brush.GradientStops.Add(new GradientStop(from, 0));
        brush.GradientStops.Add(new GradientStop(to, 1));
        return brush;
    }

    private static SolidColorBrush Solid(string hex) => new((Color)ColorConverter.ConvertFromString(hex));

    private static RadialGradientBrush Radial(string hex)
    {
        var color = (Color)ColorConverter.ConvertFromString(hex);
        var brush = new RadialGradientBrush
        {
            GradientOrigin = new Point(0.5, 0.5),
            Center = new Point(0.5, 0.5),
            RadiusX = 0.5,
            RadiusY = 0.5,
        };
        brush.GradientStops.Add(new GradientStop(color, 0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1));
        return brush;
    }

    public static bool IsDark => Palettes[Current].Dark;
    public static string Dark => Palettes[Current].Shadow;
}
