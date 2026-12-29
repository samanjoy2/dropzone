using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Dropzone.Native;

/// <summary>Notification-area icon with a native menu.</summary>
internal sealed class TrayIcon(nint hwnd) : IDisposable
{
    public const int Message = Win32.WM_APP + 1;

    /// <summary>Explorer broadcasts this after it restarts; the icon must then be added again.</summary>
    public static readonly uint TaskbarCreated = Win32.RegisterWindowMessage("TaskbarCreated");

    public void Add()
    {
        var data = Data();
        data.uFlags = 1 | 2 | 4;
        data.uCallbackMessage = Message;
        data.hIcon = LoadImage(GetModuleHandle(null), 32512, 1, GetSystemMetrics(49), GetSystemMetrics(50), 0x8000);
        data.szTip = "Dropzone";
        Shell_NotifyIcon(0, ref data);
    }

    public void Dispose()
    {
        var data = Data();
        Shell_NotifyIcon(2, ref data);
    }

    /// <summary>Shows a menu at the cursor. Returns the 1-based index of the chosen entry, or 0.</summary>
    public int ShowMenu(params string[] entries)
    {
        nint menu = CreatePopupMenu();
        for (int i = 0; i < entries.Length; i++)
            AppendMenu(menu, entries[i] == "-" ? 0x800u : 0u, (nuint)(i + 1), entries[i]);
        Win32.GetCursorPos(out var p);
        Win32.SetForegroundWindow(hwnd); // Required so the menu closes when clicking elsewhere.
        int choice = TrackPopupMenu(menu, 0x100 | 0x80 | 0x2, p.X, p.Y, 0, hwnd, 0);
        Win32.PostMessage(hwnd, Win32.WM_NULL, 0, 0);
        DestroyMenu(menu);
        return choice;
    }

    private NOTIFYICONDATA Data() => new() { cbSize = Marshal.SizeOf<NOTIFYICONDATA>(), hWnd = hwnd, uID = 1, szTip = "", szInfo = "", szInfoTitle = "" };

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public int cbSize; public nint hWnd; public int uID, uFlags, uCallbackMessage; public nint hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public int dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public int uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public int dwInfoFlags; public Guid guidItem; public nint hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "Shell_NotifyIconW")]
    private static extern bool Shell_NotifyIcon(int message, ref NOTIFYICONDATA data);
    [DllImport("user32.dll", EntryPoint = "LoadImageW")]
    private static extern nint LoadImage(nint instance, nint name, uint type, int cx, int cy, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetModuleHandleW")]
    private static extern nint GetModuleHandle(string? name);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll")] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "AppendMenuW")]
    private static extern bool AppendMenu(nint menu, uint flags, nuint id, string text);
    [DllImport("user32.dll")] private static extern int TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint hwnd, nint rect);
}

/// <summary>
/// Asks Windows to report full-screen apps (games, videos, slideshows) without reserving any screen
/// space, so the edge tab can step aside. Event-driven: nothing is polled.
/// </summary>
internal sealed class FullscreenWatcher : IDisposable
{
    public const int Message = Win32.WM_APP + 2;
    private const int FullscreenNotification = 2;
    private APPBARDATA _data;

    public FullscreenWatcher(nint hwnd)
    {
        _data = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = hwnd, uCallbackMessage = Message };
        SHAppBarMessage(0, ref _data);
    }

    /// <summary>True or false for a full-screen change, null for any other notification.</summary>
    public static bool? Parse(nint wParam, nint lParam) => wParam == FullscreenNotification ? lParam != 0 : null;

    public void Dispose() => SHAppBarMessage(1, ref _data);

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA { public int cbSize; public nint hWnd; public int uCallbackMessage, uEdge; public Win32.RECT rc; public nint lParam; }

    [DllImport("shell32.dll")] private static extern nuint SHAppBarMessage(int message, ref APPBARDATA data);
}

internal static class Startup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool IsEnabled
    {
        get { using var key = Registry.CurrentUser.OpenSubKey(RunKey); return key?.GetValue("Dropzone") is string; }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue("Dropzone", $"\"{Environment.ProcessPath}\" --background");
            else key.DeleteValue("Dropzone", false);
        }
    }

    public static System.Windows.Media.Color? WindowsAccent
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            return key?.GetValue("AccentColor") is int abgr ? System.Windows.Media.Color.FromRgb((byte)abgr, (byte)(abgr >> 8), (byte)(abgr >> 16)) : null;
        }
    }

    public static bool AppsUseLightTheme
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is 1;
        }
    }
}
