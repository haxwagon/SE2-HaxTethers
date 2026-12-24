using Keen.Game2.Simulation.WorldObjects.Shared;
using Keen.Game2.Simulation.GameSystems.Ownership;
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

// Only the local server owns the live block references, solver and body writes.
internal sealed partial class Winch
{
    internal sealed record Hardware(MountKind Kind,LineSpec Size,Vector3D Offset);
    internal static double ModelScale(double diameter)=>diameter>.05?2.68:diameter>.01?1.34:1;
    // Authored drum fairlead and quick-release sleeve exits in block coordinates.
    static readonly Dictionary<Guid,Hardware> Fittings=new()
    {
        [new("dc2f91e4-5f35-8256-9358-3f39c08f7ef3")]=new(MountKind.Winch,LineSpec.Light,new(.125,-.026,-.017)),
        [new("9f7d11fa-6fd3-52fa-9104-4ed7058dfaad")]=new(MountKind.Winch,LineSpec.Industrial,new(.125,-.327,-.545)),
        [new("97893228-629f-5ba5-8228-7d127087de41")]=new(MountKind.TowPoint,LineSpec.Industrial,new(.125,-.4078,-.5636)),
        [new("4f1258f4-26aa-8132-9427-63a2af596be2")]=new(MountKind.Winch,LineSpec.Heavy,new(.125,-.101,-.085)),
        [new("04cf7e60-ad5b-887c-8edf-bde69fe0b8cd")]=new(MountKind.TowPoint,LineSpec.Light,new(.125,.008,-.0229)),
        [new("f7a35ae4-450d-81d4-9ee7-b66e92cbee32")]=new(MountKind.TowPoint,LineSpec.Heavy,new(.125,-.1414,-.0943))
    };
    internal static IEnumerable<Guid> BlockIds => Fittings.Keys.Concat(Guides.Keys);
    internal static Hardware? Identify(CubeBlockComponent? block) =>
        block==null?null:Fittings.GetValueOrDefault(block.Definition.Guid);
    internal enum Target { Standard, Loose, Parked, Native, Surface, Guide }
    internal sealed record Pick(WorldTransform View,long Time,bool Dispense=false,Target TargetKind=Target.Standard,
        Guid Definition=default,Vector3D Expected=default);
    internal sealed record Display(string Text,long Until,Vector3D? A=null,Vector3D? B=null,
        double Length=0,double Diameter=0,double Fraction=0,HookMode Mode=HookMode.Attached,
        Vec[]? Path=null,RopeTip Tip=RopeTip.Hook,Vector3D? Axis=null,double Roll=0,object? Source=null,object? Destination=null,ColorHSV? Paint=null);
    internal sealed class Link(Session client,Session server)
    {
        public readonly Session Client=client, Server=server;
        public Pick? Pending;
        public volatile Pick? Camera;
        long lastUse;
        // Native Use and the clear-air shortcut can see the same physical press.
        // Neither may replay a pickup after the server has already consumed it.
        public void QueueUse(Pick pick)
        {
            var prior=Interlocked.Read(ref lastUse);
            if(pick.Time-prior<180 || Interlocked.CompareExchange(ref lastUse,pick.Time,prior)!=prior)return;
            Interlocked.CompareExchange(ref Pending,pick,null);
        }
        public int Release;
        public volatile int Feed;
        public long Heartbeat;
        public long PanelHeartbeat;
        public volatile bool InputPaused;
        public volatile bool Seated;
        public readonly List<Entity> Pilots=new();
        internal bool Sitting()
        {
            var ids=Server.SessionComponents.Components.OfType<IdentitiesSessionComponent>().FirstOrDefault();
            if(ids==null)return false;
            Pilots.Clear();
            Server.TryFillAliveCharacters(Pilots);
            foreach(var pilot in Pilots)
                if(pilot.AsInterface<IOwnerProvider>()?.Owner==ids.LocalIdentity &&
                   pilot.TryGet<SeatableComponent>()?.CurrentSeat!=null)return true;
            return false;
        }
        public bool ShowingPanel=>Environment.TickCount64-Interlocked.Read(ref PanelHeartbeat)<450;
        // Simulation thread owns the live list. Only immutable snapshots reach rendering.
        internal readonly List<Winch> Lines=new();
        internal Winch Controller=new();
        internal readonly HashSet<CubeBlockComponent> ActiveHeads=new();
        internal volatile Head[] Heads=[];
        internal volatile Display[] Visible=[];
        internal volatile Display? State;
        internal long Last=-1;
        internal void Focus(Winch next)
        {
            if(Controller==next)return;
            Feed=0;
            Controller=next;
            State=next.reading;
        }
    }
    static Link? active;
    internal static Link? Current=>Volatile.Read(ref active);
    // One setting per live block. The game owns save data and block lifetimes.
    sealed class Limit { public readonly DrumControl Drive=new(); public readonly TipControl Tips=new(); }
    static readonly ConditionalWeakTable<CubeBlockComponent,Limit> limits=new();
    internal static DrumControl Motor(CubeBlockComponent block)=>limits.GetValue(block,_=>new()).Drive;
    static int Payout(CubeBlockComponent block)=>(int)Math.Round(Motor(block).Maximum*10);
    DrumControl Drive=>Motor(drum!.Block);
    double Length=>strap?.RestLength??loose.Length;
    internal static Link Open(Session client,Session server)
    {
        var link=new Link(client,server);
        Interlocked.Exchange(ref active,link);
        return link;
    }
    internal static void Close(Link link)=>Interlocked.CompareExchange(ref active,null,link);

    // Called only from the server scene thread, after the UI broker resolves its secure ID.
    internal static bool IsSelected(Session server,CubeBlockComponent block)=>
        Current is {} link && link.Server==server && Live(link) &&
        ReferenceEquals(link.Controller.drum?.Block,block) && Instruments.Valid(server,block);

    internal static bool SelectDrum(Session server,CubeBlockComponent block)
    {
        if(Current is not {} link || link.Server!=server || !Live(link) || !server.Scene.IsCurrentThreadDCS() ||
            !Instruments.Valid(server,block) || Identify(block) is not {Kind:MountKind.Winch} part)return false;
        try
        {
            var existing=link.Lines.Find(w=>w.drum?.Block==block);
            if(existing!=null){
                Verify(server,existing.drum!);
                if(link.Controller!=existing && link.Controller.InHand)return false;
                link.Focus(existing);
                return true;
            }
            if(link.Controller.InHand)return false;
            var end=Resolve(server,block,part);
            var next=new Winch{drum=end,tips=Settings(block)};
            link.Lines.Add(next);
            link.Focus(next);
            return true;
        }
        catch(InvalidOperationException){return false;}
    }

    internal static (bool Locked,int Reel) PanelModes(Link link,CubeBlockComponent block){
        var w=link.Lines.Find(w=>w.drum?.Block==block);
        return (w?.Attached==true,w?.Drive.Destination is not {} goal?1:
            goal<w.Length?0:goal>w.Length?2:1);
    }
    internal static Display? Status(Link link,CubeBlockComponent block)=>
        link.Lines.Find(w=>w.drum?.Block==block)?.reading;

    sealed class End(CubeBlockComponent block,Hardware part,GridPhysicsComponent body,bool surface=false)
    {
        public readonly bool Surface=surface;
        public readonly CubeBlockComponent Block=block;
        public readonly CubeGridComponent Grid=block.Grid;
        public readonly GridPhysicsComponent Body=body;
        public readonly Hardware Part=part;
        public readonly Mount Mount=new(new(),new(),new(),part.Kind);
        public readonly BodyArgs.Motion Motion=((IPhysicsMotionProvider)body).Motion;
        internal readonly MountMotion? Rig=surface?null:BearingFor(block,part).Motion;
        public Vector3D Point=>WorldTransform.Transform(Rig==null?Part.Offset:D(Rig.Transform(V(Part.Offset),Rig.Pose)),Block.Data.GetWorldTransform());
    }
    Strap? strap;
    TipControl tips=new();
    bool Attached=>strap!=null;
    readonly CableSpan cable=new();
    IPhysics? space;
    Vec? lastTip;
    bool queryFailed;
    void ResetCable(){cable.Reset();lastTip=null;}

    Vec Sweep(Vec from,Vec to,double radius)
    {
        var delta=to-from;
        double span=delta.Length;
        if(space==null || queryFailed || span<1e-6)return to;
        // Rotating the probe budget among nodes lets a fast ship travel tens
        // of metres between visits. Cover the entire displacement.
        try
        {
            using var hits=Keen.VRage.Library.Memory.Buffer.Inline1<SweepQueryHit>("Winch cable");
            using var ray=RayCastArgs.CreateFromTo(D(from),D(to+delta*(radius/span)));
            space.CastRay(hits,in ray,CollisionPreset.Closest);
            if(hits.Count>0)
            {
                var hit=hits[0];
                var normal=V(hit.Normal);
                if(!hit.IsInsideHit() && Vec.Dot(normal,delta)<0 && normal.Length is >.9 and <1.1)
                    return V(hit.Position)+normal*radius;
            }
        }
        catch(Exception e){queryFailed=true;Log.Write("Winch contact queries disabled: "+e.Message);}
        return to;
    }
    LooseEnd loose=new();
    string note="";
    long noteUntil;
    End? drum,hook;
    Display? reading;
    bool InHand=>!Attached && loose.Mode==HookMode.Held;
    long last=-1;
    const double Capacity=LooseEnd.Capacity, Minimum=1, Speed=LooseEnd.Speed;
    static Vec V(Vector3D v)=>new(v.X,v.Y,v.Z);
    static Vector3D D(Vec v)=>new(v.X,v.Y,v.Z);
    static void Require(bool ok,string error)
    {
        if(!ok)throw new InvalidOperationException(error);
    }
    static bool Live(Link link)=>ReferenceEquals(Volatile.Read(ref active),link) &&
        Sessions.Client==link.Client && Sessions.Server==link.Server && !link.Server.IsUnloading;

    internal static void Tick(Scene __instance)
    {
        try { TickCore(__instance); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(Winch), nameof(Tick), failure); }
    }

    internal static void TickCore(Scene __instance)
    {
        var link=Volatile.Read(ref active);
        if(link==null || !Live(link) || link.Server.Scene!=__instance || !__instance.IsCurrentThreadDCS())return;
        if(link.Lines.Count==0 && link.ActiveHeads.Count==0 && Volatile.Read(ref link.Pending)==null && Volatile.Read(ref link.Release)==0){
            link.Seated=false;
            return;
        }
        var clock=link.Server.Get<IGameTime>();
        if(clock.DeltaTime!=UpdateTime.TIME_PER_FRAME || clock.FrameTime.Ticks<=link.Last)return;
        link.Last=clock.FrameTime.Ticks;
        long now=Environment.TickCount64;
        if(link.Server.TryGet<ILoadingPhase>()?.SyncLoading==true){
            Interlocked.Exchange(ref link.Pending,null);
            foreach(var line in link.Lines)line.Stop(link,"Winch disarmed");
            link.Lines.Clear();link.Visible=[];link.State=null;
            return;
        }
        bool seated=link.Seated=link.Sitting();
        // Never sample a cockpit or third-person camera as the character's hand.
        if(seated && link.Controller.InHand){
            var carried=link.Controller;
            carried.Drive.Stop();
            carried.ground=null;
            carried.tips.Release();
            carried.loose.LetGo();
            carried.resuming=false;
            Interlocked.Exchange(ref link.Pending,null);
            Interlocked.Exchange(ref link.Release,0);
            Log.Write("Seat entered · tip dropped at last hand position");
        }
        bool input=!link.InputPaused && Instruments.Foreground() && (link.ShowingPanel || now-Interlocked.Read(ref link.Heartbeat)<=600);
        if(!input){
            if(!Instruments.Foreground())link.InputPaused=true;
            link.Feed=0;
            foreach(var line in link.Lines)if(line.drum!=null && line.Drive.Momentary)line.Drive.Stop();
            Interlocked.Exchange(ref link.Pending,null);
            Interlocked.Exchange(ref link.Release,0);
        }
        try
        {
            var selected=link.Controller;
            var release=Interlocked.Exchange(ref link.Release,0);
            var pick=Interlocked.Exchange(ref link.Pending,null);
            if(release!=0){
                link.Feed=0;
                if(selected.drum!=null && (selected.InHand || release==1 && selected.tips.Tip==RopeTip.Magnetic))selected.Drop(link);
            }
            else if(!seated && input && pick!=null && !link.ShowingPanel && now-pick.Time<=500){
                if(pick.TargetKind is Target.Loose or Target.Parked)selected.GrabClear(link,pick);
                else if(pick.TargetKind==Target.Guide)selected.Thread(link,pick);
                else if(pick.TargetKind==Target.Surface)selected.SurfaceUse(link,pick.View);
                else selected.Select(link,pick);
            }
        }
        catch(Exception e){Log.Write("Winch input rejected: "+e.Message);}
        // Each line reads the current velocities, including all previous anchor
        // impulses on the same grid this tick. A failed line cannot reset its peers.
        foreach(var line in link.Lines){
            if(line.drum==null)continue;
            if((!input || link.Camera==null || link.ShowingPanel) && line.InHand){line.loose.ResetHandSample();line.resuming=true;continue;}
            line.last=link.Last;
            try{
                double dt=clock.DeltaTime.TotalSeconds;
                line.UpdateDrill(link,dt);
                if(line.Attached)line.Advance(link,now,dt);
                else line.AdvanceFree(link,now,dt);
            }catch(Exception e){
                line.Stop(link,e is InvalidOperationException?e.Message:"Winch unavailable");
                Log.Write("Winch stopped: "+e);
            }
        }
        link.Lines.RemoveAll(w=>w.drum==null || (w!=link.Controller && !w.Attached && w.loose.Mode==HookMode.Stowed && w.tips.Tip==RopeTip.Hook && w.Drive.Destination==null));
        PublishHeads(link,now);
        link.Visible=link.Lines.Select(w=>w.reading).OfType<Display>().ToArray();
        link.State=link.Controller.reading;
    }

    void Stop(Link link,string text)
    {
        if(drum!=null){Drive.Stop();Log.Write("Winch reset · "+text);}
        strap=null;tips.Release();ground=null;route.Clear();
        ResetCable();
        drum=hook=null;
        loose=new();
        reading=new(text,Environment.TickCount64+4200);
    }

    static bool Powered(CubeBlockComponent block)=>block is PowerableBlockComponent
        { Functional:true,Enabled:true,Supplied:true } && !block.Data.Has<DisabledTag>();
    static void Verify(Session server,End end,bool needPower=true)
    {
        var b=end.Block;
        Require(Instruments.Valid(server,b) && b.Grid==end.Grid && (end.Surface || Identify(b)==end.Part) &&
            Instruments.Alive(server,end.Body) && end.Body.Entity==end.Grid.Entity &&
            ((IPhysicsMotionProvider)end.Body).Motion==end.Motion,"Mount or grid changed");
        Require(b.BuildProgress>=1,"Complete the attachment block");
        Require(end.Surface || !needPower || end.Part.Kind==MountKind.TowPoint || Powered(b),"Power the winch");
        var parts=server.SessionComponents.Components;
        var ids=parts.OfType<IdentitiesSessionComponent>().SingleOrDefault();
        var local=server.TryGet<IInProcessClientProvider>();
        var permissions=parts.OfType<PermissionsSessionComponent>().SingleOrDefault();
        Require(parts.OfType<SinglePlayerSecureEntityIdsSessionComponent>().Any() &&
            ids!=null && local!=null && ids.LocalIdentity.IsValid() &&
            ids.TryGetClientFromIdentity(ids.LocalIdentity)==local.LocalClientId &&
            !ids.GetClientIds().Any(id=>id!=local.LocalClientId) &&
            permissions?.IsOwner(end.Grid.Entity,ids.LocalIdentity)==true,
            "Single player only · own both grids");
        var data=end.Grid.Data;
        Require(end.Motion==BodyArgs.Motion.Static ||
            end.Motion==BodyArgs.Motion.Dynamic && data.Has<IsSimulated>() &&
            data.Has<DynamicTag>() && !data.Has<TransformDriven>(),"Grid is not locally simulated");
    }

    static End Resolve(Session server,CubeBlockComponent block,Hardware part)
    {
        var body=block.Grid.Entity.Components.OfType<GridPhysicsComponent>().SingleOrDefault()
            ?? throw new InvalidOperationException("Grid physics unavailable");
        var end=new End(block,part,body);
        Verify(server,end);
        return end;
    }

    internal static bool Hit(WorldTransform view,Vector3D point)=>LooseEnd.Hit(V(view.Position),
        V(WorldTransform.TransformDirection(new Vector3D(0,0,-1),view)),V(point),.18);
    internal static bool WithinReach(WorldTransform view,Vector3D point)=>
        (point-view.Position).Length()<=3 && Hit(view,point);
    internal static Vector3D Outlet(WorldTransform pose)=>WorldTransform.TransformDirection(new Vector3D(0,-1,0),pose);

    void Note(string text){note=text;noteUntil=Environment.TickCount64+2200;}
    void Drop(Link link)
    {
        if(drum==null)return;
        Drive.Stop();
        if(ground!=null){Note("Use F at the auger to unscrew it");return;}
        if(Attached && hook!=null)
        {
            Verify(link.Server,drum,false);
            if(!Instruments.Valid(link.Server,hook.Block)){Stop(link,"Attachment removed");return;}
            var anchor=Read(link.Server,drum).Sample.AtAnchor.Velocity;
            var tip=Read(link.Server,hook).Sample.AtAnchor.Velocity;
            loose.Drop(V(hook.Point-drum.Point),strap!.RestLength,tip-anchor,anchor);
            hook=null;strap=null;tips.Release();
        }
        else if(loose.Mode==HookMode.Held)loose.LetGo();
        else if(loose.Mode==HookMode.Stowed){Stop(link,"Winch deselected");return;}
        Note("Loose hook · aim at the hook to grab it");
    }

    internal static Vector3D Parked(CubeBlockComponent block,Hardware part)
    {
        var pose=block.Data.GetWorldTransform();
        if(bearings.TryGetValue(block,out var b))
            return WorldTransform.Transform(D(b.Offset+b.Motion.Direction(b.Motion.Pose)*LooseEnd.Stop),pose);
        if(ClientHead(block) is {} head){
            var rig=new MountMotion(head.Kind,head.Size);
            var parked=rig.Transform(V(part.Offset),head.Pose)+rig.Direction(head.Pose)*LooseEnd.Stop;
            return WorldTransform.Transform(D(parked),pose);
        }
        return WorldTransform.Transform(part.Offset,pose)+Outlet(pose)*LooseEnd.Stop;
    }

    // Draw and pick the same nearby fittings. The server always resolves its own
    // blocks, even when the ray misses the winch collision cell beside the hook.
    internal static CubeBlockComponent? Nearby(Session session,WorldTransform view,List<CubeBlockComponent>? cache)
    {
        const double drawRange=22;
        const double gridRange=drawRange+2; // Allow for the swiveling fairlead and parked hook beyond the cells.
        CubeBlockComponent? hit=null;
        double closest=13;
        cache?.Clear();
        foreach(var entity in session.GetEntitiesOfType<CubeGridComponent>())
        {
            var grid=entity.TryGet<CubeGridComponent>();
            if(grid==null || grid.GridClosing)continue;
            // Grids start with empty bounds. Keep scanning until a usable box is available.
            if(BoundingBoxData.TryGetWorldAABB(grid.Data) is { } bounds &&
                bounds.Size is {X:>0,Y:>0,Z:>0} size && V(size).IsFinite &&
                bounds.DistanceSquared(view.Position)>gridRange*gridRange)continue;
            foreach(var block in grid.CubeBlockStorage.GetAllCubeBlocks())
            {
                if(block==null || Identify(block) is not {Kind:MountKind.Winch} part || !Instruments.Valid(session,block) ||
                    block.BuildProgress<1)continue;
                var p=Parked(block,part);
                var distance=(p-view.Position).Length();
                if(distance<drawRange)cache?.Add(block);
                if(distance<closest && Hit(view,p)){closest=distance;hit=block;}
            }
        }
        return hit;
    }

    void GrabClear(Link link,Pick pick)
    {
        if(InHand || !Instruments.Foreground())return;
        bool Clear(Vector3D point)=>WithinReach(pick.View,point) &&
            Instruments.Aim(link.Server,pick.View,out var incomplete,(point-pick.View.Position).Length())==null && !incomplete;
        if(pick.TargetKind==Target.Loose)
        {
            var target=link.Lines.Find(w=>w.drum!=null && !w.Attached && w.loose.Mode==HookMode.Loose &&
                w.reading?.A is {} mouth && (mouth-pick.Expected).Length()<.15);
            if(target?.drum is not {} source)return;
            Verify(link.Server,source);
            if(!Clear(source.Point+D(target.loose.Offset)))return;
            link.Focus(target);
        }
        else
        {
            var block=Nearby(link.Server,pick.View,null);
            if(block==null || block.Definition.Guid!=pick.Definition ||
                Identify(block) is not { Kind:MountKind.Winch } fitting)return;
            var point=Parked(block,fitting);
            if(!Clear(point) || (point-pick.Expected).Length()>.15 ||
                !SelectDrum(link.Server,block))return;
        }
        var chosen=link.Controller;
        if(chosen.Attached || (pick.TargetKind==Target.Parked && chosen.loose.Mode!=HookMode.Stowed))return;
        chosen.Drive.Stop();chosen.loose.Grab();
    }

    void Select(Link link,Pick pick)
    {
        var view=pick.View;
        bool dispense=pick.Dispense;
        if(!Attached && pick.TargetKind==Target.Standard && !dispense && drum!=null && loose.Mode!=HookMode.Held &&
            Instruments.Valid(link.Server,drum.Block) && Hit(view,drum.Point+D(loose.Offset)))
        { Drive.Stop();loose.Grab();Note("Hook in hand · walk or fly to a tow point");return; }
        var block=Instruments.Aim(link.Server,view,out var incomplete);
        var part=Identify(block);
        if(pick.TargetKind==Target.Native && (block==null || block.Definition.Guid!=pick.Definition ||
            (block.Data.GetWorldTransform().Position-pick.Expected).Length()>.15 ||
            (InHand && part?.Kind!=MountKind.TowPoint)))return;
        Require(!incomplete,"More than 128 loaded grids");
        if(!InHand && part?.Kind==MountKind.TowPoint && block!=null)
        {
            var connected=link.Lines.Find(w=>w.hook?.Block==block && w.tips.Tip==RopeTip.Hook);
            if(connected?.hook==null || (connected.hook.Point-view.Position).Length()>3)return;
            link.Focus(connected);
            connected.Drop(link);
            connected.loose.Grab();
            return;
        }
        if(!InHand)
        {
            if(part?.Kind!=MountKind.Winch)block=Nearby(link.Server,view,null);
            if(block==null || !SelectDrum(link.Server,block))
                throw new InvalidOperationException("Aim at an owned, powered winch within 12 m");
            var chosen=link.Controller;
            if(dispense || chosen.Attached || chosen.loose.Mode!=HookMode.Stowed)return;
            chosen.Drive.Stop();chosen.loose.Grab();
            return;
        }
        if(!tips.Accepts(TipSurface.TowPoint)){SurfaceUse(link,view);return;}
        if(drum==null || block==null || part?.Kind!=MountKind.TowPoint)
        {Note("Aim at a matching tow point or drop the hook");return;}
        Verify(link.Server,drum);
        if(link.Lines.Any(w=>w.hook?.Block==block)){Note("Tow point occupied");return;}
        if(part.Size!=drum.Part.Size){Note("Line sizes differ");return;}
        End end;
        try {end=Resolve(link.Server,block,part);}
        catch(InvalidOperationException ex){Note(ex.Message);return;}
        if(Connect(link,end.Point,end))Log.Write($"Winch connected · {part.Size.Diameter*1000:0} mm");
    }

    bool resuming;
    int Feed(Link link,long now)
    {
        if(drum==null || !Powered(drum.Block)){
            if(drum!=null)Drive.Stop();
            return 0;
        }
        if(tips.Drilling)return 0;
        if(link.Controller==this && !link.ShowingPanel && !link.InputPaused &&
           now-Interlocked.Read(ref link.Heartbeat)<150 && link.Feed is -1 or 1){
            Drive.Stop();
            if(link.Feed<0 && Length<=Math.Max(Attached?1:LooseEnd.Stop,Drive.Minimum) ||
               link.Feed>0 && Length>=Drive.Maximum)return 0;
            return link.Feed;
        }
        return Drive.Direction(Length,Attached);
    }

    static Vec Gravity(Link link, End end, Vec a)
    {
        var gravity=end.Grid.Data.TryGet<GravityEffectData>(out var g)?V(g.GravitySum):default;
        // Static stations need not carry a live gravity probe.
        if(end.Motion==BodyArgs.Motion.Static && gravity==default)
        {
            var tracker=link.Server.SessionComponents.Components.OfType<PlanetTrackerSessionComponent>().FirstOrDefault();
            var nearest=tracker?.TryGetClosestPlanet(D(a));
            if(nearest.HasValue && !nearest.Value.Planet.Lifetime.IsInvalidOrExpired)
            {
                var planet=nearest.Value.Planet;
                var field=planet.Component.Entity.Components.OfType<GravityGeneratorComponent>().FirstOrDefault();
                if(field!=null && (planet.Transform.Position-D(a)).Length()<=field.AffectDistance)
                    gravity=V(field.GetGravityAtPoint(D(a)).GravitySum);
            }
        }
        return gravity;
    }

    void AdvanceFree(Link link,long now,double dt)
    {
        var end=drum!;
        var read=Read(link.Server,end);
        var a=read.Sample.Anchor;
        var gravity=Gravity(link,end,a);
        var camera=link.Camera;
        Vec? hand=camera!=null && now-camera.Time<450 ?
            V(WorldTransform.Transform(new Vector3D(.24,-.17,-.82),camera.View))-a:null;
        var feed=Feed(link,now);
        double max=feed>0?Drive.Upper:Drive.Maximum;
        if(resuming && loose.Mode==HookMode.Held){
            if(hand==null)return;
            loose.ResetHandSample();
        }
        resuming=false;
        var prior=loose.Mode;
        double paid=loose.Length;
        Prune(link);
        if(prior==HookMode.Held && hand is {} candidate && ground==null && feed==0){
            space??=link.Server.SessionComponents.Components.OfType<IPhysics>().FirstOrDefault();
            var proposedPath=Route(link,a,a+candidate,null);
            if(blocked){
                hand=null; // Keep the last reachable grip through a temporary query failure.
            }
            else if(Strap.Distance(proposedPath)>Math.Max(loose.Length,max)+1e-6){
                loose.LetGo();
                Note("Reached routed length limit");
            }
        }
        if(!blocked && prior!=HookMode.Stowed && ground==null){
            var target=hand??loose.Offset;
            var nodesBefore=new List<Vec>{a};
            nodesBefore.AddRange(route.Select(c=>c.Point));nodesBefore.Add(a+target);
            bool taut=Strap.Distance(nodesBefore)>=loose.Length-.003 && target.Length>.16;
            var shift=Align(link,end,nodesBefore[1],taut,dt);
            if(shift!=default){
                loose.ShiftOrigin(shift);
                hand-=shift;
                read=Read(link.Server,end);a=read.Sample.Anchor;
            }
        }
        if(loose.Mode==HookMode.Loose && blocked && feed<0){Drive.Stop();feed=0;}
        if(ground==null){
            Prune(link);
            var bends=route.Count==0?null:route.Select(c=>c.Point-a).ToArray();
            loose.Step(V(Lead(end)),read.Sample.AtAnchor.Velocity,gravity,hand,feed,dt,max,camera?.Time,Drive.Lower(false),bends);
            if(loose.RemainingBends<route.Count)route.RemoveRange(loose.RemainingBends,route.Count-loose.RemainingBends);
        }
        Drive.Finish(loose.Length,false,blocked && feed<0);
        if(prior==HookMode.Held && loose.Mode!=prior){
            Note(feed==0?"Reached maximum payout · hook released":"Spooling · hook released");
            Log.Write($"Held hook released · feed {feed} · hand {hand?.Length:F2} m · limit {max:F1} m");
        }
        double diameter=end.Part.Size.Diameter;
        space??=link.Server.SessionComponents.Components.OfType<IPhysics>().FirstOrDefault();
        if(loose.Mode==HookMode.Loose && lastTip is {} lastPosition)
        {
            var proposed=a+loose.Offset;
            var corrected=Sweep(lastPosition,proposed,diameter>.05?.10:diameter>.01?.05:.035);
            if(corrected!=proposed)loose.Contact(corrected-a,route.Count==0?null:route.Select(c=>c.Point-a).ToArray());
        }
        var point=ground==null?a+loose.Offset:V(DrillPoint());
        if(ground==null && Powered(end.Block) && tips.Tip==RopeTip.Magnetic && TryMagnet(link,point,lastTip)){
            RotateDrum(link,end,loose.Length-paid);
            Advance(link,now,dt);return;
        }
        if(loose.Mode==HookMode.Stowed){cable.Reset();route.Clear();previousEnd=null;blocked=false;}
        var nodes=loose.Mode==HookMode.Stowed ? new[]{a,point}:Route(link,a,point,null);
        lastTip=point;
        if(loose.Mode==HookMode.Held)loose.EnsureLength(Strap.Distance(nodes),max);
        RotateDrum(link,end,loose.Length-paid);
        AlignGuides(link,nodes,!blocked && Strap.Distance(nodes)>=loose.Length-.003,dt);
        var path=DrawPath(nodes,read.Sample.AtAnchor.Velocity,gravity,loose.Length,diameter,dt);
        string status=!Powered(end.Block)?"Unpowered · brake engaged":blocked?"Rope path blocked · motor stopped":ground!=null?$"Drilling {tips.Depth:P0}":now<noteUntil?note:$"{tips.Tip} · {loose.Mode} · {loose.Length:F1} m";
        reading=new(status,now+700,D(a),D(point),loose.Length,diameter,0,loose.Mode,path,tips.Tip,
            ground==null?null:-ground.Normal,tips.Depth*Math.Tau*5,end.Block.Entity,Paint:end.Block.Color);
    }

    readonly record struct Reading(GridSample Sample,WorldTransform Pose,RigidBodyMassProperties Mass,RigidBodyData Body);
    static Reading Read(Session session,End end)
    {
        Verify(session,end,false);
        var p=V(end.Point);
        if(end.Motion==BodyArgs.Motion.Static)
            return new(new(end.Mount,true,p,p,default,default),default,default,default);
        var data=end.Grid.Data;
        var pose=data.GetWorldTransform();
        if(!data.TryGet<RigidBodyData>(out var body) || !data.TryGet<RigidBodyMassProperties>(out var mass) ||
            !(mass.InvMass>0 && float.IsFinite(mass.InvMass)) || !V(mass.InvInertiaTensor).IsFinite)
            throw new InvalidOperationException("No valid dynamic body");
        var center=WorldTransform.Transform(mass.CenterOfMass,pose);
        return new(new(end.Mount,false,p,V(center),V(body.LinearVelocity),V(body.AngularVelocity),mass.InvMass),pose,mass,body);
    }

}
