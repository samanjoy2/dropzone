namespace Dropzone.Motion;

/// <summary>
/// A spring described the way a designer thinks about it: how long it takes to respond (seconds)
/// and how much it settles (1 = no bounce, lower = more bounce).
/// </summary>
public readonly record struct Spring(double Response, double Damping)
{
    public static readonly Spring Tight = new(0.20, 1.0);
    public static readonly Spring Snappy = new(0.30, 0.86);
    public static readonly Spring Smooth = new(0.42, 1.0);
    public static readonly Spring Morph = new(0.40, 0.80);
    public static readonly Spring Bouncy = new(0.42, 0.62);

    /// <summary>
    /// Advances the spring by <paramref name="dt"/> using the exact solution of the damped oscillator,
    /// so the motion is identical at 60 Hz and 180 Hz and can never blow up after a slow frame.
    /// </summary>
    public void Step(ref double value, ref double velocity, double target, double dt)
    {
        double w = 2 * Math.PI / Response;
        double x = value - target, v = velocity;

        if (Damping < 1)
        {
            double decay = Damping * w;
            double wd = w * Math.Sqrt(1 - Damping * Damping);
            double e = Math.Exp(-decay * dt);
            var (s, c) = Math.SinCos(wd * dt);
            value = target + e * (x * c + (v + decay * x) / wd * s);
            velocity = e * (v * c - (decay * v + w * w * x) / wd * s);
        }
        else
        {
            double e = Math.Exp(-w * dt);
            double b = v + w * x;
            value = target + e * (x + b * dt);
            velocity = e * (v - w * b * dt);
        }
    }
}
