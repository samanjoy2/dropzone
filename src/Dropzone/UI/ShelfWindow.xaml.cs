using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Dropzone.Model;
using Dropzone.Motion;
using Dropzone.Native;

namespace Dropzone.UI;

/// <summary>The shelf. This part wires things up and handles shelves, filters, selection and keys.</summary>
public partial class ShelfWindow : Window, ISettingsHost
{
    private sealed record FilterOption(Category? Category, string Label, int Count, bool IsActive);

    private readonly Library _library;
    private readonly Settings _settings;
    private readonly Stack<Action> _undo = new();
    private readonly PreviewWindow _preview = new();
    private readonly MotionValue _markX, _markWidth, _listX, _footer, _emptyA, _emptyB;
    private TrayIcon? _tray;
    private FullscreenWatcher? _fullscreen;
    private nint _hwnd;
    private Category? _filter;
    private bool _summaryQueued;

    internal ShelfWindow(Library library, bool background)
    {
        _library = library;
        _settings = library.Settings;
        Theme.Attach(this);
        InitializeComponent();
        InitStage();
        InitToast();

        _markX = new MotionValue(0, v => TabMarkMove.X = v, 0.1);
        _markWidth = new MotionValue(0, v => TabMark.Width = Math.Max(0, v), 0.1);
        _listX = new MotionValue(0, v => { ListMove.X = v; List.Opacity = 1 - Math.Min(1, Math.Abs(v) / 46); }, 0.1);
        _footer = new MotionValue(0, ApplyFooter, 0.002);
        _emptyA = new MotionValue(0, v => CardAMove.Y = v, 0.1);
        _emptyB = new MotionValue(0, v => CardBMove.Y = v, 0.1);

        Tabs.ItemsSource = _library.Shelves;
        List.DragStarted += item => DragOut(List.SelectedItems.Contains(item) ? List.Selection : [item], List.RowOf(item));
        List.ItemActivated += OpenItem;
        _library.Shelves.CollectionChanged += (_, _) => QueueSummary();
        Theme.SetAccent(_settings, _library.Active, false);
        ShowShelf(_library.Active, 0);
        ApplyAppearance();

        PreviewKeyDown += OnKey;
        _preview.Dismissed += RestartIdle;
        _preview.Step += delta => List.MoveTo(Math.Clamp(List.SelectedIndex + delta, 0, Math.Max(0, List.Items.Count - 1)));

        var helper = new WindowInteropHelper(this);
        _hwnd = helper.EnsureHandle();
        Win32.AddExStyle(_hwnd, Win32.WS_EX_TOOLWINDOW); // Keep out of Alt+Tab.
        HwndSource.FromHwnd(_hwnd)!.AddHook(OnMessage);
        _tray = new TrayIcon(_hwnd);
        _tray.Add();
        _fullscreen = new FullscreenWatcher(_hwnd);
        if (!ResumeHotkey())
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () => ShowToast("Another app uses the shortcut", "Change", () => OpenSettings(3)));
        ApplyShake();
        if (_settings.CaptureClipboard) Win32.AddClipboardFormatListener(_hwnd);

        StartStage(background);
        Loaded += (_, _) => MoveTabMark(false);
    }

    private nint OnMessage(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        switch (msg)
        {
            case Win32.WM_HOTKEY:
                ToggleFromHotkey();
                handled = true;
                break;
            case Win32.WM_CLIPBOARDUPDATE:
                OnClipboardChanged();
                break;
            case Win32.WM_DISPLAYCHANGE:
                Dispatcher.BeginInvoke(DispatcherPriority.Background, () => Place(false));
                break;
            case Win32.WM_SETTINGCHANGE:
                Dispatcher.BeginInvoke(DispatcherPriority.Background, OnSystemSettingsChanged);
                break;
            case TrayIcon.Message:
                int what = (int)(lParam & 0xFFFF);
                if (what == Win32.WM_LBUTTONUP) ToggleFromTray();
                else if (what is Win32.WM_RBUTTONUP or Win32.WM_CONTEXTMENU) Dispatcher.BeginInvoke(TrayMenu);
                break;
            case FullscreenWatcher.Message:
                if (FullscreenWatcher.Parse(wParam, lParam) is { } on) SetFullscreen(on);
                break;
            default:
                if (msg == (int)TrayIcon.TaskbarCreated) _tray?.Add();
                break;
        }
        return 0;
    }

    private void TrayMenu()
    {
        switch (_tray!.ShowMenu("Show shelf", "Settings", "-", "Quit Dropzone"))
        {
            case 1: Summon(); break;
            case 2: Summon(); OpenSettings(); break;
            case 4: Quit(); break;
        }
    }

    public void Quit()
    {
        _library.Flush();
        _tray?.Dispose();
        _fullscreen?.Dispose();
        _shake?.Dispose();
        Win32.UnregisterHotKey(_hwnd, 1);
        Win32.RemoveClipboardFormatListener(_hwnd);
        Application.Current.Shutdown();
    }

    // ---------------------------------------------------------------- Shelves

    private void ShowShelf(Shelf shelf, int direction)
    {
        if (List.ItemsSource is ListCollectionView old) ((INotifyCollectionChanged)old).CollectionChanged -= OnViewChanged;
        _filter = null;
        var view = new ListCollectionView(shelf.Items);
        ((INotifyCollectionChanged)view).CollectionChanged += OnViewChanged;
        List.ItemsSource = view;
        List.Flow?.ScrollTo(0, false);
        if (direction != 0 && !Ticker.ReduceMotion)
        {
            _listX.Jump(direction * 44);
            _listX.To(0, Spring.Snappy);
        }
        QueueSummary();
    }

    private void SelectShelf(Shelf shelf)
    {
        if (shelf == _library.Active) return;
        int direction = Math.Sign(_library.Shelves.IndexOf(shelf) - _library.Shelves.IndexOf(_library.Active));
        _library.Active = shelf;
        Theme.SetAccent(_settings, shelf);
        ShowShelf(shelf, direction);
        MoveTabMark(true);
    }

    private void MoveTabMark(bool animate) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
    {
        if (Tabs.ItemContainerGenerator.ContainerFromItem(_library.Active) is not FrameworkElement tab || tab.ActualWidth == 0) return;
        double x = tab.TranslatePoint(default, Tabs).X;
        if (animate) { _markX.To(x, Spring.Snappy); _markWidth.To(tab.ActualWidth, Spring.Snappy); }
        else { _markX.Jump(x); _markWidth.Jump(tab.ActualWidth); }
        tab.BringIntoView();
    });

    private static Shelf ShelfOf(object sender) => (Shelf)((FrameworkElement)sender).DataContext;

    private void TabClick(object sender, RoutedEventArgs e) => SelectShelf(ShelfOf(sender));

    private void TabDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left) BeginRename(ShelfOf(sender));
    }

    private void BeginRename(Shelf shelf)
    {
        Activate();
        shelf.IsRenaming = true;
        MoveTabMark(true);
    }

    private void RenameShown(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not true) return;
        var box = (TextBox)sender;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { box.Focus(); box.SelectAll(); });
    }

    private void RenameLost(object sender, KeyboardFocusChangedEventArgs e) => EndRename((TextBox)sender, true);

    private void RenameKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape)) return;
        e.Handled = true;
        EndRename((TextBox)sender, e.Key == Key.Enter);
        List.Focus();
    }

    private void EndRename(TextBox box, bool keep)
    {
        var shelf = ShelfOf(box);
        if (!shelf.IsRenaming) return;
        var name = box.Text.Trim();
        if (keep && name.Length > 0) { shelf.Name = name; _library.Save(); }
        shelf.IsRenaming = false;
        box.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
        MoveTabMark(true);
        QueueSummary();
        RestartIdle();
    }

    private void TabMenu(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var shelf = ShelfOf(sender);
        var menu = new ContextMenu();
        Add(menu, "Rename", "\uE8AC", () => BeginRename(shelf));

        var colors = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (name, hex) in Theme.Accents)
        {
            var dot = new Button
            {
                Style = (Style)FindResource("IconButton"), Width = 24, Height = 24, ToolTip = name,
                Content = new System.Windows.Shapes.Ellipse
                {
                    Width = 14, Height = 14, Fill = Theme.BrushOf(hex),
                    Stroke = Theme.Get("Ink"), StrokeThickness = hex.Equals(shelf.Color, StringComparison.OrdinalIgnoreCase) ? 2 : 0
                }
            };
            dot.Click += (_, _) =>
            {
                shelf.Color = hex;
                Theme.SetAccent(_settings, _library.Active);
                _library.Save();
                menu.IsOpen = false;
            };
            colors.Children.Add(dot);
        }
        menu.Items.Add(new MenuItem { Header = colors, Icon = "\uE790", StaysOpenOnClick = true });
        Add(menu, "Any other colour…", "\uE713", () => OpenSettings(1));
        menu.Items.Add(new Separator());
        Add(menu, "Remove all items", "\uE711", () => RemoveItems(shelf, [.. shelf.Items]), enabled: shelf.Count > 0);
        Add(menu, "Delete shelf", "\uE74D", () => DeleteShelf(shelf), enabled: _library.Shelves.Count > 1);
        OpenMenu(menu, (FrameworkElement)sender);
    }

    private void DeleteShelf(Shelf shelf)
    {
        int index = _library.Shelves.IndexOf(shelf);
        if (index < 0 || _library.Shelves.Count < 2) return;
        if (shelf == _library.Active) SelectShelf(_library.Shelves[index == 0 ? 1 : index - 1]);
        _library.Shelves.Remove(shelf);
        _library.Save();
        MoveTabMark(true);
        Offer($"Deleted “{shelf.Name}”", () =>
        {
            _library.Shelves.Insert(Math.Min(index, _library.Shelves.Count), shelf);
            SelectShelf(shelf);
            _library.Save();
        });
    }

    private void NewShelfClick(object sender, RoutedEventArgs e)
    {
        var shelf = _library.AddShelf();
        SelectShelf(shelf);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => BeginRename(shelf));
    }

    private void TabsWheel(object sender, MouseWheelEventArgs e)
    {
        var scroll = (ScrollViewer)sender;
        scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - e.Delta * 0.5);
        e.Handled = true;
    }

    // ---------------------------------------------------------------- Filters, summary, view

    private void OnViewChanged(object? sender, NotifyCollectionChangedEventArgs e) => QueueSummary();

    /// <summary>Coalesces many item changes into one refresh.</summary>
    private void QueueSummary()
    {
        if (_summaryQueued) return;
        _summaryQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, RefreshSummary);
    }

    private void RefreshSummary()
    {
        _summaryQueued = false;
        var items = _library.Active.Items;
        var groups = items.GroupBy(i => i.Category).Select(g => (g.Key, Count: g.Count())).OrderBy(g => g.Key).ToList();
        if (_filter is { } f && groups.All(g => g.Key != f)) { SetFilter(null); return; }

        if (groups.Count > 1 && _settings.ShowCategories)
            Filters.ItemsSource = groups.Select(g => new FilterOption(g.Key, g.Key.ToString(), g.Count, _filter == g.Key))
                .Prepend(new FilterOption(null, "All", items.Count, _filter is null)).ToList();
        FilterBar.Visibility = groups.Count > 1 && _settings.ShowCategories ? Visibility.Visible : Visibility.Collapsed;

        long bytes = items.Sum(i => Math.Max(0, i.Size));
        SummaryText.Text = items.Count switch { 0 => "Empty", 1 => "1 item", var n => $"{n:N0} items" } + (bytes > 0 ? $" · {ShelfItem.FormatSize(bytes)}" : "");
        DragAll.IsEnabled = items.Count > 0;

        bool wasEmpty = Empty.Visibility == Visibility.Visible;
        Empty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (items.Count == 0 && !wasEmpty) DropCards();

        int total = _library.Shelves.Sum(s => s.Count);
        var label = total > 99 && _settings.ShowCount ? "99+" : total == 0 || !_settings.ShowCount ? "" : total.ToString();
        if (PillCount.Text != label) { PillCount.Text = label; Fx.Pop(PillCount, 1.6); }
        MoveTabMark(true); // Counts change the width of a tab.
    }

    private void DropCards()
    {
        if (Ticker.ReduceMotion) return;
        _emptyA.Jump(-34); _emptyB.Jump(-52);
        _emptyA.To(0, Spring.Bouncy, 0.05);
        _emptyB.To(0, Spring.Bouncy, 0.13);
    }

    private void FilterClick(object sender, RoutedEventArgs e) => SetFilter(((FilterOption)((FrameworkElement)sender).DataContext).Category);

    private void SetFilter(Category? category)
    {
        _filter = category;
        ((ListCollectionView)List.ItemsSource).Filter = category is { } c ? o => ((ShelfItem)o).Category == c : null;
        QueueSummary();
    }

    private void ViewClick(object sender, RoutedEventArgs e)
    {
        _settings.GridView = !_settings.GridView;
        ApplyView();
        _library.Save();
    }

    private void ApplyView()
    {
        List.IsGrid = _settings.GridView;
        List.ItemTemplate = (DataTemplate)FindResource(_settings.GridView ? "TileTemplate" : "ListTemplate");
        ViewButton.Content = _settings.GridView ? "\uE8FD" : "\uF0E2";
        ViewButton.ToolTip = _settings.GridView ? "Show as list" : "Show as grid";
    }

    private void ListSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        int n = List.SelectedItems.Count;
        if (n > 0) BatchText.Text = $"{n:N0} selected";
        Batch.IsHitTestVisible = n > 0;
        Summary.IsHitTestVisible = n == 0;
        _footer.To(n > 0 ? 1 : 0, Spring.Snappy);
        if (_preview.IsOpen && List.SelectedItem is ShelfItem item) ShowPreview(item);
    }

    private void ApplyFooter(double v)
    {
        SummaryMove.Y = -v * 14;
        Summary.Opacity = Math.Clamp(1 - v * 2, 0, 1);
        BatchMove.Y = (1 - v) * 14;
        Batch.Opacity = Math.Clamp(v * 2 - 1, 0, 1);
        // Hidden, not just transparent, so Tab and screen readers skip the inactive half.
        Summary.Visibility = Summary.Opacity > 0 ? Visibility.Visible : Visibility.Hidden;
        Batch.Visibility = Batch.Opacity > 0 ? Visibility.Visible : Visibility.Hidden;
    }

    // ---------------------------------------------------------------- Items

    private void OpenItem(ShelfItem item)
    {
        if (item.Kind == ItemKind.Text) { ShowPreview(item); return; }
        var target = item.Kind == ItemKind.Link ? DropReader.AsLink(item.Text) : item.Path;
        if (target is null || !FileOps.Open(target)) Notify("Windows could not open this item");
    }

    private void RowAction(object sender, RoutedEventArgs e)
    {
        var item = (ShelfItem)((FrameworkElement)sender).DataContext;
        if ((string)((FrameworkElement)sender).Tag == "remove") { RemoveItems(_library.Active, [item]); return; }
        List.SelectedItem = item;
        TogglePreview(item);
    }

    private void TogglePreview(ShelfItem item)
    {
        if (_preview.IsShowing(item)) _preview.Dismiss(); else ShowPreview(item);
    }

    private void ShowPreview(ShelfItem item) => _preview.Present(item, PanelOnScreen(), _hwnd);

    private void RemoveItems(Shelf shelf, IReadOnlyList<ShelfItem> items, bool offerUndo = true)
    {
        if (items.Count == 0) return;
        if (_preview.IsOpen) _preview.Dismiss();
        var places = items.Select(i => (Item: i, Index: shelf.Items.IndexOf(i))).Where(p => p.Index >= 0).OrderBy(p => p.Index).ToList();

        // Rows on screen shrink away first; the rest of the list then closes the gap.
        double delay = 0;
        foreach (var (item, _) in places)
        {
            if (shelf == _library.Active && List.RowOf(item) is { } row)
            {
                row.Leave(delay, () => shelf.Items.Remove(item));
                delay = Math.Min(delay + 0.022, 0.2);
            }
            else shelf.Items.Remove(item);
        }
        List.UnselectAll();
        _library.Save();
        if (!offerUndo) return;
        Offer(places.Count == 1 ? "Removed from shelf" : $"Removed {places.Count:N0} items", () =>
        {
            int n = 0;
            foreach (var (item, index) in places)
            {
                if (shelf.Items.Contains(item)) continue;
                item.EnterDelay = Math.Min(n++, 12) * 0.025;
                shelf.Items.Insert(Math.Min(index, shelf.Items.Count), item);
            }
            _library.Save();
        });
    }

    private void ListMenu(object sender, MouseButtonEventArgs e)
    {
        if (List.ItemAt(e.OriginalSource) is not { } clicked) return;
        e.Handled = true;
        if (!List.SelectedItems.Contains(clicked)) List.SelectedItem = clicked;
        var items = List.Selection;
        bool single = items.Count == 1;
        var menu = new ContextMenu();
        if (single)
        {
            Add(menu, "Open", "\uE8A7", () => OpenItem(clicked), "Enter");
            Add(menu, "Preview", "\uE890", () => ShowPreview(clicked), "Space");
            if (clicked.Path is { } path) Add(menu, "Show in folder", "\uE838", () => FileOps.Reveal(path));
            menu.Items.Add(new Separator());
        }
        Add(menu, "Copy", "\uE8C8", () => CopyItems(items), "Ctrl+C");
        if (items.Any(i => i.Path is not null))
            Add(menu, single ? "Copy path" : "Copy paths", "\uE8AB", () => CopyText(string.Join(Environment.NewLine, items.Select(i => i.Path).OfType<string>())));
        Add(menu, "Copy to a folder…", "\uF413", () => Transfer(items, false));
        Add(menu, "Move to a folder…", "\uE8DE", () => Transfer(items, true));
        Add(menu, "Zip together", "\uF012", () => ZipItems(items));
        foreach (var other in _library.Shelves.Where(s => s != _library.Active).Take(6))
            Add(menu, $"Send to {other.Name}", "\uE72A", () => SendTo(items, other));
        menu.Items.Add(new Separator());
        Add(menu, "Remove from shelf", "\uE711", () => RemoveItems(_library.Active, items), "Del");
        OpenMenu(menu, List);
    }

    private void SendTo(IReadOnlyList<ShelfItem> items, Shelf target)
    {
        var from = _library.Active;
        foreach (var item in items) from.Items.Remove(item);
        for (int i = items.Count - 1; i >= 0; i--)
        {
            items[i].EnterDelay = Math.Min(i, 12) * 0.025;
            target.Items.Insert(0, items[i]);
        }
        _library.Save();
    }

    private static void Add(ContextMenu menu, string text, string icon, Action run, string keys = "", bool enabled = true)
    {
        var entry = new MenuItem { Header = text, Icon = icon, InputGestureText = keys, IsEnabled = enabled };
        entry.Click += (_, _) => run();
        menu.Items.Add(entry);
    }

    private void OpenMenu(ContextMenu menu, UIElement at)
    {
        _menuOpen = true;
        menu.Closed += (_, _) => { _menuOpen = false; RestartIdle(); };
        menu.PlacementTarget = at;
        menu.IsOpen = true;
    }

    // ---------------------------------------------------------------- Keyboard

    private void OnKey(object sender, KeyEventArgs e)
    {
        RestartIdle(Untouched);
        if (e.OriginalSource is TextBox) return;
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control), shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        bool onButton = e.OriginalSource is System.Windows.Controls.Primitives.ButtonBase;
        var selected = List.SelectedItem as ShelfItem;
        e.Handled = true;
        switch (e.Key)
        {
            case Key.Escape:
                if (_preview.IsOpen) _preview.Dismiss();
                else if (List.SelectedItems.Count > 0) List.UnselectAll();
                else Dismiss();
                return;
            case Key.Tab when ctrl:
                int count = _library.Shelves.Count, at = _library.Shelves.IndexOf(_library.Active);
                SelectShelf(_library.Shelves[(at + (shift ? count - 1 : 1)) % count]);
                return;
            case Key.V when ctrl: Paste(); return;
            case Key.Z when ctrl: Undo(); return;
            case Key.A when ctrl: List.SelectAll(); return;
            case Key.C when ctrl && selected is not null: CopyItems(List.Selection); return;
            case Key.Delete when selected is not null: RemoveItems(_library.Active, List.Selection); return;
            case Key.Space when selected is not null && !onButton: TogglePreview(selected); return;
            case Key.Enter when selected is not null && !onButton: OpenItem(selected); return;
        }
        e.Handled = false;
    }
}
