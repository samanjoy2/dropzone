using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using Dropzone.Model;
using Dropzone.Motion;
using Dropzone.Native;

namespace Dropzone.UI;

/// <summary>Clicking the edge tab opens the shelf; dragging it moves the shelf to any height, side or screen.</summary>
public partial class ShelfWindow
{
    /// <summary>The part of the tab that lies past the screen edge, so it looks cut off there.</summary>
    private const double TabHidden = 14;
    /// <summary>The tab first slides this far inside the window, until all of it and its glow shows. Beyond that the window moves.</summary>
    private const double PullRoom = TabHidden + Halo;
    /// <summary>Within this distance the tab clings to the edge, so it slides up and down without a steady hand.</summary>
    private const double Cling = 20;

    private bool _tabHeld, _tabMoved;
    private double _tabOffset; // Top of the tab, from the top of the panel.
    private Win32.POINT _tabStart;
    private double _tabGrabX, _tabGrabY; // Where in the tab it was grabbed.
    private double _tabX, _tabY, _tabSpeedX, _tabSpeedY;
    private long _tabTime;

    private double TabWide => TabWidth + Math.Max(0, _peek.Value) * PeekWidth;
    private double TabShift => Math.Clamp(_pull.Value, 0, PullRoom);
    private double WinLeft => _winX.Value + Math.Max(0, _pull.Value - PullRoom) * DpiScale * (_settings.Dock == Dock.Right ? -1 : 1);

    private static double ClampTab(double top, Win32.RECT work, double s) =>
        Math.Clamp(top, work.Top + 4 * s, Math.Max(work.Top + 4 * s, work.Bottom - (TabHeight + 4) * s));

    private void InitTabDrag()
    {
        MouseLeftButtonDown += (_, e) =>
        {
            if (_stance != Stance.Tab) return;
            e.Handled = true;
            Win32.GetCursorPos(out var p);
            TabGrab(p);
            if (!CaptureMouse()) _tabHeld = false;
        };
        MouseMove += (_, _) =>
        {
            if (!_tabHeld) return;
            Win32.GetCursorPos(out var p);
            TabDrag(p);
        };
        MouseLeftButtonUp += (_, e) =>
        {
            if (!_tabHeld) return;
            e.Handled = true;
            bool click = !_tabMoved;
            ReleaseMouseCapture();
            if (click) Summon();
        };
        LostMouseCapture += (_, _) =>
        {
            if (!_tabHeld) return;
            Win32.GetCursorPos(out var p);
            TabRelease(p);
        };
    }

    private void TabGrab(Win32.POINT p)
    {
        _dwell.Stop();
        _tabHeld = true;
        _tabStart = p;
        // Catch it where it is, even in flight.
        _pull.Jump(Math.Max(0, _pull.Value));
        _winX.Jump(_winX.Value);
        _winY.Jump(_winY.Value);
        var tab = OnScreen(TabRect);
        double s = DpiScale;
        (_tabX, _tabY) = (tab.X, tab.Y);
        (_tabGrabX, _tabGrabY) = ((p.X - tab.X) / s, (p.Y - tab.Y) / s);
        _tabSpeedX = _tabSpeedY = 0;
        _tabTime = Stopwatch.GetTimestamp();
    }

    private void TabDrag(Win32.POINT p)
    {
        double s = DpiScale;
        if (!_tabMoved && Math.Abs(p.X - _tabStart.X) + Math.Abs(p.Y - _tabStart.Y) < 5 * s) return; // Still a click.
        _tabMoved = true;
        double x = p.X - _tabGrabX * s, y = p.Y - _tabGrabY * s, dt = Stopwatch.GetElapsedTime(_tabTime).TotalSeconds;
        if (dt >= 0.004) // Shorter steps say little about speed. The tab itself follows every one.
        {
            double keep = Math.Exp(-dt / 0.04);
            _tabSpeedX = _tabSpeedX * keep + (x - _tabX) / dt * (1 - keep);
            _tabSpeedY = _tabSpeedY * keep + (y - _tabY) / dt * (1 - keep);
            _tabTime = Stopwatch.GetTimestamp();
            (_tabX, _tabY) = (x, y);
        }
        MoveTab(p, x, y);
    }

    /// <summary>Puts the tab's corner at a point on the screen, hanging on to whichever side is nearer.</summary>
    private void MoveTab(Win32.POINT p, double x, double y, Dock? side = null)
    {
        double s = DpiScale, wide = TabWide;
        var work = Win32.MonitorAt(p.X, p.Y, out _).rcWork;
        _settings.Dock = side ?? (x + (wide + TabHidden) / 2 * s < (work.Left + work.Right) / 2.0 ? Dock.Left : Dock.Right);
        bool left = _settings.Dock == Dock.Left;
        double pull = left ? (x - work.Left) / s + TabHidden : (work.Right - x) / s - wide;
        pull = pull < Cling ? 0 : pull < Cling * 2 ? (pull - Cling) * 2 : pull;
        _winX.Jump(left ? work.Left : work.Right - Width * s);
        _winY.Jump(ClampTab(y, work, s) - (Halo + _tabOffset) * s);
        _pull.Jump(pull);
        CommitStage();
    }

    private void TabRelease(Win32.POINT p)
    {
        _tabHeld = false;
        if (!_tabMoved) return;
        double s = DpiScale;
        if (Stopwatch.GetElapsedTime(_tabTime).TotalSeconds > 0.08) _tabSpeedX = _tabSpeedY = 0; // Held still first.

        // Land where a throw at this speed would carry it.
        var work = Win32.MonitorAt(p.X, p.Y, out _).rcWork;
        double x = p.X - _tabGrabX * s, y = p.Y - _tabGrabY * s;
        double middle = x + (TabWide + TabHidden) / 2 * s + _tabSpeedX * 0.12;
        MoveTab(p, x, y, middle < (work.Left + work.Right) / 2.0 ? Dock.Left : Dock.Right);
        double top = ClampTab(y + _tabSpeedY * 0.12, work, s);
        _settings.DockY = Math.Clamp((top + TabHeight / 2 * s - work.Top) / work.Height, 0, 1);
        _settings.X = (int)(_settings.Dock == Dock.Left ? work.Left : work.Right - _settings.Width * s); // Remembers which screen.
        _settings.Y = (int)Math.Clamp(top, work.Top, work.Bottom - 40);
        _tabMoved = false;
        _winY.Kick(_tabSpeedY);
        Place(true);
        _pull.Kick(_tabSpeedX / s * (_settings.Dock == Dock.Left ? 1 : -1));
        _pull.To(0, Spring.Morph);
        _library.Save();
    }
}
