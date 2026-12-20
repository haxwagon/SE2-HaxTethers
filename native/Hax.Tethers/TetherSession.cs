namespace Hax.Tethers;

/// <summary>
/// One world, one simulation owner. Selection and computation produce no game writes.
/// Recheck both mounts in the same exclusive physics phase before consuming a pair.
/// </summary>
public sealed class TetherSession
{
    private GridTether? line;
    private (GridSample A, GridSample B, GridSample? Guide, GridStep Step)? pending;
    private bool ended;
    public Mount? A { get; private set; }
    public Mount? B { get; private set; }
    public Mount? Guide { get; private set; }
    public bool Connected => !ended && line?.Connected == true;
    public LineSpec? SocketSize { get; private set; }
    public LineSpec? Profile { get; private set; }
    public double RestLength => line?.RestLength ?? 0;
    public LineState State => ended ? LineState.WorldEnded : line?.State ?? LineState.Detached;

    public bool Select(Mount mount, LineSpec socketSize)
    {
        if (ended || line != null || B != null || !mount.HasRearPort || socketSize == null) return false;
        if (A is not { } first)
        {
            A = mount;
            SocketSize = socketSize;
        }
        else if (SocketSize != socketSize || first.Grid == mount.Grid || first.Body == mount.Body || first.Block == mount.Block)
            return false;
        else B = mount;
        return true;
    }

    public bool ThreadGuide(Mount? guide, LineSpec size)
    {
        if (ended || line != null || size != SocketSize || B == null) return false;
        if (guide is { } g && (!g.Valid || g.Kind != MountKind.Guide ||
            g.Block == A?.Block || g.Block == B?.Block)) return false;
        Guide = guide;
        return true;
    }

    public bool Attach(LineSpec profile, double restLength)
    {
        if (ended || line != null || A is not { } first || B is not { } second ||
            profile == null || profile != SocketSize || !double.IsFinite(restLength) || restLength <= 0) return false;
        line = new(first, second, profile, restLength, Guide);
        Profile = profile;
        return true;
    }

    public LineStep Sample(long tick, double seconds, GridSample? a, GridSample? b, GridSample? atGuide = null, DrumFeed feed = default)
    {
        // A missed commit expires here. Never replay an earlier impulse.
        pending = null;
        if (line == null || ended) return new(State);
        var result = line.Step(tick, seconds, a, b, atGuide, feed);
        if (result.WriteCount != 0) pending = (a!.Value, b!.Value, atGuide, result);
        return result.Line;
    }

    // Caller must hold authority over both bodies through application. Returning both
    // commands together cannot make two unrelated engine writes atomic on its own.
    public GridStep? TakePair(long tick, GridSample? liveA, GridSample? liveB, GridSample? liveGuide = null)
    {
        if (pending is not { } pair) return null;
        pending = null;
        if (pair.Step.Tick != tick || pair.A != liveA || pair.B != liveB || pair.Guide != liveGuide)
        {
            line!.Invalidate(tick != pair.Step.Tick ? LineState.OutOfSequence :
                GridTether.Fault(pair.A.Mount, liveA) ?? GridTether.Fault(pair.B.Mount, liveB)
                ?? LineState.InvalidSample);
            return null;
        }
        return pair.Step;
    }

    public void Release()
    {
        pending = null;
        line?.Release();
    }


    // Only the free end can be unplugged. The drum remains part of its mount.
    public bool DisconnectAt(Mount mount)
    {
        if (!Connected || !mount.CanQuickRelease || (mount != A && mount != B)) return false;
        DetachRope();
        return true;
    }

    // Leave both mounts selected after manual detachment. Never reattach automatically.
    // The first fresh simulation sample must match the original lifetimes.
    public void DetachRope()
    {
        Release();
        if (line?.State is LineState.Released or LineState.Snapped)
        {
            line = null;
            Profile = null;
        }
        else Reset();
    }

    public void Reset()
    {
        Release();
        line = null;
        A = B = Guide = null;
        SocketSize = null;
        Profile = null;
    }

    public void EndWorld()
    {
        ended = true;
        Reset();
    }
}
