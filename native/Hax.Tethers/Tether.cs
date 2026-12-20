namespace Hax.Tethers;

public enum LineState
{
    Detached, Slack, Taut, Snapped, Released, EndpointLost, BlockChanged, BodyChanged,
    InvalidSample, WorldEnded, OutOfSequence
}

public readonly record struct Point(Vector3d Position, Vector3d Velocity, double InverseMass=0);

/// <summary>Load includes the trigger on a snap. Tension is the load actually applied.</summary>
public readonly record struct LineStep(LineState State, double Extension = 0,
    double SeparationSpeed = 0, double Load = 0, Vector3d ImpulseA = default, Vector3d ImpulseB = default)
{
    public double Tension => State == LineState.Taut ? Load : 0;
    public Vector3d GuideImpulse => -(ImpulseA + ImpulseB);
}

/// <summary>One attachment. A terminal state is permanent, so reattaching requires a new line.</summary>
public sealed class Tether
{
    public LineSpec Profile { get; }
    public double RestLength { get; private set; }
    public LineState State { get; private set; } = LineState.Slack;
    public bool Connected => State is LineState.Slack or LineState.Taut;

    public Tether(LineSpec profile, double restLength)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!double.IsFinite(restLength) || restLength <= 0)
            throw new ArgumentOutOfRangeException(nameof(restLength));
        Profile = profile;
        RestLength = restLength;
    }

    public void Release() => Stop(LineState.Released);

    internal LineStep Stop(LineState reason)
    {
        if (Connected) State = reason;
        return new(State);
    }

    public LineStep Step(Point a, Point b, double seconds, Point? guide = null) =>
        Advance(a, b, seconds, guide, 0);

    internal LineStep Advance(Point a, Point b, double seconds, Point? guide, double feed)
    {
        if (!Connected) return new(State);
        if (!(seconds > 0) || !double.IsFinite(seconds) || !a.Velocity.IsFinite || !b.Velocity.IsFinite)
            return Stop(LineState.InvalidSample);

        // The keeper redirects one continuous line. Both legs share one tension.
        var start = (guide ?? b).Position - a.Position;
        var end = (guide ?? a).Position - b.Position;
        double first = start.Length, last = end.Length;
        if (!double.IsFinite(first + last) || (guide != null && (first == 0 || last == 0)))
            return Stop(LineState.InvalidSample);
        RestLength += feed;
        double extension = first + (guide != null ? last : 0) - RestLength;
        var axis = first > 0 ? start * (1 / first) : default;
        var back = last > 0 ? end * (1 / last) : default;
        double speed = Vector3d.Dot((guide ?? b).Velocity - a.Velocity, axis);
        if (guide is { } g) speed += Vector3d.Dot(g.Velocity - b.Velocity, back);
        if (!double.IsFinite(speed)) return Stop(LineState.InvalidSample);

        // A loose line exerts no damping. A closing line can unload but never push.
        double load = extension <= 0 ? 0 : Math.Max(0, extension * Profile.Spring + (speed - feed / seconds) * Profile.Damping);
        if (!double.IsFinite(load)) return Stop(LineState.InvalidSample);
        if (load >= Profile.BreakLoad)
            return new(State = LineState.Snapped, extension, speed, load);

        load=Profile.StableForce(load,seconds,a.InverseMass+b.InverseMass+
            (guide?.InverseMass??0)*Vector3d.Dot(axis+back,axis+back));
        var impulse = axis * (load * seconds);
        var opposite = back * (load * seconds);
        if (!impulse.IsFinite || !opposite.IsFinite || !(impulse + opposite).IsFinite)
            return Stop(LineState.InvalidSample);
        State = load > 0 ? LineState.Taut : LineState.Slack;
        return new(State, extension, speed, load, impulse, opposite);
    }
}
