using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Dropzone.UI;

/// <summary>A compact colour picker: shade field, hue bar and hex box. Reports changes while dragging.</summary>
internal sealed class ColorPicker : StackPanel
{
    private readonly Field _field, _hue;
    private readonly TextBox _hex;
    private double _h, _s, _v;
    private bool _writing;

    public event Action<string>? Picked;

    public ColorPicker(string hex)
    {
        Margin = new Thickness(0, 10, 0, 4);
        _field = new Field(DrawShades, p => { _s = p.X; _v = 1 - p.Y; Report(); }) { Height = 120, Focusable = false };
        _hue = new Field(DrawHue, p => { _h = p.X * 359.99; Report(); }) { Height = 16, Margin = new Thickness(0, 10, 0, 10), Focusable = false };
        _hex = new TextBox
        {
            Width = 96, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 5, 8, 5), BorderThickness = new Thickness(0), FontSize = 12.5,
            CharacterCasing = CharacterCasing.Upper, MaxLength = 7
        };
        System.Windows.Automation.AutomationProperties.SetName(_hex, "Hex colour");
        _hex.SetResourceReference(Control.BackgroundProperty, "Control");
        _hex.SetResourceReference(Control.ForegroundProperty, "Ink");
        _hex.SetResourceReference(TextBox.CaretBrushProperty, "Ink");
        _hex.TextChanged += (_, _) =>
        {
            if (_writing || Theme.TryParse(_hex.Text) is not { } c || _hex.Text.Trim('#', ' ').Length != 6) return;
            (_h, _s, _v) = ToHsv(c);
            Redraw();
            Picked?.Invoke(Theme.Hex(c));
        };
        Children.Add(_field);
        Children.Add(_hue);
        Children.Add(_hex);
        Set(hex);
    }

    public void Set(string hex)
    {
        (_h, _s, _v) = ToHsv(Theme.TryParse(hex) ?? Colors.White);
        Write();
        Redraw();
    }

    private void Report()
    {
        Write();
        Redraw();
        Picked?.Invoke(_hex.Text);
    }

    private void Write()
    {
        _writing = true;
        _hex.Text = Theme.Hex(FromHsv(_h, _s, _v));
        _writing = false;
    }

    private void Redraw() { _field.InvalidateVisual(); _hue.InvalidateVisual(); }

    private void DrawShades(DrawingContext dc, Size size)
    {
        var box = new Rect(size);
        dc.DrawRoundedRectangle(new LinearGradientBrush(Colors.White, FromHsv(_h, 1, 1), 0), null, box, 9, 9);
        dc.DrawRoundedRectangle(new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90), null, box, 9, 9);
        DrawKnob(dc, new Point(_s * size.Width, (1 - _v) * size.Height), size, FromHsv(_h, _s, _v));
    }

    private void DrawHue(DrawingContext dc, Size size)
    {
        var stops = new GradientStopCollection(Enumerable.Range(0, 7).Select(i => new GradientStop(FromHsv(i * 60 % 360, 1, 1), i / 6.0)));
        dc.DrawRoundedRectangle(new LinearGradientBrush(stops, 0), null, new Rect(size), 8, 8);
        DrawKnob(dc, new Point(_h / 360 * size.Width, size.Height / 2), size, FromHsv(_h, 1, 1));
    }

    private static void DrawKnob(DrawingContext dc, Point p, Size size, Color fill)
    {
        p = new Point(Math.Clamp(p.X, 8, Math.Max(8, size.Width - 8)), Math.Clamp(p.Y, 8, Math.Max(8, size.Height - 8)));
        dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)), 4), p, 7, 7);
        dc.DrawEllipse(new SolidColorBrush(fill), new Pen(Brushes.White, 2), p, 7, 7);
    }

    internal static Color FromHsv(double h, double s, double v)
    {
        double C(double n) { double k = (n + h / 60) % 6; return v - v * s * Math.Max(0, Math.Min(Math.Min(k, 4 - k), 1)); }
        return Color.FromRgb((byte)Math.Round(C(5) * 255), (byte)Math.Round(C(3) * 255), (byte)Math.Round(C(1) * 255));
    }

    internal static (double H, double S, double V) ToHsv(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, max = Math.Max(r, Math.Max(g, b)), d = max - Math.Min(r, Math.Min(g, b));
        double h = d == 0 ? 0 : max == r ? (g - b) / d : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return ((h * 60 + 360) % 360, max == 0 ? 0 : d / max, max);
    }

    private sealed class Field(Action<DrawingContext, Size> draw, Action<Point> pick) : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc) { if (ActualWidth > 0) draw(dc, RenderSize); }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { CaptureMouse(); Pick(e); e.Handled = true; }
        protected override void OnMouseMove(MouseEventArgs e) { if (IsMouseCaptured) Pick(e); }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();
        private void Pick(MouseEventArgs e)
        {
            var p = e.GetPosition(this);
            pick(new Point(Math.Clamp(p.X / ActualWidth, 0, 1), Math.Clamp(p.Y / ActualHeight, 0, 1)));
        }
    }
}
