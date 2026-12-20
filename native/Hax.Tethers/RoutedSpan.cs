namespace Hax.Tethers;

// Each leg has fixed end contacts. Redistribute slack by leg length as the
// line slides; keep every contact exact and stay within the drawing budget.
public sealed class RoutedSpan
{
    readonly List<CableSpan> legs=new();
    int count;
    public void Reset()=>count=0;
    public Vector3d[] Step(Vector3d[] path,Vector3d velocity,Vector3d gravity,
        double length,double radius,double dt,CableSpan.Sweep? sweep=null)
    {
        if(path.Length is <2 or >Strap.MaxBends+2)throw new ArgumentException("Invalid path");
        double distance=Strap.Distance(path);
        if(distance>=length-1e-5 || distance<1e-6){Reset();return HullRoute.Subdivide(path);}
        while(legs.Count<path.Length-1)legs.Add(new());
        if(count!=path.Length)foreach(var leg in legs)leg.Reset();
        count=path.Length;
        var result=new List<Vector3d>(CableSpan.MaxSegments+1){path[0]};
        int budget=CableSpan.MaxSegments-2*(count-1);
        for(int i=1;i<count;i++){
            double fraction=(path[i]-path[i-1]).Length/distance;
            int allocation=2+(int)Math.Floor(fraction*budget);
            var points=legs[i-1].Step(path[i-1],path[i],velocity,gravity,
                Math.Min(LooseEnd.Capacity,fraction*length),radius,dt,sweep,allocation);
            for(int j=1;j<points.Length;j++)result.Add(points[j]);
        }
        return result.ToArray();
    }
}
