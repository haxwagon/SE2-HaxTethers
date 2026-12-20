namespace Hax.Tethers;

/// <summary>Square footprint and socket sizes in metres. A guide cannot terminate a line.</summary>
public readonly record struct MountLayout(double Width, double ControlScale, double? RearPort)
{
    public static MountLayout For(MountKind kind, LineSpec size)
    {
        ArgumentNullException.ThrowIfNull(size);
        if(size==LineSpec.Industrial)return kind==MountKind.Guide?new(1,3.72,null):new(1.5,4.56,.50);
        bool heavy = size == LineSpec.Heavy;
        return kind switch
        {
            MountKind.Guide => heavy ? new(.50, 1.86, null) : new(.25, .93, null),
            MountKind.TowPoint or MountKind.Winch => heavy ? new(.75, 2.28, .50) : new(.50, 1.52, .50),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }
}

public enum KeeperPosition { Unknown, Open, Closed, Obstructed }
public enum KeeperMotion { Hold, Lift, Close }

public readonly record struct KeeperReading(Mount Guide, KeeperPosition Position, bool LatchEngaged,
    bool RopePresent, bool PathClear)
{
    public bool RetainsLine => Guide.Valid && Guide.Kind == MountKind.Guide &&
        Position == KeeperPosition.Closed && LatchEngaged && RopePresent;

    // The handle is accessible with rope in place. A request alone never opens the keeper.
    public KeeperMotion Request(bool open, double measuredLoad)
    {
        if (!Guide.Valid || Guide.Kind != MountKind.Guide || !PathClear || measuredLoad != 0)
            return KeeperMotion.Hold;
        if (open && Position == KeeperPosition.Closed) return KeeperMotion.Lift;
        if (!open && Position == KeeperPosition.Open && !LatchEngaged) return KeeperMotion.Close;
        return KeeperMotion.Hold;
    }
}
