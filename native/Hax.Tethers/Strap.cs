namespace Hax.Tethers;

// One continuous frictionless rope. Each contact receives the vector sum
// of the pulls on its two neighbours, including contacts on an anchor grid.
public sealed class Strap(LineSpec size,double length)
{
    public double RestLength { get; private set; }=length;
    public bool Stalled { get; private set; }
    public double Load { get; private set; }
    public bool Snapped { get; private set; }
    public const int MaxBends=16;
    // A light load pulled off-centre may hit either speed limit. Reduce every
    // impulse on the rope by the same factor so reactions remain balanced.
    public static double ImpulseScale(double linearChange,double angularChange)
    {
        if(!double.IsFinite(linearChange+angularChange) || linearChange<0 || angularChange<0)
            throw new InvalidOperationException("Invalid contact impulse");
        return 1/Math.Max(1,Math.Max(linearChange/2,angularChange));
    }
    public static double Distance(IReadOnlyList<Vector3d> path)
    {
        double d=0;
        for(int i=1;i<path.Count;i++)d+=(path[i]-path[i-1]).Length;
        return d;
    }
    public void Obstructed(double seconds,bool payOut,double limit)
    {
        if(!(seconds>0 && seconds<=.1 && limit>=1 && limit<=100))throw new ArgumentOutOfRangeException();
        if(payOut)RestLength=Math.Clamp(RestLength+LooseEnd.Speed*seconds,1,Math.Max(RestLength,limit));
        Stalled=false;
        Load=0;
    }
    public Vector3d[] Step(ReadOnlySpan<Point> path,double dt,int feed,double limit,double minimum=1)
    {
        if(Snapped || path.Length is <2 or >MaxBends+2 || !(dt>0 && dt<=.1) ||
            feed is <-1 or >1 || !(minimum>=1 && minimum<=100 && RestLength>=1 && RestLength<=100 && limit>=1 && limit<=100))
            throw new InvalidOperationException("Invalid strap sample");
        var forces=new Vector3d[path.Length];
        double distance=0,rate=0;
        for(int i=1;i<path.Length;i++)
        {
            var delta=path[i].Position-path[i-1].Position;
            double span=delta.Length;
            if(span<=1e-6)continue; // Adjacent contacts can coincide while a bend slides free.
            var direction=delta*(1/span);
            distance+=span;
            rate+=Vector3d.Dot(path[i].Velocity-path[i-1].Velocity,direction);
            forces[i-1]+=direction;
            forces[i]-=direction;
        }
        if(!double.IsFinite(distance+rate))throw new InvalidOperationException("Invalid rope path");
        // Stall at the motor limit. External loads can still snap a stopped line.
        double stall=size.StallLoad;
        if(feed>=0)Stalled=false;
        double demand=feed*LooseEnd.Speed*dt;
        double next=Math.Clamp(RestLength+demand,Math.Min(minimum,RestLength),Math.Max(RestLength,limit));
        if(feed<0)
        {
            if(Stalled)next=RestLength;
            else if(distance>next)
            {
                // Solve for the most the drum can wind this step including
                // the damper's response to shortening. A load moving away
                // can still exceed the motor limit after the brake engages.
                double passive=(distance-RestLength)*size.Spring+rate*size.Damping;
                double travel=(stall-passive)/(size.Spring+size.Damping/dt);
                if(travel<=.01*dt){
                    next=RestLength;
                    Stalled=true;
                }else next=Math.Max(next,RestLength-travel);
            }
        }
        double speed=Stalled?0:(next-RestLength)/dt;
        RestLength=next;
        double extension=distance-RestLength;
        Load=extension<=0?0:Math.Max(0,extension*size.Spring+(rate-speed)*size.Damping);
        Snapped=Load>=size.BreakLoad;
        double inverse=0;
        for(int i=0;i<forces.Length;i++)inverse+=path[i].InverseMass*Vector3d.Dot(forces[i],forces[i]);
        if(!Snapped)Load=size.StableForce(Load,dt,inverse);
        for(int i=0;i<forces.Length;i++)forces[i]*=Snapped?0:Load*dt;
        return forces;
    }
}
