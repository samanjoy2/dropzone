using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dropzone.Model;

namespace Dropzone.UI;

public sealed class ShelfListBox : ListBox
{
    private readonly Queue<ShelfItem> _offscreen = new();
    private Point _pressedAt;
    private bool _pressed;
    private int _anchor;

    public static readonly DependencyProperty IsGridProperty = DependencyProperty.Register(nameof(IsGrid), typeof(bool), typeof(ShelfListBox),
        new PropertyMetadata(false, (d, _) => ((ShelfListBox)d).Flow?.InvalidateMeasure()));

    public bool IsGrid { get => (bool)GetValue(IsGridProperty); set => SetValue(IsGridProperty, value); }

    public static readonly DependencyProperty RowHeightProperty = DependencyProperty.Register(nameof(RowHeight), typeof(double), typeof(ShelfListBox),
        new PropertyMetadata(58.0, (d, _) => ((ShelfListBox)d).Flow?.InvalidateMeasure()));

    public double RowHeight { get => (double)GetValue(RowHeightProperty); set => SetValue(RowHeightProperty, value); }

    internal FlowPanel? Flow { get; set; }

    public event Action<ShelfItem>? DragStarted;
    public event Action<ShelfItem>? ItemActivated;

    public IReadOnlyList<ShelfItem> Selection => [.. Items.Cast<ShelfItem>().Where(SelectedItems.Contains)];

    public ShelfRow? RowOf(ShelfItem item) => ItemContainerGenerator.ContainerFromItem(item) as ShelfRow;

    protected override DependencyObject GetContainerForItemOverride() => new ShelfRow();
    protected override bool IsItemItsOwnContainerOverride(object item) => item is ShelfRow;

    protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
    {
        base.PrepareContainerForItemOverride(element, item);
        ((ShelfRow)element).ResetMotion();
        System.Windows.Automation.AutomationProperties.SetName(element, ((ShelfItem)item).Title);
    }

    protected override void ClearContainerForItemOverride(DependencyObject element, object item)
    {
        base.ClearContainerForItemOverride(element, item);
        // Keep recently seen thumbnails so scrolling back is instant, and let go of the rest.
        if (item is not ShelfItem gone) return;
        _offscreen.Enqueue(gone);
        while (_offscreen.Count > 150)
        {
            var old = _offscreen.Dequeue();
            if (RowOf(old) is null) old.ReleaseThumb();
        }
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        _pressedAt = e.GetPosition(this);
        _pressed = ItemAt(e.OriginalSource) is not null && !IsInsideButton(e.OriginalSource);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (ItemAt(e.OriginalSource) is null) { UnselectAll(); Focus(); }
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (!_pressed || e.LeftButton != MouseButtonState.Pressed) { _pressed = false; return; }
        var d = e.GetPosition(this) - _pressedAt;
        if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _pressed = false;
        if (InputHitTest(_pressedAt) is not { } hit || ItemAt(hit) is not { } item) return;
        ReleaseMouseCapture(); // ListBox captures the mouse to sweep-select; dragging replaces that here.
        e.Handled = true;
        DragStarted?.Invoke(item);
    }

    protected override void OnMouseDoubleClick(MouseButtonEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.ChangedButton == MouseButton.Left && !IsInsideButton(e.OriginalSource) && ItemAt(e.OriginalSource) is { } item)
            ItemActivated?.Invoke(item);
    }

    protected override void OnSelectionChanged(SelectionChangedEventArgs e)
    {
        base.OnSelectionChanged(e);
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && e.AddedItems.Count > 0) _anchor = Items.IndexOf(e.AddedItems[^1]);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        int columns = Flow?.Columns ?? 1;
        int step = e.Key switch
        {
            Key.Down => columns, Key.Up => -columns,
            Key.Right when IsGrid => 1, Key.Left when IsGrid => -1,
            Key.PageDown => columns * 6, Key.PageUp => -columns * 6,
            Key.Home => -Items.Count, Key.End => Items.Count,
            _ => 0
        };
        if (step == 0 || Items.Count == 0 || Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { base.OnKeyDown(e); return; }

        e.Handled = true;
        int from = Keyboard.FocusedElement is ShelfRow row ? ItemContainerGenerator.IndexFromContainer(row) : SelectedIndex;
        int to = from < 0 ? 0 : Math.Clamp(from + step, 0, Items.Count - 1);
        MoveTo(to, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
    }

    public void MoveTo(int index, bool extend = false)
    {
        if (index < 0 || index >= Items.Count) return;
        if (extend)
        {
            int a = Math.Clamp(_anchor, 0, Items.Count - 1);
            SetSelectedItems(Enumerable.Range(Math.Min(a, index), Math.Abs(a - index) + 1).Select(i => Items[i]));
        }
        else SelectedIndex = index;
        Flow?.Reveal(index);
        UpdateLayout();
        (ItemContainerGenerator.ContainerFromIndex(index) as ShelfRow)?.Focus();
    }

    public ShelfItem? ItemAt(object? source)
    {
        var d = source as DependencyObject;
        while (d is not null and not ShelfRow) d = Above(d);
        return (d as ShelfRow)?.DataContext as ShelfItem;
    }

    private bool IsInsideButton(object source)
    {
        for (var d = source as DependencyObject; d is not null && d != this; d = Above(d))
            if (d is System.Windows.Controls.Primitives.ButtonBase or System.Windows.Controls.Primitives.ScrollBar) return true;
        return false;
    }

    private static DependencyObject? Above(DependencyObject d) =>
        d is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
}
