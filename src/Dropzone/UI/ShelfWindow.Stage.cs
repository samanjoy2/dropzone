using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Dropzone.Model;
using Dropzone.Motion;
using Dropzone.Native;

namespace Dropzone.UI;

/// <summary>Where the shelf is and how it opens, collapses, docks and hides.</summary>
public partial class ShelfWindow
{
    private enum Stance { Hidden, Tab, Open }

    /// <summary>Transparent space around the panel for its shadow and for springs to overshoot into.</summary>
    private const double Halo = 28;
    private const double EdgeGap = 12, TabWidth = 22, TabHeight = 78, DockReach = 44;

    private Stance _stance = Stance.Hidden;
    private MotionValue _openX = null!, _openY = null!, _visible = null!, _panelX = null!, _winX = null!, _winY = null!;
    private readonly RectangleGeometry _bodyClip = new() { RadiusX = 18, RadiusY = 18 };
    private DispatcherTimer _idle = null!, _dwell = null!;
    private bool _shapeDirty, _moveDirty, _menuOpen, _dialogOpen, _resizing, _hiddenByFullscreen, _visiting;

    private double DpiScale => VisualTreeHelper.GetDpi(this).DpiScaleX;

    private void InitStage()
    {
        _openX = new MotionValue(0, _ => _shapeDirty = true);
        _openY = new MotionValue(0, _ => _shapeDirty = true);
        _panelX = new MotionValue(Halo, _ => _shapeDirty = true, 0.1);
        _winX = new MotionValue(0, _ => _moveDirty = true, 0.4);
        _winY = new MotionValue(0, _ => _moveDirty = true, 0.4);
        _visible = new MotionValue(0, ApplyVisibility);
        Ticker.FrameDone += CommitStage;

        _idle = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(650) };
        _idle.Tick += (_, _) => OnIdle();
        _dwell = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(110) };
        _dwell.Tick += (_, _) => { _dwell.Stop(); if (_stance == Stance.Tab && CursorInside()) Open(); };

        MouseEnter += (_, _) => { _idle.Stop(); if (_stance == Stance.Tab) _dwell.Start(); };
        MouseLeave += (_, _) => { _dwell.Stop(); RestartIdle(); };
        Deactivated += (_, _) => RestartIdle();
        DpiChanged += (_, _) => { Thumbnails.Scale = DpiScale; Dispatcher.BeginInvoke(() => Place(false)); };
        ApplySize();
    }

    private void StartStage(bool background)
    {
        Thumbnails.Scale = DpiScale;
        Place(false);
        bool toTab = background && CanUseTab;
        if (background && !CanUseTab) { CommitStage(); return; } // Waits in the tray.
        _visible.Jump(0);
        double open = toTab ? 0 : 1;
        _openX.Jump(open);
        _openY.Jump(open);
        CommitStage();
        Reveal(toTab ? Stance.Tab : Stance.Open);
        if (_library.IsFirstRun) DropCards();
    }

    private bool CanUseTab => _settings.AutoHide && _settings.Dock != Dock.None;

    private void Reveal(Stance stance)
    {
        if (_stance == Stance.Hidden) { Show(); _visible.To(1, Spring.Morph); }
        _stance = stance;
        Body.IsHitTestVisible = stance == Stance.Open;
        _shapeDirty = true;
    }

    private void Open(bool stagger = true)
    {
        if (_stance == Stance.Open) return;
        if (_visiting) { _visiting = false; Place(false); } // Summoned while heading home from the cursor.
        bool wasHidden = _stance == Stance.Hidden;
        _hiddenByFullscreen = false;
        if (wasHidden) { _openX.Jump(1); _openY.Jump(1); }
        Reveal(Stance.Open);
        Raise();
        Body.Visibility = Visibility.Visible;
        // Width leads and height follows, so the tab unfolds instead of just scaling up.
        _openX.To(1, new Spring(0.34, 0.80));
        _openY.To(1, new Spring(0.42, 0.78));
        if (stagger && List.Flow is { } flow)
        {
            int i = 0;
            foreach (var row in flow.Rows) row.Enter(0.05 + Math.Min(i++, 10) * 0.018, 16, 0.96);
        }
        if (_library.Active.Count == 0) DropCards();
    }

    private void CollapseToTab()
    {
        if (_stance != Stance.Open) return;
        if (_preview.IsOpen) _preview.Dismiss();
        if (_visiting) { EndVisit(); return; }
        Reveal(Stance.Tab);
        _openX.To(0, new Spring(0.36, 0.95));
        _openY.To(0, new Spring(0.32, 1), 0, () =>
        {
            if (_stance != Stance.Tab) return;
            Body.Visibility = Visibility.Collapsed; // Nothing inside is measured or drawn while collapsed.
        });
    }

    /// <summary>Puts the shelf away: to its edge tab when docked, otherwise fully hidden.</summary>
    private void Dismiss()
    {
        if (_visiting || CanUseTab) { CollapseToTab(); return; }
        if (_preview.IsOpen) _preview.Dismiss();
        _stance = Stance.Hidden;
        Body.IsHitTestVisible = false;
        _visible.To(0, new Spring(0.24, 1), 0, () => { if (_stance == Stance.Hidden) Hide(); });
    }

    public void Summon()
    {
        Open();
        Activate();
        Win32.SetForegroundWindow(_hwnd);
        List.Focus();
    }

    private void ToggleFromHotkey()
    {
        if (_stance == Stance.Open && IsActive) Dismiss(); else Summon();
    }

    private void ToggleFromTray()
    {
        if (_stance == Stance.Open) Dismiss(); else Summon();
    }

    /// <summary>
    /// Brings the shelf to the cursor, for a drag that started far away. A docked shelf goes back to its
    /// edge afterwards; a floating one stays. Focus is left alone so the drag is not disturbed.
    /// </summary>
    private void VisitCursor()
    {
        if (_dragItems is not null || CursorInside()) return;
        Win32.GetCursorPos(out var p);
        var work = Win32.MonitorAt(p.X, p.Y, out double s).rcWork;
        double w = _settings.Width * s, h = _settings.Height * s, gap = 36 * s;
        double x = p.X + gap + w < work.Right ? p.X + gap : p.X - gap - w;
        x = Math.Clamp(x, work.Left, Math.Max(work.Left, work.Right - w));
        double y = Math.Clamp(p.Y - h / 2, work.Top + 8, Math.Max(work.Top + 8, work.Bottom - h - 8));

        _openX.Jump(1);
        _openY.Jump(1);
        Body.Visibility = Visibility.Visible;
        if (_settings.Dock == Dock.None) { _settings.X = (int)x; _settings.Y = (int)y; Place(false); }
        else
        {
            _visiting = true;
            _panelX.Jump(Halo);
            _winX.Jump(x - Halo * s);
            _winY.Jump(y - Halo * s);
        }
        CommitStage();
        _visible.Jump(0);
        _stance = Stance.Hidden;
        Reveal(Stance.Open);
        Raise();
        RestartIdle(2500); // Time to reach it before it goes home.
    }

    private void Raise()
    {
        const uint keep = Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE;
        Win32.SetWindowPos(_hwnd, Win32.HWND_TOPMOST, 0, 0, 0, 0, keep);
        if (!_settings.OnTop) Win32.SetWindowPos(_hwnd, Win32.HWND_NOTOPMOST, 0, 0, 0, 0, keep); // In front now, but may be covered later.
    }

    private void EndVisit()
    {
        _stance = Stance.Hidden;
        Body.IsHitTestVisible = false;
        _visible.To(0, new Spring(0.2, 1), 0, () =>
        {
            if (_stance != Stance.Hidden) return; // Called back meanwhile.
            _visiting = false;
            if (!CanUseTab) { Hide(); Place(false); return; }
            _openX.Jump(0);
            _openY.Jump(0);
            Body.Visibility = Visibility.Collapsed;
            Place(false);
            Reveal(Stance.Tab);
        });
    }

    private void SetFullscreen(bool on)
    {
        if (on && _stance == Stance.Tab && _settings.HideInFullscreen) { _hiddenByFullscreen = true; Hide(); }
        else if (!on && _hiddenByFullscreen) { _hiddenByFullscreen = false; Show(); }
    }

    // ---------------------------------------------------------------- Auto-hide

    private void RestartIdle() => RestartIdle(_settings.HideDelay);

    private void RestartIdle(int delay)
    {
        _idle.Stop();
        _idle.Interval = TimeSpan.FromMilliseconds(delay);
        if (_stance == Stance.Open && CanUseTab) _idle.Start();
    }

    private void OnIdle()
    {
        if (_stance != Stance.Open || !CanUseTab || CursorInside()) { _idle.Stop(); return; }
        bool busy = _menuOpen || _dialogOpen || _resizing || _headerDown || _dropping || _dragItems is not null || Toast.IsHitTestVisible ||
                    _settingsWindow is { IsOpen: true } || _preview.IsOpen || _library.Shelves.Any(s => s.IsRenaming);
        if (busy) return; // The timer keeps ticking and looks again.
        _idle.Stop();
        CollapseToTab();
    }

    private bool CursorInside()
    {
        Win32.GetCursorPos(out var p);
        var shape = PanelOnScreen();
        if (_stance == Stance.Tab) shape = OnScreen(TabRect);
        return shape.Contains(p.X, p.Y);
    }

    // ---------------------------------------------------------------- Shape

    private double PanelXFor(Dock dock) => dock switch
    {
        Dock.Left => EdgeGap,
        Dock.Right => Width - EdgeGap - _settings.Width,
        _ => Halo
    };

    private Rect PanelRect => new(_panelX.Value, Halo, _settings.Width, _settings.Height);

    /// <summary>The tab extends past the window edge, so its outer corners look cut by the screen.</summary>
    private Rect TabRect
    {
        get
        {
            double y = Halo + (_settings.Height - TabHeight) / 2;
            return _settings.Dock == Dock.Left ? new Rect(-14, y, TabWidth + 14, TabHeight) : new Rect(Width - TabWidth, y, TabWidth + 14, TabHeight);
        }
    }

    private void ApplySize()
    {
        double k = _settings.Scale;
        Body.LayoutTransform = k == 1 ? Transform.Identity : new ScaleTransform(k, k);
        Body.Width = _settings.Width / k;
        Body.Height = _settings.Height / k;
        Width = _settings.Width + Halo * 2;
        Height = _settings.Height + Halo * 2;
        _shapeDirty = true;
    }

    /// <summary>Runs once per animated frame, after every spring has moved.</summary>
    private void CommitStage()
    {
        if (_moveDirty)
        {
            _moveDirty = false;
            Win32.SetWindowPos(_hwnd, 0, (int)Math.Round(_winX.Value), (int)Math.Round(_winY.Value), 0, 0,
                Win32.SWP_NOSIZE | Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER);
        }
        if (!_shapeDirty) return;
        _shapeDirty = false;

        double ox = _openX.Value, oy = _openY.Value, scale = DpiScale;
        Rect tab = TabRect, panel = PanelRect;
        double Snap(double v) => Math.Round(v * scale) / scale;
        double left = Snap(tab.Left + (panel.Left - tab.Left) * ox), right = Snap(tab.Right + (panel.Right - tab.Right) * ox);
        double top = Snap(tab.Top + (panel.Top - tab.Top) * oy), bottom = Snap(tab.Bottom + (panel.Bottom - tab.Bottom) * oy);
        var shape = new Rect(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));
        double corner = Theme.Corner, tabCorner = Math.Min(11, corner);
        double radius = tabCorner + (corner - tabCorner) * Math.Clamp(oy, 0, 1);
        Surface.SetShape(shape, radius);

        BodyMove.X = panel.Left;
        BodyMove.Y = panel.Top;
        bool atRest = ox == 1 && oy == 1;
        if (atRest) Body.Clip = null; // Rounded clips cost an extra pass per frame; only pay while morphing.
        else
        {
            double k = _settings.Scale; // The clip lives inside the scaled body.
            _bodyClip.Rect = new Rect((shape.X - panel.Left) / k, (shape.Y - panel.Top) / k, shape.Width / k, shape.Height / k);
            _bodyClip.RadiusX = _bodyClip.RadiusY = radius / k;
            if (Body.Clip is null) Body.Clip = _bodyClip;
        }
        Body.Opacity = Math.Clamp((Math.Min(ox, oy) - 0.35) / 0.5, 0, 1);

        Pill.Opacity = Math.Clamp(1 - oy * 3.2, 0, 1);
        PillMove.X = _settings.Dock == Dock.Left ? 0 : Width - TabWidth;
        PillMove.Y = tab.Top + (PillCount.Text.Length > 0 ? 13 : 26);
    }

    private void ApplyVisibility(double v)
    {
        Root.Opacity = Math.Clamp(v, 0, 1);
        double away = 1 - v;
        bool floating = _visiting || _settings.Dock == Dock.None;
        RootScale.ScaleX = RootScale.ScaleY = floating ? 1 - away * 0.08 : 1;
        RootMove.X = floating ? 0 : _settings.Dock switch { Dock.Right => away * 60, Dock.Left => -away * 60, _ => 0 };
    }

    // ---------------------------------------------------------------- Position

    private Rect OnScreen(Rect inWindow)
    {
        double s = DpiScale;
        return new Rect(_winX.Value + inWindow.X * s, _winY.Value + inWindow.Y * s, inWindow.Width * s, inWindow.Height * s);
    }

    private Rect PanelOnScreen() => OnScreen(PanelRect);

    /// <summary>Moves the window to where the settings say it belongs, keeping it on a monitor that exists.</summary>
    private void Place(bool animate)
    {
        if (_visiting) return; // Goes home by itself in EndVisit.
        Win32.POINT anchor;
        if (_settings is { X: { } sx, Y: { } sy }) anchor = new Win32.POINT { X = sx + 20, Y = sy + 20 };
        else Win32.GetCursorPos(out anchor);
        var work = Win32.MonitorAt(anchor.X, anchor.Y, out double s).rcWork;
        double w = Width * s, h = Height * s, m = Halo * s, x, y;

        if (_settings.Dock == Dock.None)
        {
            x = Math.Clamp((_settings.X ?? work.Left) - m, work.Left - m, Math.Max(work.Left - m, work.Right - w + m));
            y = Math.Clamp((_settings.Y ?? work.Top) - m, work.Top - m, Math.Max(work.Top - m, work.Bottom - h + m));
        }
        else
        {
            x = _settings.Dock == Dock.Right ? work.Right - w : work.Left;
            double gap = 8 * s, middle = work.Top + _settings.DockY * work.Height;
            y = Math.Clamp(middle - h / 2, work.Top - m + gap, Math.Max(work.Top - m + gap, work.Bottom - h + m - gap));
        }

        double px = PanelXFor(_settings.Dock);
        if (animate)
        {
            _winX.To(x, Spring.Morph);
            _winY.To(y, Spring.Morph);
            _panelX.To(px, Spring.Morph);
        }
        else
        {
            _winX.Jump(x);
            _winY.Jump(y);
            _panelX.Jump(px);
            CommitStage();
        }
        // The grip sits on the corner that can move: the inner one when docked right.
        bool gripLeft = _settings.Dock == Dock.Right;
        Grip.HorizontalAlignment = gripLeft ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        Grip.Cursor = gripLeft ? Cursors.SizeNESW : Cursors.SizeNWSE;
        GripFlip.ScaleX = gripLeft ? -1 : 1;
        HideButton.Content = _settings.Dock switch { Dock.Left => "\uE76B", Dock.Right => "\uE76C", _ => "\uE738" };
    }

    // Dragging the header moves the window by hand (not DragMove), so letting go can carry its speed into a spring.
    private bool _headerDown;
    private Win32.POINT _grabCursor;
    private double _grabX, _grabY, _speedX, _speedY;
    private long _grabTime;

    private void HeaderDown(object sender, MouseButtonEventArgs e)
    {
        Win32.GetCursorPos(out _grabCursor);
        _grabX = _winX.Value;
        _grabY = _winY.Value;
        _winX.Jump(_grabX);
        _winY.Jump(_grabY);
        _speedX = _speedY = 0;
        _grabTime = System.Diagnostics.Stopwatch.GetTimestamp();
        _headerDown = Header.CaptureMouse();
    }

    private void HeaderMove(object sender, MouseEventArgs e)
    {
        if (!_headerDown) return;
        Win32.GetCursorPos(out var p);
        double x = _grabX + p.X - _grabCursor.X, y = _grabY + p.Y - _grabCursor.Y;
        double dt = System.Diagnostics.Stopwatch.GetElapsedTime(_grabTime).TotalSeconds;
        if (dt > 0.004)
        {
            double keep = Math.Exp(-dt / 0.04);
            _speedX = _speedX * keep + (x - _winX.Value) / dt * (1 - keep);
            _speedY = _speedY * keep + (y - _winY.Value) / dt * (1 - keep);
            _grabTime = System.Diagnostics.Stopwatch.GetTimestamp();
            _winX.Jump(x);
            _winY.Jump(y);
            CommitStage();
        }
    }

    private void HeaderUp(object sender, MouseButtonEventArgs e) => Header.ReleaseMouseCapture();

    private void HeaderLost(object sender, MouseEventArgs e)
    {
        if (!_headerDown) return;
        _headerDown = false;
        Win32.GetCursorPos(out var p);
        if (Math.Abs(p.X - _grabCursor.X) + Math.Abs(p.Y - _grabCursor.Y) < 4) return; // A click, not a move.
        if (System.Diagnostics.Stopwatch.GetElapsedTime(_grabTime).TotalSeconds > 0.08) _speedX = _speedY = 0; // Held still first.

        _visiting = false;

        // Land where a throw at this speed would carry it.
        var panel = PanelOnScreen();
        panel.Offset(_speedX * 0.12, _speedY * 0.12);
        var work = Win32.MonitorAt(p.X, p.Y, out double s).rcWork;
        _settings.Dock = panel.Right > work.Right - DockReach * s ? Dock.Right : panel.Left < work.Left + DockReach * s ? Dock.Left : Dock.None;
        _settings.DockY = Math.Clamp((panel.Top + panel.Height / 2 - work.Top) / work.Height, 0, 1);
        _settings.X = (int)Math.Clamp(panel.Left, work.Left, Math.Max(work.Left, work.Right - panel.Width));
        _settings.Y = (int)Math.Clamp(panel.Top, work.Top, Math.Max(work.Top, work.Bottom - panel.Height));
        _winX.Kick(_speedX);
        _winY.Kick(_speedY);
        Place(true);
        _library.Save();
        RestartIdle();
    }

    // ---------------------------------------------------------------- Resizing

    private Win32.POINT _gripCursor;
    private double _gripWidth, _gripHeight;

    private void GripStarted(object sender, DragStartedEventArgs e)
    {
        _resizing = true;
        Win32.GetCursorPos(out _gripCursor);
        _gripWidth = _settings.Width;
        _gripHeight = _settings.Height;
    }

    private void GripDelta(object sender, DragDeltaEventArgs e)
    {
        Win32.GetCursorPos(out var p);
        double s = DpiScale, dx = (p.X - _gripCursor.X) / s;
        // A shelf docked right is pinned to that edge, so pulling left makes it wider.
        if (_settings.Dock == Dock.Right && !_visiting) dx = -dx;
        _settings.Width = Math.Round(Math.Clamp(_gripWidth + dx, 300, 620));
        _settings.Height = Math.Round(Math.Clamp(_gripHeight + (p.Y - _gripCursor.Y) / s, 320, 900));
        ApplySize();
        if (_settings.Dock == Dock.Right) Place(false);
        CommitStage();
    }

    private void GripCompleted(object sender, DragCompletedEventArgs e)
    {
        _resizing = false;
        var work = Win32.MonitorAt((int)PanelOnScreen().Left, (int)PanelOnScreen().Top, out _).rcWork;
        var panel = PanelOnScreen();
        _settings.DockY = Math.Clamp((panel.Top + panel.Height / 2 - work.Top) / work.Height, 0, 1);
        Place(true);
        _library.Save();
        RestartIdle();
    }

    private void HideClick(object sender, RoutedEventArgs e) => Dismiss();
}
