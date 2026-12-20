namespace Hax.Tethers;

public enum HandTool { Weld, Grind }
public enum WorkResult { Blocked, Duplicate, RolledBack, Committed }

/// <summary>Amount is measured in native fixed-point item units, from authoritative work.</summary>
public readonly record struct Work(long Sequence, Lifetime Owner, Lifetime Target, Lifetime Tool,
    HandTool Action, Guid Item, long Amount)
{
    public long ShipDelta => Action == HandTool.Weld ? -Amount : Amount;
}

public readonly record struct ToolRoute(Mount Ship, Lifetime Port, Lifetime Inventory, Lifetime Owner,
    bool Live, bool Powered, bool Authorized, bool Reachable, bool FiltersAllow, bool SmallPortCompatible,
    long Stock, long Space)
{
    internal bool Accepts(Work work) => Inventory != null && Owner == work.Owner && Live &&
        Powered && Authorized && Reachable && FiltersAllow && SmallPortCompatible &&
        (work.Action == HandTool.Weld ? Stock : Space) >= work.Amount;
}

/// <summary>
/// A future adapter must reserve actual tool progress AND exact component deltas together.
/// Dispose rolls back any uncommitted reservation. An ordinary inventory transfer cannot
/// implement this contract. Multi-item jobs require an atomic vector and are refused here.
/// </summary>
public interface IToolTransaction : IDisposable
{
    Work ActualWork { get; }
    ToolRoute ReadRoute();
    bool CommitTogether(long shipDelta);
}

public sealed class ToolLink
{
    private readonly Mount ship;
    private readonly Lifetime port, owner;
    private long last;
    private bool active = true;
    private bool busy;

    internal ToolLink(Mount ship, Lifetime owner, Lifetime port) =>
        (this.ship, this.owner, this.port) = (ship, owner, port);
    internal void Sever() => active = false;
    private bool Eligible(ToolRoute route, Work work) => active && route.Ship == ship &&
        route.Port == port && route.Accepts(work);

    // Invoke only from the authoritative, exclusive work phase. Null means unsupported.
    public WorkResult Execute(Work request, Func<Work, IToolTransaction?>? reserve)
    {
        if (!active || busy || request.Owner != owner || request.Target == null || request.Tool == null ||
            !Enum.IsDefined(request.Action) || request.Item == Guid.Empty || request.Amount <= 0 || reserve == null)
            return WorkResult.Blocked;
        if (request.Sequence <= last) return WorkResult.Duplicate;
        last = request.Sequence;
        busy = true;
        try
        {
            using var tx = reserve(request);
            if (tx == null) return WorkResult.Blocked;
            var first = tx.ReadRoute();
            if (!Eligible(first,request) || tx.ActualWork != request) return WorkResult.RolledBack;
            var final = tx.ReadRoute();
            if (final.Inventory != first.Inventory || tx.ActualWork != request || !Eligible(final,request))
                return WorkResult.RolledBack;
            return tx.CommitTogether(request.ShipDelta) ? WorkResult.Committed : WorkResult.RolledBack;
        }
        finally { busy = false; }
    }
}
