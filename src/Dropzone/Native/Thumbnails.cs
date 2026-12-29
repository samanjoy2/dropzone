using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Dropzone.Model;

namespace Dropzone.Native;

/// <summary>
/// Real Windows thumbnails and icons (the same ones Explorer shows), loaded on one background
/// thread, newest request first, with a small shared cache.
/// </summary>
internal static partial class Thumbnails
{
    private const int CacheLimit = 256;

    private readonly record struct Key(string Path, long Stamp, int Size);

    private static readonly ConcurrentStack<(ShelfItem Item, string Path, int Size)> Pending = new();
    private static readonly SemaphoreSlim Signal = new(0);
    private static readonly Dictionary<Key, LinkedListNode<(Key Key, ImageSource Image)>> Cache = [];
    private static readonly LinkedList<(Key Key, ImageSource Image)> Recent = new();
    private static Thread? _worker;
    private static Dispatcher? _ui;

    /// <summary>Largest monitor scale in use, so thumbnails are crisp but not oversized.</summary>
    public static double Scale { get; set; } = 1;

    public static void Request(ShelfItem item)
    {
        if (item.Path is null) return;
        _ui ??= Dispatcher.CurrentDispatcher;
        if (_worker is null)
        {
            _worker = new Thread(Work) { IsBackground = true, Name = "Thumbnails", Priority = ThreadPriority.BelowNormal };
            _worker.SetApartmentState(ApartmentState.STA); // Shell thumbnail handlers expect it.
            _worker.Start();
        }
        Pending.Push((item, item.Path, (int)Math.Ceiling(72 * Scale)));
        Signal.Release();
    }

    private static void Work()
    {
        while (true)
        {
            Signal.Wait();
            if (!Pending.TryPop(out var job)) continue;

            ImageSource? image = null;
            bool missing = false;
            long size = -1;
            try
            {
                bool folder = job.Item.Kind == ItemKind.Folder;
                FileSystemInfo info = folder ? new DirectoryInfo(job.Path) : new FileInfo(job.Path);
                missing = !info.Exists;
                if (!missing)
                {
                    if (!folder) size = ((FileInfo)info).Length;
                    var key = new Key(job.Path, info.LastWriteTimeUtc.Ticks, job.Size);
                    if (Cache.TryGetValue(key, out var hit))
                    {
                        Recent.Remove(hit);
                        Recent.AddFirst(hit);
                        image = hit.Value.Image;
                    }
                    else if ((image = Load(job.Path, job.Size)) is not null)
                    {
                        Cache[key] = Recent.AddFirst((key, image));
                        if (Cache.Count > CacheLimit)
                        {
                            Cache.Remove(Recent.Last!.Value.Key);
                            Recent.RemoveLast();
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or ArgumentException) { }

            _ui!.BeginInvoke(DispatcherPriority.Background, () =>
            {
                if (job.Item.Path != job.Path) return;
                job.Item.IsMissing = missing;
                if (size >= 0) job.Item.Size = size;
                job.Item.Thumb = image;
            });
        }
    }

    /// <summary>Loads a frozen image. With <paramref name="contentOnly"/>, returns null rather than a generic file icon.</summary>
    public static BitmapSource? Load(string path, int pixels, bool contentOnly = false)
    {
        var iid = typeof(IShellItemImageFactory).GUID;
        if (SHCreateItemFromParsingName(path, 0, ref iid, out var factory) != 0) return null;
        nint bitmap = 0;
        try
        {
            const int biggerSizeOk = 0x1, thumbnailOnly = 0x8;
            if (factory.GetImage(new SIZE { cx = pixels, cy = pixels }, contentOnly ? thumbnailOnly : biggerSizeOk, out bitmap) != 0)
                return null;
            return Convert(bitmap);
        }
        finally
        {
            if (bitmap != 0) Win32.DeleteObject(bitmap);
            Marshal.ReleaseComObject(factory);
        }
    }

    /// <summary>Copies an HBITMAP while keeping its alpha channel, which WPF's own converter drops.</summary>
    private static BitmapSource? Convert(nint hbitmap)
    {
        if (GetObject(hbitmap, Marshal.SizeOf<BITMAP>(), out var bm) == 0 || bm.bmWidth <= 0) return null;
        int w = bm.bmWidth, h = Math.Abs(bm.bmHeight), stride = w * 4;
        var header = new BITMAPINFOHEADER { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
        var pixels = new byte[stride * h];
        nint dc = GetDC(0);
        int lines = GetDIBits(dc, hbitmap, 0, (uint)h, pixels, ref header, 0);
        ReleaseDC(0, dc);
        if (lines == 0) return null;

        bool hasAlpha = false;
        for (int i = 3; i < pixels.Length; i += 4)
            if (pixels[i] != 0) { hasAlpha = true; break; }

        var image = BitmapSource.Create(w, h, 96, 96, hasAlpha ? PixelFormats.Pbgra32 : PixelFormats.Bgr32, null, pixels, stride);
        image.Freeze();
        return image;
    }

    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public nint bmBits; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int biSize, biWidth, biHeight; public short biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPels, biYPels, biClrUsed, biClrImportant;
        public int spare; // Room for one colour entry, which GetDIBits may touch.
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SIZE size, int flags, out nint bitmap);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, nint bindContext, ref Guid iid, out IShellItemImageFactory item);

    [DllImport("gdi32.dll", EntryPoint = "GetObjectW")]
    private static extern int GetObject(nint h, int size, out BITMAP bitmap);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(nint dc, nint bitmap, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER info, uint usage);

    [DllImport("user32.dll")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hwnd, nint dc);
}
