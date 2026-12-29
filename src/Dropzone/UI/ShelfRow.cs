using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Dropzone.Motion;

namespace Dropzone.UI;

/// <summary>A list container that can glide to a new place, pop in and shrink away.</summary>
public sealed class ShelfRow : ListBoxItem
{
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly TranslateTransform _move = new();
    private readonly MotionValue _x, _y, _size, _fade;
    private bool _pressedWhileSelected;

    public ShelfRow()
    {
        RenderTransformOrigin = new Point(0.5, 0.5);
        RenderTransform = new TransformGroup { Children = { _scale, _move } };
        _x = new MotionValue(0, v => _move.X = v, 0.1);
        _y = new MotionValue(0, v => _move.Y = v, 0.1);
        _size = new MotionValue(1, v => _scale.ScaleX = _scale.ScaleY = Math.Max(0, v));
        _fade = new MotionValue(1, v => Opacity = Math.Clamp(v, 0, 1), 0.01);
    }

    public bool IsLeaving { get; private set; }

    /// <summary>Containers are reused while scrolling; start each reuse at rest.</summary>
    public void ResetMotion()
    {
        IsLeaving = false;
        _x.Jump(0); _y.Jump(0); _size.Jump(1); _fade.Jump(1);
        IsHitTestVisible = true;
    }

    /// <summary>Layout already moved this row; visually start from where it was and glide over.</summary>
    public void GlideFrom(double dx, double dy)
    {
        if (Ticker.ReduceMotion) return;
        if (dx != 0) { _x.Offset(dx); _x.To(0, Spring.Snappy); }
        if (dy != 0) { _y.Offset(dy); _y.To(0, Spring.Snappy); }
    }

    public void Enter(double delay, double fromY = -14, double fromScale = 0.9)
    {
        if (Ticker.ReduceMotion) return;
        _y.Jump(fromY); _size.Jump(fromScale); _fade.Jump(0);
        _y.To(0, Spring.Morph, delay);
        _size.To(1, Spring.Morph, delay);
        _fade.To(1, Spring.Tight, delay);
    }

    public void Leave(double delay, Action? done)
    {
        IsLeaving = true;
        IsHitTestVisible = false;
        _x.To(28, Spring.Tight, delay);
        _size.To(0.86, Spring.Tight, delay);
        _fade.To(0, new Spring(0.16, 1), delay, done);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        // Pressing on one of several selected rows may start a drag of all of them,
        // so the selection is only reduced if the button is released without dragging.
        _pressedWhileSelected = IsSelected && Keyboard.Modifiers == ModifierKeys.None;
        if (_pressedWhileSelected) { Focus(); e.Handled = true; }
        else base.OnMouseLeftButtonDown(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_pressedWhileSelected && ItemsControl.ItemsControlFromItemContainer(this) is ListBox list && list.SelectedItems.Count > 1)
        {
            list.UnselectAll();
            IsSelected = true;
        }
        _pressedWhileSelected = false;
        base.OnMouseLeftButtonUp(e);
    }
}
