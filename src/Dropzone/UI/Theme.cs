using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Dropzone.Model;
using Dropzone.Motion;
using Dropzone.Native;

namespace Dropzone.UI;

/// <summary>
/// All colours come from two choices: a background and an accent. Text, hover and edge colours are derived
/// from them, so any custom pair stays readable.
/// </summary>
internal static class Theme
{
    public const string FollowWindows = "windows";

    public static readonly (string Name, string Hex)[] Accents =
    [
        ("Sky", "#6CB6FF"), ("Mint", "#4ADEA8"), ("Lime", "#B8E04A"), ("Gold", "#F5C542"), ("Rose", "#FF6F91"),
        ("Violet", "#A78BFA"), ("Aqua", "#35D0E0"), ("Silver", "#DADDE3")
    ];

    public static readonly (string Name, string Hex)[] DarkBackgrounds =
        [("Black", "#070708"), ("Pure black", "#000000"), ("Graphite", "#1B1C20"), ("Midnight", "#0A0F1C"), ("Forest", "#08130F"), ("Wine", "#160A10")];

    public static readonly (string Name, string Hex)[] LightBackgrounds =
        [("Paper", "#FAF8F4"), ("White", "#FFFFFF"), ("Mist", "#EEF1F5"), ("Sand", "#F3ECDF")];

    private static readonly Color First = Parse(Accents[0].Hex);

    /// <summary>
    /// Deliberately not frozen: one change recolours everything drawn with it from code. Never put these in a
    /// ResourceDictionary, because WPF freezes any brush a control template picks up from there.
    /// </summary>
    public static readonly SolidColorBrush Accent = new(First);
    public static readonly SolidColorBrush AccentSoft = new(First) { Opacity = 0.2 };

    /// <summary>A faint light in the accent colour falling on the top of the panel.</summary>
    public static readonly RadialGradientBrush TopLight = new()
    {
        Center = new Point(0.5, 0), GradientOrigin = new Point(0.5, 0), RadiusX = 0.95, RadiusY = 0.45,
        GradientStops = { new GradientStop(First, 0), new GradientStop(First, 1) }
    };

    private static readonly List<FrameworkElement> Roots = [];
    private static Color _from = First, _to = First;
    private static byte _light;
    private static readonly MotionValue Mix = new(1, t =>
    {
        t = Math.Clamp(t, 0, 1);
        var c = Blend(_from, _to, t);
        Accent.Color = AccentSoft.Color = c;
        TopLight.GradientStops[0].Color = Color.FromArgb(_light, c.R, c.G, c.B);
        TopLight.GradientStops[1].Color = Color.FromArgb(0, c.R, c.G, c.B);
    });

    public static event Action? Changed;
    public static bool IsLight { get; private set; }
    public static double Corner { get; private set; } = 18;

    public static void SetAccent(Settings settings, Shelf shelf, bool animate = true)
    {
        var target = settings.Accent switch
        {
            null => TryParse(shelf.Color) ?? First,
            FollowWindows => Startup.WindowsAccent ?? First,
            var hex => TryParse(hex) ?? First
        };
        _light = (byte)Math.Round(Math.Clamp(settings.Glow, 0, 1) * 70);
        _from = Accent.Color;
        _to = target;
        // Resources change once, straight to the new colour; swapping them on every frame made WPF re-resolve
        // the whole window each time. The large drawn surfaces are what visibly glides.
        foreach (var root in Roots) PutAccent(root);
        Mix.Jump(0);
        if (animate) Mix.To(1, Spring.Smooth); else Mix.Jump(1);
    }

    /// <summary>Gives a window the accent resources and keeps them current. For the app's few long-lived windows.</summary>
    public static void Attach(FrameworkElement root)
    {
        Roots.Add(root);
        PutAccent(root);
    }

    private static void PutAccent(FrameworkElement root)
    {
        root.Resources["Accent"] = Frozen(_to);
        root.Resources["AccentSoft"] = Frozen(Color.FromArgb(51, _to.R, _to.G, _to.B));
        root.Resources["OnAccent"] = Frozen(InkOn(_to));
    }

    public static void Apply(Settings settings)
    {
        Ticker.Speed = settings.Speed > 0 ? settings.Speed : 1;
        Ticker.ReduceMotion = settings.Speed <= 0 || !SystemParameters.ClientAreaAnimation;
        Corner = settings.Corner;

        bool light = settings.Theme == ThemeChoice.Light || (settings.Theme == ThemeChoice.System && Startup.AppsUseLightTheme);
        var ground = TryParse(light ? settings.LightBackground : settings.DarkBackground) ?? Parse(light ? LightBackgrounds[0].Hex : DarkBackgrounds[0].Hex);
        var ink = InkOn(ground);
        IsLight = ink.R < 128;

        var r = Application.Current.Resources;
        void Put(string key, Color c, double alpha = 1) => r[key] = Frozen(Color.FromArgb((byte)Math.Round(255 * alpha), c.R, c.G, c.B));
        Put("Panel", ground, Math.Clamp(settings.Opacity, 0.7, 1));
        Put("Raised", Blend(ground, Colors.White, IsLight ? 0.75 : 0.065));
        Put("Ink", ink);
        Put("InkDim", Blend(ground, ink, IsLight ? 0.68 : 0.62));
        Put("PanelEdge", ink, 0.12);
        Put("Hover", ink, IsLight ? 0.05 : 0.07);
        Put("Control", ink, IsLight ? 0.08 : 0.095);
        Put("Hairline", ink, 0.08);
        Changed?.Invoke();
    }

    public static Brush Get(string key) => (Brush)Application.Current.Resources[key];

    /// <summary>Near-black or near-white, whichever reads better; pure black or white on mid tones, where every bit counts.</summary>
    public static Color InkOn(Color back)
    {
        Color dark = Color.FromRgb(0x12, 0x12, 0x14), light = Color.FromRgb(0xF6, 0xF5, 0xF2);
        bool useDark = Contrast(back, Colors.Black) >= Contrast(back, Colors.White);
        var soft = useDark ? dark : light;
        return Contrast(back, soft) >= 7 ? soft : useDark ? Colors.Black : Colors.White;
    }

    /// <summary>WCAG contrast ratio, 1 to 21.</summary>
    public static double Contrast(Color a, Color b)
    {
        double x = Luminance(a), y = Luminance(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static double Luminance(Color c)
    {
        static double Channel(byte v) { double s = v / 255.0; return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }

    public static Color Blend(Color a, Color b, double t)
    {
        byte Mixed(byte x, byte y) => (byte)Math.Round(x + (y - x) * t);
        return Color.FromRgb(Mixed(a.R, b.R), Mixed(a.G, b.G), Mixed(a.B, b.B));
    }

    /// <summary>Accepts #RGB and #RRGGBB, with or without the #.</summary>
    public static Color? TryParse(string? hex)
    {
        hex = hex?.Trim().TrimStart('#');
        if (hex is { Length: 3 }) hex = string.Concat(hex.Select(c => new string(c, 2)));
        return hex is { Length: 6 } && int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v)
            ? Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v) : null;
    }

    public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    public static SolidColorBrush BrushOf(string hex) => Frozen(TryParse(hex) ?? First);
    private static Color Parse(string hex) => TryParse(hex)!.Value;
    private static SolidColorBrush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
}
