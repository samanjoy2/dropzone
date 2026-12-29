using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows;
using System.Windows.Media.Imaging;
using Dropzone.Model;
using ComDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;
using IDataObject = System.Windows.IDataObject;

namespace Dropzone.Native;

/// <summary>What a drop or paste contained, detached from the source application.</summary>
internal sealed class DropContent
{
    public List<string> Paths { get; } = [];
    public BitmapSource? Image { get; set; }
    public string? Url { get; set; }
    public string? UrlTitle { get; set; }
    public string? Text { get; set; }
    public bool IsEmpty => Paths.Count == 0 && Image is null && Url is null && string.IsNullOrWhiteSpace(Text);
}

internal static class DropReader
{
    private const string UrlFormat = "UniformResourceLocatorW";
    private const string FileDescriptors = "FileGroupDescriptorW";
    private const string FileContents = "FileContents";

    public static bool CanRead(IDataObject data)
    {
        try
        {
            return data.GetDataPresent(DataFormats.FileDrop) || data.GetDataPresent(FileDescriptors) ||
                   data.GetDataPresent(UrlFormat) || data.GetDataPresent(DataFormats.UnicodeText) ||
                   data.GetDataPresent(DataFormats.Bitmap);
        }
        catch (COMException) { return false; }
    }

    /// <summary>Must run on the UI thread while the source's data object is still alive.</summary>
    public static DropContent Read(IDataObject data)
    {
        var content = new DropContent();
        if (Get(data, DataFormats.FileDrop) is string[] { Length: > 0 } paths)
        {
            content.Paths.AddRange(paths);
            return content;
        }

        // Browsers, Outlook and archive tools hand over files that do not exist on disk yet.
        ReadVirtualFiles(data, content);
        if (content.Paths.Count > 0) return content;

        if (content.Url is null && Get(data, UrlFormat) is MemoryStream urlStream)
            content.Url = AsLink(ReadUnicode(urlStream));

        if (content.Url is null && Get(data, DataFormats.Bitmap) is BitmapSource bitmap)
        {
            bitmap = Opaque(bitmap);
            bitmap.Freeze();
            content.Image = bitmap;
            return content;
        }

        if (Get(data, DataFormats.UnicodeText) is string text)
        {
            if (content.Url is null) content.Url = AsLink(text);
            if (content.Url is null) content.Text = text;
        }
        return content;
    }

    /// <summary>Returns a normalized address if the text is exactly one web link.</summary>
    public static string? AsLink(string? text)
    {
        text = text?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > 8192 || text.Any(char.IsWhiteSpace)) return null;
        if (text.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) text = "https://" + text;
        return Uri.TryCreate(text, UriKind.Absolute, out var uri) &&
               uri.Scheme is "http" or "https" or "ftp" or "mailto" ? text : null;
    }

    private static object? Get(IDataObject data, string format)
    {
        try { return data.GetDataPresent(format) ? data.GetData(format) : null; }
        catch (Exception ex) when (ex is COMException or OutOfMemoryException or NotSupportedException or ArgumentException) { return null; }
    }

    private static string ReadUnicode(MemoryStream stream)
    {
        var s = System.Text.Encoding.Unicode.GetString(stream.ToArray());
        int end = s.IndexOf('\0');
        return end >= 0 ? s[..end] : s;
    }

    /// <summary>Clipboard bitmaps often carry an all-zero alpha channel, which would look invisible.</summary>
    private static BitmapSource Opaque(BitmapSource source)
    {
        if (source.Format != System.Windows.Media.PixelFormats.Bgra32 && source.Format != System.Windows.Media.PixelFormats.Pbgra32)
            return new WriteableBitmap(source);
        int stride = source.PixelWidth * 4;
        var pixels = new byte[stride * source.PixelHeight];
        source.CopyPixels(pixels, stride, 0);
        for (int i = 3; i < pixels.Length; i += 4)
            if (pixels[i] != 0) return new WriteableBitmap(source);
        return BitmapSource.Create(source.PixelWidth, source.PixelHeight, source.DpiX, source.DpiY,
            System.Windows.Media.PixelFormats.Bgr32, null, pixels, stride);
    }

    private static void ReadVirtualFiles(IDataObject data, DropContent content)
    {
        if (Get(data, FileDescriptors) is not MemoryStream stream || data is not ComDataObject com) return;
        var raw = stream.ToArray();
        const int descriptorSize = 592, nameOffset = 72;
        if (raw.Length < 4 + descriptorSize) return;
        int count = Math.Min(BitConverter.ToInt32(raw, 0), (raw.Length - 4) / descriptorSize);

        for (int i = 0; i < count; i++)
        {
            int start = 4 + i * descriptorSize;
            var attributes = (FileAttributes)BitConverter.ToInt32(raw, start + 36);
            var name = System.Text.Encoding.Unicode.GetString(raw, start + nameOffset, 520);
            int end = name.IndexOf('\0');
            if (end >= 0) name = name[..end];
            name = Path.GetFileName(name);
            if (name.Length == 0 || attributes.HasFlag(FileAttributes.Directory)) continue;

            // A dragged browser link arrives as "Page title.url"; keep the title, store it as a link.
            if (count == 1 && name.EndsWith(".url", StringComparison.OrdinalIgnoreCase) && data.GetDataPresent(UrlFormat))
            {
                content.UrlTitle = Path.GetFileNameWithoutExtension(name);
                return;
            }

            var target = Stash.NewFile(name);
            try
            {
                if (SaveContents(com, i, target)) content.Paths.Add(target);
                else Directory.Delete(Path.GetDirectoryName(target)!, true);
            }
            catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException or NotImplementedException) { }
        }
    }

    private static unsafe bool SaveContents(ComDataObject data, int index, string target)
    {
        var format = new FORMATETC
        {
            cfFormat = unchecked((short)DataFormats.GetDataFormat(FileContents).Id),
            dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = index, tymed = TYMED.TYMED_ISTREAM | TYMED.TYMED_HGLOBAL
        };
        data.GetData(ref format, out var medium);
        try
        {
            using var file = File.Create(target);
            if (medium.tymed == TYMED.TYMED_ISTREAM && medium.unionmember != 0)
            {
                var source = (IStream)Marshal.GetObjectForIUnknown(medium.unionmember);
                try
                {
                    var buffer = new byte[128 * 1024];
                    int read;
                    do
                    {
                        read = 0;
                        source.Read(buffer, buffer.Length, (nint)(&read));
                        file.Write(buffer, 0, read);
                    } while (read > 0);
                }
                finally { Marshal.ReleaseComObject(source); }
                return file.Length > 0;
            }
            if (medium.tymed == TYMED.TYMED_HGLOBAL && medium.unionmember != 0)
            {
                nint p = GlobalLock(medium.unionmember);
                try { file.Write(new ReadOnlySpan<byte>((void*)p, checked((int)GlobalSize(medium.unionmember)))); }
                finally { GlobalUnlock(medium.unionmember); }
                return true;
            }
            return false;
        }
        finally { Win32.ReleaseStgMedium(ref medium); }
    }

    [DllImport("kernel32.dll")] private static extern nint GlobalLock(nint h);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(nint h);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(nint h);
}
