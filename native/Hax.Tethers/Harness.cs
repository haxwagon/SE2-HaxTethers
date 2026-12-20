namespace Hax.Tethers;

public enum Mobility { Unknown, Walking, Jetpack, Seated, Dead, Disconnected }
public readonly record struct CharacterSample(Lifetime Owner, Point Harness, Mobility Mode,
    bool ControllerVerified, bool QuickReleaseAvailable)
{
    internal bool Usable => Owner != null && Mode is Mobility.Walking or Mobility.Jetpack &&
        ControllerVerified && QuickReleaseAvailable && Harness.Position.IsFinite && Harness.Velocity.IsFinite;
}

public readonly record struct TowCommand(Vector3d PlayerImpulse, BodyImpulse? Ship, BodyImpulse? Guide);

/// <summary>One personal line. No substitute rigid body is created for the player.</summary>
public sealed class Harness
{
    private readonly Lifetime owner;
    private readonly Mount ship;
    private readonly Mount? guide;
    private readonly Tether rope;
    private long tick = -1;
    private (GridSample Ship, CharacterSample Suit, GridSample? Guide, TowCommand Batch)? pending;
    public LineState State => rope.State;
    public bool Connected => rope.Connected;
    public double RestLength => rope.RestLength;
    public ToolLink? Service { get; private set; }

    public Harness(Mount ship, Lifetime owner, LineSpec socket, LineSpec plug, double length, Mount? guide = null)
    {
        if (!ship.HasRearPort || owner == null || socket != plug ||
            (guide is { } g && (!g.Valid || g.Kind != MountKind.Guide || g.Block == ship.Block)))
            throw new ArgumentException("A compatible tow point or winch and a live suit are required.");
        this.ship = ship;
        this.guide = guide;
        this.owner = owner;
        rope = new(plug, length);
    }

    // Tool access can be switched off while the mechanical tow remains active.
    public void EnableTools(Lifetime rearPort)
    {
        if (!Connected || Service != null || rearPort == null) throw new InvalidOperationException();
        Service = new ToolLink(ship, owner, rearPort);
    }
    public void DisableTools()
    {
        Service?.Sever();
        Service = null;
    }

    private LineStep Stop(LineState reason)
    {
        pending = null;
        DisableTools();
        return rope.Stop(reason);
    }
    public void QuickRelease() => Stop(LineState.Released);
    public void EndWorld() => Stop(LineState.WorldEnded);

    public LineStep Sample(long step, double dt, GridSample? grid, CharacterSample suit, GridSample? roller = null, DrumFeed feed = default)
    {
        pending = null;
        if (!Connected) return new(State);
        if (step <= tick) return Stop(LineState.OutOfSequence);
        tick = step;
        if (!suit.Usable || suit.Owner != owner) return Stop(LineState.EndpointLost);
        if (GridTether.Fault(ship,grid) is { } fault) return Stop(fault);
        if (guide is { } g && GridTether.Fault(g,roller) is { } bad) return Stop(bad);
        if (guide == null && roller != null) return Stop(LineState.InvalidSample);
        var body = grid!.Value;
        var delta = feed.Delta(ship, null, dt, rope.RestLength);
        var result = rope.Advance(body.AtAnchor, suit.Harness, dt, roller?.AtAnchor, delta);
        if (!Connected) DisableTools();
        if (result.Tension == 0) return result;
        var batch = new TowCommand(result.ImpulseB, body.Resolve(result.ImpulseA), roller?.Resolve(result.GuideImpulse));
        if (batch.Ship is { Angular.IsFinite: false } || batch.Guide is { Angular.IsFinite: false })
            return Stop(LineState.InvalidSample);
        pending = (body,suit,roller,batch);
        return result;
    }

    public TowCommand? Take(long step, GridSample? grid, CharacterSample suit, GridSample? roller = null)
    {
        if (pending is not { } request) return null;
        pending = null;
        if (step == tick && request.Ship == grid && request.Suit == suit && request.Guide == roller)
            return request.Batch;
        Stop(LineState.InvalidSample);
        return null;
    }
}
