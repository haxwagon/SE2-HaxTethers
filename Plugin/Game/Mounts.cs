using System.Runtime.CompilerServices;
using Hax.Tethers;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.GameSystems.Queries;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Multiplayer.Replications.InProcess;
using Keen.VRage.Physics;
using Keen.VRage.Physics.Queries;
using Vec=Hax.Tethers.Vector3d;

namespace HaxTethers.Game;

internal sealed partial class Winch
{
    internal sealed record Head(Entity Client,MountKind Kind,LineSpec Size,MountPose Pose);
    sealed class Bearing(CubeBlockComponent block,Hardware part)
    {
        internal readonly CubeBlockComponent Block=block;
        internal readonly Hardware Part=part;
        internal readonly MountMotion Motion=new(part.Kind,part.Size);
        internal Entity? Client;
        internal long Retry;
        internal Vec Offset=>Motion.Transform(V(Part.Offset),Motion.Pose);
    }
    // The server owns motion. Only publish immutable local poses. A block keeps
    // its last orientation when unhooked or when another drum becomes active.
    static readonly ConditionalWeakTable<CubeBlockComponent,Bearing> bearings=new();
    static Bearing BearingFor(CubeBlockComponent b,Hardware p)=>bearings.GetValue(b,k=>new(k,p));
    internal static Head? ClientHead(CubeBlockComponent block)=>
        Current?.Heads.FirstOrDefault(h=>ReferenceEquals(h.Client,block.Entity));
    static void PublishHeads(Link link,long now)
    {
        if(link.ActiveHeads.Count==0)return;
        var list=new List<Head>();
        foreach(var block in link.ActiveHeads.ToArray()){
            if(!Instruments.Valid(link.Server,block) || block.BuildProgress<1 ||
               !bearings.TryGetValue(block,out var b)){
                link.ActiveHeads.Remove(block);bearings.Remove(block);continue;
            }
            // Client models can be re-created while their server block survives.
            if(now>=b.Retry){
                b.Retry=now+(b.Client==null?500:2000);
                try{
                    var pairs=link.Server.SessionComponents.Components.OfType<IInProcessReplicationPairingProvider>().FirstOrDefault();
                    b.Client=pairs?.GetPairedObject(block.Entity);
                }catch(NoMatchingLocalPairingException){b.Client=null;b.Retry=now+500;}
            }
            if(b.Client!=null)list.Add(new(b.Client,b.Part.Kind,b.Part.Size,b.Motion.Pose));
        }
        link.Heads=list.ToArray();
    }
    static Vector3D Lead(End end)=>WorldTransform.TransformDirection(
        D(end.Rig!.Direction(end.Rig.Pose)),end.Block.Data.GetWorldTransform());
    static void RotateDrum(Link link,End end,double change)
    {
        if(Math.Abs(change)<1e-9)return;
        end.Rig!.Spin(change);
        link.ActiveHeads.Add(end.Block);
    }
    bool ClearArc(Link link,CubeBlockComponent block,MountMotion rig,MountPose next)
    {
        if(space==null)return false;
        var transform=block.Data.GetWorldTransform();
        bool SweepPoint(Vec local,int part)
        {
            var a=WorldTransform.Transform(D(rig.Transform(local,rig.Pose,part)),transform);
            var b=WorldTransform.Transform(D(rig.Transform(local,next,part)),transform);
            if((b-a).Length()<.000001)return true;
            using var hits=Keen.VRage.Library.Memory.Buffer.Inline4<SweepQueryHit>("Hax bearing sweep");
            using var ray=RayCastArgs.CreateFromTo(a,b);
            space.CastRay(hits,in ray,CollisionPreset.Default);
            foreach(var hit in hits){
                var entity=HitEntity(link,hit);
                if(entity==block.Entity || BlockAt(entity,hit)==block)continue;
                return false;
            }
            return true;
        }
        var span=rig.Width;
        var extent=rig.Kind==MountKind.TowPoint?.38:rig.Kind==MountKind.Winch?.09:.15;
        var nose=rig.Trunnion+rig.Forward*(span*extent);
        if(!SweepPoint(nose,2))return false;
        for(int sign=-1;sign<=1;sign+=2){
            if(!SweepPoint(nose+rig.Axle*(sign*span*.13),2))return false;
            var cheek=(rig.Kind==MountKind.Winch?rig.Rotor:rig.Trunnion)+rig.Axle*(sign*span*.38);
            if(!SweepPoint(cheek,1))return false;
        }
        return true;
    }
    Vec Align(Link link,End end,Vec neighbor,bool taut,double seconds)
    {
        if(end.Rig is not {} rig)return default;
        var before=V(end.Point);
        var frame=end.Block.Data.GetWorldTransform();
        var local=V(WorldTransform.TransformInv(D(neighbor),frame));
        var centre=rig.Foot+rig.Up*Vec.Dot(rig.Trunnion-rig.Foot,rig.Up);
        if(!rig.Aim(local-centre,taut,seconds,next=>ClearArc(link,end.Block,rig,next)))return default;
        link.ActiveHeads.Add(end.Block);
        return V(end.Point)-before;
    }
    static readonly Dictionary<Guid,LineSpec> Guides=new(){
        [new("7b983a0a-2281-8332-9c0f-6ca374a65f12")]=LineSpec.Light,
        [new("14eee215-7c3a-82ed-b366-f30645b76795")]=LineSpec.Heavy,
        [new("36526837-9d8c-5f52-af0d-426408ada4fb")]=LineSpec.Industrial
    };
    internal static bool IsGuide(CubeBlockComponent? block)=>block!=null && Guides.ContainsKey(block.Definition.Guid);
    void Thread(Link link,Pick pick)
    {
        if(!InHand || drum==null || ground!=null)return;
        var block=Instruments.Aim(link.Server,pick.View,out var incomplete,3);
        if(block==null || incomplete || !Instruments.Valid(link.Server,block) ||
           !Guides.TryGetValue(block.Definition.Guid,out var size) || size!=drum.Part.Size)return;
        var existing=route.FindIndex(c=>c.Guide && c.Block==block);
        if(existing>=0){route.RemoveAt(existing);Note("Guide released");return;}
        if(route.Count>=Strap.MaxBends || link.Lines.Any(w=>w.route.Any(c=>c.Guide && c.Block==block)))return;
        var pivot=new MountMotion(MountKind.Guide,size).Trunnion;
        var corner=new Corner(block,block.Grid,pivot,true);
        Contact(link,corner); // Verify owner, finished construction and physics.
        var path=new List<Vec>{V(drum.Point)};
        path.AddRange(route.Where(c=>c.Guide).Select(c=>c.Point));
        path.Add(corner.Point);path.Add(V(drum.Point)+loose.Offset);
        if(Strap.Distance(path)>Math.Max(loose.Length,Drive.Maximum))return;
        route.RemoveAll(c=>!c.Guide);
        route.Add(corner);
        BearingFor(block,new(MountKind.Guide,size,D(pivot)));
        Note("Line through guide");
    }
    void AlignGuides(Link link,Vec[] nodes,bool taut,double seconds)
    {
        for(int i=0;i<route.Count;i++){
            var c=route[i];
            if(!c.Guide || c.Block==null || !bearings.TryGetValue(c.Block,out var b))continue;
            var tangent=MountMotion.GuideTangent(nodes[i]-nodes[i+1],nodes[i+2]-nodes[i+1]);
            var local=WorldTransform.TransformDirectionInv(D(tangent),c.Block.Data.GetWorldTransform());
            if(b.Motion.Aim(V(local),taut,seconds,next=>ClearArc(link,c.Block,b.Motion,next)))
                link.ActiveHeads.Add(c.Block);
        }
    }
}
