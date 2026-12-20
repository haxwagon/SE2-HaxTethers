namespace Hax.Tethers;

// Follow the side chosen by the person carrying the line, or the leading
// face of a hull moving into the line. Retain each pair in hull coordinates.
public static class HullRoute
{
    public delegate bool Blocked(Vector3d a,Vector3d b);
    public static bool Wrap(Vector3d a,Vector3d b,Vector3d entry,Vector3d exit,
        Vector3d preferred,double radius,Blocked blocked,out Vector3d first,out Vector3d last)
    {
        first=last=default;
        var chord=b-a;
        if(chord.Length<.02)return false;
        var axis=chord*(1/chord.Length);
        preferred-=axis*Vector3d.Dot(axis,preferred);
        if(preferred.Length<.001)
            preferred=Vector3d.Cross(axis,Math.Abs(axis.Z)<.9?new(0,0,1):new(0,1,0));
        preferred*=1/preferred.Length;
        var across=Vector3d.Cross(axis,preferred);
        double pad=radius+.012;
        double start=Math.Clamp(Vector3d.Dot(entry-a,axis)-pad,.001,chord.Length-.002);
        double end=Math.Clamp(Vector3d.Dot(exit-a,axis)+pad,start+.0001,chord.Length-.001);
        var left=a+axis*start;
        var right=a+axis*end;
        bool Clear(Vector3d shift)=>!blocked(left+shift,right+shift) &&
            !blocked(a,left+shift) && !blocked(right+shift,b);
        foreach(var direction in new[]{preferred,-preferred,across,-across})
        {
            double low=0,high=Math.Max(.04,2*pad);
            while(high<=100 && !Clear(direction*high)){low=high;high*=2;}
            if(high>100)continue;
            for(int i=0;i<12 && high-low>.002;i++){
                double m=(low+high)*.5;
                if(Clear(direction*m))high=m;else low=m;
            }
            var offset=direction*(high+pad);
            if(!Clear(offset))continue;
            first=left+offset;
            last=right+offset;
            return true;
        }
        return false;
    }

    public static Vector3d[] Subdivide(Vector3d[] path)
    {
        int budget=CableSpan.MaxSegments;
        double span=Strap.Distance(path);
        var samples=new List<Vector3d>(budget+1){path[0]};
        for(int i=1;i<path.Length;i++){
            var d=path[i]-path[i-1];
            int n=Math.Clamp((int)Math.Ceiling(d.Length/Math.Max(.42,span/(CableSpan.MaxSegments-path.Length))),1,
                budget-(path.Length-1-i));
            for(int j=1;j<n;j++)samples.Add(path[i-1]+d*((double)j/n));
            samples.Add(path[i]);
            budget-=n;
        }
        return samples.ToArray();
    }
}
