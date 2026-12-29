using System.Collections.Specialized;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;
using Dropzone.Model;

namespace Dropzone.Native;

/// <summary>Builds what other applications receive when items are dragged out or copied.</summary>
internal static class Outgoing
{
    public static DataObject Build(IReadOnlyList<ShelfItem> items, bool forClipboard)
    {
        var data = new DataObject();
        var files = new StringCollection();
        foreach (var item in items)
            if (item.Path is { } path && !item.IsMissing) files.Add(path);
        if (files.Count > 0)
        {
            data.SetFileDropList(files);
            // Tell Explorer to copy. Its default on the same drive would be to move the originals.
            data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes((int)(DragDropEffects.Copy | DragDropEffects.Link))));
        }

        var texts = items.Where(i => i.Text is not null).Select(i => i.Text!).ToList();
        if (texts.Count > 0) data.SetText(string.Join(Environment.NewLine, texts), TextDataFormat.UnicodeText);
        if (items is [{ Kind: ItemKind.Link, Text: { } url }])
            data.SetData("UniformResourceLocatorW", new MemoryStream(System.Text.Encoding.Unicode.GetBytes(url + "\0")));

        if (forClipboard && items is [{ Kind: ItemKind.File, Path: { } image }] && Stash.Owns(image) &&
            Categories.Of(ItemKind.File, image) == Category.Images && TryLoad(image) is { } bitmap)
            data.SetImage(bitmap); // A pasted screenshot can be pasted again as a picture, not only as a file.

        return data;
    }

    public static bool Copy(IReadOnlyList<ShelfItem> items)
    {
        var data = Build(items, true);
        for (int attempt = 0; attempt < 4; attempt++)
        {
            try { Clipboard.SetDataObject(data, true); return true; }
            catch (COMException) { Thread.Sleep(25); } // Another app has the clipboard open.
        }
        return false;
    }

    private static BitmapImage? TryLoad(string path)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException) { return null; }
    }
}
