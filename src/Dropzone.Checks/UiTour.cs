using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Dropzone;
using Dropzone.Model;
using Dropzone.Motion;
using Dropzone.UI;

/// <summary>
/// Drives the real shelf window without touching the mouse or keyboard, saves pictures and measures frames:
/// Dropzone.Checks --tour &lt;data folder&gt; &lt;picture folder&gt;
/// </summary>
internal static class UiTour
{
    private static ShelfWindow _w = null!;
    private static string _out = "";

    private static object? Call(string method, params object?[] args) =>
        typeof(ShelfWindow).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            .First(m => m.Name == method && m.GetParameters().Length == args.Length).Invoke(_w, args);

    private static T Part<T>(string name) => (T)_w.FindName(name)!;

    private static async Task Wait(int ms) => await Task.Delay(ms);

    private static void Shot(FrameworkElement root, string name)
    {
        root.UpdateLayout();
        const double k = 1.5;
        var bmp = new RenderTargetBitmap((int)(root.ActualWidth * k), (int)(root.ActualHeight * k), 96 * k, 96 * k, PixelFormats.Pbgra32);
        bmp.Render(root);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(Path.Combine(_out, name + ".png"));
        enc.Save(f);
    }

    private static void Shot(string name) => Shot(Part<Grid>("Root"), name);

    /// <summary>Records the shelf in real time. Files are named by order and by how long each frame stays, in ms.</summary>
    private static async Task Film()
    {
        const double k = 1.25;
        var root = Part<Grid>("Root");
        int w = (int)(root.ActualWidth * k), h = (int)(root.ActualHeight * k);
        var frames = new List<(BitmapSource Picture, double At)>();
        var clock = Stopwatch.StartNew();
        double next = 0;
        void Grab(object? s, EventArgs e)
        {
            double now = clock.Elapsed.TotalMilliseconds;
            if (now < next || !Ticker.IsRunning && frames.Count > 0 && now < next + 200) return;
            next = now + 38;
            var bmp = new RenderTargetBitmap(w, h, 96 * k, 96 * k, PixelFormats.Pbgra32);
            bmp.Render(root);
            bmp.Freeze();
            frames.Add((bmp, now));
        }
        CompositionTarget.Rendering += Grab;
        var surface = Part<ShelfSurface>("Surface");
        await Wait(700);
        Call("ViewClick", _w, new RoutedEventArgs()); await Wait(1300);
        Call("ViewClick", _w, new RoutedEventArgs()); await Wait(1100);
        surface.SetDropHint(true);
        Call("ShowDropCaption", "Add to Paper"); await Wait(900);
        Call("EndDropHint");
        surface.Ripple(new Point(200, 300)); await Wait(1000);
        foreach (var colour in new[] { "#A78BFA", "#B8E04A", "#FF6F91" })
        {
            library.Settings.Accent = colour;
            Call("ApplyAppearance");
            await Wait(650);
        }
        library.Settings.Accent = null;
        Call("ApplyAppearance"); await Wait(500);
        Call("SelectShelf", library.Shelves[1]); await Wait(1200);
        Call("SelectShelf", library.Shelves[0]); await Wait(900);
        Call("CollapseToTab"); await Wait(1100);
        Call("Open", true); await Wait(1300);
        CompositionTarget.Rendering -= Grab;
        double end = clock.Elapsed.TotalMilliseconds;
        for (int i = 0; i < frames.Count; i++)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(frames[i].Picture));
            using var f = File.Create(Path.Combine(_out, $"{i:0000}-{(i + 1 < frames.Count ? frames[i + 1].At : end) - frames[i].At:0}.png"));
            enc.Save(f);
        }
    }

    /// <summary>Frame gaps and UI-thread time while something animates.</summary>
    private static async Task Measure(string what, Action start, int ms = 700)
    {
        await Wait(300);
        var gaps = new List<double>(256);
        TimeSpan last = default;
        void Tick(object? s, EventArgs e)
        {
            var t = ((RenderingEventArgs)e).RenderingTime;
            if (last != default && t != last) gaps.Add((t - last).TotalMilliseconds);
            last = t;
        }
        var cpu = Process.GetCurrentProcess().TotalProcessorTime;
        long alloc = GC.GetTotalAllocatedBytes();
        var clock = Stopwatch.StartNew();
        CompositionTarget.Rendering += Tick;
        start();
        await Wait(ms);
        CompositionTarget.Rendering -= Tick;
        double used = (Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalMilliseconds;
        gaps.Sort();
        if (gaps.Count == 0) { Console.WriteLine($"{what,-26} no frames"); return; }
        Console.WriteLine($"{what,-26} {1000 / gaps.Average(),6:0} fps   median {gaps[gaps.Count / 2],5:0.0} ms   p99 {gaps[(int)(gaps.Count * .99)],5:0.0} ms   worst {gaps[^1],5:0.0} ms   cpu {used / clock.ElapsedMilliseconds * 100,4:0}% of a core   alloc {(GC.GetTotalAllocatedBytes() - alloc) / 1024,5:N0} KB");
    }

    public static int Run(string data, string? pictures, string? dropFile = null, bool film = false, string? exitPdf = null)
    {
        if (pictures is not null) Directory.CreateDirectory(_out = pictures);
        Stash.UseDataDir(data);
        // A plain Application with the app's styles; the real App class would also open its own window.
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Dropzone;component/UI/Styles.xaml") });
        int code = 0;
        app.DispatcherUnhandledException += (_, e) => { Console.WriteLine("CRASH " + e.Exception); e.Handled = true; code = 1; app.Shutdown(1); };
        app.Dispatcher.BeginInvoke(async () =>
        {
            try
            {
                await Open();
                if (dropFile is not null) code = await OleDrop(dropFile) ? 0 : 1;
                else if (film) await Film();
                else if (exitPdf is not null) await PreviewThenQuit(exitPdf);
                else if (pictures is not null) await Tour();
                else await Timing();
            }
            catch (Exception ex) { Console.WriteLine("FAILED " + ex); code = 1; }
            if (_w is not null) Call("Quit"); else app.Shutdown();
        });
        app.Run();
        return code;
    }

    private static Library library = null!;
    private static ShelfListBox list = null!;

    private static async Task Open()
    {
        library = new Library();
        library.Settings.AutoHide = true;
        Theme.Apply(library.Settings);
        _w = new ShelfWindow(library, false);
        list = Part<ShelfListBox>("List");
        await Wait(1500);
    }

    private static async Task Tour()
    {
        Shot("01-list");

        list.SelectedItems.Add(list.Items[1]);
        list.SelectedItems.Add(list.Items[2]);
        await Wait(500);
        Shot("02-selected");
        list.UnselectAll();

        Call("ViewClick", _w, new RoutedEventArgs());
        await Wait(70); Shot("03-to-grid-midway");
        await Wait(700); Shot("04-grid");
        Call("ViewClick", _w, new RoutedEventArgs());
        await Wait(600);

        Call("OpenSettings", -1);
        await Wait(700);
        var settings = (Window)typeof(ShelfWindow).GetField("_settingsWindow", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_w)!;
        var content = (FrameworkElement)settings.Content;
        Shot(content, "05-appearance");
        foreach (var (page, name) in new[] { (1, "05-shelves"), (2, "05-behaviour"), (3, "05-shortcut"), (4, "05-general") })
        {
            settings.GetType().GetMethod("Go")!.Invoke(settings, [page]);
            await Wait(450);
            Shot(content, name);
        }
        var s = library.Settings;
        (s.Theme, s.Accent) = (ThemeChoice.Light, "#A78BFA");
        settings.GetType().GetMethod("Go")!.Invoke(settings, [0]);
        Call("ApplyAppearance");
        await Wait(600); Shot(content, "06-appearance-light"); Shot("07-list-light");
        (s.Theme, s.Accent, s.DarkBackground, s.Corner, s.Scale) = (ThemeChoice.Dark, "#B8E04A", "#0A0F1C", 4, 1.15);
        Call("ApplyAppearance");
        await Wait(600); Shot("07-custom");
        var d = new Settings();
        (s.Accent, s.DarkBackground, s.Corner, s.Scale) = (null, d.DarkBackground, d.Corner, d.Scale);
        Call("ApplyAppearance");
        settings.GetType().GetMethod("Dismiss")!.Invoke(settings, null);
        await Wait(500);

        Call("CollapseToTab");
        await Wait(70); Shot("08-collapsing-1");
        await Wait(70); Shot("08-collapsing-2");
        await Wait(700); Shot("09-tab");
        Call("Open", true);
        await Wait(60); Shot("10-opening-1");
        await Wait(70); Shot("10-opening-2");
        await Wait(900);

        var surface = Part<ShelfSurface>("Surface");
        surface.SetDropHint(true);
        Call("ShowDropCaption", "Add to Paper");
        await Wait(500); Shot("11-drop-hint");
        Call("EndDropHint");
        surface.Ripple(new Point(200, 300));
        await Wait(120); Shot("12-ripple");
        await Wait(700);

        Call("RemoveItems", library.Active, new[] { (ShelfItem)list.Items[0], (ShelfItem)list.Items[3] }, true);
        await Wait(130); Shot("13-removing");
        await Wait(700); Shot("14-undo-toast");
        Call("Undo");
        await Wait(800); Shot("15-undone");

        Call("SelectShelf", library.Shelves[1]);
        await Wait(1300); Shot("16-empty");
        Call("SelectShelf", library.Shelves[0]);
        await Wait(600);

        Call("ZipItems", (IReadOnlyList<ShelfItem>)[.. library.Active.Items]);
        await Wait(1500); Shot("17-zipped");

        var preview = (Window)typeof(ShelfWindow).GetField("_preview", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_w)!;
        foreach (var (title, shot) in new[] { ("Manuscript.pdf", "20-pdf"), ("Figure 2.png", "21-image"), ("analyse.py", "22-code"), ("Supplementary", "23-folder"), ("Submission guidelines", "24-link") })
        {
            Call("ShowPreview", library.Active.Items.First(i => i.Title == title));
            await Wait(1200);
            Shot((FrameworkElement)preview.Content, shot);
        }
        preview.GetType().GetMethod("Dismiss")!.Invoke(preview, null);
        await Wait(500);

        var ghost = (Window)typeof(ShelfWindow).GetField("_ghost", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_w)!;
        ghost.GetType().GetMethod("Begin")!.Invoke(ghost, [(IReadOnlyList<ShelfItem>)[.. library.Active.Items], null]);
        await Wait(500);
        Shot((FrameworkElement)ghost.Content, "25-ghost");
        ghost.GetType().GetMethod("End")!.Invoke(ghost, [true]);
        await Wait(500);
    }

    /// <summary>The process must also end cleanly after Windows' PDF renderer was used; the exit code tells.</summary>
    private static async Task PreviewThenQuit(string pdf)
    {
        var item = new ShelfItem { Kind = ItemKind.File, Path = pdf, Title = Path.GetFileName(pdf) };
        library.Active.Items.Add(item);
        await Wait(500);
        Call("ShowPreview", item);
        await Wait(2000);
        Console.WriteLine("previewed a PDF, now quitting");
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint GetProp(nint hwnd, string name);

    /// <summary>Calls the window's registered IDropTarget exactly as Windows does during a real drag.</summary>
    private sealed unsafe class Ole(nint target)
    {
        private void* Slot(int i) => (*(void***)target)[i];
        private static long At(Point p) => (uint)(int)p.X | ((long)(int)p.Y << 32);
        public int Enter(nint data, Point p) { int e = 7; ((delegate* unmanaged[Stdcall]<nint, nint, uint, long, int*, int>)Slot(3))(target, data, 1, At(p), &e); return e; }
        public int Over(Point p) { int e = 7; ((delegate* unmanaged[Stdcall]<nint, uint, long, int*, int>)Slot(4))(target, 1, At(p), &e); return e; }
        public void Leave() => ((delegate* unmanaged[Stdcall]<nint, int>)Slot(5))(target);
        public int Drop(nint data, Point p) { int e = 7; ((delegate* unmanaged[Stdcall]<nint, nint, uint, long, int*, int>)Slot(6))(target, data, 1, At(p), &e); return e; }
    }

    private static async Task<bool> OleDrop(string file)
    {
        bool all = true;
        void Check(bool ok, string what, object? detail = null) { all &= ok; Console.WriteLine($"{(ok ? "  ok  " : " FAIL ")} {what} {(ok ? "" : detail)}"); }
        static nint Com(DataObject d) => Marshal.GetComInterfaceForObject(d, typeof(System.Runtime.InteropServices.ComTypes.IDataObject));
        string Stance() => typeof(ShelfWindow).GetField("_stance", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_w)!.ToString()!;

        var ole = new Ole(GetProp(new System.Windows.Interop.WindowInteropHelper(_w).Handle, "OleDropTargetInterface"));
        var root = Part<Grid>("Root");
        Point Screen(double x, double y) => root.PointToScreen(new Point(x, y));
        var middle = Screen(root.ActualWidth / 2, root.ActualHeight / 2);
        var (paper, design) = (library.Shelves[0], library.Shelves[1]);
        int start = paper.Count;

        Call("CollapseToTab");
        await Wait(700);
        Check(Stance() == "Tab", "collapsed", Stance());
        var files = new DataObject();
        files.SetFileDropList([file]);
        var data = Com(files);
        Check(ole.Enter(data, Screen(root.ActualWidth - 8, root.ActualHeight / 2)) == 1, "edge tab accepts files as a copy");
        await Wait(600);
        Check(Stance() == "Open", "dragging onto the tab opens the shelf", Stance());
        Check(ole.Over(middle) == 1, "open shelf accepts the drag");
        Check(ole.Drop(data, middle) == 1, "drop reports copy, so the source keeps its file");
        await Wait(500);
        Check(paper.Count == start + 1 && paper.Items[0].Title == Path.GetFileName(file) && File.Exists(file), "file is on the shelf", paper.Count);

        var words = Com(new DataObject(DataFormats.UnicodeText, "Dropped words"));
        var tabs = Part<ItemsControl>("Tabs");
        var second = (FrameworkElement)tabs.ItemContainerGenerator.ContainerFromItem(design);
        var onTab = second.PointToScreen(new Point(second.ActualWidth / 2, second.ActualHeight / 2));
        ole.Enter(words, middle);
        for (int i = 0; i < 14; i++) { ole.Over(onTab); await Wait(50); } // Windows repeats this while the drag hovers.
        Check(library.Active == design, "holding a drag over a shelf's tab opens that shelf", library.Active.Name);
        ole.Over(middle);
        ole.Drop(words, middle);
        await Wait(500);
        Check(design.Count == 1 && design.Items[0].Text == "Dropped words", "text lands on the shelf that was opened", design.Count);

        Check(ole.Enter(Com(new DataObject("Private.Format", "x")), middle) == 0, "unknown data is refused");
        ole.Leave();
        var gone = new DataObject();
        gone.SetFileDropList([file + ".missing"]);
        var goneCom = Com(gone);
        ole.Enter(goneCom, middle);
        ole.Drop(goneCom, middle);
        await Wait(300);
        Check(design.Count == 1 && Part<TextBlock>("ToastText").Text.Contains("no longer available"), "vanished file is explained, not added");
        ole.Enter(words, middle);
        ole.Leave();
        await Wait(500);
        Check(Part<Border>("DropCaption").Opacity == 0, "leaving clears the drop hint");
        Call("CollapseToTab");
        await Wait(700);
        Call("VisitCursor");
        await Wait(700);
        Check(Stance() == "Open", "a shake brings the shelf to the cursor", Stance());
        Call("CollapseToTab");
        await Wait(1000);
        var home = (Rect)Call("PanelOnScreen")!;
        Check(Stance() == "Tab" && home.Right > SystemParameters.WorkArea.Right - 20, "and it returns to its edge", (Stance(), home));
        return all;
    }

    private static async Task Timing()
    {
        Console.WriteLine($"Render tier {RenderCapability.Tier >> 16}");
        for (int i = 0; i < 500; i++) library.Active.Items.Add(new ShelfItem { Kind = ItemKind.Text, Text = $"Note number {i}", Title = $"Note {i}" });
        await Wait(800);
        await Measure("collapse", () => Call("CollapseToTab"));
        await Measure("open", () => Call("Open", true));
        await Measure("switch shelf", () => Call("SelectShelf", library.Shelves[1]));
        await Measure("switch back", () => Call("SelectShelf", library.Shelves[0]));
        await Measure("list to grid", () => Call("ViewClick", _w, new RoutedEventArgs()));
        await Measure("grid to list", () => Call("ViewClick", _w, new RoutedEventArgs()));
        await Measure("scroll 500 rows", () => list.Flow!.ScrollTo(20000, true));
        await Measure("remove 5 rows", () => Call("RemoveItems", library.Active, library.Active.Items.Skip(340).Take(5).ToArray(), true));

        await Wait(7500); // Let the toast time out.
        var p = Process.GetCurrentProcess();
        var before = p.TotalProcessorTime;
        await Wait(5000);
        p.Refresh();
        Console.WriteLine($"idle for 5 s: {(p.TotalProcessorTime - before).TotalMilliseconds:0} ms of CPU, render loop running: {Ticker.IsRunning}");
        Console.WriteLine($"memory: {p.PrivateMemorySize64 / 1048576} MB private, {GC.GetTotalMemory(true) / 1048576} MB managed");
    }
}
