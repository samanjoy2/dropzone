using System.Windows.Media.Imaging;
using Dropzone.Native;

namespace Dropzone.Model;

/// <summary>All shelves and settings, plus the operations that change them.</summary>
internal sealed class Library
{
    private const int LongTextLimit = 200_000;
    private readonly Store _store;
    private Shelf _active;

    public Library()
    {
        _store = new Store(Snapshot);
        var state = Store.Load(out bool damaged);
        Settings = state?.Settings ?? new Settings();
        Settings.Repair();
        foreach (var record in state?.Shelves ?? [])
        {
            var shelf = new Shelf { Id = record.Id, Name = record.Name, Color = record.Color };
            foreach (var r in record.Items)
                shelf.Items.Add(new ShelfItem { Id = r.Id, Kind = r.Kind, Path = r.Path, Text = r.Text, Title = r.Title, AddedUtc = r.AddedUtc, Size = r.Size });
            Shelves.Add(shelf);
        }
        IsFirstRun = state is null && !damaged;
        if (Shelves.Count == 0) Shelves.Add(new Shelf { Name = "Shelf" });
        _active = Shelves.FirstOrDefault(s => s.Id == state?.ActiveShelf) ?? Shelves[0];
        _active.IsActive = true;

        // If the state could not be read, stashed files are still wanted. Never sweep them then.
        if (state is not null && !damaged)
        {
            var inUse = Shelves.SelectMany(s => s.Items).Select(i => i.Path).OfType<string>().ToList();
            Task.Run(() => Stash.Sweep(inUse));
        }
    }

    public Settings Settings { get; }
    public bool IsFirstRun { get; }
    public System.Collections.ObjectModel.ObservableCollection<Shelf> Shelves { get; } = [];

    public Shelf Active
    {
        get => _active;
        set
        {
            if (_active == value) return;
            _active.IsActive = false;
            _active = value;
            _active.IsActive = true;
            Save();
        }
    }

    public void Save() => _store.Touch();
    public void Flush() => _store.Flush();

    public Shelf AddShelf()
    {
        int n = Shelves.Count + 1;
        while (Shelves.Any(s => s.Name == $"Shelf {n}")) n++;
        var color = UI.Theme.Accents.Select(a => a.Hex).MinBy(hex => Shelves.Count(s => s.Color == hex))!; // The least used one.
        var shelf = new Shelf { Name = $"Shelf {n}", Color = color };
        Shelves.Add(shelf);
        Save();
        return shelf;
    }

    /// <summary>Turns dropped or pasted content into items. File work happens off the UI thread.</summary>
    public async Task<(int Added, int Duplicates)> Add(DropContent content, Shelf shelf)
    {
        var known = shelf.Items.Select(i => i.Path ?? i.Text).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var (items, duplicates) = await Task.Run(() => Build(content, known));
        for (int i = items.Count - 1; i >= 0; i--)
        {
            items[i].EnterDelay = Math.Min(i, 12) * 0.028;
            shelf.Items.Insert(0, items[i]);
        }
        if (items.Count > 0) Save();
        return (items.Count, duplicates);
    }

    internal static (List<ShelfItem> Items, int Duplicates) Build(DropContent content, HashSet<string> known)
    {
        var items = new List<ShelfItem>();
        int duplicates = 0;
        foreach (var raw in content.Paths)
        {
            if (!known.Add(raw)) { duplicates++; continue; }
            bool folder = Directory.Exists(raw);
            if (!folder && !File.Exists(raw)) continue;
            var path = raw;
            try { path = KeepIfTemporary(raw, folder); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            var name = Path.GetFileName(path.TrimEnd('\\'));
            items.Add(new ShelfItem
            {
                Kind = folder ? ItemKind.Folder : ItemKind.File, Path = path,
                Title = name.Length > 0 ? name : path, Size = folder ? -1 : new FileInfo(path).Length
            });
        }

        if (content.Image is { } image)
        {
            var path = Stash.NewFile($"Image {DateTime.Now:yyyy-MM-dd HH.mm.ss}.png");
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var file = File.Create(path)) encoder.Save(file);
            items.Add(new ShelfItem { Kind = ItemKind.File, Path = path, Title = Path.GetFileName(path), Size = new FileInfo(path).Length });
        }

        if (content.Url is { } url)
        {
            if (known.Add(url)) items.Add(new ShelfItem { Kind = ItemKind.Link, Text = url, Title = LinkTitle(content.UrlTitle, url) });
            else duplicates++;
        }

        if (content.Text is { } text && !string.IsNullOrWhiteSpace(text))
        {
            if (!known.Add(text)) duplicates++;
            else if (text.Length > LongTextLimit)
            {
                var path = Stash.NewFile($"Text {DateTime.Now:yyyy-MM-dd HH.mm.ss}.txt");
                File.WriteAllText(path, text);
                items.Add(new ShelfItem { Kind = ItemKind.File, Path = path, Title = TextTitle(text), Size = new FileInfo(path).Length });
            }
            else items.Add(new ShelfItem { Kind = ItemKind.Text, Text = text, Title = TextTitle(text) });
        }
        return (items, duplicates);
    }

    internal static string TextTitle(string text)
    {
        var line = text.AsSpan().Trim();
        int end = line.IndexOfAny('\r', '\n');
        if (end >= 0) line = line[..end].TrimEnd();
        return line.Length > 80 ? string.Concat(line[..79].TrimEnd(), "…") : line.ToString();
    }

    private static string LinkTitle(string? title, string url)
    {
        if (!string.IsNullOrWhiteSpace(title)) return title;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return url;
        var tail = Uri.UnescapeDataString(uri.AbsolutePath).Trim('/');
        return tail.Length > 0 ? tail : uri.Host.Length > 0 ? uri.Host : url;
    }

    /// <summary>Archive tools and browsers drop files from the temp folder and delete them soon after, so keep a copy.</summary>
    private static string KeepIfTemporary(string path, bool folder)
    {
        var temp = Path.GetFullPath(Path.GetTempPath());
        if (Stash.Owns(path) || !path.StartsWith(temp, StringComparison.OrdinalIgnoreCase)) return path;
        var target = Stash.NewFile(Path.GetFileName(path.TrimEnd('\\')));
        if (!folder) { File.Copy(path, target); return target; }
        Directory.CreateDirectory(target);
        foreach (var dir in Directory.EnumerateDirectories(path, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(path, dir)));
        foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(target, Path.GetRelativePath(path, file)));
        return target;
    }

    private StateFile Snapshot() => new()
    {
        Settings = Settings with { }, // A copy, because the file is written on another thread.
        ActiveShelf = Active.Id,
        Shelves = [.. Shelves.Select(s => new ShelfRecord
        {
            Id = s.Id, Name = s.Name, Color = s.Color,
            Items = [.. s.Items.Select(i => new ItemRecord { Id = i.Id, Kind = i.Kind, Path = i.Path, Text = i.Text, Title = i.Title, AddedUtc = i.AddedUtc, Size = i.Size })]
        })]
    };
}
