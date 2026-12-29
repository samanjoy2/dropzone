using System.Runtime.InteropServices;
using System.Windows;
using ComDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace Dropzone.Native;

/// <summary>Keeps Explorer's own drag picture visible while files hover over the shelf.</summary>
internal sealed class DropImage
{
    private readonly IDropTargetHelper? _helper;

    public DropImage()
    {
        try { _helper = (IDropTargetHelper)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("4657278A-411B-11d2-839A-00C04FD918D0"))!)!; }
        catch (Exception ex) when (ex is COMException or InvalidCastException) { }
    }

    public void Enter(nint hwnd, System.Windows.IDataObject data, DragDropEffects effect)
    {
        if (data is ComDataObject com) { var p = Cursor(); _helper?.DragEnter(hwnd, com, ref p, (int)effect); }
    }

    public void Over(DragDropEffects effect) { var p = Cursor(); _helper?.DragOver(ref p, (int)effect); }

    public void Leave() => _helper?.DragLeave();

    public void Drop(System.Windows.IDataObject data, DragDropEffects effect)
    {
        if (data is ComDataObject com) { var p = Cursor(); _helper?.Drop(com, ref p, (int)effect); }
    }

    private static Win32.POINT Cursor() { Win32.GetCursorPos(out var p); return p; }

    [ComImport, Guid("4657278B-411B-11D2-839A-00C04FD918D0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDropTargetHelper
    {
        [PreserveSig] int DragEnter(nint hwnd, ComDataObject data, ref Win32.POINT p, int effect);
        [PreserveSig] int DragLeave();
        [PreserveSig] int DragOver(ref Win32.POINT p, int effect);
        [PreserveSig] int Drop(ComDataObject data, ref Win32.POINT p, int effect);
        [PreserveSig] int Show(bool show);
    }
}
