namespace Hax.Tethers;

// The adapter must issue a fresh token on every creation, even if an engine ID is reused.
public sealed class Lifetime;

public enum MountKind { TowPoint, Guide, Winch }
public readonly record struct Mount(Lifetime Grid, Lifetime Body, Lifetime Block, MountKind Kind = MountKind.TowPoint)
{
    internal bool Valid => Grid != null && Body != null && Block != null;
    public bool CanQuickRelease => Valid && Kind == MountKind.TowPoint;
    public bool HasDrum => Valid && Kind == MountKind.Winch;
    public bool HasRearPort => Valid && Kind is MountKind.TowPoint or MountKind.Winch;
}

/// <summary>One simulation tick of powered feed. Positive speed pays out in m/s.</summary>
public readonly record struct DrumFeed(Mount Source, double Speed, double SpeedLimit, double Minimum, double Capacity)
{
    internal double Delta(Mount a, Mount? b, double seconds, double length)
    {
        if (!Source.HasDrum || (Source != a && Source != b) ||
            !(Minimum > 0 && Minimum <= length && length <= Capacity && double.IsFinite(Capacity)) ||
            !(SpeedLimit > 0 && double.IsFinite(SpeedLimit) && Math.Abs(Speed) <= SpeedLimit) ||
            !double.IsFinite(Speed * seconds)) return 0;
        return Math.Clamp(length + Speed * seconds, Minimum, Capacity) - length;
    }
}

/// <summary>All vectors in world axes. Angular velocity is rad/s. Static mounts are immobile.</summary>
public readonly record struct GridSample(Mount Mount, bool IsStatic, Vector3d Anchor,
    Vector3d CenterOfMass, Vector3d LinearVelocity, Vector3d AngularVelocity,double InverseMass=0)
{
    internal bool Valid => Mount.Valid && Anchor.IsFinite && CenterOfMass.IsFinite
        && LinearVelocity.IsFinite && AngularVelocity.IsFinite && InverseMass>=0 && double.IsFinite(InverseMass);

    public Point AtAnchor => new(Anchor, IsStatic ? default :
        LinearVelocity + Vector3d.Cross(AngularVelocity, Anchor - CenterOfMass), IsStatic?0:InverseMass);

    internal BodyImpulse? Resolve(Vector3d impulse) => IsStatic || impulse == default ? null :
        new(Mount, Anchor, impulse, Vector3d.Cross(Anchor - CenterOfMass, impulse));
}

/// <summary>Use Linear at Anchor OR Linear at COM plus Angular. Never apply both forms.</summary>
public readonly record struct BodyImpulse(Mount Mount, Vector3d Anchor, Vector3d Linear, Vector3d Angular);

public readonly record struct GridStep(long Tick, LineStep Line, BodyImpulse? A = null, BodyImpulse? B = null, BodyImpulse? Guide = null)
{
    public int WriteCount => (A.HasValue ? 1 : 0) + (B.HasValue ? 1 : 0) + (Guide.HasValue ? 1 : 0);
}

/// <summary>Single simulation owner. Computes both commands before returning either one.</summary>
public sealed class GridTether
{
    private readonly Tether line;
    private readonly Mount first, second;
    private readonly Mount? guide;
    private long lastTick = -1;
    public LineState State => line.State;
    public bool Connected => line.Connected;
    public double RestLength => line.RestLength;

    public GridTether(Mount a, Mount b, LineSpec profile, double restLength, Mount? guide = null)
    {
        if (!a.HasRearPort || !b.HasRearPort || a.Grid == b.Grid || a.Body == b.Body || a.Block == b.Block)
            throw new ArgumentException("Select live blocks on two distinct grids and bodies.");
        if (guide is { } g && (!g.Valid || g.Kind != MountKind.Guide || g.Block == a.Block || g.Block == b.Block))
            throw new ArgumentException("Only a separate guide can redirect this line.");
        this.guide = guide;
        (first, second) = (a, b);
        line = new(profile, restLength);
    }

    public void Release() => line.Release();
    public void EndWorld() => line.Stop(LineState.WorldEnded);

    internal void Invalidate(LineState reason) => line.Stop(reason);

    internal static LineState? Fault(Mount expected, GridSample? sample)
    {
        if (sample is not { } current || !current.Mount.Valid) return LineState.EndpointLost;
        if (current.Mount.Block != expected.Block) return LineState.BlockChanged;
        if (current.Mount != expected) return LineState.BodyChanged;
        if (!current.Valid) return LineState.InvalidSample;
        return null;
    }

    public GridStep Step(long tick, double seconds, GridSample? a, GridSample? b, GridSample? atGuide = null, DrumFeed feed = default)
    {
        if (!Connected) return new(tick, new(State));
        if (tick <= lastTick) return new(tick, line.Stop(LineState.OutOfSequence));
        lastTick = tick;
        if ((Fault(first, a) ?? Fault(second, b) ?? (guide is { } g ? Fault(g, atGuide) : null)) is { } fault)
            return new(tick, line.Stop(fault));

        var left = a!.Value;
        var right = b!.Value;
        if (guide == null && atGuide != null) return new(tick, line.Stop(LineState.InvalidSample));
        var delta = feed.Delta(first, second, seconds, line.RestLength);
        var step = line.Advance(left.AtAnchor, right.AtAnchor, seconds, atGuide?.AtAnchor, delta);
        if (step.Tension == 0) return new(tick, step);

        var one = left.Resolve(step.ImpulseA);
        var two = right.Resolve(step.ImpulseB);
        var reaction = atGuide?.Resolve(step.GuideImpulse);
        if (reaction is { Angular.IsFinite: false } || one is { Angular.IsFinite: false } || two is { Angular.IsFinite: false })
            return new(tick, line.Stop(LineState.InvalidSample));
        return new(tick, step, one, two, reaction);
    }
}
