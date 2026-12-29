using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Dropzone.Model;
using Dropzone.Motion;
using Dropzone.Native;
using Microsoft.Win32;

namespace Dropzone.UI;

/// <summary>Everything that enters or leaves the shelf: drag and drop, clipboard, batch actions, toasts.</summary>
public partial class ShelfWindow
{
    private readonly DropImage _dropImage = new();
    private readonly DragGhost _ghost = new();
    private readonly DispatcherTimer _tabHover = new() { Interval = TimeSpan.FromMilliseconds(320) };
    private IReadOnlyList<ShelfItem>? _dragItems;
    private Shelf? _hoverShelf;
    private bool _dropping, _droppedInside, _leaving;
    private uint _ownClipboard;

    // ---------------------------------------------------------------- Drop in

    protected override void OnDragEnter(DragEventArgs e)
    {
        base.OnDragEnter(e);
        _idle.Stop();
        if (_leaving && _dropping) { _leaving = false; e.Effects = EffectFor(e); e.Handled = true; return; } // Only crossed into another element.
        _leaving = false;
        if (_dragItems is null && !DropReader.CanRead(e.Data)) { e.Effects = DragDropEffects.None; e.Handled = true; return; }
        _dropping = true;
        Open(false);
        e.Effects = EffectFor(e);
        if (_dragItems is null)
        {
            _dropImage.Enter(_hwnd, e.Data, e.Effects);
            Surface.SetDropHint(true);
            ShowDropCaption($"Add to {_library.Active.Name}");
        }
        e.Handled = true;
    }

    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        e.Handled = true;
        _leaving = false;
        if (!_dropping) { e.Effects = DragDropEffects.None; return; }
        e.Effects = EffectFor(e);
        if (_dragItems is null) _dropImage.Over(e.Effects);
        TrackTabHover(e.GetPosition(this));
        if (_dragItems is not null) ShowInsertLine(e.GetPosition(List));
    }

    protected override void OnDragLeave(DragEventArgs e)
    {
        base.OnDragLeave(e);
        e.Handled = true;
        // WPF also raises this when crossing between elements, followed at once by DragEnter. The cursor
        // position cannot tell the two apart: pressing Esc cancels a drag while still over the shelf.
        _leaving = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (!_leaving) return;
            _leaving = false;
            if (_dragItems is null) _dropImage.Leave();
            EndDropHint();
            RestartIdle();
        });
    }

    protected override async void OnDrop(DragEventArgs e)
    {
        base.OnDrop(e);
        e.Handled = true;
        _leaving = false;
        if (!_dropping) return;
        e.Effects = EffectFor(e);
        var at = e.GetPosition(Surface);
        var target = _hoverShelf ?? _library.Active;

        if (_dragItems is { } moving)
        {
            _droppedInside = true;
            int index = List.Flow?.InsertIndexAt(e.GetPosition(List)) ?? 0;
            EndDropHint();
            DropInside(moving, target, index);
            return;
        }

        DropContent content;
        try
        {
            _dropImage.Drop(e.Data, e.Effects);
            content = DropReader.Read(e.Data); // Needs the source app, so it cannot be deferred.
        }
        finally { EndDropHint(); }
        Surface.Ripple(at);
        if (target != _library.Active) SelectShelf(target);
        await AddContent(content, target);
        RestartIdle();
    }

    private void DropInside(IReadOnlyList<ShelfItem> moving, Shelf target, int index)
    {
        // Dragging can switch the visible shelf, so look up where the items actually live.
        var from = _library.Shelves.FirstOrDefault(s => s.Items.Contains(moving[0]));
        if (from is null) return;
        if (from != target)
        {
            foreach (var item in moving) from.Items.Remove(item);
            for (int i = 0; i < moving.Count; i++)
            {
                moving[i].EnterDelay = Math.Min(i, 12) * 0.025;
                target.Items.Insert(Math.Min(index + i, target.Items.Count), moving[i]);
            }
            if (target != _library.Active) SelectShelf(target);
        }
        else if (_filter is null)
        {
            var before = index < from.Items.Count ? from.Items.Skip(index).FirstOrDefault(i => !moving.Contains(i)) : null;
            foreach (var item in moving)
            {
                int old = from.Items.IndexOf(item);
                int to = before is null ? from.Items.Count - 1 : from.Items.IndexOf(before);
                if (before is not null && old < to) to--;
                if (old != to) from.Items.Move(old, to);
            }
        }
        _library.Save();
    }

    private static DragDropEffects EffectFor(DragEventArgs e) =>
        e.AllowedEffects.HasFlag(DragDropEffects.Copy) ? DragDropEffects.Copy :
        e.AllowedEffects.HasFlag(DragDropEffects.Link) ? DragDropEffects.Link : DragDropEffects.None;

    /// <summary>Holding a drag over another shelf's tab opens that shelf.</summary>
    private void TrackTabHover(Point p)
    {
        Shelf? over = null;
        if (InputHitTest(p) is DependencyObject hit)
            for (var d = hit; d is not null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
                if (d is RadioButton { DataContext: Shelf shelf }) { over = shelf; break; }
        if (over == _hoverShelf) return;
        _hoverShelf = over;
        _tabHover.Stop();
        if (over is not null && over != _library.Active) _tabHover.Start();
        if (_dragItems is null) ShowDropCaption($"Add to {(over ?? _library.Active).Name}");
    }

    private void OnTabHover(object? sender, EventArgs e)
    {
        _tabHover.Stop();
        if (_hoverShelf is { } shelf && _dropping) SelectShelf(shelf);
    }

    private void ShowInsertLine(Point p)
    {
        if (List.Flow is not { } flow || _hoverShelf is not null || _settings.GridView || _filter is not null) { InsertLine.Visibility = Visibility.Collapsed; return; }
        double y = flow.InsertIndexAt(p) * flow.RowHeight - flow.VerticalOffset + 2;
        if (InsertLine.Visibility != Visibility.Visible) { InsertLine.Visibility = Visibility.Visible; _insertY.Jump(y); }
        else if (_insertY.Target != y) _insertY.To(y, Spring.Tight);
    }

    private void ShowDropCaption(string text)
    {
        DropCaptionText.Text = text;
        _caption.To(1, Spring.Snappy);
    }

    private void EndDropHint()
    {
        _dropping = false;
        _hoverShelf = null;
        _tabHover.Stop();
        InsertLine.Visibility = Visibility.Collapsed;
        Surface.SetDropHint(false);
        _caption.To(0, Spring.Tight);
    }

    private async Task AddContent(DropContent content, Shelf shelf)
    {
        if (content.IsEmpty) { Notify("Nothing here that the shelf can hold"); return; }
        try
        {
            var (added, duplicates) = await _library.Add(content, shelf);
            if (added > 0 && _filter is not null && shelf == _library.Active) SetFilter(null);
            if (added > 0) List.Flow?.ScrollTo(0, true);
            if (added == 0) Notify(duplicates > 0 ? "Already on this shelf" : "That file is no longer available");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Notify("Could not save this item. Is the disk full?"); }
    }

    // ---------------------------------------------------------------- Drag out

    private Point _dragAllFrom;

    private void DragAllDown(object sender, MouseButtonEventArgs e) => _dragAllFrom = e.GetPosition(this);

    private void DragAllMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragItems is not null || !DragAll.IsMouseCaptured) return;
        if ((e.GetPosition(this) - _dragAllFrom).Length < 5) return;
        DragAll.ReleaseMouseCapture();
        DragOut([.. _library.Active.Items], DragAll);
    }

    private void DragAllClick(object sender, RoutedEventArgs e) => List.SelectAll();

    private void DragOut(IReadOnlyList<ShelfItem> items, FrameworkElement? from)
    {
        if (items.Count == 0 || _dragItems is not null) return;
        var data = Outgoing.Build(items, false);
        if (data.GetFormats().Length == 0) { Notify("These files were moved or deleted"); return; }
        if (_preview.IsOpen) _preview.Dismiss();

        bool move = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        var allowed = DragDropEffects.Copy | DragDropEffects.Link | (move ? DragDropEffects.Move : 0);
        _dragItems = items;
        _droppedInside = false;
        _ghost.Begin(items, from);
        var result = DragDropEffects.None;
        try { result = DragDrop.DoDragDrop(List, data, allowed); }
        catch (COMException) { } // The receiving app failed; treat it as cancelled.
        finally
        {
            _dragItems = null;
            _ghost.End(result != DragDropEffects.None || _droppedInside);
            EndDropHint();
        }

        if (!_droppedInside)
        {
            if (move) RemoveVanished(items);
            else if (result != DragDropEffects.None && _settings.RemoveAfterDrag && _library.Shelves.FirstOrDefault(s => s.Items.Contains(items[0])) is { } shelf)
                RemoveItems(shelf, items);
        }
        RestartIdle();
    }

    /// <summary>After a move, drops the items whose files are no longer where the shelf saw them.</summary>
    private async void RemoveVanished(IReadOnlyList<ShelfItem> items)
    {
        await Task.Delay(700); // Explorer moves the files after the drop has returned.
        var gone = await Task.Run(() => items.Where(i => i.Path is { } p && !File.Exists(p) && !Directory.Exists(p)).ToList());
        if (gone.Count > 0 && _library.Shelves.FirstOrDefault(s => s.Items.Contains(gone[0])) is { } shelf) RemoveItems(shelf, gone, false);
    }

    // ---------------------------------------------------------------- Clipboard

    private void CopyItems(IReadOnlyList<ShelfItem> items)
    {
        bool ok = Outgoing.Copy(items);
        _ownClipboard = Win32.GetClipboardSequenceNumber();
        Notify(ok ? items.Count == 1 ? "Copied" : $"Copied {items.Count:N0} items" : "Another app is using the clipboard. Try again.");
    }

    private void CopyText(string text)
    {
        try { Clipboard.SetText(text); Notify("Copied"); }
        catch (COMException) { Notify("Another app is using the clipboard. Try again."); }
        _ownClipboard = Win32.GetClipboardSequenceNumber();
    }

    private void PasteClick(object sender, RoutedEventArgs e) => Paste();

    private async void Paste()
    {
        if (ReadClipboard() is { } content) await AddContent(content, _library.Active);
    }

    private DropContent? ReadClipboard()
    {
        try { return Clipboard.GetDataObject() is { } data ? DropReader.Read(data) : new DropContent(); }
        catch (COMException) { Notify("Another app is using the clipboard. Try again."); return null; }
    }

    private async void OnClipboardChanged()
    {
        if (!_settings.CaptureClipboard || Win32.GetClipboardSequenceNumber() == _ownClipboard) return;
        await Task.Delay(120); // Lets the copying app finish writing all formats.
        try
        {
            // Password managers mark what they copy; those entries are never collected.
            if (Clipboard.GetDataObject() is not { } data || data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing")) return;
            if (data.GetDataPresent("CanIncludeInClipboardHistory") && data.GetData("CanIncludeInClipboardHistory") is MemoryStream { Length: >= 4 } flag &&
                BitConverter.ToInt32(flag.ToArray()) == 0) return;
            var content = DropReader.Read(data);
            if (!content.IsEmpty) await _library.Add(content, _library.Active);
        }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException) { }
    }

    // ---------------------------------------------------------------- Batch actions

    private void BatchClick(object sender, RoutedEventArgs e)
    {
        var items = List.Selection;
        switch ((string)((FrameworkElement)sender).Tag)
        {
            case "copy": CopyItems(items); break;
            case "copyto": Transfer(items, false); break;
            case "moveto": Transfer(items, true); break;
            case "zip": ZipItems(items); break;
            case "remove": RemoveItems(_library.Active, items); break;
        }
    }

    private async void Transfer(IReadOnlyList<ShelfItem> items, bool move)
    {
        var dialog = new OpenFolderDialog { Title = move ? "Move to folder" : "Copy to folder" };
        _dialogOpen = true;
        try
        {
            if (dialog.ShowDialog(this) != true) return;
            var pairs = await Task.Run(() => items.Select(i => (Item: i, Path: FileOps.Materialize(i))).Where(p => p.Path is not null).ToList());
            if (pairs.Count == 0) { Notify("These files were moved or deleted"); return; }

            bool ok = await FileOps.Transfer([.. pairs.Select(p => p.Path!)], dialog.FolderName, move, _hwnd);
            if (move)
                foreach (var (item, path) in pairs)
                {
                    var moved = Path.Combine(dialog.FolderName, Path.GetFileName(path!.TrimEnd('\\')));
                    bool isFolder = item.Kind == ItemKind.Folder;
                    if (item.Path is not null && !(isFolder ? Directory.Exists(path) : File.Exists(path)) && (isFolder ? Directory.Exists(moved) : File.Exists(moved)))
                        item.Path = moved;
                }
            _library.Save();
            var folder = Path.GetFileName(dialog.FolderName.TrimEnd('\\'));
            if (folder.Length == 0) folder = dialog.FolderName;
            Notify(ok ? $"{(move ? "Moved" : "Copied")} {Items(pairs.Count)} to {folder}" : "Stopped before everything was transferred");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Notify("Windows could not access one of the files"); }
        finally { _dialogOpen = false; RestartIdle(); }
    }

    private async void ZipItems(IReadOnlyList<ShelfItem> items)
    {
        if (_toastSticky) return; // One at a time.
        var shelf = _library.Active;
        using var cancel = new CancellationTokenSource();
        var progress = new Progress<double>(SetToastProgress);
        ShowToast($"Zipping {Items(items.Count)}…", "Cancel", cancel.Cancel, sticky: true);
        try
        {
            var target = Stash.NewFile($"{Stash.SafeName(shelf.Name, "Shelf")} {DateTime.Now:yyyy-MM-dd HH.mm.ss}.zip");
            int skipped = await Task.Run(() =>
            {
                var sources = items.Select(FileOps.Materialize).OfType<string>().ToList();
                if (sources.Count == 0) throw new FileNotFoundException();
                return items.Count - sources.Count + FileOps.Zip(sources, target, progress, cancel.Token);
            });
            var content = new DropContent();
            content.Paths.Add(target);
            await _library.Add(content, shelf);
            Notify(skipped == 0 ? "ZIP ready. Drag it anywhere." : $"ZIP ready, but {Items(skipped)} could not be read");
        }
        catch (OperationCanceledException) { HideToast(); }
        catch (FileNotFoundException) { Notify("These files were moved or deleted"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Notify("Could not write the ZIP. Is the disk full?"); }
        finally { RestartIdle(); }
    }

    private static string Items(int n) => n == 1 ? "1 item" : $"{n:N0} items";

    // ---------------------------------------------------------------- Toast

    private MotionValue _toastY = null!, _caption = null!, _insertY = null!;
    private DispatcherTimer _toastTimer = null!;
    private Action? _toastAction;
    private bool _toastSticky;

    private void InitToast()
    {
        _toastY = new MotionValue(1, v => { ToastMove.Y = v * 24; Toast.Opacity = Math.Clamp(1 - v, 0, 1); }, 0.002);
        _caption = new MotionValue(0, v =>
        {
            DropCaption.Opacity = Math.Clamp(v, 0, 1);
            ShelfPage.Opacity = 1 - 0.65 * Math.Clamp(v, 0, 1);
        }, 0.002);
        _insertY = new MotionValue(0, v => InsertMove.Y = v, 0.1);
        _toastTimer = new DispatcherTimer();
        _toastTimer.Tick += (_, _) => HideToast();
        _tabHover.Tick += OnTabHover;
    }

    private void Notify(string text) => ShowToast(text, null, null);

    /// <summary>Confirms something reversible and lets the user take it back, here or with Ctrl+Z.</summary>
    private void Offer(string text, Action undo)
    {
        _undo.Push(undo);
        ShowToast(text, "Undo", Undo);
    }

    private void Undo()
    {
        if (!_undo.TryPop(out var action)) return;
        HideToast();
        action();
    }

    private void ShowToast(string text, string? button, Action? action, bool sticky = false)
    {
        ToastText.Text = text;
        ToastButton.Content = button;
        ToastButton.Visibility = button is null ? Visibility.Collapsed : Visibility.Visible;
        _toastAction = action;
        _toastSticky = sticky;
        ToastProgress.Width = 0;
        Toast.Visibility = Visibility.Visible;
        Toast.IsHitTestVisible = true;
        _toastY.To(0, Spring.Morph);
        _toastTimer.Stop();
        if (sticky) return;
        _toastTimer.Interval = TimeSpan.FromSeconds(button is null ? 2.4 : 6);
        _toastTimer.Start();
    }

    private void HideToast()
    {
        _toastTimer.Stop();
        _toastSticky = false;
        _toastAction = null;
        Toast.IsHitTestVisible = false;
        _toastY.To(1, Spring.Tight, 0, () => { if (!Toast.IsHitTestVisible) Toast.Visibility = Visibility.Collapsed; });
    }

    private void SetToastProgress(double value)
    {
        if (_toastSticky) ToastProgress.Width = Math.Max(0, Toast.ActualWidth - 18) * value;
    }

    private void ToastClick(object sender, RoutedEventArgs e) => _toastAction?.Invoke();
}
