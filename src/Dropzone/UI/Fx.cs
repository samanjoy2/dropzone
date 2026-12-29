using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Dropzone.Motion;

namespace Dropzone.UI;

/// <summary>Attached behaviours. <c>ui:Fx.Press="True"</c> gives any control a springy press.</summary>
public static class Fx
{
    public static readonly DependencyProperty PressProperty = DependencyProperty.RegisterAttached(
        "Press", typeof(bool), typeof(Fx), new PropertyMetadata(false, OnPressChanged));

    private static readonly DependencyProperty ScaleProperty = DependencyProperty.RegisterAttached(
        "Scale", typeof(MotionValue), typeof(Fx));

    public static bool GetPress(DependencyObject d) => (bool)d.GetValue(PressProperty);
    public static void SetPress(DependencyObject d, bool value) => d.SetValue(PressProperty, value);

    private static void OnPressChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement el || e.NewValue is not true) return;
        el.PreviewMouseLeftButtonDown += (_, _) => Of(el).To(0.88, Spring.Tight);
        el.PreviewMouseLeftButtonUp += (_, _) => Of(el).To(1, Spring.Bouncy);
        el.MouseLeave += (_, _) => { if (el.GetValue(ScaleProperty) is MotionValue m && m.Target != 1) m.To(1, Spring.Bouncy); };
    }

    /// <summary>A quick pulse, used when a number changes or something lands.</summary>
    public static void Pop(FrameworkElement el, double from = 1.25)
    {
        if (Ticker.ReduceMotion) return;
        var m = Of(el);
        m.Jump(from);
        m.To(1, Spring.Bouncy);
    }

    private static MotionValue Of(FrameworkElement el)
    {
        if (el.GetValue(ScaleProperty) is MotionValue existing) return existing;
        var scale = new ScaleTransform(1, 1);
        el.RenderTransformOrigin = new Point(0.5, 0.5);
        el.RenderTransform = scale;
        var value = new MotionValue(1, v => scale.ScaleX = scale.ScaleY = v);
        el.SetValue(ScaleProperty, value);
        return value;
    }
}
