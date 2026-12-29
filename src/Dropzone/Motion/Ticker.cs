using System.Windows.Media;

namespace Dropzone.Motion;

/// <summary>
/// Drives every live <see cref="MotionValue"/> from the display's own refresh.
/// It unhooks from the render loop as soon as nothing is moving, so an idle shelf costs no CPU.
/// </summary>
public static class Ticker
{
    private static readonly List<MotionValue> Active = new(64);
    private static TimeSpan _last = TimeSpan.MinValue;
    private static bool _running;

    /// <summary>Raised once per frame after all values moved; use it to commit batched work.</summary>
    public static event Action? FrameDone;

    /// <summary>When set (Windows "Animation effects" off), values jump straight to their target.</summary>
    public static bool ReduceMotion { get; set; }

    /// <summary>1 is normal; higher is quicker.</summary>
    public static double Speed { get; set; } = 1;

    public static bool IsRunning => _running;

    internal static void Add(MotionValue value)
    {
        if (value.IsActive) return;
        value.IsActive = true;
        Active.Add(value);
        if (_running) return;
        _running = true;
        _last = TimeSpan.MinValue;
        CompositionTarget.Rendering += OnRendering;
    }

    private static void OnRendering(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _last) return; // WPF can raise Rendering more than once for the same frame.
        double dt = _last == TimeSpan.MinValue ? 1.0 / 120 : (now - _last).TotalSeconds;
        _last = now;
        Advance(Math.Clamp(dt, 0, 0.05) * Speed); // After a hitch, continue smoothly instead of skipping ahead.
    }

    internal static void Advance(double dt)
    {
        // Values added by a callback land at the end and are picked up in this same pass.
        for (int i = 0; i < Active.Count;)
        {
            var value = Active[i];
            if (value.Advance(dt)) { i++; continue; }
            int last = Active.Count - 1;
            Active[i] = Active[last];
            Active.RemoveAt(last);
            value.IsActive = false;
            value.RaiseSettled();
        }

        FrameDone?.Invoke();

        if (Active.Count > 0 || !_running) return;
        CompositionTarget.Rendering -= OnRendering;
        _running = false;
    }
}
