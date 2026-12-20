using System.Runtime.CompilerServices;
using Keen.Game2.Simulation;
using Keen.Game2.Simulation.Utils;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.GameSystems.GameTimes;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Core.Game.Utils;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.Scenes;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Physics.Data;
using Hax.Tethers;
using SE2Core;
using V=Hax.Tethers.Vector3d;

namespace HaxTethers.Game;

// Pass immutable measurements to the server thread. A geometric correspondence
// is sufficient for diagnostics only. It must never authorize impulse writes.
internal static class SurveyLine
{
    internal sealed record Anchor(Guid Definition, Vector3D Position);
    internal sealed record Request(Session Server,Anchor A,Anchor B,LineSpec Profile,double Length);
    sealed record Report(Request Owner,string Text);
    static volatile Request? requested;
    static volatile Report? report;
    static readonly ConditionalWeakTable<Session,Probe> probes=new();
    static bool firstTick=true;

    internal static void Clear(){requested=null;report=null;}
    internal static void Select(CubeBlockComponent a,CubeBlockComponent b,LineSpec profile,double rest)
    {
        Clear();
        if(Sessions.Server is not { } server || rest<=0)return;
        Anchor Capture(CubeBlockComponent c)=>new(c.Definition.Guid,c.Data.GetWorldTransform().Position);
        requested=new(server,Capture(a),Capture(b),profile,rest);
    }

    internal static string Reading=>report is { } r && ReferenceEquals(requested,r.Owner)?r.Text:"Waiting for server sample";

    internal static void Tick(Scene __instance)
    {
        try { TickCore(__instance); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(SurveyLine), nameof(Tick), failure); }
    }

    internal static void TickCore(Scene __instance)
    {
        var server=Sessions.Server;
        if(server==null || server.Scene!=__instance || server.IsUnloading ||
           !__instance.IsCurrentThreadDCS() || server.TryGet<ILoadingPhase>()?.SyncLoading==true)return;
        var clock=server.Get<IGameTime>();
        if(clock.DeltaTime!=UpdateTime.TIME_PER_FRAME)return;
        if(firstTick)
        {
            Log.Write($"Server simulation observed · dt {clock.DeltaTime.TotalSeconds:R} s · survey is read-only");
            firstTick=false;
        }
        var request=requested;
        if(request==null || request.Server!=server)
        {
            if(probes.TryGetValue(server,out var old))
            {
                probes.Remove(server);
                old.Dispose();
            }
            return;
        }
        var probe=probes.GetOrCreateValue(server);
        var sample=probe.Sample(request,clock.FrameTime.Ticks,clock.DeltaTime.TotalSeconds);
        if(sample!=null)report=new(request,sample);
    }

    internal static CubeBlockComponent? Find(Session server,Anchor point)
    {
        CubeBlockComponent? candidate=null;
        int hits=0,visited=0;
        foreach(var entity in server.GetEntitiesOfType<CubeGridComponent>())
        {
            if(++visited>128)return null;
            var grid=entity.TryGet<CubeGridComponent>();
            if(grid==null || grid.GridClosing)continue;
            MatrixD transform=grid.Data.GetWorldTransform();
            var p=(Vector3)Vector3D.Transform(point.Position,MatrixD.Invert(transform));
            // Probe the block centre along all three local axes, then verify
            // definition and centre independently. Reject ambiguous overlaps.
            foreach(var axis in new[]{Vector3.UnitX,Vector3.UnitY,Vector3.UnitZ})
            {
                if(!grid.TryGetClosestIntersectedBlock(p-axis*.12f,p+axis*.12f,out _,out var block).HasValue ||
                    block==null || block.IsDestroyed || block.Definition.Guid!=point.Definition ||
                    (block.Data.GetWorldTransform().Position-point.Position).Length()>.05)continue;
                candidate=block;hits++;break;
            }
        }
        return hits==1?candidate:null;
    }

    sealed class Probe:IDisposable
    {
        Request? last;
        readonly WeakComponentReference<CubeBlockComponent> aRef=new(),bRef=new();
        readonly WeakComponentReference<CubeGridComponent> gridA=new(),gridB=new();
        public void Dispose(){aRef.Dispose();bRef.Dispose();gridA.Dispose();gridB.Dispose();}
        Tether? line;
        long tick=-1;
        static V Convert(Vector3D a)=>new(a.X,a.Y,a.Z);
        static Point? Read(Session server,CubeBlockComponent block,out double kg)
        {
            kg=0;
            if(!Instruments.Valid(server,block))return null;
            var data=block.Grid.Data;
            if(!data.TryGet<RigidBodyData>(out var body) ||
               !data.TryGet<RigidBodyMassProperties>(out var mass))return null;
            kg=mass.Mass;
            var anchor=block.Data.GetWorldTransform().Position;
            var com=WorldTransform.Transform(mass.CenterOfMass,data.GetWorldTransform());
            var v=Convert(body.LinearVelocity)+V.Cross(Convert(body.AngularVelocity),Convert(anchor-com));
            return new(Convert(anchor),v);
        }
        internal string? Sample(Request input,long now,double dt)
        {
            if(!ReferenceEquals(input,last))
            {
                last=input;
                line=null;
                aRef.Component=Find(input.Server,input.A);bRef.Component=Find(input.Server,input.B);
                if(aRef.Component==null || bRef.Component==null || aRef.Component.Grid==bRef.Component.Grid)
                    return "Unresolved server anchors";
                gridA.Component=aRef.Component.Grid;gridB.Component=bRef.Component.Grid;
                line=new(input.Profile,input.Length);
                tick=-1;
            }
            if(line==null || now<=tick)return null;
            var a=aRef.Component;var b=bRef.Component;
            if(a==null || b==null || gridA.Component!=a.Grid || gridB.Component!=b.Grid)
                {line=null;return "Endpoint removed or grid changed";}
            tick=now;
            if(Read(input.Server,a,out var ma) is not { } left || Read(input.Server,b,out var mb) is not { } right || a.Grid==b.Grid)
            {
                line=null;
                return "Body or anchor unavailable";
            }
            var step=line.Step(left,right,dt);
            if(!line.Connected)line=null;
            if(now%TimeSpan.TicksPerSecond < dt*TimeSpan.TicksPerSecond)
                Log.Write($"Survey t={now} dt={dt:R} masses={ma:F1},{mb:F1} speed={step.SeparationSpeed:F3} load={step.Load:F1}");
            return $"{step.State}   {step.Load:F0} N   {step.SeparationSpeed:F2} m/s";
        }
    }
}
