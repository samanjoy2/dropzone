using System.Windows.Media;
using Dropzone.Native;

namespace Dropzone.Model;

public sealed class ShelfItem : Observable
{
    private string _title = "";
    private string? _path;
    private bool _missing;
    private long _size = -1;
    private ImageSource? _thumb;
    private bool _thumbRequested;

    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public required ItemKind Kind { get; init; }

    /// <summary>Full path for files and folders. Null for links and text.</summary>
    public string? Path
    {
        get => _path;
        set { if (Set(ref _path, value)) { Raise(nameof(Subtitle)); ReleaseThumb(); Raise(nameof(Thumb)); } }
    }

    /// <summary>The URL of a link, or the content of a text snippet.</summary>
    public string? Text { get; init; }

    public DateTime AddedUtc { get; init; } = DateTime.UtcNow;

    public string Title { get => _title; set => Set(ref _title, value); }

    public long Size { get => _size; set { if (Set(ref _size, value)) Raise(nameof(Subtitle)); } }

    public bool IsMissing { get => _missing; set { if (Set(ref _missing, value)) Raise(nameof(Subtitle)); } }

    public Category Category => Categories.Of(Kind, Path);

    /// <summary>Segoe icon shown until (or instead of) a thumbnail.</summary>
    public string Glyph => Kind switch
    {
        ItemKind.Link => "\uE71B",
        ItemKind.Text => "\uE8D2",
        ItemKind.Folder => "\uE8B7",
        _ => "\uE8A5"
    };

    public string Subtitle
    {
        get
        {
            if (IsMissing) return "Moved or deleted";
            switch (Kind)
            {
                case ItemKind.Link:
                    return Uri.TryCreate(Text, UriKind.Absolute, out var uri) && uri.Host.Length > 0 ? uri.Host : Text ?? "";
                case ItemKind.Text:
                    return $"Text · {Text?.Length ?? 0:N0} characters";
                case ItemKind.Folder:
                    return $"Folder · {ParentName}";
                default:
                    var ext = System.IO.Path.GetExtension(Path)?.TrimStart('.').ToUpperInvariant();
                    var type = string.IsNullOrEmpty(ext) ? "File" : ext;
                    return Size >= 0 ? $"{type} · {FormatSize(Size)} · {ParentName}" : $"{type} · {ParentName}";
            }
        }
    }

    private string ParentName
    {
        get
        {
            if (Path is null) return "";
            if (Stash.Owns(Path)) return "Saved in Dropzone";
            var dir = System.IO.Path.GetDirectoryName(Path);
            if (string.IsNullOrEmpty(dir)) return Path;
            var name = System.IO.Path.GetFileName(dir);
            return name.Length > 0 ? name : dir;
        }
    }

    /// <summary>
    /// Loaded only when a row on screen asks for it, and dropped again when the row scrolls away.
    /// </summary>
    public ImageSource? Thumb
    {
        get
        {
            if (_thumb is null && !_thumbRequested && Path is not null)
            {
                _thumbRequested = true;
                Thumbnails.Request(this);
            }
            return _thumb;
        }
        internal set => Set(ref _thumb, value);
    }

    internal void ReleaseThumb()
    {
        _thumb = null;
        _thumbRequested = false;
    }

    /// <summary>Seconds to wait before the entrance animation; negative means no entrance is due.</summary>
    internal double EnterDelay { get; set; } = -1;

    public static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        double v = bytes;
        string[] units = ["KB", "MB", "GB", "TB"];
        int i = -1;
        do { v /= 1024; i++; } while (v >= 1023.95 && i < units.Length - 1);
        return v >= 100 ? $"{v:0} {units[i]}" : $"{v:0.#} {units[i]}";
    }
}
