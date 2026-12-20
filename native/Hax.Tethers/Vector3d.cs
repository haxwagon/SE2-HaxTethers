namespace Hax.Tethers;

public readonly record struct Vector3d(double X, double Y, double Z)
{
    public bool IsFinite => double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Z);
    public double Length => Math.Sqrt(Dot(this, this));

    public static double Dot(Vector3d a, Vector3d b) => a.X*b.X + a.Y*b.Y + a.Z*b.Z;
    public static Vector3d Cross(Vector3d a, Vector3d b) =>
        new(a.Y*b.Z - a.Z*b.Y, a.Z*b.X - a.X*b.Z, a.X*b.Y - a.Y*b.X);
    public static Vector3d operator +(Vector3d a, Vector3d b) => new(a.X+b.X, a.Y+b.Y, a.Z+b.Z);
    public static Vector3d operator -(Vector3d a, Vector3d b) => new(a.X-b.X, a.Y-b.Y, a.Z-b.Z);
    public static Vector3d operator -(Vector3d a) => new(-a.X, -a.Y, -a.Z);
    public static Vector3d operator *(Vector3d a, double scale) => new(a.X*scale, a.Y*scale, a.Z*scale);
}
