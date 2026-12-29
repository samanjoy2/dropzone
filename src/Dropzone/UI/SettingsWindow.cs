using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using Dropzone.Model;
using Dropzone.Motion;
using Dropzone.Native;

namespace Dropzone.UI;

/// <summary>What the settings window needs from the shelf. Every change applies at once, so the shelf is the preview.</summary>
internal interface ISettingsHost
{
    Library Library { get; }
    void ApplyAppearance();
    void ApplyBehaviour();
    void SuspendHotkey();
    bool ResumeHotkey();
    void Quit();
}

internal sealed class SettingsWindow : Window
{
    private const double Edge = 28, W = 620, H = 600;

    private readonly ISettingsHost _host;
    private readonly Settings _s;
    private readonly ShelfSurface _surface = new();
    private readonly Grid _root = new();
    private readonly StackPanel _nav = new() { Margin = new Thickness(14, 0, 10, 0) };
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly TranslateTransform _pageMove = new();
    private readonly MotionValue _show, _page;
    private readonly (string Name, string Glyph, Action<StackPanel> Build)[] _pages;
    private int _current;
    private Button? _recording;

    public SettingsWindow(ISettingsHost host)
    {
        _host = host;
        _s = host.Library.Settings;
        Title = "Dropzone settings";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = null;
        UseLayoutRounding = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = W + Edge * 2;
        Height = H + Edge * 2;
        FontFamily = (FontFamily)Application.Current.FindResource("TextFont");
        FontSize = 13;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        SetResourceReference(ForegroundProperty, "Ink");
        Theme.Attach(this);

        _pages =
        [
            ("Appearance", "\uE790", Appearance), ("Shelves", "\uE8F1", Shelves), ("Behaviour", "\uE8B0", Behaviour),
            ("Shortcut", "\uE765", Shortcut), ("General", "\uE713", General)
        ];
        for (int i = 0; i < _pages.Length; i++)
        {
            int index = i;
            var label = new StackPanel { Orientation = Orientation.Horizontal, Children = { Glyph(_pages[i].Glyph), new TextBlock { Text = _pages[i].Name } } };
            var tab = new RadioButton { Style = Find("NavItem"), Content = label, IsChecked = i == 0, GroupName = "nav" };
            System.Windows.Automation.AutomationProperties.SetName(tab, _pages[i].Name);
            tab.Checked += (_, _) => Go(index);
            _nav.Children.Add(tab);
        }

        var close = new Button { Style = Find("IconButton"), Content = "\uE711", FontSize = 12, ToolTip = "Close (Esc)", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 12, 0) };
        close.Click += (_, _) => Dismiss();
        var header = new Grid { Background = Brushes.Transparent, Height = 56, Children = { new TextBlock { Text = "Settings", FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(24, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }, close } };
        header.MouseLeftButtonDown += (_, _) => DragMove();

        _scroll.RenderTransform = _pageMove;
        var body = new Grid { Margin = new Thickness(Edge) };
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition());
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(168) });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumnSpan(header, 2);
        Grid.SetRow(_nav, 1);
        Grid.SetRow(_scroll, 1);
        Grid.SetColumn(_scroll, 1);
        _scroll.Margin = new Thickness(0, 0, 6, 14);
        body.Children.Add(header);
        body.Children.Add(_nav);
        body.Children.Add(_scroll);
        _root.Children.Add(_surface);
        _root.Children.Add(body);
        _root.RenderTransformOrigin = new Point(0.5, 0.5);
        _root.RenderTransform = _scale;
        Content = _root;
        Reshape();
        Theme.Changed += Reshape;

        _show = new MotionValue(0, v => { _root.Opacity = Math.Clamp(v, 0, 1); _scale.ScaleX = _scale.ScaleY = 0.94 + 0.06 * v; });
        _page = new MotionValue(0, v => { _pageMove.Y = v; _scroll.Opacity = 1 - Math.Min(1, Math.Abs(v) / 26); }, 0.1);
        PreviewKeyDown += OnKey;
        Closing += (_, e) => { e.Cancel = true; Dismiss(); }; // Reused, never destroyed.
        Rebuild();
    }

    public bool IsOpen { get; private set; }
    public event Action? Dismissed;

    /// <param name="shelf">Shelf rectangle in physical pixels; the window opens beside it so changes are visible.</param>
    public void Present(Rect shelf)
    {
        if (IsOpen) { Activate(); return; }
        IsOpen = true;
        Rebuild();
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        var work = Win32.MonitorAt((int)(shelf.X + shelf.Width / 2), (int)(shelf.Y + shelf.Height / 2), out double s).rcWork;
        bool left = shelf.Left - work.Left > work.Right - shelf.Right;
        double x = left ? shelf.Left - (W + Edge + 12) * s : shelf.Right + (12 - Edge) * s;
        double y = shelf.Y + shelf.Height / 2 - Height * s / 2;
        Win32.SetWindowPos(hwnd, 0, (int)Math.Max(work.Left - Edge * s, x), (int)Math.Clamp(y, work.Top - Edge * s, Math.Max(work.Top, work.Bottom - Height * s + Edge * s)), 0, 0,
            Win32.SWP_NOSIZE | Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
        Show();
        Activate();
        _show.To(1, Spring.Morph);
    }

    public void Dismiss()
    {
        if (!IsOpen) return;
        IsOpen = false;
        StopRecording();
        _show.To(0, new Spring(0.2, 1), 0, () => { if (!IsOpen) Hide(); });
        Dismissed?.Invoke();
    }

    public void Go(int page)
    {
        bool down = page > _current;
        _current = page;
        ((RadioButton)_nav.Children[page]).IsChecked = true;
        Rebuild();
        if (Ticker.ReduceMotion) return;
        _page.Jump(down ? 22 : -22);
        _page.To(0, Spring.Snappy);
    }

    private void Reshape() => _surface.SetShape(new Rect(Edge, Edge, W, H), Theme.Corner);

    private void Rebuild()
    {
        StopRecording();
        var panel = new StackPanel { Margin = new Thickness(8, 0, 20, 10) };
        _pages[_current].Build(panel);
        _scroll.Content = panel;
        _scroll.ScrollToTop();
    }

    // ---------------------------------------------------------------- Pages

    private void Appearance(StackPanel p)
    {
        Section(p, "Theme");
        Row(p, "Mode", null, Choice(_s.Theme, [("Dark", ThemeChoice.Dark), ("Light", ThemeChoice.Light), ("Auto", ThemeChoice.System)], v => { _s.Theme = v; Look(); Rebuild(); }));
        bool light = _s.Theme == ThemeChoice.Light || (_s.Theme == ThemeChoice.System && Startup.AppsUseLightTheme);
        Block(p, "Background", Swatches(light ? Theme.LightBackgrounds : Theme.DarkBackgrounds, () => light ? _s.LightBackground : _s.DarkBackground,
            hex => { if (light) _s.LightBackground = hex; else _s.DarkBackground = hex; Look(); }));

        Section(p, "Accent");
        var follow = new CheckBox { Style = Find("Switch"), IsChecked = _s.Accent is null, Content = Words("Use each shelf's own colour", "The accent changes as you switch shelves.") };
        follow.Click += (_, _) => { _s.Accent = follow.IsChecked == true ? null : Theme.Accents[0].Hex; Look(); Rebuild(); };
        p.Children.Add(follow);
        if (_s.Accent is not null)
        {
            var windows = new CheckBox { Style = Find("Switch"), IsChecked = _s.Accent == Theme.FollowWindows, Content = Words("Match the Windows accent colour", null) };
            windows.Click += (_, _) => { _s.Accent = windows.IsChecked == true ? Theme.FollowWindows : Theme.Accents[0].Hex; Look(); Rebuild(); };
            p.Children.Add(windows);
            if (_s.Accent != Theme.FollowWindows) Block(p, "Colour", Swatches(Theme.Accents, () => _s.Accent!, hex => { _s.Accent = hex; Look(); }));
        }
        Row(p, "Light at the top", "A soft glow in the accent colour", Slide(0, 1, 0.05, _s.Glow, v => $"{v * 100:0}%", v => { _s.Glow = v; Look(); }));

        Section(p, "Shape");
        Row(p, "Corners", null, Slide(0, 28, 1, _s.Corner, v => v == 0 ? "Square" : $"{v:0}", v => { _s.Corner = v; Look(); }));
        Row(p, "Panel opacity", null, Slide(0.7, 1, 0.01, _s.Opacity, v => $"{v * 100:0}%", v => { _s.Opacity = v; Look(); }));
        Row(p, "Text and icon size", null, Choice(_s.Scale, [("Small", 0.9), ("Normal", 1.0), ("Large", 1.15), ("Largest", 1.3)], v => { _s.Scale = v; Look(); }));
        Row(p, "Row height", null, Choice(_s.RowHeight, [("Compact", 48.0), ("Normal", 58.0), ("Roomy", 68.0)], v => { _s.RowHeight = v; Look(); }));

        Section(p, "Motion");
        Row(p, "Animations", null, Choice(_s.Speed, [("Off", 0.0), ("Calm", 0.7), ("Normal", 1.0), ("Quick", 1.5)], v => { _s.Speed = v; Look(); }));
        if (!SystemParameters.ClientAreaAnimation) Note(p, "Animation effects are turned off in Windows, so Dropzone does not animate.");

        var reset = Push("Reset appearance", () =>
        {
            var d = new Settings();
            (_s.Theme, _s.DarkBackground, _s.LightBackground, _s.Accent, _s.Glow, _s.Corner, _s.Opacity, _s.Scale, _s.RowHeight, _s.Speed) =
                (d.Theme, d.DarkBackground, d.LightBackground, d.Accent, d.Glow, d.Corner, d.Opacity, d.Scale, d.RowHeight, d.Speed);
            Look();
            Rebuild();
        });
        reset.Margin = new Thickness(0, 22, 0, 0);
        p.Children.Add(reset);
    }

    private void Shelves(StackPanel p)
    {
        Section(p, "Shelf colours");
        foreach (var shelf in _host.Library.Shelves)
            Block(p, shelf.Name, Swatches(Theme.Accents, () => shelf.Color, hex => { shelf.Color = hex; Look(); }));
        if (_s.Accent is not null) Note(p, "One accent colour is used for all shelves right now. These colours still mark the tabs.");

        Section(p, "Contents");
        Toggle(p, "Show as a grid", null, _s.GridView, v => { _s.GridView = v; Look(); });
        Toggle(p, "Show category filters", "Documents, images, links and so on, when a shelf has a mix", _s.ShowCategories, v => { _s.ShowCategories = v; Look(); });
        Toggle(p, "Remove items after dragging out", "Only from the shelf. Your files are not deleted.", _s.RemoveAfterDrag, v => { _s.RemoveAfterDrag = v; Act(); });
    }

    private void Behaviour(StackPanel p)
    {
        Section(p, "Position");
        Row(p, "Place", "Or drag the shelf by its top, or its tab", Choice(_s.Dock, [("Left edge", Model.Dock.Left), ("Right edge", Model.Dock.Right), ("Floating", Model.Dock.None)], v => { _s.Dock = v; Act(); }));
        Toggle(p, "Stay above other windows", null, _s.OnTop, v => { _s.OnTop = v; Act(); });

        Section(p, "Edge tab");
        Toggle(p, "Collapse when not in use", "Needs the left or right edge", _s.AutoHide, v => { _s.AutoHide = v; Act(); });
        Row(p, "Wait before collapsing", null, Choice(_s.HideDelay, [("Short", 300), ("Normal", 650), ("Long", 1500), ("5 s", 5000)], v => { _s.HideDelay = v; Act(); }));
        Row(p, "Open the tab with", "Dragging something to it always opens it", Choice(_s.OpenOnHover, [("A click", false), ("Pointing at it", true)], v => { _s.OpenOnHover = v; Act(); }));
        Toggle(p, "Show the number of items", null, _s.ShowCount, v => { _s.ShowCount = v; Act(); });
        Toggle(p, "Hide in full-screen apps", "Games, videos and presentations", _s.HideInFullscreen, v => { _s.HideInFullscreen = v; Act(); });

        Section(p, "Collecting");
        Toggle(p, "Shake while dragging to call the shelf", "It comes to your cursor and goes back afterwards", _s.ShakeToSummon, v => { _s.ShakeToSummon = v; Act(); });
        Toggle(p, "Collect everything I copy", "Skips anything a password manager marks as private", _s.CaptureClipboard, v => { _s.CaptureClipboard = v; Act(); });
    }

    private void Shortcut(StackPanel p)
    {
        Section(p, "Global shortcut");
        var button = new Button { Style = Find("PillButton"), Content = HotkeyText(), ToolTip = "Click, then press a new shortcut" };
        var problem = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };
        button.Click += (_, _) =>
        {
            _host.SuspendHotkey(); // So the current shortcut can be pressed again.
            _recording = button;
            button.Content = "Press keys…";
            button.Focus();
        };
        button.LostKeyboardFocus += (_, _) => StopRecording();
        Row(p, "Show or hide the shelf", "Works in every app", button);
        p.Children.Add(problem);
        if (!_host.ResumeHotkey())
        {
            problem.Text = $"{HotkeyText()} is already used by another app. Choose another shortcut.";
            problem.Visibility = Visibility.Visible;
        }

        Section(p, "On the shelf");
        foreach (var (what, keys) in new[]
        {
            ("Preview", "Space"), ("Open", "Enter"), ("Paste", "Ctrl + V"), ("Copy", "Ctrl + C"), ("Select everything", "Ctrl + A"),
            ("Remove from shelf", "Delete"), ("Undo", "Ctrl + Z"), ("Next shelf", "Ctrl + Tab"), ("Move files instead of copying", "Shift + drag out"), ("Put away", "Esc")
        })
        {
            var text = new TextBlock { Text = keys, FontSize = 12.5 };
            text.SetResourceReference(TextBlock.ForegroundProperty, "InkDim");
            Row(p, what, null, text);
        }
    }

    private void General(StackPanel p)
    {
        Section(p, "Windows");
        Toggle(p, "Start with Windows", null, Startup.IsEnabled, v => Startup.IsEnabled = v);

        Section(p, "Your data");
        Note(p, "Dropped files stay where they are; the shelf only remembers them. Pasted images, ZIPs and files from the browser are kept in Dropzone's own folder until you remove them from the shelf. Nothing is sent anywhere.");
        p.Children.Add(Push("Open data folder", () => { Directory.CreateDirectory(Stash.DataDir); FileOps.Open(Stash.DataDir); }));

        Section(p, "About");
        Note(p, $"Dropzone {typeof(App).Assembly.GetName().Version?.ToString(3)}");
        p.Children.Add(Push("Quit Dropzone", _host.Quit));
    }

    private void Look() { _host.ApplyAppearance(); }
    private void Act() { _host.ApplyBehaviour(); }

    // ---------------------------------------------------------------- Shortcut recording

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (_recording is null)
        {
            if (e.Key == Key.Escape) { e.Handled = true; Dismiss(); }
            return;
        }
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape) { StopRecording(); return; }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.ImeProcessed or Key.DeadCharProcessed) return;
        var held = Keyboard.Modifiers;
        bool functionKey = key is >= Key.F1 and <= Key.F24;
        if (!functionKey && (held & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) == 0) return; // A plain letter would block typing everywhere.
        _s.HotkeyModifiers = (int)held; // ModifierKeys uses the same bits as RegisterHotKey.
        _s.HotkeyKey = KeyInterop.VirtualKeyFromKey(key);
        _host.Library.Save();
        Rebuild(); // Registers the new shortcut and reports a conflict.
    }

    private void StopRecording()
    {
        if (_recording is not { } button) return;
        _recording = null;
        button.Content = HotkeyText();
        _host.ResumeHotkey();
    }

    private string HotkeyText()
    {
        var parts = new List<string>();
        int m = _s.HotkeyModifiers;
        if ((m & 8) != 0) parts.Add("Win");
        if ((m & 2) != 0) parts.Add("Ctrl");
        if ((m & 1) != 0) parts.Add("Alt");
        if ((m & 4) != 0) parts.Add("Shift");
        var key = KeyInterop.KeyFromVirtualKey(_s.HotkeyKey);
        parts.Add(key is >= Key.D0 and <= Key.D9 ? ((int)(key - Key.D0)).ToString() : key.ToString());
        return string.Join(" + ", parts);
    }

    // ---------------------------------------------------------------- Building blocks

    private static Style Find(string key) => (Style)Application.Current.FindResource(key);

    private static TextBlock Glyph(string glyph) => new()
    {
        Text = glyph, FontFamily = (FontFamily)Application.Current.FindResource("IconFont"), FontSize = 15, Margin = new Thickness(0, 1, 11, 0), VerticalAlignment = VerticalAlignment.Center
    };

    private static void Section(StackPanel p, string title) => p.Children.Add(new TextBlock
    {
        Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, p.Children.Count == 0 ? 6 : 26, 0, 6)
    });

    private static StackPanel Words(string label, string? hint)
    {
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap } } };
        if (hint is null) return words;
        var small = new TextBlock { Text = hint, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        small.SetResourceReference(TextBlock.ForegroundProperty, "InkDim");
        words.Children.Add(small);
        return words;
    }

    private static void Note(StackPanel p, string text)
    {
        var note = new TextBlock { Text = text, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, LineHeight = 18, Margin = new Thickness(0, 4, 0, 12) };
        note.SetResourceReference(TextBlock.ForegroundProperty, "InkDim");
        p.Children.Add(note);
    }

    private static void Row(StackPanel p, string label, string? hint, FrameworkElement control)
    {
        var row = new Grid { MinHeight = 42 };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        control.VerticalAlignment = VerticalAlignment.Center;
        control.Margin = new Thickness(14, 0, 0, 0);
        Grid.SetColumn(control, 1);
        System.Windows.Automation.AutomationProperties.SetHelpText(control, label);
        row.Children.Add(Words(label, hint));
        row.Children.Add(control);
        p.Children.Add(row);
    }

    private static void Block(StackPanel p, string label, FrameworkElement content)
    {
        p.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 10, 0, 8) });
        p.Children.Add(content);
    }

    private static void Toggle(StackPanel p, string label, string? hint, bool value, Action<bool> set)
    {
        var box = new CheckBox { Style = Find("Switch"), IsChecked = value, Content = Words(label, hint) };
        System.Windows.Automation.AutomationProperties.SetName(box, label);
        box.Click += (_, _) => set(box.IsChecked == true);
        p.Children.Add(box);
    }

    private static Button Push(string text, Action run)
    {
        var b = new Button { Style = Find("PillButton"), Content = text, HorizontalAlignment = HorizontalAlignment.Left };
        b.Click += (_, _) => run();
        return b;
    }

    private static Border Choice<T>(T current, (string Label, T Value)[] options, Action<T> set) where T : notnull
    {
        var strip = new StackPanel { Orientation = Orientation.Horizontal };
        var group = Guid.NewGuid().ToString();
        foreach (var (label, value) in options)
        {
            var option = new RadioButton { Style = Find("Segment"), Content = label, GroupName = group, IsChecked = EqualityComparer<T>.Default.Equals(value, current) };
            option.Click += (_, _) => set(value);
            strip.Children.Add(option);
        }
        var box = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(2), Child = strip };
        box.SetResourceReference(Border.BackgroundProperty, "Control");
        return box;
    }

    private static StackPanel Slide(double min, double max, double step, double value, Func<double, string> show, Action<double> set)
    {
        var text = new TextBlock { Text = show(value), Width = 50, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 };
        text.SetResourceReference(TextBlock.ForegroundProperty, "InkDim");
        var slider = new Slider { Minimum = min, Maximum = max, SmallChange = step, LargeChange = step * 4, TickFrequency = step, IsSnapToTickEnabled = true, Value = value, Width = 170, IsMoveToPointEnabled = true };
        slider.ValueChanged += (_, e) => { double v = Math.Round(e.NewValue, 3); text.Text = show(v); set(v); };
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { slider, text } };
    }

    /// <summary>Ready-made colours plus a custom one that unfolds a picker.</summary>
    private static StackPanel Swatches((string Name, string Hex)[] colours, Func<string> get, Action<string> set)
    {
        var row = new WrapPanel();
        var holder = new StackPanel { Children = { row } };
        var rings = new List<(Ellipse Ring, string? Hex)>();
        ColorPicker? picker = null;

        void Mark()
        {
            bool known = colours.Any(c => c.Hex.Equals(get(), StringComparison.OrdinalIgnoreCase));
            foreach (var (ring, hex) in rings) ring.Opacity = hex is null ? known ? 0 : 1 : hex.Equals(get(), StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        }

        void AddDot(string name, string? hex, Brush fill, Action click)
        {
            var ring = new Ellipse { Width = 30, Height = 30, StrokeThickness = 2 };
            ring.SetResourceReference(Shape.StrokeProperty, "Ink");
            var dot = new Ellipse { Width = 22, Height = 22, Fill = fill, StrokeThickness = 1 };
            dot.SetResourceReference(Shape.StrokeProperty, "PanelEdge");
            var b = new Button { Style = Find("IconButton"), Width = 36, Height = 34, ToolTip = name, Content = new Grid { Children = { ring, dot } } };
            b.Click += (_, _) => { click(); Mark(); };
            rings.Add((ring, hex));
            row.Children.Add(b);
        }

        foreach (var (name, hex) in colours) AddDot(name, hex, Theme.BrushOf(hex), () => { set(hex); picker?.Set(hex); });
        var rainbow = new LinearGradientBrush(new GradientStopCollection(Enumerable.Range(0, 7).Select(i => new GradientStop(ColorPicker.FromHsv(i * 60 % 360, 0.65, 1), i / 6.0))), 45);
        AddDot("Custom colour", null, rainbow, () =>
        {
            if (picker is not null) { holder.Children.Remove(picker); picker = null; return; }
            picker = new ColorPicker(get());
            picker.Picked += hex => { set(hex); Mark(); };
            holder.Children.Add(picker);
        });
        Mark();
        return holder;
    }
}
