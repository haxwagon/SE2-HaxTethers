namespace Hax.Tethers;

/// <summary>Prototype tuning in metres, N/m, N·s/m and N.</summary>
public sealed record LineSpec
{
    public static readonly LineSpec Light = new(.008,1_000);
    public static readonly LineSpec Heavy = new(.024,10_000);
    public static readonly LineSpec Industrial = new(.080,100_000);
    public double RatedKg { get; }
    public double WorkingLoad=>RatedKg*9.81;
    public double StallLoad=>1.5*WorkingLoad;
    public double Diameter { get; }
    public double Spring=>WorkingLoad;
    public double Damping=>WorkingLoad*.4;
    public double BreakLoad=>5*WorkingLoad;
    // For a very small load the explicit spring can reverse the relative
    // velocity several times in one tick. Bound its gain using both masses.
    public double StableForce(double force,double dt,double inverseMass)
    {
        if(!double.IsFinite(inverseMass) || inverseMass<0)throw new ArgumentOutOfRangeException(nameof(inverseMass));
        return force/Math.Max(1,inverseMass*dt*(Damping+Spring*dt));
    }
    private LineSpec(double diameter,double kg)=>(Diameter,RatedKg)=(diameter,kg);
}
