using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Dropzone;
using Dropzone.Model;
using Dropzone.Motion;
using Dropzone.Native;
using Dropzone.UI;

// Plain console checks, no test framework needed: dotnet run --project src/Dropzone.Checks
internal static class Program
{
    private static int _failed, _passed;
    private static string _work = "";

    private static void Check(bool ok, string what, object? detail = null)
    {
        if (ok) _passed++; else _failed++;
        Console.WriteLine($"{(ok ? "  ok  " : " FAIL ")} {what}{(ok || detail is null ? "" : $"  [{detail}]")}");
    }

    private static void Section(string name, Action body)
    {
        Console.WriteLine(name);
        try { body(); }
        catch (Exception ex) { Check(false, $"{name} threw", ex); }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        int code = Run(args);
        PdfPages.EndProcess(code); // As the app does; see there.
        return code;
    }

    private static int Run(string[] args)
    {
        if (args is ["--timing", var folder]) return UiTour.Run(folder, null);
        if (args is ["--drop", var dropData, var dropFile]) return UiTour.Run(dropData, null, dropFile);
        if (args is ["--tour", var data, var pictures]) return UiTour.Run(data, pictures);
        if (args is ["--film", var filmData, var frames]) return UiTour.Run(filmData, frames, film: true);

        bool exit = args is ["--exit"], fold = args is ["--fold"], tab = args is ["--tab"];
        // Beside the binaries rather than in %TEMP%, because temp files get special treatment by design.
        _work = Path.Combine(AppContext.BaseDirectory, "work" + string.Concat(args)); // Own folder, so that modes can run side by side.
        if (Directory.Exists(_work)) Directory.Delete(_work, true);
        Directory.CreateDirectory(_work);
        Stash.UseDataDir(Path.Combine(_work, "data"));

        if (fold) return UiTour.Run(Path.Combine(_work, "data"), null, fold: true);
        if (tab) return UiTour.Run(Path.Combine(_work, "data"), null, tab: true);
        if (exit) return UiTour.Run(Path.Combine(_work, "data"), null, exitPdf: MakePdf());

        Section("Springs", Springs);
        Section("Shake gesture", Shaking);
        Section("Colours", Colours);
        Section("Classification", Classification);
        Section("Adding content", Adding);
        Section("ZIP", Zipping);
        Section("Saving", Saving);
        Section("Clipboard and drag formats", Formats);
        Section("PDF and thumbnails", Rendering);
        Section("List", ListPanel);

        Console.WriteLine($"\n{_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    private static void Springs()
    {
        foreach (var spring in new[] { Spring.Tight, Spring.Snappy, Spring.Smooth, Spring.Morph, Spring.Bouncy })
        {
            double Run(int hz) { double x = 0, v = 0; for (int i = 0; i < hz / 5; i++) spring.Step(ref x, ref v, 1, 1.0 / hz); return x; }
            Check(Math.Abs(Run(60) - Run(180)) < 1e-9, $"same motion at 60 and 180 Hz ({spring})");
            double y = 0, w = 0;
            spring.Step(ref y, ref w, 1, 5);
            Check(Math.Abs(y - 1) < 1e-3 && double.IsFinite(w), "settles after a very long frame", y);
        }
        double last = 0; int settled = 0;
        var m = new MotionValue(0, v => last = v);
        m.To(10, Spring.Smooth, 0, () => settled++);
        for (int i = 0; i < 10; i++) Ticker.Advance(0.01);
        double before = m.Velocity;
        m.To(-5, Spring.Smooth, 0, () => settled += 10);
        Check(m.Velocity == before && before > 0, "retargeting keeps speed");
        for (int i = 0; i < 300; i++) Ticker.Advance(0.01);
        Check(last == -5 && settled == 10, "arrives exactly and reports once", (last, settled));
        Check(!Ticker.IsRunning, "render loop stops when nothing moves");
    }

    private static void Shaking()
    {
        bool Run(Func<int, double> x, int ms) { var t = new ShakeTracker(); for (int i = 0; i < ms; i += 8) if (t.Feed(x(i), i)) return true; return false; }
        Check(Run(t => 90 * Math.Sin(t / 1000.0 * 2 * Math.PI * 4), 1200), "four quick swings per second is a shake");
        Check(!Run(t => t * 1.5, 1500), "a straight drag is not");
        Check(!Run(t => 90 * Math.Sin(t / 1000.0 * 2 * Math.PI * 1), 4000), "slow back and forth is not");
        Check(!Run(t => 8 * Math.Sin(t / 1000.0 * 2 * Math.PI * 8) + t * 0.2, 2000), "a trembling hand is not");
    }

    private static void Colours()
    {
        Check(Theme.TryParse("#6cb6ff") == Color.FromRgb(0x6C, 0xB6, 0xFF) && Theme.TryParse("fff") == Colors.White && Theme.TryParse("#12") is null && Theme.TryParse("zzzzzz") is null, "hex parsing");
        var random = new Random(1);
        bool roundTrip = true;
        double worst = 21;
        for (int i = 0; i < 5000; i++)
        {
            var c = Color.FromRgb((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256));
            var (h, s, v) = ColorPicker.ToHsv(c);
            roundTrip &= ColorPicker.FromHsv(h, s, v) == c;
            worst = Math.Min(worst, Theme.Contrast(c, Theme.InkOn(c)));
        }
        Check(roundTrip, "picker keeps every colour exactly");
        Check(worst >= 4.5, "text is readable on any custom colour", worst);
        var settings = new Settings { Width = double.NaN, Corner = 900, HideDelay = -5 };
        settings.Repair();
        Check(settings is { Width: 340, Corner: 28, HideDelay: 100 }, "broken values are repaired");
    }

    private static void Classification()
    {
        Check(Categories.Of(ItemKind.File, "a.PDF") == Category.Documents, "pdf");
        Check(Categories.Of(ItemKind.File, "noext") == Category.Other, "no extension");
        Check(ShelfItem.FormatSize(1023) == "1023 B" && ShelfItem.FormatSize(1536).StartsWith('1') && ShelfItem.FormatSize(1048575) == "1 MB", "sizes", ShelfItem.FormatSize(1048575));
        Check(DropReader.AsLink(" https://example.com/a ") == "https://example.com/a", "link with spaces around");
        Check(DropReader.AsLink("www.example.com") == "https://www.example.com", "www link");
        Check(DropReader.AsLink("see https://example.com") is null && DropReader.AsLink("javascript:alert(1)") is null && DropReader.AsLink("file:///c:/x.exe") is null, "not links");
        Check(Library.TextTitle("\r\n  Hello \nWorld") == "Hello", "title is first line");
        Check(Stash.SafeName("a/b:c?.txt") == "a_b_c_.txt" && Stash.SafeName("  ..") == "Item", "safe names");
        Check(Stash.SafeName(new string('x', 400) + ".png").Length == 120 && Stash.SafeName(new string('x', 400) + ".png").EndsWith(".png"), "long names keep extension");
    }

    private static string Make(string name, string content = "hello")
    {
        var p = Path.Combine(_work, name);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, content);
        return p;
    }

    private static void Adding()
    {
        var a = Make("src/a.txt");
        var folder = Path.GetDirectoryName(Make("src/folder/in.txt"))!;
        var temp = Path.Combine(Path.GetTempPath(), $"dz-{Guid.NewGuid():N}.txt");
        File.WriteAllText(temp, "temp");
        var content = new DropContent();
        content.Paths.AddRange([a, a, folder, temp, Path.Combine(_work, "nope.txt")]);
        var (items, dup) = Library.Build(content, new(StringComparer.OrdinalIgnoreCase));
        File.Delete(temp);
        Check(items.Count == 3 && dup == 1, "files, folder, duplicate and missing", (items.Count, dup));
        Check(items[0].Path == a && File.Exists(a), "dropped file is referenced, not copied");
        Check(items[1].Kind == ItemKind.Folder, "folder kind");
        Check(Stash.Owns(items[2].Path!) && File.ReadAllText(items[2].Path!) == "temp", "temp file is kept after its source is gone");
        var big = Library.Build(new DropContent { Text = new string('x', 300_000) }, []).Items[0];
        Check(big.Kind == ItemKind.File, "very long text becomes a file");
    }

    private static void Zipping()
    {
        var one = Make("zip/one/same.txt", "1");
        var two = Make("zip/two/same.txt", "2");
        Make("zip/tree/sub/ünï.txt", "deep");
        Directory.CreateDirectory(Path.Combine(_work, "zip/empty"));
        var locked = Make("zip/locked.bin");
        var target = Path.Combine(_work, "out.zip");
        int skipped;
        using (File.Open(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            skipped = FileOps.Zip([one, two, Path.Combine(_work, "zip/tree"), Path.Combine(_work, "zip/empty"), locked], target, null, default);
        using (var zip = ZipFile.OpenRead(target))
        {
            var names = zip.Entries.Select(e => e.FullName).Order().ToArray();
            Check(names.SequenceEqual(new[] { "empty/", "same (2).txt", "same.txt", "tree/sub/ünï.txt" }.Order()), "names, folders and collisions", string.Join(" | ", names));
            using var r = new StreamReader(zip.GetEntry("same (2).txt")!.Open());
            Check(r.ReadToEnd() == "2", "content of renamed entry");
        }
        Check(skipped == 1, "locked file is skipped and counted", skipped);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        var gone = Path.Combine(_work, "cancelled.zip");
        try { FileOps.Zip([one], gone, null, cancel.Token); Check(false, "cancel throws"); }
        catch (OperationCanceledException) { Check(!File.Exists(gone), "cancelled ZIP leaves no file"); }
        var url = FileOps.Materialize(new ShelfItem { Kind = ItemKind.Link, Text = "https://example.com", Title = "A: b" });
        Check(url!.EndsWith("A_ b.url") && File.ReadAllText(url).Contains("URL=https://example.com"), "link becomes a .url file");
        var copyTo = Path.Combine(_work, "copied");
        Directory.CreateDirectory(copyTo);
        Check(FileOps.Transfer([one], copyTo, false, 0).Result && File.Exists(Path.Combine(copyTo, "same.txt")) && File.Exists(one), "shell copy");
        Check(FileOps.Transfer([two], Path.Combine(_work, "zip/tree"), true, 0).Result && !File.Exists(two) && File.Exists(Path.Combine(_work, "zip/tree/same.txt")), "shell move");
    }

    private static void Saving()
    {
        var kept = Stash.NewFile("kept.txt"); File.WriteAllText(kept, "k");
        var orphan = Stash.NewFile("orphan.txt"); File.WriteAllText(orphan, "o");
        var library = new Library();
        Check(library.IsFirstRun && library.Shelves.Count == 1, "first run starts with one shelf");
        library.Active.Items.Add(new ShelfItem { Kind = ItemKind.File, Path = kept, Title = "kept.txt", Size = 1 });
        library.Active.Items.Add(new ShelfItem { Kind = ItemKind.Text, Text = "Zeile 1\nüñ 🎉", Title = "t" });
        var second = library.AddShelf();
        library.Active = second;
        library.Settings.GridView = true;
        library.Flush();
        var again = new Library();
        Thread.Sleep(400);
        Check(!again.IsFirstRun && again.Shelves.Count == 2 && again.Active.Id == second.Id && again.Settings.GridView, "shelves and settings return");
        Check(again.Shelves[0].Items.Count == 2 && again.Shelves[0].Items[1].Text == "Zeile 1\nüñ 🎉", "items return unchanged");
        Check(File.Exists(kept) && !File.Exists(orphan), "only unreferenced stash files are swept");

        var state = Path.Combine(Stash.DataDir, "state.json");
        File.WriteAllText(state, "{ broken");
        var damaged = new Library();
        Thread.Sleep(300);
        Check(!damaged.IsFirstRun && File.Exists(state + ".damaged") && File.Exists(kept), "damaged state is kept aside and stash is untouched");
    }

    private static BitmapSource Picture(int w, int h, Color c)
    {
        var px = new byte[w * h * 4];
        for (int i = 0; i < px.Length; i += 4) { px[i] = c.B; px[i + 1] = c.G; px[i + 2] = c.R; px[i + 3] = 255; }
        var b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        b.Freeze();
        return b;
    }

    private static void Formats()
    {
        var text = new DataObject(DataFormats.UnicodeText, "plain words");
        Check(DropReader.Read(text).Text == "plain words", "text");
        Check(DropReader.Read(new DataObject(DataFormats.UnicodeText, "https://example.com/x")).Url == "https://example.com/x", "link as text");
        var web = new DataObject();
        web.SetData("UniformResourceLocatorW", new MemoryStream(Encoding.Unicode.GetBytes("https://example.com/page\0")));
        web.SetData(DataFormats.UnicodeText, "https://example.com/page");
        Check(DropReader.Read(web).Url == "https://example.com/page", "browser link");
        var img = new DataObject();
        img.SetImage(Picture(8, 8, Colors.Red));
        Check(DropReader.Read(img).Image is { PixelWidth: 8 }, "bitmap");
        Check(!DropReader.CanRead(new DataObject("Something.Else", "x")) , "unknown formats are refused");
        Check(DropReader.Read(new DataObject("Something.Else", "x")).IsEmpty, "unknown formats read as empty");

        var virt = new DataObject();
        var desc = new byte[4 + 592];
        BitConverter.GetBytes(1).CopyTo(desc, 0);
        Encoding.Unicode.GetBytes("..\\evil\\mail attachment.txt").CopyTo(desc, 4 + 72);
        virt.SetData("FileGroupDescriptorW", new MemoryStream(desc));
        virt.SetData("FileContents", new MemoryStream(Encoding.UTF8.GetBytes("from outlook")));
        var got = DropReader.Read(virt);
        Check(got.Paths.Count == 1 && Path.GetFileName(got.Paths[0]) == "mail attachment.txt" && Stash.Owns(got.Paths[0]) && File.ReadAllText(got.Paths[0]).StartsWith("from outlook"),
            "virtual file is saved and cannot escape the stash", string.Join(",", got.Paths));

        var file = Make("src/out.txt");
        var outgoing = Outgoing.Build([new ShelfItem { Kind = ItemKind.File, Path = file }, new ShelfItem { Kind = ItemKind.Text, Text = "note" }], false);
        Check(outgoing.GetFileDropList().Contains(file) && outgoing.GetText() == "note", "mixed drag carries files and text");
        Check(outgoing.GetData("Preferred DropEffect") is MemoryStream s && s.ToArray()[0] == 5, "Explorer is told to copy, not move");
    }

    private static string MakePdf()
    {
        var sb = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        void Obj(string body) { offsets.Add(sb.Length); sb.Append($"{offsets.Count} 0 obj\n{body}\nendobj\n"); }
        const string draw = "1 0 0 rg 0 0 200 100 re f";
        Obj("<</Type/Catalog/Pages 2 0 R>>");
        Obj("<</Type/Pages/Kids[3 0 R 5 0 R]/Count 2>>");
        Obj("<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 200]/Contents 4 0 R>>");
        Obj($"<</Length {draw.Length}>>stream\n{draw}\nendstream");
        Obj("<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 200]>>");
        int xref = sb.Length;
        sb.Append($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) sb.Append($"{o:0000000000} 00000 n \n");
        sb.Append($"trailer<</Size {offsets.Count + 1}/Root 1 0 R>>\nstartxref\n{xref}\n%%EOF");
        return Make("doc.pdf", sb.ToString());
    }

    private static Color PixelAt(BitmapSource image, int x, int y)
    {
        var c = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var p = new byte[4];
        c.CopyPixels(new Int32Rect(x, y, 1, 1), p, 4, 0);
        return Color.FromArgb(p[3], p[2], p[1], p[0]);
    }

    private static void Rendering()
    {
        // On a background thread, as in the app.
        var file = MakePdf();
        var (count, page) = Task.Run(() => { using var pdf = PdfPages.Open(file); return (pdf.Count, pdf.Render(0, 400)); }).GetAwaiter().GetResult();
        Check(count == 2, "page count", count);
        Check(page.PixelWidth == 400 && page.PixelHeight == 400, "requested width", (page.PixelWidth, page.PixelHeight));
        Check(PixelAt(page, 200, 300) is { R: > 240, G: < 20 } && PixelAt(page, 200, 60) is { R: > 240, G: > 240 }, "page is drawn the right way up");
        var bad = Make("bad.pdf", "not a pdf");
        Check(Task.Run(() => { try { PdfPages.Open(bad).Dispose(); return false; } catch (Exception) { return true; } }).GetAwaiter().GetResult(), "damaged PDF is reported");

        var png = Path.Combine(_work, "teal.png");
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(Picture(300, 150, Colors.Teal)));
        using (var f = File.Create(png)) enc.Save(f);
        var thumb = Thumbnails.Load(png, 96);
        Check(thumb is not null && PixelAt(thumb, thumb.PixelWidth / 2, thumb.PixelHeight / 2) is { G: > 110, R: < 20, A: 255 }, "picture thumbnail",
            thumb is null ? "none" : (thumb.PixelWidth, thumb.PixelHeight, PixelAt(thumb, thumb.PixelWidth / 2, thumb.PixelHeight / 2)));
        var icon = Thumbnails.Load(Path.Combine(Environment.SystemDirectory, "notepad.exe"), 72);
        Check(icon is not null && PixelAt(icon, 0, 0).A < 255, "icon keeps transparency", icon is null ? null : PixelAt(icon, 0, 0));
        Check(Thumbnails.Load(Path.Combine(_work, "none.txt"), 72) is null, "missing file gives no thumbnail");
    }

    private static void Pump(int ms)
    {
        var frame = new DispatcherFrame();
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) => { t.Stop(); frame.Continue = false; };
        t.Start();
        Dispatcher.PushFrame(frame);
    }

    private static void ListPanel()
    {
        var app = new App();
        app.InitializeComponent();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        Theme.Apply(new Settings());
        var shelf = new Shelf { Name = "Big" };
        for (int i = 0; i < 10_000; i++) shelf.Items.Add(new ShelfItem { Kind = ItemKind.Text, Text = $"t{i}", Title = $"Item {i}" });

        var panel = new System.Windows.Controls.ItemsPanelTemplate(new FrameworkElementFactory(typeof(FlowPanel)));
        var viewer = new FrameworkElementFactory(typeof(System.Windows.Controls.ScrollViewer));
        viewer.SetValue(System.Windows.Controls.ScrollViewer.CanContentScrollProperty, true);
        viewer.AppendChild(new FrameworkElementFactory(typeof(System.Windows.Controls.ItemsPresenter)));
        var list = new ShelfListBox
        {
            ItemsSource = shelf.Items, ItemsPanel = panel, SelectionMode = System.Windows.Controls.SelectionMode.Extended,
            Template = new System.Windows.Controls.ControlTemplate(typeof(ShelfListBox)) { VisualTree = viewer }
        };
        var clock = Stopwatch.StartNew();
        var window = new Window { Content = list, Width = 340, Height = 480, Left = -20000, Top = 0, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        Pump(200);
        Console.WriteLine($"       10,000 items shown in {clock.ElapsedMilliseconds - 200} ms");
        int Rows() => list.Flow!.Rows.Count();
        string FirstTitle() => ((ShelfItem)list.Flow!.Rows.First().DataContext).Title;
        Check(Rows() < 20, "10,000 items use only the visible rows", Rows());

        list.Flow!.ScrollTo(58 * 5000, false);
        Pump(60);
        Check(Rows() < 20 && FirstTitle() == "Item 4998", "jump to the middle", (Rows(), FirstTitle()));
        list.Flow.ScrollTo(0, false);
        Pump(60);
        Check(FirstTitle() == "Item 0", "and back");

        shelf.Items.RemoveAt(1);
        shelf.Items.Insert(0, new ShelfItem { Kind = ItemKind.Text, Text = "new", Title = "New", EnterDelay = 0 });
        shelf.Items.Move(0, 3);
        Pump(60);
        var shown = list.Flow.Rows.Take(5).Select(r => ((ShelfItem)r.DataContext).Title).ToArray();
        Check(shown.SequenceEqual(["Item 0", "Item 2", "Item 3", "New", "Item 4"]), "remove, insert and move keep order", string.Join(",", shown));

        list.IsGrid = true;
        Pump(400);
        Check(list.Flow.Columns == 3 && Rows() < 30, "grid", (list.Flow.Columns, Rows()));
        list.MoveTo(9000);
        Pump(500);
        Check(list.RowOf(shelf.Items[9000]) is { IsSelected: true }, "selecting far away brings it into view");
        list.SelectAll();
        shelf.Items.Clear();
        Pump(60);
        Check(Rows() == 0, "clear", Rows());
        Pump(300);
        Check(!Ticker.IsRunning, "no animation keeps running afterwards");
        window.Close();
    }
}
