using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Dropzone.Native;

/// <summary>Recognises a quick left-right-left-right movement. Pure logic, so it can be tested.</summary>
internal sealed class ShakeTracker(double minTravel = 45, int reversalsNeeded = 4, int windowMs = 750)
{
    private readonly Queue<long> _reversals = new();
    private int _direction;
    private double _last = double.NaN, _turn;

    public void Reset()
    {
        _reversals.Clear();
        _direction = 0;
        _last = double.NaN;
    }

    public bool Feed(double x, long timeMs)
    {
        if (double.IsNaN(_last)) { _last = _turn = x; return false; }
        int direction = Math.Sign(x - _last);
        if (direction == 0) return false;
        if (_direction != 0 && direction != _direction)
        {
            // Small wobbles do not count as a change of direction.
            if (Math.Abs(_last - _turn) >= minTravel) _reversals.Enqueue(timeMs);
            _turn = _last;
        }
        _direction = direction;
        _last = x;
        while (_reversals.TryPeek(out long t) && timeMs - t > windowMs) _reversals.Dequeue();
        if (_reversals.Count < reversalsNeeded) return false;
        _reversals.Clear();
        return true;
    }
}

/// <summary>
/// Notices when the mouse is shaken while something is being dragged. Runs on its own thread and only
/// looks at positions while the button is held, so it cannot slow down the shelf or the mouse.
/// </summary>
internal sealed class ShakeDetector : IDisposable
{
    private const int WM_INPUT = 0x00FF;
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private readonly Action _shaken;
    private readonly ShakeTracker _tracker = new();
    private Dispatcher? _own;
    private bool _firedThisDrag;

    public ShakeDetector(Action shaken)
    {
        _shaken = shaken;
        var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            using var source = new HwndSource(new HwndSourceParameters("DropzoneShake") { ParentWindow = -3 /* message-only */, WindowStyle = 0 });
            source.AddHook(OnMessage);
            var mouse = new RAWINPUTDEVICE { usagePage = 1, usage = 2, flags = 0x100 /* also while another app is active */, target = source.Handle };
            RegisterRawInputDevices([mouse], 1, Marshal.SizeOf<RAWINPUTDEVICE>());
            _own = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
            mouse.flags = 0x1;
            mouse.target = 0;
            RegisterRawInputDevices([mouse], 1, Marshal.SizeOf<RAWINPUTDEVICE>());
        }) { IsBackground = true, Name = "Shake detector" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
    }

    public void Dispose() => _own?.BeginInvokeShutdown(DispatcherPriority.Send);

    private nint OnMessage(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg != WM_INPUT) return 0;
        bool held = GetAsyncKeyState(GetSystemMetrics(23) != 0 ? 2 : 1) < 0; // Respects swapped buttons.
        if (!held)
        {
            _firedThisDrag = false;
            _tracker.Reset();
            return 0;
        }
        if (_firedThisDrag || !Win32.GetCursorPos(out var p) || !_tracker.Feed(p.X, Environment.TickCount64)) return 0;
        if (!DragInProgress()) return 0;
        _firedThisDrag = true;
        _ui.BeginInvoke(_shaken);
        return 0;
    }

    /// <summary>Windows shows this helper window under the cursor while files, images or links are dragged.</summary>
    private static bool DragInProgress()
    {
        for (nint w = FindWindowEx(0, 0, "SysDragImage", null); w != 0; w = FindWindowEx(0, w, "SysDragImage", null))
            if (IsWindowVisible(w)) return true;
        return false;
    }

    [StructLayout(LayoutKind.Sequential)] private struct RAWINPUTDEVICE { public ushort usagePage, usage; public uint flags; public nint target; }
    [DllImport("user32.dll")] private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, int size);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowExW")] private static extern nint FindWindowEx(nint parent, nint after, string? cls, string? title);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
}
