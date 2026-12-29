using System.Collections.Frozen;

namespace Dropzone.Model;

public enum ItemKind { File, Folder, Link, Text }

public enum Category { Documents, Images, Media, Archives, Code, Folders, Links, Text, Other }

public static class Categories
{
    private static readonly FrozenDictionary<string, Category> ByExtension = Build();

    private static FrozenDictionary<string, Category> Build()
    {
        var map = new Dictionary<string, Category>(StringComparer.OrdinalIgnoreCase);
        void Add(Category c, string list) { foreach (var e in list.Split(' ')) map["." + e] = c; }
        Add(Category.Documents, "pdf doc docx docm dot dotx rtf odt txt md tex epub xls xlsx xlsm csv tsv ods ppt pptx pptm odp pages numbers key msg eml bib");
        Add(Category.Images, "png jpg jpeg jfif gif bmp webp tif tiff heic heif avif svg ico psd ai eps raw cr2 cr3 nef arw dng");
        Add(Category.Media, "mp4 mkv mov avi webm wmv m4v mpg mpeg mp3 wav flac aac ogg m4a wma opus");
        Add(Category.Archives, "zip rar 7z tar gz bz2 xz zst cab iso tgz");
        Add(Category.Code, "cs xaml js jsx ts tsx py ipynb java kt c h cpp hpp rs go rb php html htm css scss json xml yaml yml toml sql sh ps1 bat cmd r m swift lua csproj sln slnx ini cfg log");
        return map.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    public static Category Of(ItemKind kind, string? path) => kind switch
    {
        ItemKind.Folder => Category.Folders,
        ItemKind.Link => Category.Links,
        ItemKind.Text => Category.Text,
        _ => ByExtension.TryGetValue(Path.GetExtension(path) ?? "", out var c) ? c : Category.Other
    };

    /// <summary>Files whose content can be shown as plain text in the preview.</summary>
    public static bool IsPlainText(string path) =>
        Of(ItemKind.File, path) == Category.Code ||
        Path.GetExtension(path).ToLowerInvariant() is ".txt" or ".md" or ".csv" or ".tsv" or ".tex" or ".bib" or ".svg";
}
