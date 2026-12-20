namespace Hax.Tethers;

public enum HookMode { Stowed, Held, Loose, Attached }

// A free end has no grid mass. Integrate a point on a unilateral length constraint
// in a translating frame, preserving tangential motion when the line goes taut.
public sealed class LooseEnd
{
    public const double Capacity=100,Speed=1.5;
    public const double Stop=.15;
    public HookMode Mode {get;private set;}
    public double Length {get;private set;}=Stop;
    public Vector3d Offset {get;private set;}
    public int RemainingBends {get;private set;}
    Vector3d velocity;
    Vector3d? previousSpeed;
    bool sampledHand;
    long lastHandFrame;
    double handElapsed;
    public void EnsureLength(double length,double limit)
    {
        if(Mode==HookMode.Held && double.IsFinite(length))Length=Math.Max(Length,Math.Min(length,limit));
    }
    public void Grab(){Mode=HookMode.Held;ResetHandSample();}
    // Moving a fairlead must not drag a free tip sideways in world space.
    public void ShiftOrigin(Vector3d shift)
    {
        if(!shift.IsFinite)throw new ArgumentException();
        Offset-=shift;
    }
    public void ResetHandSample(){sampledHand=false;handElapsed=0;velocity=default;previousSpeed=null;}
    public void LetGo(){
        if(Mode==HookMode.Held)Mode=HookMode.Loose;
    }
    public void Drop(Vector3d offset,double length,Vector3d relativeVelocity=default,Vector3d? anchorSpeed=null)
    {
        Mode=HookMode.Loose;
        Offset=offset;
        Length=Math.Clamp(length,Stop,Capacity);
        velocity=relativeVelocity;
        previousSpeed=anchorSpeed;
    }
    public static bool Hit(Vector3d eye,Vector3d forward,Vector3d point,double radius)
    {
        var delta=point-eye;
        double depth=Vector3d.Dot(delta,forward);
        return depth is >0 and <=12 && (delta-forward*depth).Length<=radius;
    }
    public void Contact(Vector3d corrected,IReadOnlyList<Vector3d>? bends=null)
    {
        if(Mode!=HookMode.Loose || !corrected.IsFinite || corrected.Length>Length)return;
        if(bends is {Count:>0}){
            var pivot=default(Vector3d);
            double budget=Length;
            foreach(var bend in bends){
                budget-=(bend-pivot).Length;
                pivot=bend;
            }
            if(budget<=0)return;
            var leg=corrected-pivot;
            if(leg.Length>budget)corrected=pivot+leg*(budget/leg.Length);
        }
        var normal=corrected-Offset;
        if(normal.Length<1e-8)return;
        normal*=1/normal.Length;
        velocity-=normal*Math.Min(0,Vector3d.Dot(velocity,normal));
        Offset=corrected;
    }
    public void Step(Vector3d outlet,Vector3d anchorSpeed,Vector3d gravity,Vector3d? hand,
        int feed,double dt,double maxPayout=Capacity,long? handFrame=null,double minimum=Stop,IReadOnlyList<Vector3d>? bends=null)
    {
        if(!outlet.IsFinite || !anchorSpeed.IsFinite || !gravity.IsFinite ||
            !(dt>0 && dt<=.1) || !(minimum>=Stop && minimum<=Capacity && maxPayout>=Stop && maxPayout<=Capacity) ||
            Math.Abs(outlet.Length-1)>.001 || feed is <-1 or >1)
            throw new ArgumentException("Invalid loose hook sample");
        RemainingBends=bends?.Count??0;
        if(Mode==HookMode.Held)
        {
            // A missed camera frame is not the player dropping the end.
            if(feed==0 && hand==null){ResetHandSample();return;}
            handElapsed+=dt;
            // The HUD can run slower than physics. Keep the previous relative
            // offset until there is another camera sample for this moving grid.
            if(feed==0 && sampledHand && handFrame==lastHandFrame)return;
            if(feed==0 && hand is {} h && h.IsFinite && h.Length<=Math.Max(Length,maxPayout))
            {
                if(sampledHand && handElapsed<.25){
                    var sample=(h-Offset)*(1/handElapsed);
                    velocity+=(sample-velocity)*(1-Math.Exp(-handElapsed/.045));
                }else velocity=default;
                lastHandFrame=handFrame??0;
                handElapsed=0;
                sampledHand=true;
                previousSpeed=anchorSpeed;
                Offset=h;
                Length=Math.Max(Length,h.Length);
                return;
            }
            LetGo();
        }
        // Reducing the limit does not pull a ship or teleport the hook.
        Length=Math.Clamp(Length+feed*Speed*dt,Math.Min(Length,minimum),Math.Max(Length,maxPayout));
        if(Length<=Stop+1e-7 && feed<=0)
        {
            Length=Stop;
            Mode=HookMode.Stowed;
            RemainingBends=0;
            Offset=outlet*Stop;
            previousSpeed=null;
            velocity=default;
            return;
        }
        if(Mode==HookMode.Stowed)
        {
            Mode=HookMode.Loose;
            Offset=outlet*Stop;
        }
        if(previousSpeed is {} old)velocity+=old-anchorSpeed;
        previousSpeed=anchorSpeed;
        velocity+=gravity*dt;
        // Spend line on the legs from the drum to the last contact first.
        // The remaining length constrains the tip around THAT contact. When
        // a leg runs out, follow the incoming leg with the unused travel.
        Vector3d pivot=default;
        double available=Length;
        if(bends!=null){
            for(int i=0;i<bends.Count;i++){
                var leg=bends[i]-pivot;
                var span=leg.Length;
                if(!double.IsFinite(span))throw new ArgumentException("Invalid rope contact");
                if(span>=available){
                    RemainingBends=i;
                    Offset=pivot+leg*(available/span);
                    velocity=default;
                    return;
                }
                available-=span;
                pivot=bends[i];
            }
        }
        if(gravity.Length<.02 && feed>0 && Length<maxPayout)
        {
            var tail=Offset-pivot;
            var direction=tail.Length>.001?tail*(1/tail.Length):outlet;
            velocity+=direction*(Speed-Vector3d.Dot(velocity,direction));
        }
        Offset+=velocity*dt;
        var segment=Offset-pivot;
        var radius=segment.Length;
        if(radius>=available)
        {
            var n=segment*(1/radius);
            Offset=pivot+n*available;
            velocity-=n*Math.Max(0,Vector3d.Dot(velocity,n));
        }
    }
}
