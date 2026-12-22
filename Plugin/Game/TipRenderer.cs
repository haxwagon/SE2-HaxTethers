using Keen.VRage.Render.Materials.Templates;
using Keen.VRage.Multiplayer.Replications.InProcess;
using Keen.VRage.Library.Utils;
using Hax.Tethers;
using Keen.Game2.Client.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Model;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Extensions;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Render.Contracts;
using Keen.VRage.Render.Data;
using Keen.VRage.Render.EngineComponents;
using V=Keen.VRage.Library.Mathematics.Vector3D;

namespace HaxTethers.Game;

// Parked fittings are rigid children of the grid. Submit nothing per frame
// until the tip, block pose or hover state changes.
internal sealed partial class Instruments
{
    sealed class FittingModel : IDisposable
    {
        RootEntity root;
        ModelEntity part;
        RelativeTransform pose;
        MeshEffectHandle? highlight;
        int asset=-1;
        ColorHSV? paint;
        internal bool Used;
        internal V Side;
        internal object? Source;
        internal void Show(RootEntity parent,RelativeTransform transform,int index,bool lit,ColorHSV? color)
        {
            Used=true;
            var contracts=RenderEngineComponent.Instance.RenderContracts;
            if(!parent.IsValid){Dispose();return;}
            if(asset!=index || !part.IsValid || !root.Id.Equals(parent.Id))
            {
                Dispose();
                var handle=new ResourceHandle<ModelAsset>(TipAssets.Models[index]);
                if(!handle.TryGetFileHandle(out _))return;
                root=parent;
                part=contracts.CreateModelEntity("Hax winch tip",handle,transform,root,
                    RenderFlags.Visible|RenderFlags.ThirdPersonCharacter);
                asset=index;
            }
            else if(!pose.Equals(in transform))part.UpdateTransform(transform);
            if(!Nullable.Equals(color,paint)){
                ColoringCustomData? data=color is {} hsv?new ColoringCustomData{PrimaryColoringHSV=hsv}:null;
                part.SetEntityCustomData(data);
                paint=color;
            }
            pose=transform;
            if(lit && highlight==null)
                highlight=contracts.GetMeshEffectSystem().CreateHighlight(part,new HighlightProperties(new ColorSRGB(100,225,255),0),null);
            if(!lit && highlight!=null){highlight.Value.Dispose();highlight=null;}
        }
        public void Dispose()
        {
            highlight?.Dispose();highlight=null;
            if(part.IsValid)part.Dispose();
            part=default;paint=null;asset=-1;root=default;
        }
        internal bool OnGrid(GridRenderComponent grid)=>root.IsValid && root.Id.Equals(grid.RenderRootEntity.Id);
    }
    readonly Dictionary<CubeBlockComponent,FittingModel> stowed=new();
    readonly List<FittingModel> moving=new();
    int shown;
    RootEntity tipRoot;
    V tipOrigin;
    internal static Winch.Display? Match(CubeBlockComponent block,Winch.Display[] snapshot,V mouth,bool destination=false)
    {
        if(snapshot.Length==0)return null;
        var pairs=Winch.Current?.Client.SessionComponents.Components.OfType<IInProcessReplicationPairingProvider>().FirstOrDefault();
        Entity? source;
        try{source=pairs?.GetPairedObject(block.Entity);}
        catch(NoMatchingLocalPairingException){source=null;}
        return source!=null?snapshot.FirstOrDefault(l=>ReferenceEquals(destination?l.Destination:l.Source,source)):
            snapshot.FirstOrDefault(l=>(destination?l.B:l.A) is {} a && (a-mouth).Length()<.12);
    }
    void UpdateTips(WorldTransform view)
    {
        UpdateMounts();
        foreach(var item in stowed.Values)item.Used=false;
        foreach(var block in parked)
        {
            if(!Valid(block) || block.BuildProgress<1 || Winch.Identify(block) is not {} hardware)continue;
            var mouth=Local(block.Data.GetWorldTransform(),hardware.Offset);
            var match=Match(block,lines,mouth);
            if(match!=null && match.Mode!=HookMode.Stowed)continue;
            var grid=block.Grid.Entity.TryGet<GridRenderComponent>();
            if(grid==null)continue;
            if(!stowed.TryGetValue(block,out var item))stowed.Add(block,item=new());
            int index=9*(int)(match?.Tip??RopeTip.Hook)+(hardware.Size.Diameter>.05?6:hardware.Size.Diameter>.01?3:0);
            item.Show(grid.RenderRootEntity,mounts.TryGetValue(block,out var swivel)?swivel.LeadPose:block.Data.Get<RelativeTransform>(),index,
                glow is {} p && (Winch.Parked(block,hardware)-p).Length()<.02,block.Color);
        }
        foreach(var pair in stowed.Where(p=>!p.Value.Used).ToArray()){
            pair.Value.Dispose();stowed.Remove(pair.Key);
        }
        shown=0;
        foreach(var line in lines)
        {
            if(line.Mode==HookMode.Stowed || line.B is not {} end || line.A is not {} start ||
                (end-view.Position).Length()>100)continue;
            if(!tipRoot.IsValid){
                tipOrigin=end;
                tipRoot=RenderEngineComponent.Instance.RenderContracts.CreateRootEntity("Hax tips",new WorldTransform(end));
            }
            else if(shown==0 && (tipOrigin-end).Length()>256){tipOrigin=end;tipRoot.UpdateTransform(new WorldTransform(end));}
            var axis=line.Axis??(line.Path is {Length:>1} path?end-Point(path[^2]):end-start);
            if(axis.Length()<.001)axis=V.UnitZ;
            axis*=1/axis.Length();
            if(shown==moving.Count)moving.Add(new());
            var fitting=moving[shown++];
            var side=ReferenceEquals(fitting.Source,line.Source)?fitting.Side-axis*V.Dot(axis,fitting.Side):V.Zero;
            if(side.Length()<.01)side=V.Cross(axis,Math.Abs(axis.Y)<.95?V.UnitY:V.UnitX);
            if(line.Mode==HookMode.Held && line.Axis==null){
                var across=WorldTransform.TransformDirection(V.UnitX,view);
                axis=across;side=WorldTransform.TransformDirection(V.UnitY,view);
            }
            side*=1/side.Length();
            fitting.Side=side;fitting.Source=line.Source;
            var normal=V.Cross(axis,side);
            var x=side*Math.Cos(line.Roll)+normal*Math.Sin(line.Roll);
            var y=V.Cross(axis,x);
            var q=System.Numerics.Quaternion.CreateFromRotationMatrix(new System.Numerics.Matrix4x4(
                (float)x.X,(float)x.Y,(float)x.Z,0,(float)y.X,(float)y.Y,(float)y.Z,0,
                (float)axis.X,(float)axis.Y,(float)axis.Z,0,0,0,0,1));
            var pose=new RelativeTransform((Vector3)(end-tipOrigin),new Quaternion(q.X,q.Y,q.Z,q.W));
            int index=(int)line.Tip*9+(line.Diameter>.05?6:line.Diameter>.01?3:0)+(line.Mode==HookMode.Attached?2:1);
            fitting.Show(tipRoot,pose,index,glow is {} p && (p-end).Length()<.02,line.Paint);
        }
        while(moving.Count>shown){moving[^1].Dispose();moving.RemoveAt(moving.Count-1);}
    }
    void DisposeTips()
    {
        foreach(var item in stowed.Values)item.Dispose();
        stowed.Clear();
        foreach(var mount in mounts.Values)mount.Release(!Leaving && !Session.IsUnloading);
        mounts.Clear();
        foreach(var item in moving)item.Dispose();
        moving.Clear();
        if(tipRoot.IsValid)tipRoot.Dispose();
        tipRoot=default;
    }
}
