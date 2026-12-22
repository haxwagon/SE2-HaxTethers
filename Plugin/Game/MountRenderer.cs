using Hax.Tethers;
using Keen.Game2.Client.WorldObjects.CubeBlocks.Render;
using Keen.Game2.Client.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Model;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Extensions;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using Keen.VRage.Render.Contracts;
using Keen.VRage.Render.Data;
using Keen.VRage.Render.EngineComponents;
using SE2Core;
using Keen.VRage.Render.Materials.Templates;
using Vec=Hax.Tethers.Vector3d;

namespace HaxTethers.Game;

internal sealed partial class Instruments
{
    // Use one transform implementation for the visible fitting and the rope anchor.
    static RelativeTransform LocalPart(MountMotion rig,MountPose pose,int index)
    {
        var origin=rig.Transform(default,pose,index);
        var x=rig.Transform(new(1,0,0),pose,index)-origin;
        var y=rig.Transform(new(0,1,0),pose,index)-origin;
        var z=rig.Transform(new(0,0,1),pose,index)-origin;
        var q=System.Numerics.Quaternion.CreateFromRotationMatrix(new System.Numerics.Matrix4x4(
            (float)x.X,(float)x.Y,(float)x.Z,0,(float)y.X,(float)y.Y,(float)y.Z,0,
            (float)z.X,(float)z.Y,(float)z.Z,0,0,0,0,1));
        return new(new Vector3((float)origin.X,(float)origin.Y,(float)origin.Z),new Quaternion(q.X,q.Y,q.Z,q.W));
    }

    sealed class MovingMount(CubeBlockComponent block,Winch.Head head)
    {
        internal readonly MountMotion Rig=new(head.Kind,head.Size);
        internal bool Used;
        internal MountPose Pose;
        internal RelativeTransform LeadPose;
        internal RootEntity Root;
        BlockModelRenderer? owner;
        RenderId ownerId;
        ResourceHandle<ModelAsset> original;
        readonly List<ModelEntity> parts=new();
        RelativeTransform last;
        ColorHSV? paint;
        internal bool Show(Winch.Head state)
        {
            var component=block.Entity.TryGet<BlockRenderComponent>();
            if(component==null || Hooks.MountRenderer?.GetValue(component) is not BlockModelRenderer renderer ||
               !renderer.FullRenderModel.IsValid || renderer.DamagedRenderModel.IsValid ||
               block.Grid.Entity.TryGet<GridRenderComponent>() is not {} grid || !grid.RenderRootEntity.IsValid)return false;
            var model=renderer.FullRenderModel;
            var root=grid.RenderRootEntity;
            if(owner!=null && (owner!=renderer || !ownerId.Equals(model.Id) || !Root.Id.Equals(root.Id)))Release(true);
            var parent=block.Data.Get<RelativeTransform>();
            if(owner==null){
                if(!MountAssets.Models.TryGetValue(block.Definition.Guid,out var ids))return false;
                var handles=ids.Select(id=>new ResourceHandle<ModelAsset>(id)).ToArray();
                if(handles.Any(h=>!h.TryGetFileHandle(out _)))return false;
                Root=root;
                original=renderer.CurrentFullModelHandle;
                owner=renderer;ownerId=model.Id;
                var contracts=RenderEngineComponent.Instance.RenderContracts;
                for(int i=1;i<ids.Length;i++)
                    parts.Add(contracts.CreateModelEntity("Hax swivel",handles[i],parent*LocalPart(Rig,state.Pose,i),Root,
                        RenderFlags.Visible|RenderFlags.IsBlockGrid|RenderFlags.ThirdPersonCharacter));
                model.UpdateModel(handles[0]);
                renderer.OnFullModelCreated?.Invoke(model);
            }else if(Pose!=state.Pose || !last.Equals(in parent)){
                for(int i=0;i<parts.Count;i++)parts[i].UpdateTransform(parent*LocalPart(Rig,state.Pose,i+1));
            }
            if(!Nullable.Equals(paint,block.Color)){
                paint=block.Color;
                ColoringCustomData? color=paint is {} hsv?new ColoringCustomData{PrimaryColoringHSV=hsv}:null;
                foreach(var part in parts)part.SetEntityCustomData(color);
            }
            Pose=state.Pose;last=parent;
            LeadPose=parent*LocalPart(Rig,Pose,2);
            return true;
        }
        internal void Release(bool restore)
        {
            foreach(var part in parts)if(part.IsValid)part.Dispose();
            parts.Clear();paint=null;
            var old=owner;owner=null;Root=default;
            if(restore && old!=null && old.FullRenderModel is {IsValid:true} model && model.Id.Equals(ownerId)){
                model.UpdateModel(original);
                old.OnFullModelCreated?.Invoke(model);
            }
        }
    }
    readonly Dictionary<CubeBlockComponent,MovingMount> mounts=new();
    void UpdateMounts()
    {
        foreach(var mount in mounts.Values)mount.Used=false;
        if(link!=null)
        foreach(var head in link.Heads){
            if(!ReferenceEquals(head.Client.Scene,Session.Scene) || !Session.Scene.IsEntityAlive(head.Client.DEntity) ||
               head.Client.TryGet<CubeBlockComponent>() is not {} block || !Valid(block) || block.BuildProgress<1)continue;
            if(!mounts.TryGetValue(block,out var mount))mounts.Add(block,mount=new(block,head));
            try{mount.Used=mount.Show(head);}
            catch(Exception e){Log.Write("Mount display failed: "+e.Message);}
        }
        foreach(var item in mounts.Where(i=>!i.Value.Used).ToArray()){
            mounts.Remove(item.Key);
            item.Value.Release(true);
        }
    }
    internal void ReleaseRender(GridRenderComponent? grid,BlockRenderComponent? block)
    {
        if(stowed.Count>0)foreach(var item in stowed.ToArray()){
            if(grid!=null?!item.Value.OnGrid(grid):!ReferenceEquals(item.Key.Entity,block?.Entity))continue;
            stowed.Remove(item.Key);
            item.Value.Dispose();
        }
        if(mounts.Count>0)foreach(var item in mounts.ToArray()){
            if(grid!=null?!item.Value.Root.Id.Equals(grid.RenderRootEntity.Id):!ReferenceEquals(item.Key.Entity,block?.Entity))continue;
            mounts.Remove(item.Key);
            item.Value.Release(false);
        }
    }
}
