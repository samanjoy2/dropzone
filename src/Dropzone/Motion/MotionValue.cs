namespace Dropzone.Motion;

/// <summary>
/// A number that glides to wherever it is told to go. Changing the target mid-flight keeps the
/// current speed, so interrupted animations bend toward the new goal instead of restarting.
/// </summary>
public sealed class MotionValue
{
    private readonly Action<double> _apply;
    private readonly double _restDelta;
    private double _value, _velocity, _delay;
    private Spring _spring = Spring.Snappy;
    private Action? _settled;

    /// <param name="restDelta">Distance from the target that counts as arrived, in the value's own unit.</param>
    public MotionValue(double initial, Action<double> apply, double restDelta = 0.001)
    {
        _value = Target = initial;
        _apply = apply;
        _restDelta = restDelta;
    }

    public double Value => _value;
    public double Velocity => _velocity;
    public double Target { get; private set; }
    public bool IsActive { get; internal set; }

    public void To(double target, Spring spring, double delay = 0, Action? settled = null)
    {
        _settled = settled;
        Target = target;
        _spring = spring;
        _delay = delay;
        if (Ticker.ReduceMotion)
        {
            _value = target;
            _velocity = 0;
            _delay = 0;
            _apply(target);
            if (!IsActive) RaiseSettled();
            return;
        }
        Ticker.Add(this); // Even when already there, so that `settled` always fires.
    }

    public void Jump(double value)
    {
        _settled = null;
        _value = Target = value;
        _velocity = 0;
        _delay = 0;
        _apply(value);
    }

    /// <summary>Moves the current position without touching the target (the "invert" step of FLIP).</summary>
    public void Offset(double delta)
    {
        _value += delta;
        _apply(_value);
    }

    public void Kick(double velocity) => _velocity = velocity;

    internal bool Advance(double dt)
    {
        if (_delay > 0)
        {
            _delay -= dt;
            if (_delay > 0) return true;
            dt = -_delay;
            _delay = 0;
        }

        _spring.Step(ref _value, ref _velocity, Target, dt);
        if (Math.Abs(_value - Target) < _restDelta && Math.Abs(_velocity) < _restDelta * 20)
        {
            _value = Target;
            _velocity = 0;
            _apply(_value);
            return false;
        }
        _apply(_value);
        return true;
    }

    internal void RaiseSettled()
    {
        var done = _settled;
        _settled = null;
        done?.Invoke();
    }
}
