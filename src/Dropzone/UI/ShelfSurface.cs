using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Dropzone.Motion;

namespace Dropzone.UI;

/// <summary>
/// Draws the shelf's body: shadow, fill, edge and drop feedback. Morphing between the edge tab and the
/// open panel only changes this one drawing, so no layout runs while it animates.
/// </summary>
public sealed class ShelfSurface : FrameworkElement
{
    private const int Blur = 24, Corner = 20, Middle = 4;
    private static readonly CroppedBitmap[] ShadowSlices = BuildShadow();

    // Brighter on top, like a bevel catching light. This is what lifts a black panel off a dark wallpaper.
    private static readonly Pen DarkEdge = EdgePen(0x3C, 0x16), LightEdge = EdgePen(0x14, 0x2A, black: true);

    private static Pen EdgePen(byte top, byte bottom, bool black = false)
    {
        byte c = black ? (byte)0 : (byte)255;
        var pen = new Pen(new LinearGradientBrush(Color.FromArgb(top, c, c, c), Color.FromArgb(bottom, c, c, c), 90), 1);
        pen.Freeze();
        return pen;
    }

    private readonly MotionValue _glow, _ripple;
    private readonly DashStyle _dash = new([4, 4], 0);
    private readonly Pen _dashPen;
    private Rect _rect;
    private double _radius = 18;
    private Point _rippleAt;
    private bool _dashMoving;

    public ShelfSurface()
    {
        _dashPen = new Pen(Theme.Accent, 1.5) { DashStyle = _dash, DashCap = PenLineCap.Round };
        _glow = new MotionValue(0, _ => InvalidateVisual());
        _ripple = new MotionValue(1, _ => InvalidateVisual());
        Loaded += (_, _) => Theme.Changed += InvalidateVisual;
        Unloaded += (_, _) => Theme.Changed -= InvalidateVisual;
    }

    public void SetShape(Rect rect, double radius)
    {
        if (rect == _rect && radius == _radius) return;
        _rect = rect;
        _radius = radius;
        InvalidateVisual();
    }

    public void SetDropHint(bool on)
    {
        if (on && !_dashMoving)
            _dash.BeginAnimation(DashStyle.OffsetProperty, new DoubleAnimation(0, -8, TimeSpan.FromSeconds(0.7)) { RepeatBehavior = RepeatBehavior.Forever });
        _dashMoving = on;
        _glow.To(on ? 1 : 0, Spring.Snappy, 0, () => { if (!_dashMoving) _dash.BeginAnimation(DashStyle.OffsetProperty, null); });
    }

    public void Ripple(Point at)
    {
        _rippleAt = at;
        _ripple.Jump(0);
        _ripple.To(1, new Spring(0.75, 1));
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_rect.Width <= 0 || _rect.Height <= 0) return;
        DrawShadow(dc);

        dc.DrawRoundedRectangle(Theme.Get("Panel"), null, _rect, _radius, _radius);

        bool tall = _rect.Height > 160;
        if (tall) dc.DrawRoundedRectangle(Theme.TopLight, null, _rect, _radius, _radius);

        double glow = Math.Clamp(_glow.Value, 0, 1), ripple = Math.Clamp(_ripple.Value, 0, 1);
        if (ripple < 1)
        {
            var clip = new RectangleGeometry(_rect, _radius, _radius);
            clip.Freeze();
            dc.PushClip(clip);
            dc.PushOpacity((1 - ripple) * 0.45);
            double r = 20 + ripple * 420;
            dc.DrawEllipse(Theme.Accent, null, _rippleAt, r, r);
            dc.Pop();
            dc.Pop();
        }

        var inner = Rect.Inflate(_rect, -0.5, -0.5);
        dc.DrawRoundedRectangle(null, Theme.IsLight ? LightEdge : DarkEdge, inner, _radius - 0.5, _radius - 0.5);

        if (glow > 0.01)
        {
            dc.PushOpacity(glow);
            dc.DrawRoundedRectangle(Theme.AccentSoft, null, _rect, _radius, _radius);
            if (_rect.Width > 80)
            {
                double inset = 9 + (1 - glow) * 10;
                var dashed = Rect.Inflate(_rect, -inset, -inset);
                double r = Math.Max(4, _radius - 8);
                dc.DrawRoundedRectangle(null, _dashPen, dashed, r, r);
            }
            dc.Pop();
        }
    }

    private void DrawShadow(DrawingContext dc)
    {
        double cx = Math.Min(Corner, _rect.Width / 2), cy = Math.Min(Corner, _rect.Height / 2);
        double[] xs = [_rect.Left - Blur, _rect.Left + cx, _rect.Right - cx, _rect.Right + Blur];
        double[] ys = [_rect.Top - Blur + 5, _rect.Top + cy + 5, _rect.Bottom - cy + 5, _rect.Bottom + Blur + 5];
        for (int row = 0; row < 3; row++)
            for (int col = 0; col < 3; col++)
            {
                double w = xs[col + 1] - xs[col], h = ys[row + 1] - ys[row];
                if (w > 0 && h > 0) dc.DrawImage(ShadowSlices[row * 3 + col], new Rect(xs[col], ys[row], w, h));
            }
    }

    /// <summary>
    /// Computes a soft shadow once and slices it in nine. A live DropShadowEffect would re-blur the
    /// whole window on every animated frame.
    /// </summary>
    private static CroppedBitmap[] BuildShadow()
    {
        const int size = 2 * (Blur + Corner) + Middle;
        var pixels = new byte[size * size * 4];
        const double half = size / 2.0, box = half - Blur, r = 18;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                double qx = Math.Abs(x + 0.5 - half) - box + r, qy = Math.Abs(y + 0.5 - half) - box + r;
                double d = Math.Sqrt(Math.Pow(Math.Max(qx, 0), 2) + Math.Pow(Math.Max(qy, 0), 2)) + Math.Min(Math.Max(qx, qy), 0) - r;
                double t = Math.Clamp((d + 8) / (Blur + 8), 0, 1);
                pixels[(y * size + x) * 4 + 3] = (byte)(110 * Math.Pow(1 - t, 2.6));
            }
        var full = BitmapSource.Create(size, size, 96, 96, PixelFormats.Pbgra32, null, pixels, size * 4);
        int[] at = [0, Blur + Corner, Blur + Corner + Middle, size];
        var slices = new CroppedBitmap[9];
        for (int row = 0; row < 3; row++)
            for (int col = 0; col < 3; col++)
            {
                var s = new CroppedBitmap(full, new Int32Rect(at[col], at[row], at[col + 1] - at[col], at[row + 1] - at[row]));
                s.Freeze();
                slices[row * 3 + col] = s;
            }
        return slices;
    }
}
