using Keen.VRage.Core;
using Keen.VRage.Library.Mathematics;
using N=System.Numerics.Vector3;
using Mat=System.Numerics.Matrix4x4;

namespace HaxTethers.Game;

internal sealed partial class Instruments
{
    static readonly string[] Models=["TowPoint8","TowPoint24","Guide8","Guide24","Winch8","Winch24","TowPoint80","Guide80","Winch80"];
    InspectionModel? model;
    int modelIndex=-1;
    WorldTransform? pinned;

    void NextModel(int direction)
    {
        modelIndex=((modelIndex<0 && direction<0?0:modelIndex)+direction+Models.Length)%Models.Length;
        pinned=null;model=null;
        try
        {
            model=new InspectionModel(Models[modelIndex]);
            Notice($"Visual test · {Models[modelIndex]}");
        }
        catch(InvalidDataException e){Notice($"Model unavailable · {e.Message}");}
    }

    void DrawModel(WorldTransform camera)
    {
        if(model==null)return;
        var pose=pinned??camera;
        double distance=modelIndex>=6?3.2:modelIndex%2==0?1.05:1.6;
        var origin=Local(pose,new(0,0,-distance));
        var axisX=Local(pose,new(1,0,0))-pose.Position;
        var axisY=Local(pose,new(0,1,0))-pose.Position;
        var axisZ=Local(pose,new(0,0,1))-pose.Position;
        Vector3D At(N p)=>origin+axisX*p.X+axisY*p.Y+axisZ*p.Z;
        var orient=Mat.CreateRotationZ(.31f)*Mat.CreateRotationX(-1.06f);
        var frame=model.Frame;
        if((camera.Position-origin).Length()<40)
        {
            foreach(var part in model.Parts)
            {
                var m=InspectionModel.Transform(part,frame)*orient;
                foreach(ref readonly var face in part.Faces.AsSpan())
                {
                    var a=At(N.Transform(face.A,m));
                    var b=At(N.Transform(face.B,m));
                    var c=At(N.Transform(face.C,m));
                    // Some source panels are single-sided. Wind each toward the viewer.
                    if(Vector3D.Dot(Vector3D.Cross(b-a,c-a),camera.Position-a)<0)(b,c)=(c,b);
                    mesh!.AddTriangle(a,b,c,new ColorSRGB(face.R,face.G,face.BColor),true);
                }
            }

        }
        var action=model.Playing?"O  Pause":"O  Play";
        mesh!.AddText(Local(camera,new(0,.39,-1)),
            $"{Models[modelIndex]}   ·   Visual only   ·   Left Alt + B  Next    P  {(pinned.HasValue?"Unpin":"Pin")}    {action}    X  Close",
            Cyan,.59f);
    }
}
