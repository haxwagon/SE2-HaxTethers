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
    sealed record Corner(CubeBlockComponent? Block,CubeGridComponent? Grid,Vec Position,bool Guide=false)
    {
        internal static Corner At(CubeBlockComponent? b,Vec p)=>new(b,b?.Grid,
            b==null?p:V(WorldTransform.TransformInv(D(p),b.Data.GetWorldTransform())));
        internal Vec Point=>Block==null?Position:V(WorldTransform.Transform(D(Position),Block.Data.GetWorldTransform()));
    }
    readonly List<Corner> route=new();
    Vec? previousEnd;
    bool blocked;
    bool Obstruction(Link link,Vec a,Vec b,End? end,out SweepQueryHit obstacle)
    {
        obstacle=default;
        if(space==null || (b-a).Length<.0001)return false;
        using var hits=Keen.VRage.Library.Memory.Buffer.Inline4<SweepQueryHit>("Winch hull");
        using var ray=RayCastArgs.CreateFromTo(D(a),D(b));
        space.CastRay(hits,in ray,CollisionPreset.Default);
        double closest=double.PositiveInfinity;
        foreach(var h in hits)
        {
            var entity=HitEntity(link,h);
            if(entity==null)continue;
            if(route.Any(c=>c.Guide && (entity==c.Block?.Entity || entity==c.Grid?.Entity) &&
                ((a-c.Point).Length<.0001 || (b-c.Point).Length<.0001) && BlockAt(entity,h)==c.Block))continue;
            if(entity==drum!.Grid.Entity || entity==end?.Grid.Entity || entity==drum.Block.Entity || entity==end?.Block.Entity)
            {
                var block=BlockAt(entity,h);
                if(block==drum.Block || block!=null && block==end?.Block && !end.Surface)continue;
            }
            if(entity.TryGet<GridPhysicsComponent>()==null && entity.TryGet<CubeBlockComponent>()==null &&
                entity.TryGet<VoxelStorageComponentBase>()==null)continue;
            double distance=(V(h.Position)-a).Length;
            if(!double.IsFinite(distance) || distance>=closest)continue;
            closest=distance;obstacle=h;
        }
        return double.IsFinite(closest);
    }
    void Prune(Link link)=>route.RemoveAll(c=>c.Block!=null && (!Instruments.Valid(link.Server,c.Block) || c.Block.Grid!=c.Grid || c.Block.BuildProgress<1));
    Vec[] Route(Link link,Vec a,Vec b,End? end)
    {
        blocked=space==null;
        bool Occluded(Vec start,Vec finish)=>Obstruction(link,start,finish,end,out _);
        Prune(link);
        var nodes=new List<Vec>{a};
        nodes.AddRange(route.Select(c=>c.Point));nodes.Add(b);
        // A bend slides out as soon as its neighbours can see each other.
        for(int i=nodes.Count-2;i>0;i--)
        {
            if(route[i-1].Guide || Occluded(nodes[i-1],nodes[i+1]))continue;
            nodes.RemoveAt(i);route.RemoveAt(i-1);
        }
        for(int i=0;i<nodes.Count-1;i++)
        {
            var start=nodes[i];var finish=nodes[i+1];
            if(!Obstruction(link,start,finish,end,out var hit))continue;
            if(route.Count+2>Strap.MaxBends ||
               !Obstruction(link,finish,start,end,out var reverse)){blocked=true;break;}
            var owner=HitEntity(link,hit);
            var block=BlockAt(owner,hit);
            var far=BlockAt(HitEntity(link,reverse),reverse);
            if((block==null && owner?.TryGet<VoxelStorageComponentBase>()==null) ||
                block!=null && (!Instruments.Valid(link.Server,block) || far?.Grid!=block.Grid)){
                blocked=true;break;
            }
            var preferred=previousEnd is {} old?old-b:default;
            if(block!=null && block.Grid.Data.TryGet<RigidBodyData>(out var body) &&
               drum!.Grid.Data.TryGet<RigidBodyData>(out var baseBody) && Attached)
                preferred=V(body.LinearVelocity)-V(baseBody.LinearVelocity);
            if(preferred.Length<.001)preferred=V(hit.Normal);
            if(!HullRoute.Wrap(start,finish,V(hit.Position),V(reverse.Position),preferred,
                end==null && ground==null?(drum!.Part.Size.Diameter>.05?.125:.065):drum!.Part.Size.Diameter*.5,Occluded,out var first,out var second)){
                blocked=true;break;
            }
            route.Insert(i,Corner.At(block,first));route.Insert(i+1,Corner.At(far,second));
            nodes.Insert(i+1,first);nodes.Insert(i+2,second);
            i+=2;
        }
        previousEnd=b;
        return nodes.ToArray();
    }

    readonly RoutedSpan routed=new();
    Vec[] DrawPath(Vec[] nodes,Vec velocity,Vec gravity,double length,double diameter,double dt)
    {
        if(blocked){cable.Reset();return [];}
        if(nodes.Length>2){
            cable.Reset();
            return routed.Step(nodes,velocity,gravity,length,diameter*.5,dt,Sweep);
        }
        routed.Reset();
        return cable.Step(nodes[0],nodes[^1],velocity,gravity,length,diameter*.5,dt,Sweep);
    }

    Reading Contact(Link link,Corner corner)
    {
        if(corner.Block is not {} block)
            return new(new(default,true,corner.Point,corner.Point,default,default),default,default,default);
        var body=block.Grid.Entity.TryGet<GridPhysicsComponent>()??throw new InvalidOperationException("Contact grid removed");
        var mount=new End(block,new(MountKind.TowPoint,drum!.Part.Size,D(corner.Position)),body,true);
        return Read(link.Server,mount);
    }

    void ApplyLoads(Link link,Reading[] reads,CubeGridComponent?[] grids,Vec[] impulses)
    {
        // Group contacts by body so later contacts cannot overwrite earlier
        // reaction impulses on the same deck, hull or drum.
        var pending=new Dictionary<CubeGridComponent,(Reading Initial,RigidBodyData Body)>();
        double Solve(double scale)
        {
            pending.Clear();
            for(int i=0;i<reads.Length;i++)
            {
                var read=reads[i];
                if(read.Sample.IsStatic || impulses[i]==default)continue;
                var grid=grids[i]??throw new InvalidOperationException("Missing contact grid");
                if(!pending.TryGetValue(grid,out var change))change=(read,read.Body);
                var body=change.Body;
                body.ApplyImpulseAt(read.Mass,read.Pose,D(read.Sample.Anchor),(Vector3)D(impulses[i]*scale));
                pending[grid]=(change.Initial,body);
            }
            double fraction=1;
            foreach(var (grid,change) in pending)
            {
                Require(!Unsafe.IsNullRef(ref grid.Data.TryGetWritePtr<RigidBodyData>()),"Missing contact body");
                fraction=Math.Min(fraction,Strap.ImpulseScale(
                    (V(change.Body.LinearVelocity)-V(change.Initial.Body.LinearVelocity)).Length,
                    (V(change.Body.AngularVelocity)-V(change.Initial.Body.AngularVelocity)).Length));
            }
            return fraction;
        }
        var fraction=Solve(1);
        if(fraction<1 && Solve(.999*fraction)<1)return;
        if(!Live(link) || link.Controller==this && Volatile.Read(ref link.Release)!=0)return;
        foreach(var (grid,change) in pending)grid.Data.TryGetWritePtr<RigidBodyData>()=change.Body;
    }

    void Advance(Link link,long now,double seconds)
    {
        var a=drum!;
        var left=Read(link.Server,a);
        var right=hook!=null?Read(link.Server,hook):new Reading(
            new(default,true,V(DrillPoint()),V(DrillPoint()),default,default),default,default,default);
        space??=link.Server.SessionComponents.Components.OfType<IPhysics>().FirstOrDefault();
        var nodes=Route(link,left.Sample.Anchor,right.Sample.Anchor,hook);
        var line=strap!;
        var size=a.Part.Size;
        var paid=line.RestLength;
        Vec leftSpeed=default,rightSpeed=default;
        if(!blocked){
            bool taut=Strap.Distance(nodes)>=paid-.0001;
            leftSpeed=Align(link,a,nodes[1],taut,seconds)*(1/seconds);
            if(hook!=null)rightSpeed=Align(link,hook,nodes[^2],taut,seconds)*(1/seconds);
            if(leftSpeed!=default || rightSpeed!=default){
                left=Read(link.Server,a);
                if(hook!=null)right=Read(link.Server,hook);
                nodes=Route(link,left.Sample.Anchor,right.Sample.Anchor,hook);
            }
            AlignGuides(link,nodes,taut && !blocked,seconds);
        }
        var feed=Feed(link,now);
        if(!blocked)
        {
            var reads=new Reading[nodes.Length];
            var grids=new CubeGridComponent?[nodes.Length];
            reads[0]=left;grids[0]=a.Grid;reads[^1]=right;grids[^1]=hook?.Grid;
            try{
                for(int i=0;i<route.Count;i++){
                    reads[i+1]=Contact(link,route[i]);
                    grids[i+1]=route[i].Grid;
                }
            }catch(InvalidOperationException){
                // A transient or unowned contact cannot receive impulses. Keep both endpoints.
                blocked=true;
            }
            if(!blocked){
                var points=reads.Select(r=>r.Sample.AtAnchor).ToArray();
                points[0]=points[0] with {Velocity=points[0].Velocity+leftSpeed};
                points[^1]=points[^1] with {Velocity=points[^1].Velocity+rightSpeed};
                var impulses=line.Step(points,seconds,feed,Math.Max(1,Drive.Upper),Drive.Lower(true));
                if(line.Snapped){Stop(link,$"Snapped · {line.Load:F0} N");return;}
                if(line.Load>0)ApplyLoads(link,reads,grids,impulses);
            }
        }
        if(blocked)line.Obstructed(seconds,feed>0,Math.Max(1,Drive.Upper));
        RotateDrum(link,a,line.RestLength-paid);
        Drive.Finish(line.RestLength,true,blocked && feed<=0 || line.Stalled);
        if(line.Stalled && link.Controller==this)link.Feed=0;
        string mode=blocked?"Path blocked · force suspended · pay out or reposition":!Powered(a.Block)?"Brake engaged":tips.Removing?$"Unscrewing {1-tips.Depth:P0}":
            line.Stalled || feed==0 && line.Load>=.99*size.StallLoad?"Tight · stopped · over rated load":
            line.Load>size.WorkingLoad?"Over rated load":feed<0?"Reel":feed>0?"Pay out":line.Load>0?"Taut":"Slack";
        lastTip=right.Sample.Anchor;
        var path=DrawPath(nodes,left.Sample.AtAnchor.Velocity,Gravity(link,a,nodes[0]),line.RestLength,size.Diameter,seconds);
        Vector3D? axis=ground!=null?-ground.Normal:hook is {Surface:true}?
            -WorldTransform.TransformDirection(magnetNormal,hook.Block.Data.GetWorldTransform()):null;
        reading=new($"{tips.Tip} · {mode} · {line.RestLength:F1} m · {line.Load/1000:F1} kN",
            now+700,D(nodes[0]),D(nodes[^1]),line.RestLength,size.Diameter,line.Load/size.BreakLoad,
            Path:path,Tip:tips.Tip,Axis:axis,Roll:tips.Depth*Math.Tau*5,Source:a.Block.Entity,Destination:hook?.Block.Entity,Paint:a.Block.Color);
    }
}
