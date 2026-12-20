namespace Hax.Tethers;

// A rope in the translating fairlead frame. Equal mass samples share constraint
// corrections. The anchors have zero inverse mass here: GridTether already
// applies the equal and opposite impulses at the real grid attachment points.
public sealed class CableSpan
{
    public const int MaxSegments=128;
    public delegate Vector3d Sweep(Vector3d from, Vector3d to, double radius);
    readonly Vector3d[] points=new Vector3d[MaxSegments+1], previous=new Vector3d[MaxSegments+1],
        source=new Vector3d[MaxSegments+1], sourcePrevious=new Vector3d[MaxSegments+1],
        probes=new Vector3d[MaxSegments+1];
    int count,phase;
    Vector3d lastAnchor,lastSpeed;
    public void Reset()=>count=0;

    // One fresh world-space snapshot per simulation tick. No mutable simulation
    // buffers escape to the render thread.
    public Vector3d[] Step(Vector3d anchor,Vector3d end,Vector3d speed,Vector3d gravity,
        double length,double radius,double dt,Sweep? sweep=null,int maxSegments=MaxSegments)
    {
        if(maxSegments is <2 or >MaxSegments)throw new ArgumentOutOfRangeException(nameof(maxSegments));
        var axis=end-anchor;
        var distance=axis.Length;
        if(!anchor.IsFinite || !end.IsFinite || !speed.IsFinite || !gravity.IsFinite ||
            !(dt>0 && dt<=.1 && length>=0 && length<=LooseEnd.Capacity && radius>0 && distance<=200))
            throw new ArgumentException("Invalid cable sample");
        int n=Math.Clamp((int)Math.Ceiling(Math.Max(length,distance)/.42),2,maxSegments);
        var rest=Math.Max(length,distance)/n;
        bool straight=distance>=length-1e-5;
        if(count==0 || straight || (anchor-lastAnchor-lastSpeed*dt).Length>4 ||
           (axis-points[count]).Length>3)
        {
            var direction=distance>1e-6?axis*(1/distance):new Vector3d(1,0,0);
            var down=gravity-direction*Vector3d.Dot(gravity,direction);
            if(down.Length<1e-6)down=Vector3d.Cross(direction,Math.Abs(direction.Y)<.9?
                new Vector3d(0,1,0):new Vector3d(1,0,0));
            double bow=straight?0:.43*Math.Sqrt(length*length-distance*distance);
            down*=bow/down.Length;
            for(int i=0;i<=n;i++)
            {
                double t=(double)i/n;
                points[i]=previous[i]=axis*t+down*(4*t*(1-t));
                probes[i]=anchor+axis*t;
            }
            lastSpeed=speed;
        }
        else if(n!=count)
        {
            // Preserve motion across a change of resolution while reeling.
            Array.Copy(points,source,count+1);
            Array.Copy(previous,sourcePrevious,count+1);
            for(int i=0;i<=n;i++)
            {
                double u=(double)i*count/n;
                int j=Math.Min((int)u,count-1);
                double t=u-j;
                points[i]=source[j]*(1-t)+source[j+1]*t;
                previous[i]=sourcePrevious[j]*(1-t)+sourcePrevious[j+1]*t;
                probes[i]=anchor+points[i];
            }
        }
        count=n;
        lastAnchor=anchor;
        points[0]=previous[0]=default;
        points[n]=previous[n]=axis;
        if(!straight)
        {
            var change=(lastSpeed-speed)*dt+gravity*(dt*dt);
            var decay=Math.Exp(-1.7*dt);
            for(int i=1;i<n;i++)
            {
                var current=points[i];
                var delta=(current-previous[i])*decay+change;
                previous[i]=current;
                points[i]+=delta*Math.Min(1,.5/Math.Max(delta.Length,1e-9));
            }
            // Reverse order every pass to remove directional bias.
            for(int pass=0;pass<16;pass++)
            for(int j=0;j<n;j++)
            {
                int i=(pass&1)==0?j:n-1-j;
                var d=points[i+1]-points[i];
                double span=d.Length;
                if(span<1e-9)continue;
                var move=d*((span-rest)/span*(i==0 || i==n-1?1:.5));
                if(i!=0)points[i]+=move;
                if(i!=n-1)points[i+1]-=move;
            }
            // Sweep up to 16 nodes per tick, from the last probed position.
            if(sweep!=null)
            {
                int stride=(n+15)/16;
                phase=(phase+1)%stride;
                for(int i=1+phase;i<n;i+=stride)
                {
                    var target=anchor+points[i];
                    var hit=sweep(probes[i],target,radius);
                    if(hit.IsFinite && hit!=target)points[i]=previous[i]=hit-anchor;
                    probes[i]=anchor+points[i];
                }
            }
        }
        lastSpeed=speed;
        var world=new Vector3d[n+1];
        world[0]=anchor;
        for(int i=1;i<n;i++)world[i]=anchor+points[i];
        world[n]=end;
        return world;
    }
}
