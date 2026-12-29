using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Dropzone.Model;
using Dropzone.Motion;
using Dropzone.Native;

namespace Dropzone.UI;

/// <summary>
/// The stack of cards that trails the cursor during a drag. It swings with your movement and flies back
/// to the shelf if the drop is cancelled. The window ignores all input, so drops reach what is under it.
/// </summary>
internal sealed class DragGhost : Window
{
    private const double W = 260, H = 130;

    private readonly Canvas _cards = new() { Width = W, Height = H, RenderTransformOrigin = new Point(0.15, 0.3) };
    private readonly RotateTransform _tilt = new();
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly MotionValue _x, _y, _angle, _size, _fade;
    private readonly List<(MotionValue Spread, double Goal)> _spreads = [];
    private nint _hwnd;
    private bool _following, _dirty;
    private Win32.POINT _home;

    public DragGhost()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = null;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        IsHitTestVisible = false;
        Width = W;
        Height = H;
        FontFamily = (FontFamily)Application.Current.FindResource("TextFont");
        _cards.RenderTransform = new TransformGroup { Children = { _scale, _tilt } };
        Content = _cards;

        _x = new MotionValue(0, _ => _dirty = true, 0.4);
        _y = new MotionValue(0, _ => _dirty = true, 0.4);
        _angle = new MotionValue(0, v => _tilt.Angle = v, 0.05);
        _size = new MotionValue(1, v => _scale.ScaleX = _scale.ScaleY = Math.Max(0, v));
        _fade = new MotionValue(0, v => _cards.Opacity = Math.Clamp(v, 0, 1), 0.01);
        Ticker.FrameDone += Commit;
    }

    public void Begin(IReadOnlyList<ShelfItem> items, FrameworkElement? from)
    {
        if (_hwnd == 0)
        {
            _hwnd = new WindowInteropHelper(this).EnsureHandle();
            Win32.AddExStyle(_hwnd, Win32.WS_EX_TRANSPARENT | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE);
        }
        Build(items);
        Win32.GetCursorPos(out _home);
        if (from is not null)
        {
            var p = from.PointToScreen(new Point(0, from.ActualHeight / 2));
            _home = new Win32.POINT { X = (int)p.X, Y = (int)p.Y };
        }

        Win32.GetCursorPos(out var cursor);
        _x.Jump(cursor.X);
        _y.Jump(cursor.Y);
        _angle.Jump(0);
        _size.Jump(0.8);
        _fade.Jump(0);
        Commit();
        Show();
        _size.To(1, Spring.Bouncy);
        _fade.To(1, Spring.Tight);
        foreach (var (spread, goal) in _spreads) spread.To(goal, Spring.Bouncy);
        _following = true;
        CompositionTarget.Rendering += Follow;
    }

    public void End(bool delivered)
    {
        if (!_following) return;
        _following = false;
        CompositionTarget.Rendering -= Follow;
        _angle.To(0, Spring.Snappy);
        if (!delivered)
        {
            _x.To(_home.X, Spring.Snappy);
            _y.To(_home.Y, Spring.Snappy);
        }
        _size.To(delivered ? 0.6 : 0.85, delivered ? Spring.Snappy : Spring.Smooth);
        _fade.To(0, new Spring(delivered ? 0.2 : 0.4, 1), delivered ? 0 : 0.08, () => { if (!_following) Hide(); });
    }

    private void Follow(object? sender, EventArgs e)
    {
        Win32.GetCursorPos(out var p);
        if (_x.Target != p.X) _x.To(p.X, new Spring(0.11, 1));
        if (_y.Target != p.Y) _y.To(p.Y, new Spring(0.11, 1));
        double lean = Math.Clamp(_x.Velocity / 170, -13, 13);
        if (Math.Abs(lean - _angle.Target) > 0.2) _angle.To(lean, new Spring(0.35, 0.55));
    }

    private void Commit()
    {
        if (!_dirty || _hwnd == 0) return;
        _dirty = false;
        double s = VisualTreeHelper.GetDpi(this).DpiScaleX;
        Win32.SetWindowPos(_hwnd, Win32.HWND_TOPMOST, (int)(_x.Value - 14 * s), (int)(_y.Value - 24 * s), 0, 0,
            Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER);
    }

    private void Build(IReadOnlyList<ShelfItem> items)
    {
        _cards.Children.Clear();
        _spreads.Clear();
        int shown = Math.Min(3, items.Count);
        for (int i = shown - 1; i >= 0; i--)
        {
            var angle = new RotateTransform();
            var card = Card(items[i]);
            card.RenderTransformOrigin = new Point(0.1, 0.5);
            card.RenderTransform = angle;
            card.Opacity = 1 - i * 0.12;
            Canvas.SetLeft(card, 26 + i * 5);
            Canvas.SetTop(card, 34 + i * 6);
            _cards.Children.Add(card);
            if (i > 0) _spreads.Add((new MotionValue(0, v => angle.Angle = v, 0.05), i * 4.5));
        }
        if (items.Count < 2) return;
        var badge = new Border
        {
            MinWidth = 22, Height = 22, CornerRadius = new CornerRadius(11), Padding = new Thickness(6, 0, 6, 0), Background = Theme.Accent,
            Child = new TextBlock { Text = items.Count.ToString("N0"), Foreground = new SolidColorBrush(Theme.InkOn(Theme.Accent.Color)), FontWeight = FontWeights.SemiBold, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        Canvas.SetLeft(badge, 16);
        Canvas.SetTop(badge, 24);
        _cards.Children.Add(badge);
    }

    private static Border Card(ShelfItem item)
    {
        var row = new DockPanel { LastChildFill = true };
        var pic = new ThumbView { Item = item, Source = item.Thumb, Width = 34, Height = 34, Margin = new Thickness(0, 0, 10, 0) };
        DockPanel.SetDock(pic, System.Windows.Controls.Dock.Left);
        row.Children.Add(pic);
        row.Children.Add(new TextBlock
        {
            Text = item.Title, Foreground = Theme.Get("Ink"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
        });
        return new Border
        {
            Width = 196, Height = 50, Padding = new Thickness(8), CornerRadius = new CornerRadius(12), Background = Theme.Get("Raised"),
            BorderBrush = Theme.Get("PanelEdge"), BorderThickness = new Thickness(1), Child = row
        };
    }
}
