namespace Hax.Tethers;

public enum RopeTip { Hook, Magnetic, Auger }
public enum TipSurface { None, TowPoint, Grid, Terrain }

public sealed class TipControl
{
    public const double DrillSeconds=3;
    public RopeTip Tip { get; private set; }
    public bool AutoLock { get; private set; }
    public bool Drilling { get; private set; }
    public bool Removing { get; private set; }
    public double Depth { get; private set; }
    double delay;
    public bool Choose(RopeTip tip,HookMode mode)
    {
        if(mode!=HookMode.Stowed || Drilling || !Enum.IsDefined(tip))return false;
        if(Tip!=tip){AutoLock=false;delay=0;Depth=0;Tip=tip;}
        return true;
    }
    public bool Accepts(TipSurface surface)=>Tip switch{
        RopeTip.Hook=>surface==TipSurface.TowPoint,
        RopeTip.Magnetic=>surface==TipSurface.Grid,
        RopeTip.Auger=>surface==TipSurface.Terrain,
        _=>false
    };
    public void ToggleAuto(){if(Tip==RopeTip.Magnetic)AutoLock=!AutoLock;}
    public bool CanAutoLock(HookMode mode)=>Tip==RopeTip.Magnetic && AutoLock && delay<=0 && mode==HookMode.Loose;
    public void Release(){delay=3;Drilling=Removing=false;Depth=0;}
    public bool BeginDrill(HookMode mode)
    {
        if(Drilling || Tip!=RopeTip.Auger || mode is not (HookMode.Held or HookMode.Attached))return false;
        Drilling=true;
        Removing=mode==HookMode.Attached;
        Depth=Removing?1:0;
        return true;
    }
    public bool Step(double seconds,bool valid=true)
    {
        if(!double.IsFinite(seconds) || seconds<=0 || seconds>.1)throw new ArgumentOutOfRangeException(nameof(seconds));
        delay=Math.Max(0,delay-seconds);
        if(!Drilling)return false;
        if(!valid){Depth=Removing?1:0;Drilling=Removing=false;return false;}
        Depth+=(Removing?-1:1)*seconds/DrillSeconds;
        if(Depth>1e-9 && Depth<1-1e-9)return false;
        Depth=Removing?0:1;
        Drilling=Removing=false;
        return true;
    }
}
