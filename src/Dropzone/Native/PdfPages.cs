using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows.Media.Imaging;

namespace Dropzone.Native;

/// <summary>
/// Renders PDF pages with the renderer built into Windows (Windows.Data.Pdf). It is called through
/// its raw COM interface because the official projection package would add about 25 MB to the app.
/// Slot numbers follow the method order in Windows.Data.winmd, after the six IInspectable slots.
/// </summary>
internal sealed unsafe class PdfPages : IDisposable
{
    private static readonly Guid IidStatics = new("433a0b5f-c007-4788-90f2-08143d922599");
    private static readonly Guid IidOptions = new("3c98056f-b7cf-4c29-9a04-52d90267f425");
    private static readonly Guid IidRandomAccessStream = new("905a0fe1-bc53-11df-8c49-001e4fc686da");
    private static readonly Guid IidAsyncInfo = new("00000036-0000-0000-c000-000000000046");

    private readonly Lock _lock = new();
    private static volatile bool _used;
    private nint _document, _source;

    public int Count { get; private set; }

    /// <summary>Blocking; call from a background thread. Throws for damaged or password-protected files.</summary>
    public static PdfPages Open(string path)
    {
        var pdf = new PdfPages();
        _used = true;
        nint statics = 0, operation = 0;
        try
        {
            Check(CreateRandomAccessStreamOnFile(path, 0 /* read */, IidRandomAccessStream, out pdf._source));
            Check(WindowsCreateString("Windows.Data.Pdf.PdfDocument", 28, out nint name));
            try { Check(RoGetActivationFactory(name, IidStatics, out statics)); }
            finally { WindowsDeleteString(name); }

            Check(((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(statics, 8))(statics, pdf._source, &operation));
            Wait(operation);
            nint document;
            Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(operation, 8))(operation, &document));
            pdf._document = document;
            uint count;
            Check(((delegate* unmanaged[Stdcall]<nint, uint*, int>)Slot(document, 7))(document, &count));
            pdf.Count = (int)count;
            return pdf;
        }
        catch
        {
            pdf.Dispose();
            throw;
        }
        finally
        {
            Release(ref operation);
            Release(ref statics);
        }
    }

    /// <summary>Blocking; call from a background thread. Returns a frozen image.</summary>
    public BitmapSource Render(int page, int pixelWidth)
    {
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_document == 0, this);
            nint pdfPage = 0, options = 0, inspectable = 0, target = 0, action = 0;
            IStream? memory = null;
            try
            {
                Check(((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(_document, 6))(_document, (uint)page, &pdfPage));

                Check(WindowsCreateString("Windows.Data.Pdf.PdfPageRenderOptions", 37, out nint name));
                try { Check(RoActivateInstance(name, out inspectable)); }
                finally { WindowsDeleteString(name); }
                Check(Marshal.QueryInterface(inspectable, in IidOptions, out options));
                Check(((delegate* unmanaged[Stdcall]<nint, uint, int>)Slot(options, 9))(options, (uint)pixelWidth));

                memory = SHCreateMemStream(0, 0) ?? throw new OutOfMemoryException();
                Check(CreateRandomAccessStreamOverStream(memory, 0, IidRandomAccessStream, out target));
                Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, nint*, int>)Slot(pdfPage, 7))(pdfPage, target, inspectable, &action));
                Wait(action);
                Check(((delegate* unmanaged[Stdcall]<nint, int>)Slot(action, 8))(action));

                memory.Stat(out var stat, 1);
                memory.Seek(0, 0, 0);
                var bytes = new byte[checked((int)stat.cbSize)];
                int read = 0;
                memory.Read(bytes, bytes.Length, (nint)(&read));

                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = new MemoryStream(bytes, 0, read);
                image.EndInit();
                image.Freeze();
                return image;
            }
            finally
            {
                Release(ref action);
                Release(ref target);
                Release(ref options);
                Release(ref inspectable);
                Release(ref pdfPage);
                if (memory is not null) Marshal.ReleaseComObject(memory);
            }
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            Release(ref _document);
            Release(ref _source);
        }
    }

    /// <summary>
    /// Call last, when everything is saved. Without a graphics card, Windows' PDF component crashes while the
    /// process ends: it closes its software renderer (d3d10warp) after the threads that needs are gone.
    /// Ending the process directly skips that cleanup. Does nothing if no PDF was opened.
    /// </summary>
    public static void EndProcess(int exitCode)
    {
        if (_used) TerminateProcess(-1, (uint)exitCode); // -1 is this process.
    }

    [DllImport("kernel32.dll")] private static extern bool TerminateProcess(nint process, uint exitCode);

    private static void* Slot(nint obj, int index) => (*(void***)obj)[index];

    private static void Release(ref nint obj)
    {
        if (obj == 0) return;
        Marshal.Release(obj);
        obj = 0;
    }

    private static void Check(int hr) => Marshal.ThrowExceptionForHR(hr);

    private static void Wait(nint operation)
    {
        Check(Marshal.QueryInterface(operation, in IidAsyncInfo, out nint info));
        try
        {
            for (int spins = 0; ; spins++)
            {
                int status;
                Check(((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(info, 7))(info, &status));
                if (status == 1) return; // Completed
                if (status != 0)
                {
                    int error;
                    Check(((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(info, 8))(info, &error));
                    Check(error);
                    throw new OperationCanceledException();
                }
                if (spins > 15_000) throw new TimeoutException("The PDF took too long to open.");
                Thread.Sleep(2);
            }
        }
        finally { Marshal.Release(info); }
    }

    [DllImport("shcore.dll", CharSet = CharSet.Unicode)]
    private static extern int CreateRandomAccessStreamOnFile(string path, uint access, in Guid iid, out nint stream);

    [DllImport("shcore.dll")]
    private static extern int CreateRandomAccessStreamOverStream(IStream stream, int options, in Guid iid, out nint result);

    [DllImport("shlwapi.dll")]
    private static extern IStream? SHCreateMemStream(nint init, uint size);

    [DllImport("combase.dll", CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string text, int length, out nint hstring);

    [DllImport("combase.dll")] private static extern int WindowsDeleteString(nint hstring);
    [DllImport("combase.dll")] private static extern int RoGetActivationFactory(nint name, in Guid iid, out nint factory);
    [DllImport("combase.dll")] private static extern int RoActivateInstance(nint name, out nint instance);
}
