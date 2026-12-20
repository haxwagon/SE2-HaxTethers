using Keen.VRage.Core;
using Keen.VRage.Core.Render;
using Keen.VRage.Core.Render.Data;
using Keen.VRage.Core.Render.Materials;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using Keen.VRage.Render.Contracts;
using Keen.VRage.Render.Data;
using Keen.VRage.Render.Data.VertexFormat;
using Keen.VRage.Render.EngineComponents;
using SE2Core;
using V=Keen.VRage.Library.Mathematics.Vector3D;

namespace HaxTethers.Game;

// One persistent root and one child per visible link. Models are shared among
// equal length links and never rebuilt for a camera or anchor movement.
internal sealed class CableRenderer : IDisposable
{
    const int Sides=10;
    static readonly Guid Yellow=new("d74fe97a-dbf1-4b0f-8e1b-90f6fa3b1b27");
    readonly Dictionary<int,RuntimeModel> models=new();
    readonly List<(ModelEntity Part,int Key)> parts=new();
    RootEntity root;
    V origin;
    int used;
    bool disabled;
    internal void Begin()=>used=0;
    internal void End()
    {
        for(int i=used;i<parts.Count;i++)
        {
            var (part,key)=parts[i];
            if(key==0)break;
            part.SetRenderFlagsState(RenderFlags.Visible,false);
            parts[i]=(part,0);
        }
    }

    internal bool Draw(V a,V b,double diameter)
    {
        if(disabled)return false;
        var delta=b-a;
        double distance=delta.Length();
        if(distance<.0001)return true;
        if(!double.IsFinite(distance) || distance>2)return false;
        try
        {
            var contracts=RenderEngineComponent.Instance.RenderContracts;
            if(!root.IsValid)
            {
                origin=a;
                root=contracts.CreateRootEntity("Hax tether",new WorldTransform(origin));
            }
            else if(used==0 && (a-origin).Length()>256)
            {
                origin=a;
                root.UpdateTransform(new WorldTransform(origin));
            }
            int cm=(int)Math.Ceiling(distance*100);
            int key=diameter>.05?cm+512:diameter>.01?cm+256:cm;
            if(!models.TryGetValue(key,out var model))
            {
                model=Create(contracts,(float)(diameter*.5),cm*.01f);
                models.Add(key,model);
            }
            var dir=delta*(1/distance);
            // Shortest rotation from +Z to the link direction.
            double scale=Math.Sqrt(2*(1+Math.Clamp(dir.Z,-1,1)));
            var q=scale<1e-5?new Quaternion(1,0,0,0):
                new Quaternion((float)(-dir.Y/scale),(float)(dir.X/scale),0,(float)(scale*.5));
            var pose=new RelativeTransform((Vector3)((a-origin)+delta*.5),q);
            if(used==parts.Count)
            {
                var part=contracts.CreateModelEntity("Hax cable",model,pose,root,
                    RenderFlags.Visible|RenderFlags.SkipFarPlaneCulling);
                parts.Add((part,key));
            }
            else
            {
                var (part,old)=parts[used];
                if(old!=key)part.UpdateModel(model);
                part.UpdateTransform(pose);
                if(old==0)part.SetRenderFlagsState(RenderFlags.Visible,true);
                parts[used]=(part,key);
            }
            used++;
            return true;
        }
        catch(Exception e)
        {
            disabled=true;
            Log.Write("Cable material unavailable, using line fallback: "+e);
            return false;
        }
    }

    static RuntimeModel Create(RenderContracts contracts,float radius,float length)
    {
        if(!DefinitionManager.Instance.TryGetDefinition<MaterialDefinition>(Yellow,out var material))
            throw new InvalidOperationException("Missing PaintedMetalYellow");
        // Small overlaps keep the joints closed when links bend.
        float half=length*.5f+radius*.65f;
        const int vertices=(Sides+1)*2, indices=Sides*6;
        var mesh=new RuntimeMeshData<VertexFormatPositionUV0Packed,VertexFormatNormalTangentPacked,VertexFormatNull>(
            "Hax cable",vertices,indices,vertices);
        try
        {
            // The constructor reserves capacity. Indexed writes require live elements.
            mesh.VertexStream0.SetCount(vertices);
            mesh.VertexStream1.SetCount(vertices);
            mesh.Indices.SetCount(indices);
            mesh.SubParts.SetCount(1);
            mesh.AABB=new BoundingBox(new Vector3(-radius,-radius,-half),new Vector3(radius,radius,half));
            for(int i=0;i<=Sides;i++)
            {
                float angle=MathF.Tau*i/Sides;
                var n=new Vector3(MathF.Cos(angle),MathF.Sin(angle),0);
                var tangent=new Vector4(-n.Y,n.X,0,1);
                int a=i*2;
                for(int j=0;j<2;j++)
                {
                    var p=n*radius+new Vector3(0,0,j==0?-half:half);
                    mesh.VertexStream0[a+j]=new(p,new Vector2((float)i/Sides,j*length));
                    mesh.VertexStream1[a+j]=new(n,tangent);
                }
                if(i==Sides)break;
                int k=i*6;
                mesh.Indices[k]=a;mesh.Indices[k+1]=a+1;mesh.Indices[k+2]=a+2;
                mesh.Indices[k+3]=a+2;mesh.Indices[k+4]=a+1;mesh.Indices[k+5]=a+3;
            }
            mesh.SubParts[0]=new IRuntimeMeshData.SubPart{Name=StringId.Get("Cable"),IndexStart=0,
                IndicesCount=indices,Material=material,CullingCone=BackfaceCullingCone.CullNone};
            return contracts.CreateRuntimeModel(mesh,RenderRuntimeDataType.Unknown);
        }
        catch{mesh.Dispose();throw;}
    }

    public void Dispose()
    {
        foreach(var (part,_) in parts)part.Dispose();
        parts.Clear();
        if(root.IsValid)root.Dispose();
        root=default;
        foreach(var model in models.Values)model.Dispose();
        models.Clear();
    }
}
