using System.Runtime.CompilerServices;
using Hax.Tethers;
using Keen.Game2.Simulation;
using Keen.Game2.Simulation.GameSystems.Identities;
using Keen.Game2.Simulation.GameSystems.Permissions;
using Keen.Game2.Simulation.GameSystems.RangedAffectGenerators.Gravity;
using Keen.Game2.Simulation.Utils;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Physicss;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.GameSystems.GameTimes;
using Keen.VRage.Core.Game.GameSystems.Gravity;
using Keen.VRage.Core.Game.GameSystems.Queries;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Core.Game.Utils;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.Scenes;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Multiplayer;
using Keen.VRage.Multiplayer.SecureIds;
using Keen.VRage.Physics.Components;
using Keen.VRage.Physics;
using Keen.VRage.Physics.Queries;
using Keen.VRage.Physics.Data;
using Keen.VRage.Voxels.Components;
using SE2Core;
using Vec=Hax.Tethers.Vector3d;

namespace HaxTethers.Game;

internal sealed partial class Winch
{
    static TipControl Settings(CubeBlockComponent block)=>limits.GetValue(block,_=>new()).Tips;
    internal static (RopeTip Tip,bool Auto) Options(CubeBlockComponent block)
    {
        var control=Settings(block);
        return (control.Tip,control.AutoLock);
    }
    internal static bool Configure(Link link,CubeBlockComponent block,double min,double max,double goal)
    {
        if(!Live(link) || !Instruments.Valid(link.Server,block) || Identify(block) is not {Kind:MountKind.Winch} part)return false;
        try{
            Resolve(link.Server,block,part);
            Motor(block).Configure(min,max,goal);
            return true;
        }catch(InvalidOperationException){return false;}
    }
    internal static bool Run(Link link,CubeBlockComponent block,DrumAction action,object? tool=null)
    {
        if(!Live(link) || !link.Server.Scene.IsCurrentThreadDCS() || !Instruments.Valid(link.Server,block) ||
            Identify(block) is not {Kind:MountKind.Winch} part)return false;
        var tips=Settings(block);
        if(action is DrumAction.AutoLock or DrumAction.AutoOn or DrumAction.AutoOff or DrumAction.Lock or DrumAction.Unlock &&
           tips.Tip!=RopeTip.Magnetic)return false;
        try{
            var w=link.Lines.Find(l=>l.drum?.Block==block);
            if(w==null){
                var end=Resolve(link.Server,block,part);
                w=new Winch{drum=end,tips=tips};link.Lines.Add(w);
            }else Verify(link.Server,w.drum!);
            var motor=w.Drive;
            if(action==DrumAction.Stop){motor.Stop();return true;}
            if(w.tips.Drilling || w.InHand)return false;
            switch(action){
                case DrumAction.AutoLock:tips.ToggleAuto();return true;
                case DrumAction.AutoOn:case DrumAction.AutoOff:
                    if(tips.AutoLock!=(action==DrumAction.AutoOn))tips.ToggleAuto();
                    return true;
                case DrumAction.Lock:
                    if(w.Attached || w.loose.Mode!=HookMode.Loose)return false;
                    w.lockRequested=true;return true;
                case DrumAction.Unlock:
                    if(!w.Attached)return false;
                    w.Drop(link);return true;
                case DrumAction.ReelIn:case DrumAction.ReelOut:case DrumAction.GoTo:
                    w.toolOwner=tool;
                    w.toolDirection=action;
                    motor.Start(action,w.Length,tool!=null);
                    return true;
                default:return false;
            }
        }catch(InvalidOperationException){return false;}
    }
    object? toolOwner;
    DrumAction toolDirection;
    internal static void EndTool(Link link,object tool,DrumAction action)
    {
        foreach(var w in link.Lines)
            if(w.drum!=null && ReferenceEquals(tool,w.toolOwner) && w.toolDirection==action && w.Drive.Momentary)
                w.Drive.Stop();
    }
    internal static bool ChooseTip(Link link,CubeBlockComponent block,RopeTip tip)
    {
        if(!SelectDrum(link.Server,block))return false;
        var w=link.Controller;
        if(!w.tips.Choose(tip,w.Attached?HookMode.Attached:w.loose.Mode))return false;
        w.Drive.Stop();return true;
    }
    bool lockRequested;
    Vector3D magnetNormal;
    sealed class Terrain(VoxelStorageComponentBase rock,Vector3D point,Vector3D normal)
    {
        readonly Vector3D local=WorldTransform.TransformInv(point,rock.Data.GetWorldTransform());
        readonly Vector3D inward=WorldTransform.TransformDirectionInv(normal,rock.Data.GetWorldTransform());
        public readonly VoxelStorageComponentBase Rock=rock;
        public Vector3D Point=>WorldTransform.Transform(local,Rock.Data.GetWorldTransform());
        public Vector3D Normal=>WorldTransform.TransformDirection(inward,Rock.Data.GetWorldTransform());
    }
    Terrain? ground;
    double nextProbe;
    double Scale=>ModelScale(drum!.Part.Size.Diameter);
    Vector3D DrillPoint()=>ground!.Point+ground.Normal*((.164-.135*tips.Depth)*Scale);

    static Entity? HitEntity(Link link,SweepQueryHit hit)=>link.Server.Scene.IsEntityAlive(hit.Body)?
        Entity.TryGetFromDataEntity(new DEntityContext(link.Server.Scene,hit.Body)):null;

    static CubeBlockComponent? BlockAt(Entity? entity,SweepQueryHit hit)
    {
        if(entity?.TryGet<CubeBlockComponent>() is {} block)return block;
        if(!hit.SubCollider.IsValid || unchecked((uint)Unsafe.BitCast<Keen.VRage.Physics.Colliders.SubColliderKey,ulong>(hit.SubCollider))==uint.MaxValue)return null;
        return entity?.TryGet<GridPhysicsComponent>()?.TryGetBlockFromHit(hit.SubCollider,hit.Position,hit.Normal)?.TryGet<CubeBlockComponent>();
    }

    bool Cast(Vector3D from,Vector3D to,out SweepQueryHit hit)
    {
        hit=default;
        if(space==null || (to-from).Length()<1e-6)return false;
        using var hits=Keen.VRage.Library.Memory.Buffer.Inline1<SweepQueryHit>("Winch tip");
        using var ray=RayCastArgs.CreateFromTo(from,to);
        space.CastRay(hits,in ray,CollisionPreset.Closest);
        if(hits.Count==0 || hits[0].IsInsideHit())return false;
        hit=hits[0];
        return V(hit.Position).IsFinite && V(hit.Normal).Length is >.9 and <1.1;
    }

    bool Connect(Link link,Vector3D point,End? end)
    {
        var a=drum!;
        Verify(link.Server,a);
        var length=Strap.Distance(Route(link,V(a.Point),V(point),end));
        if(blocked){Note("No clear route for the rope");return false;}
        double max=Math.Max(loose.Length,Payout(a.Block)/10d);
        if(length>max+1e-6 || length<.10){Note($"Attachment outside payout limit ({max:F1} m)");return false;}
        strap=new(a.Part.Size,Math.Max(1,Math.Max(loose.Length,Math.Min(max,length))));
        // A loose pad can latch during powered travel. Do not carry that
        // command over to a newly attached payload.
        Drive.Stop();
        if(link.Controller==this)link.Feed=0;
        hook=end;
        cable.Reset();
        return true;
    }
    void SurfaceUse(Link link,WorldTransform view)
    {
        if(!InHand)
        {
            var target=link.Lines.FirstOrDefault(w=>w.Attached && w.ground!=null &&
                Instruments.Alive(link.Server,w.ground.Rock) && WithinReach(view,w.DrillPoint()));
            if(target?.ground==null || target.drum==null || target.tips.Drilling)return;
            Verify(link.Server,target.drum,false);
            if(target.Cast(view.Position,target.DrillPoint(),out var hit) &&
                (hit.Position-target.DrillPoint()).Length()>.05)return;
            link.Focus(target);
            target.Drive.Stop();
            target.tips.BeginDrill(HookMode.Attached);
            return;
        }
        if(drum==null || tips.Drilling)return;
        Verify(link.Server,drum);
        var to=WorldTransform.Transform(new Vector3D(0,0,-3),view);
        if(space==null){Note("Waiting for surface physics");return;}
        if(!SurfaceHit(link,view.Position,to,out var surface)){
            // The camera can start inside the character or an interaction
            // volume. Treat a missed surface as an attempted lock when a
            // block is still under the reticle.
            if(Instruments.Aim(link.Server,view,out var ambiguous,6)!=null || ambiguous)
                Note("Move within 3 m and aim at a solid face");
            else Drop(link);
            return;
        }
        if(tips.Accepts(TipSurface.Grid)){
            if(!Magnet(link,surface))Note("Aim at an owned finished block other than the drum");
            return;
        }
        if(!tips.Accepts(TipSurface.Terrain) ||
            HitEntity(link,surface)?.TryGet<VoxelStorageComponentBase>() is not {} rock){
            Note("Aim at terrain within 3 m");return;
        }
        if((surface.Position-drum.Point).Length()>Math.Max(loose.Length,Payout(drum.Block)/10d)){
            Note("Maximum payout reached");return;
        }
        if(tips.BeginDrill(HookMode.Held)){ground=new(rock,surface.Position,surface.Normal);nextProbe=0;}
    }

    void UpdateDrill(Link link,double dt)
    {
        if(ground==null){tips.Step(dt);return;}
        Require(Instruments.Alive(link.Server,ground.Rock),"Terrain removed");
        nextProbe-=dt;
        if(nextProbe<=0 || tips.Drilling)
        {
            var point=ground.Point;
            var n=ground.Normal;
            if(!Cast(point+n*.13,point-n*.13,out var hit) ||
                HitEntity(link,hit)?.TryGet<VoxelStorageComponentBase>()!=ground.Rock ||
                (point-hit.Position).Length()>.06)
            {
                ReleaseAuger(false);Note("Ground contact lost");return;
            }
            nextProbe=.2;
        }
        if(!tips.Drilling)return;
        bool removing=tips.Removing;
        bool close=link.Controller==this && link.Camera is {} cam && Environment.TickCount64-cam.Time<450 &&
            (cam.View.Position-ground.Point).Length()<=3.25 && Instruments.Foreground();
        bool done=tips.Step(dt,close);
        if(!close){if(!removing)ground=null;return;}
        if(!done)return;
        if(removing){ReleaseAuger(true);return;}
        if(!Connect(link,DrillPoint(),null)){tips.Release();ground=null;}
    }
    void ReleaseAuger(bool grab)
    {
        Drive.Stop();
        loose.Drop(V(DrillPoint()-drum!.Point),strap?.RestLength??loose.Length);
        strap=null;ground=null;tips.Release();
        if(grab)loose.Grab();
    }

    bool SurfaceHit(Link link,Vector3D eye,Vector3D to,out SweepQueryHit closest)
    {
        closest=default;
        if(space==null)return false;
        using var hits=Keen.VRage.Library.Memory.Buffer.Inline4<SweepQueryHit>("Winch surface");
        using var ray=RayCastArgs.CreateFromTo(eye,to);
        space.CastRay(hits,in ray,CollisionPreset.Default);
        double distance=double.PositiveInfinity;
        foreach(var hit in hits){
            if(hit.IsInsideHit() || V(hit.Normal).Length is <.9 or >1.1)continue;
            var owner=HitEntity(link,hit);
            if(owner?.TryGet<GridPhysicsComponent>()==null && owner?.TryGet<CubeBlockComponent>()==null &&
                owner?.TryGet<VoxelStorageComponentBase>()==null)continue;
            double span=(hit.Position-eye).Length();
            if(span>=distance || !double.IsFinite(span))continue;
            closest=hit;distance=span;
        }
        return double.IsFinite(distance);
    }

    bool Magnet(Link link,SweepQueryHit hit)
    {
        var block=BlockAt(HitEntity(link,hit),hit);
        if(block==null || !Instruments.Valid(link.Server,block) || block==drum!.Block || block.BuildProgress<1 ||
            block.Grid.Entity.TryGet<GridPhysicsComponent>() is not {} body)return false;
        var pose=block.Data.GetWorldTransform();
        var position=hit.Position+(Vector3D)hit.Normal*(.041*Scale);
        var end=new End(block,new(MountKind.TowPoint,drum.Part.Size,WorldTransform.TransformInv(position,pose)),body,true);
        try{Verify(link.Server,end);}catch(InvalidOperationException){return false;}
        magnetNormal=WorldTransform.TransformDirectionInv((Vector3D)hit.Normal,pose);
        return Connect(link,position,end);
    }
    static readonly Vector3D[] probes=[Vector3D.UnitX,-Vector3D.UnitX,Vector3D.UnitY,-Vector3D.UnitY,Vector3D.UnitZ,-Vector3D.UnitZ];
    bool TryMagnet(Link link,Vec point,Vec? lastPosition)
    {
        bool manual=lockRequested;
        lockRequested=false;
        if(!manual && !tips.CanAutoLock(loose.Mode))return false;
        if(loose.Mode!=HookMode.Loose){if(manual)Note("Pay out the magnetic tip first");return false;}
        if(lastPosition is {} p && (point-p).Length is >.001 and <2 &&
            Cast(D(p),D(point+(point-p)*(.08/(point-p).Length)),out var sweep) && Magnet(link,sweep))return true;
        foreach(var axis in probes)
            if(Cast(D(point),D(point)+axis*(.085*Scale),out var hit) && Magnet(link,hit))return true;
        if(manual)Note("No built surface in contact");
        return false;
    }
}
