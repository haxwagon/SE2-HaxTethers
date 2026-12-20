namespace Hax.Tethers;

/// <summary>Mount axes +Z out of hull, -Y neutral, +X right. Angles in radians.</summary>
public readonly record struct Swivel(double Azimuth, double Elevation)
{
    // Keep azimuth continuous across the 180-degree seam, including multiple revolutions.
    // At the pole any heading is valid, so keep the last one. Slack keeps both axes parked.
    public Swivel Aim(Vector3d localPull)
    {
        if (!localPull.IsFinite || !double.IsFinite(localPull.Length))
            throw new ArgumentException("Invalid local direction.");
        if (localPull.Length == 0) return this;
        double horizontal = Math.Sqrt(localPull.X*localPull.X + localPull.Y*localPull.Y);
        double turn = horizontal <= 1e-10*localPull.Length ? 0 :
            Math.IEEERemainder(Math.Atan2(localPull.X, -localPull.Y) - Azimuth, Math.Tau);
        return new(Azimuth + turn, Math.Atan2(localPull.Z, horizontal));
    }
}
