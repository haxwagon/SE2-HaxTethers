namespace Hax.Tethers;

// All geometry is relative to the stationary block. In the connector family
// -Z points out of the plate and -Y is the unturned lead. A CableBend uses +Y/+Z.
public readonly record struct MountPose(double Yaw,double Pitch,double Roll);

public sealed class MountMotion
{
    public MountKind Kind {get;}
    public Vector3d Foot {get;}
    public Vector3d Trunnion {get;}
    public Vector3d Rotor {get;}
    public Vector3d Up {get;}
    public Vector3d Forward {get;}
    public Vector3d Axle {get;}
    public double Radius {get;}
    public double Limit {get;}
    public double Width {get;}
    public MountPose Pose {get;private set;}
    double yawSpeed,pitchSpeed;
    readonly double response;
    public MountMotion(MountKind kind,LineSpec size)
    {
        Kind=kind;
        int i=size==LineSpec.Light?0:size==LineSpec.Heavy?1:2;
        double Select(double a,double b,double c)=>i==0?a:i==1?b:c;
        response=Select(16,11,7);
        Width=MountLayout.For(kind,size).Width;
        bool guide=kind==MountKind.Guide;
        Up=guide?new(0,1,0):new(0,0,-1);
        Forward=guide?new(0,0,1):new(0,-1,0);
        Axle=Vector3d.Cross(Forward,Up);
        // Pivots from the nine Blender rigs in their exported SE2 coordinates.
        Foot=guide?new(Select(0,.125,.125),0,Select(0,-.125,-.125)):new(.125,.125,0);
        Trunnion=kind switch{
            MountKind.Guide=>Foot+Up*Select(.0484,.0108,.0217),
            MountKind.Winch=>new(.125,.125-Select(.1581,.2371,.4742),.125-Select(.1418,.2102,.6704)),
            _=>new(.125,.125+Select(.0274,.041,.0821),.125-Select(.1479,.2193,.6886))
        };
        Rotor=new(.125,.125+Select(.0167,.0251,.0502),.125-Select(.1935,.2877,.8254));
        Radius=Select(.069,.116,.232);
        Limit=(guide?6:kind==MountKind.Winch?20:28)*Math.PI/180;
    }
    static Vector3d Turn(Vector3d v,Vector3d axis,double angle)
    {
        var c=Math.Cos(angle);
        return v*c+Vector3d.Cross(axis,v)*Math.Sin(angle)+axis*(Vector3d.Dot(axis,v)*(1-c));
    }
    // Part indices match the exported asset order. Rotation of the drum
    // happens in the yoke, independent of the elevating fairlead.
    public Vector3d Transform(Vector3d p,MountPose pose,int part=2)
    {
        if(part==0)return p;
        if(part==2)p=Trunnion+Turn(p-Trunnion,Axle,pose.Pitch);
        if(part==3)p=Rotor+Turn(p-Rotor,Axle,pose.Roll);
        return Foot+Turn(p-Foot,Up,pose.Yaw);
    }
    public Vector3d Direction(MountPose pose)=>Turn(Turn(Forward,Axle,pose.Pitch),Up,pose.Yaw);
    public void Spin(double payout)
    {
        if(Kind==MountKind.Winch && double.IsFinite(payout))
            Pose=Pose with {Roll=Math.IEEERemainder(Pose.Roll+payout/Radius,Math.Tau)};
    }
    public static Vector3d GuideTangent(Vector3d previous,Vector3d next)
    {
        if(previous.Length<1e-5 || next.Length<1e-5)return default;
        return next*(1/next.Length)-previous*(1/previous.Length);
    }
    public bool Aim(Vector3d pull,bool taut,double dt,Func<MountPose,bool>? clear=null)
    {
        if(!(dt>0 && dt<=.1) || !pull.IsFinite)throw new ArgumentException();
        if(!taut || pull.Length<1e-5){yawSpeed=pitchSpeed=0;return false;}
        var lateral=Vector3d.Cross(Up,Forward);
        if(Kind==MountKind.Guide && Vector3d.Dot(Direction(Pose),pull)<0)pull=-pull;
        var x=Vector3d.Dot(pull,lateral);var y=Vector3d.Dot(pull,Forward);
        double plane=Math.Sqrt(x*x+y*y);
        double yaw=plane<.002*pull.Length?Pose.Yaw:Math.Atan2(x,y);
        double pitch=Math.Clamp(Math.Atan2(Vector3d.Dot(pull,Up),plane),-Limit,Limit);
        // Exact critically damped spring step. Use the nearest equivalent turn.
        double Step(double value,double target,ref double speed)
        {
            var error=Math.IEEERemainder(value-target,Math.Tau);
            if(Math.Abs(error)<.0004 && Math.Abs(speed)<.005){speed=0;return value;}
            double decay=Math.Exp(-response*dt),k=speed+response*error;
            speed=(speed-response*k*dt)*decay;
            double travel=(error+k*dt)*decay-error;
            double max=response*.4*dt;
            return value+Math.Clamp(travel,-max,max);
        }
        var candidate=Pose with{
            Yaw=Math.IEEERemainder(Step(Pose.Yaw,yaw,ref yawSpeed),Math.Tau),
            Pitch=Math.Clamp(Step(Pose.Pitch,pitch,ref pitchSpeed),-Limit,Limit)};
        if(candidate==Pose)return false;
        if(clear!=null && !clear(candidate)){yawSpeed=pitchSpeed=0;return false;}
        Pose=candidate;return true;
    }
}
