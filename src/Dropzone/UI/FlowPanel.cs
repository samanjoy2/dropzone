using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Dropzone.Model;
using Dropzone.Motion;

namespace Dropzone.UI;

/// <summary>
/// Virtualizing panel for both the list and the grid. Only rows on screen exist, so 10 items and
/// 10,000 cost the same. Whenever an item's place changes (add, remove, reorder, list to grid) its row
/// glides from the old place to the new one.
/// </summary>
public sealed class FlowPanel : VirtualizingPanel, IScrollInfo
{
    private const double TileHeight = 122, MinTileWidth = 98, Pad = 2;

    private sealed class Place { public double X, Y; }

    private readonly ConditionalWeakTable<object, Place> _places = [];
    private readonly MotionValue _scroll;
    private Size _viewport, _extent;
    private double _lastWidth;
    private int _lastColumns, _first, _last = -1;
    private bool _lastGrid;

    public FlowPanel()
    {
        _scroll = new MotionValue(0, OnScrolled, 0.3);
        RenderOptions.SetClearTypeHint(this, ClearTypeHint.Auto);
    }

    private ShelfListBox? Owner => ItemsControl.GetItemsOwner(this) as ShelfListBox;
    public double RowHeight => Owner?.RowHeight ?? 58;
    private bool IsGrid => Owner?.IsGrid == true;
    private double CellHeight => IsGrid ? TileHeight : RowHeight;
    public int Columns { get; private set; } = 1;

    protected override Size MeasureOverride(Size available)
    {
        var owner = Owner;
        if (owner is null) return default;
        owner.Flow = this;

        double width = double.IsInfinity(available.Width) ? 300 : available.Width;
        double height = double.IsInfinity(available.Height) ? 600 : available.Height;
        int count = owner.Items.Count;
        Columns = IsGrid ? Math.Max(1, (int)(width / MinTileWidth)) : 1;
        int rows = (count + Columns - 1) / Columns;
        var extent = new Size(width, rows * CellHeight + Pad * 2);
        var viewport = new Size(width, height);
        if (extent != _extent || viewport != _viewport)
        {
            _extent = extent;
            _viewport = viewport;
            double max = Math.Max(0, extent.Height - height);
            if (_scroll.Target > max) _scroll.Jump(max);
            ScrollOwner?.InvalidateScrollInfo();
        }

        (_first, _last) = VisibleRange(count);
        Realize(new Size(width / Columns, CellHeight));
        return viewport;
    }

    private (int First, int Last) VisibleRange(int count)
    {
        if (count == 0) return (0, -1);
        int top = Math.Max(0, (int)((_scroll.Value - Pad) / CellHeight) - 1);
        int bottom = (int)((_scroll.Value + _viewport.Height) / CellHeight) + 1;
        return (Math.Min(top * Columns, count - 1), Math.Min((bottom + 1) * Columns - 1, count - 1));
    }

    private void Realize(Size cell)
    {
        var children = InternalChildren; // Must be touched before the generator is usable.
        var generator = (IRecyclingItemContainerGenerator)ItemContainerGenerator;

        for (int i = children.Count - 1; i >= 0; i--)
        {
            var position = new GeneratorPosition(i, 0);
            int index = generator.IndexFromGeneratorPosition(position);
            if (index >= _first && index <= _last) continue;
            if (index >= 0) generator.Recycle(position, 1);
            RemoveInternalChildRange(i, 1);
        }
        if (_last < _first) return;

        var start = generator.GeneratorPositionFromIndex(_first);
        int slot = start.Offset == 0 ? start.Index : start.Index + 1;
        using (generator.StartAt(start, GeneratorDirection.Forward, true))
        {
            for (int index = _first; index <= _last; index++, slot++)
            {
                if (generator.GenerateNext(out _) is not UIElement child) break;
                if (slot >= children.Count) AddInternalChild(child);
                else if (children[slot] != child) InsertInternalChild(slot, child);
                else { child.Measure(cell); continue; }
                generator.PrepareItemContainer(child);
                child.Measure(cell);
            }
        }
    }

    protected override Size ArrangeOverride(Size final)
    {
        var owner = Owner;
        if (owner is null) return final;
        var generator = (IItemContainerGenerator)ItemContainerGenerator;
        double cellWidth = final.Width / Columns, cellHeight = CellHeight;

        // While the user resizes the shelf, tiles should track the edge directly instead of chasing it.
        bool glide = final.Width == _lastWidth || Columns != _lastColumns || IsGrid != _lastGrid;
        _lastWidth = final.Width;
        _lastColumns = Columns;
        _lastGrid = IsGrid;

        for (int i = 0; i < InternalChildren.Count; i++)
        {
            int index = generator.IndexFromGeneratorPosition(new GeneratorPosition(i, 0));
            if (index < 0) continue;
            double x = index % Columns * cellWidth, y = index / Columns * cellHeight + Pad;
            var child = InternalChildren[i];
            child.Arrange(new Rect(x, y - _scroll.Value, cellWidth, cellHeight));

            var item = owner.Items[index];
            if (child is not ShelfRow row) continue;
            if (item is ShelfItem { EnterDelay: >= 0 } fresh)
            {
                row.Enter(fresh.EnterDelay);
                fresh.EnterDelay = -1;
                _places.AddOrUpdate(item, new Place { X = x, Y = y });
                continue;
            }
            if (!_places.TryGetValue(item, out var place)) { _places.Add(item, new Place { X = x, Y = y }); continue; }
            double dx = place.X - x, dy = place.Y - y;
            place.X = x;
            place.Y = y;
            // Places can be stale for items that were off screen; do not send those flying across the list.
            if (glide && (dx != 0 || dy != 0) && Math.Abs(dy) <= _viewport.Height && !row.IsLeaving) row.GlideFrom(dx, dy);
        }
        return final;
    }

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        base.OnItemsChanged(sender, args);
        switch (args.Action)
        {
            case System.Collections.Specialized.NotifyCollectionChangedAction.Remove:
            case System.Collections.Specialized.NotifyCollectionChangedAction.Replace:
                RemoveInternalChildRange(args.Position.Index, args.ItemUICount);
                break;
            case System.Collections.Specialized.NotifyCollectionChangedAction.Move:
                RemoveInternalChildRange(args.OldPosition.Index, args.ItemUICount);
                break;
        }
    }

    protected override void BringIndexIntoView(int index) => Reveal(index);

    public void Reveal(int index)
    {
        double top = index / Columns * CellHeight, bottom = top + CellHeight + Pad * 2;
        double target = _scroll.Target;
        if (top < target) target = top;
        else if (bottom > target + _viewport.Height) target = bottom - _viewport.Height;
        else return;
        ScrollTo(target, true);
    }

    /// <summary>Position in the list where something dropped at this point should be inserted.</summary>
    public int InsertIndexAt(Point p)
    {
        int count = Owner?.Items.Count ?? 0;
        double y = p.Y + _scroll.Value - Pad;
        if (!IsGrid) return Math.Clamp((int)Math.Round(y / RowHeight), 0, count);
        int row = Math.Max(0, (int)(y / TileHeight));
        int column = Math.Clamp((int)Math.Round(p.X / (_viewport.Width / Columns)), 0, Columns);
        return Math.Clamp(row * Columns + column, 0, count);
    }

    public IEnumerable<ShelfRow> Rows => InternalChildren.OfType<ShelfRow>();

    public void ScrollTo(double offset, bool smooth)
    {
        offset = Math.Clamp(offset, 0, Math.Max(0, _extent.Height - _viewport.Height));
        if (smooth) _scroll.To(offset, new Spring(0.24, 1)); else _scroll.Jump(offset);
    }

    private void OnScrolled(double offset)
    {
        if (Owner is { } owner && VisibleRange(owner.Items.Count) != (_first, _last)) InvalidateMeasure();
        InvalidateArrange();
        ScrollOwner?.InvalidateScrollInfo();
    }

    // IScrollInfo
    public ScrollViewer? ScrollOwner { get; set; }
    public bool CanVerticallyScroll { get; set; }
    public bool CanHorizontallyScroll { get; set; }
    public double ExtentWidth => _extent.Width;
    public double ExtentHeight => _extent.Height;
    public double ViewportWidth => _viewport.Width;
    public double ViewportHeight => _viewport.Height;
    public double HorizontalOffset => 0;
    public double VerticalOffset => _scroll.Value;
    public void SetVerticalOffset(double offset) => ScrollTo(offset, false);
    public void SetHorizontalOffset(double offset) { }
    public void LineUp() => ScrollTo(_scroll.Target - RowHeight, true);
    public void LineDown() => ScrollTo(_scroll.Target + RowHeight, true);
    public void PageUp() => ScrollTo(_scroll.Target - _viewport.Height, true);
    public void PageDown() => ScrollTo(_scroll.Target + _viewport.Height, true);
    public void MouseWheelUp() { }
    public void MouseWheelDown() { }
    public void LineLeft() { }
    public void LineRight() { }
    public void PageLeft() { }
    public void PageRight() { }
    public void MouseWheelLeft() { }
    public void MouseWheelRight() { }
    public Rect MakeVisible(Visual visual, Rect rectangle) => rectangle; // Reveal() handles this.

    protected override void OnMouseWheel(System.Windows.Input.MouseWheelEventArgs e)
    {
        if (_extent.Height <= _viewport.Height) return;
        ScrollTo(_scroll.Target - e.Delta * 0.9, true); // Uses the real delta, so touchpads stay fine-grained.
        e.Handled = true;
    }
}
