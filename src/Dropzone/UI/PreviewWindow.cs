using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dropzone.Model;
using Dropzone.Motion;
using Dropzone.Native;

namespace Dropzone.UI;

/// <summary>Quick look at an item, beside the shelf. Content loads in the background and only for what is open.</summary>
internal sealed class PreviewWindow : Window
{
    private const double Edge = 28, PanelWidth = 500;
    private const int TextLimit = 120_000;

    private readonly ShelfSurface _surface = new();
    private readonly Grid _root = new(), _stage = new() { ClipToBounds = true };
    private readonly TextBlock _title = new() { FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _subtitle = new() { FontSize = 12, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _pageText = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
    private readonly StackPanel _pager = new() { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed };
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly TranslateTransform _move = new();
    private readonly MotionValue _show, _content;
    private double _side = 1;
    private nint _hwnd;
    private ShelfItem? _item;
    private PdfPages? _pdf;
    private int _page, _ticket;

    public event Action? Dismissed;
    public event Action<int>? Step;

    public PreviewWindow()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = null;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        UseLayoutRounding = true;
        Title = "Dropzone preview";
        FontFamily = (FontFamily)Application.Current.FindResource("TextFont");
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        Theme.Attach(this);
        SetResourceReference(ForegroundProperty, "Ink");
        _subtitle.SetResourceReference(TextBlock.ForegroundProperty, "InkDim");
        _pageText.SetResourceReference(TextBlock.ForegroundProperty, "InkDim");

        var close = GlyphButton("\uE711", "Close (Esc)", Dismiss);
        var open = GlyphButton("\uE8A7", "Open", () =>
        {
            var target = _item?.Kind == ItemKind.Link ? DropReader.AsLink(_item.Text) : _item?.Path;
            if (target is not null && FileOps.Open(target)) Dismiss();
        });
        _pager.Children.Add(GlyphButton("\uE76B", "Previous page", () => TurnPage(-1)));
        _pager.Children.Add(_pageText);
        _pager.Children.Add(GlyphButton("\uE76C", "Next page", () => TurnPage(1)));

        var header = new DockPanel { Margin = new Thickness(20, 14, 12, 10) };
        foreach (var right in new FrameworkElement[] { close, open, _pager })
        {
            DockPanel.SetDock(right, System.Windows.Controls.Dock.Right);
            header.Children.Add(right);
        }
        header.Children.Add(new StackPanel { Children = { _title, _subtitle }, VerticalAlignment = VerticalAlignment.Center });

        var body = new Grid { Margin = new Thickness(Edge) };
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition());
        Grid.SetRow(_stage, 1);
        _stage.Margin = new Thickness(16, 0, 16, 16);
        body.Children.Add(header);
        body.Children.Add(_stage);
        _root.Children.Add(_surface);
        _root.Children.Add(body);
        _root.RenderTransform = new TransformGroup { Children = { _scale, _move } };
        Content = _root;

        _show = new MotionValue(0, v =>
        {
            _root.Opacity = Math.Clamp(v, 0, 1);
            _scale.ScaleX = _scale.ScaleY = 0.92 + 0.08 * v;
            _move.X = (1 - v) * 26 * _side;
        });
        _content = new MotionValue(1, v => _stage.Opacity = Math.Clamp(v, 0, 1), 0.01);

        PreviewKeyDown += (_, e) =>
        {
            e.Handled = true;
            if (e.Key is Key.Escape or Key.Space) Dismiss();
            else if (e.Key == Key.Down) Step?.Invoke(1);
            else if (e.Key == Key.Up) Step?.Invoke(-1);
            else if (e.Key is Key.Right or Key.PageDown) TurnPage(1);
            else if (e.Key is Key.Left or Key.PageUp) TurnPage(-1);
            else e.Handled = false;
        };
        MouseWheel += (_, e) => TurnPage(e.Delta < 0 ? 1 : -1);
    }

    public bool IsOpen { get; private set; }
    public bool IsShowing(ShelfItem item) => IsOpen && _item == item;

    /// <param name="shelf">The shelf's rectangle in physical pixels; the preview opens on the roomier side of it.</param>
    public void Present(ShelfItem item, Rect shelf, nint owner)
    {
        if (IsShowing(item)) return;
        if (_hwnd == 0)
        {
            _hwnd = new WindowInteropHelper(this).EnsureHandle();
            Win32.AddExStyle(_hwnd, Win32.WS_EX_TOOLWINDOW);
        }

        var work = Win32.MonitorAt((int)(shelf.X + shelf.Width / 2), (int)(shelf.Y + shelf.Height / 2), out double s).rcWork;
        double height = Math.Min(640, work.Height / s - 40);
        Width = PanelWidth + Edge * 2;
        Height = height + Edge * 2;
        _surface.SetShape(new Rect(Edge, Edge, PanelWidth, height), Theme.Corner);
        bool left = shelf.Left - work.Left > work.Right - shelf.Right;
        _side = left ? 1 : -1;
        _root.RenderTransformOrigin = new Point(left ? 1 : 0, 0.5);
        double x = left ? shelf.Left - (PanelWidth + Edge + 10) * s : shelf.Right + (10 - Edge) * s;
        double y = Math.Clamp(shelf.Y + shelf.Height / 2 - Height * s / 2, work.Top - (Edge - 12) * s, Math.Max(work.Top, work.Bottom - Height * s + (Edge - 12) * s));
        Win32.SetWindowPos(_hwnd, Win32.HWND_TOPMOST, (int)x, (int)y, 0, 0, Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);

        _item = item;
        _title.Text = item.Title;
        _subtitle.Text = item.Subtitle;
        if (!IsOpen)
        {
            IsOpen = true;
            Show();
            _show.To(1, Spring.Morph);
        }
        Load(item, (int)(PanelWidth * s));
    }

    public void Dismiss()
    {
        if (!IsOpen) return;
        IsOpen = false;
        _item = null;
        _ticket++;
        _show.To(0, new Spring(0.2, 1), 0, () =>
        {
            if (IsOpen) return;
            Hide();
            Clear(); // Free large images and close the PDF.
        });
        Dismissed?.Invoke();
    }

    private void Clear()
    {
        _stage.Children.Clear();
        _pager.Visibility = Visibility.Collapsed;
        if (_pdf is { } old) { _pdf = null; Task.Run(old.Dispose); }
    }

    private async void Load(ShelfItem item, int pixels)
    {
        int ticket = ++_ticket;
        Clear();
        _content.Jump(0);
        if (item.Text is { } text)
        {
            ShowText(text, item.Kind == ItemKind.Link);
            return;
        }
        var path = item.Path!;
        bool isPdf = item.Kind == ItemKind.File && Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase);
        bool isText = item.Kind == ItemKind.File && Categories.IsPlainText(path);

        try
        {
            if (isPdf)
            {
                var pdf = await Task.Run(() => PdfPages.Open(path));
                if (ticket != _ticket) { pdf.Dispose(); return; }
                _pdf = pdf;
                _page = 0;
                await ShowPage(ticket, pixels);
                return;
            }
            if (isText)
            {
                var content = await Task.Run(() => ReadStart(path));
                if (ticket == _ticket) ShowText(content, false, monospace: true);
                return;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or OperationCanceledException or TimeoutException or ArgumentException)
        {
            if (ticket != _ticket) return; // Damaged, locked or protected: fall through to the icon.
        }

        // Explorer's own thumbnail covers photos (rotated correctly), video, HEIC and Office files.
        var image = await Task.Run(() => Thumbnails.Load(path, Math.Max(pixels, 900), contentOnly: true));
        bool real = image is not null;
        image ??= await Task.Run(() => Thumbnails.Load(path, 256));
        if (ticket != _ticket) return;
        if (real) ShowImage(image!); else ShowDetails(item, image);
    }

    private static string ReadStart(string path)
    {
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), true);
        var buffer = new char[TextLimit];
        int n = reader.ReadBlock(buffer);
        return new string(buffer, 0, n) + (reader.Peek() >= 0 ? "\n\n[Preview ends here. Open the file to see the rest.]" : "");
    }

    private void Put(UIElement element)
    {
        _stage.Children.Clear();
        _stage.Children.Add(element);
        _content.To(1, Spring.Tight);
    }

    private void ShowImage(BitmapSource image)
    {
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var brush = new ImageBrush(image) { Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
        double room = PanelWidth - 32, tall = Height - Edge * 2 - 90;
        double k = Math.Min(1 / dpi, Math.Min(room / image.PixelWidth, tall / image.PixelHeight));
        Put(new Border { Width = image.PixelWidth * k, Height = image.PixelHeight * k, CornerRadius = new CornerRadius(8), Background = brush });
    }

    private void ShowText(string text, bool link, bool monospace = false)
    {
        var box = new TextBox
        {
            Text = text, IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontSize = monospace ? 12.5 : link ? 15 : 14, Padding = new Thickness(4, 2, 4, 8),
            SelectionBrush = Theme.Accent
        };
        if (monospace) box.FontFamily = new FontFamily("Cascadia Mono, Consolas");
        box.SetResourceReference(ForegroundProperty, "Ink");
        Put(box);
    }

    private void ShowDetails(ShelfItem item, BitmapSource? icon)
    {
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        if (icon is not null) panel.Children.Add(new Image { Source = icon, Width = 128, Height = 128 });
        var note = new TextBlock { Text = item.IsMissing ? "This item was moved or deleted" : item.Path, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 380, FontSize = 12.5, Margin = new Thickness(0, 18, 0, 30) };
        note.SetResourceReference(TextBlock.ForegroundProperty, "InkDim");
        panel.Children.Add(note);
        Put(panel);
    }

    private async Task ShowPage(int ticket, int pixels)
    {
        if (_pdf is not { } pdf) return;
        int page = _page;
        var image = await Task.Run(() => pdf.Render(page, pixels));
        if (ticket != _ticket || page != _page) return;
        _pageText.Text = $"{page + 1} of {pdf.Count}";
        _pager.Visibility = pdf.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        ShowImage(image);
    }

    private async void TurnPage(int delta)
    {
        if (_pdf is not { } pdf) return;
        int next = Math.Clamp(_page + delta, 0, pdf.Count - 1);
        if (next == _page) return;
        _page = next;
        try { await ShowPage(_ticket, (int)(PanelWidth * VisualTreeHelper.GetDpi(this).DpiScaleX)); }
        catch (Exception ex) when (ex is COMException or ObjectDisposedException or TimeoutException) { }
    }

    private static Button GlyphButton(string glyph, string tip, Action run)
    {
        var b = new Button { Style = (Style)Application.Current.FindResource("IconButton"), Content = glyph, ToolTip = tip, Focusable = false, FontSize = 13 };
        b.Click += (_, _) => run();
        return b;
    }
}
