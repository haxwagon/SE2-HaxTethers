namespace Hax.Tethers;

// One motor per block. A latched command is independent of the panel and
// of whichever winch happens to be selected on the toolbar afterwards.
public enum DrumAction { Stop, ReelIn, ReelOut, GoTo, Lock, Unlock, AutoLock, AutoOn, AutoOff, Control }
public sealed class DrumControl
{
    public double Minimum { get; private set; }=LooseEnd.Stop;
    public double Maximum { get; private set; }=LooseEnd.Capacity;
    public double Target { get; private set; }=10;
    public double? Destination { get; private set; }
    public bool Momentary { get; private set; }
    public void Configure(double min,double max,double target)
    {
        if(!double.IsFinite(min+max+target) || min<LooseEnd.Stop || max<1 || max>LooseEnd.Capacity || min>max)
            throw new ArgumentOutOfRangeException();
        Minimum=min;
        Maximum=max;
        Target=Math.Clamp(target,min,max);
        if(Destination.HasValue)Stop();
    }
    public void Stop(){Destination=null;Momentary=false;}
    public void Start(DrumAction action,double current,bool momentary=false)
    {
        Stop();
        Destination=action switch{
            DrumAction.ReelIn when current>Minimum=>Minimum,
            DrumAction.ReelOut when current<Maximum=>Maximum,
            DrumAction.GoTo=>Target,
            _=>null
        };
        Momentary=momentary && Destination!=null;
    }
    public int Direction(double length,bool attached)
    {
        if(Destination is not {} goal)return 0;
        double diff=Math.Max(attached?1:LooseEnd.Stop,goal)-length;
        if(Math.Abs(diff)<1e-7){Stop();return 0;}
        return Math.Sign(diff);
    }
    public double Lower(bool attached)=>Math.Max(attached?1:LooseEnd.Stop,Destination??Minimum);
    public double Upper=>Destination??Maximum;
    public void Finish(double length,bool attached,bool stalled)
    {
        if(stalled)Stop();
        else Direction(length,attached);
    }
}

// Focus transitions can produce stale key edges and invalid hand samples.
// Wait for a clean release before accepting a new press, even if HUD drawing paused.
public sealed class CarryInput
{
    long resumeAt;
    bool wait;
    public bool Ready(long now,bool focused,bool released)
    {
        if(!focused){wait=true;resumeAt=now+250;return false;}
        if(!wait)return true;
        if(!released || now<resumeAt)return false;
        wait=false;
        return false;
    }
}
