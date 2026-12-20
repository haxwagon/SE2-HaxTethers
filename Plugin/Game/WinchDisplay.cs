using Hax.Tethers;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Simulation.GameSystems.Permissions;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using V=Keen.VRage.Library.Mathematics.Vector3D;

namespace HaxTethers.Game;

internal sealed partial class Instruments
{
    static readonly string[] WinchKeys=["attach","reel","payout","detach","grabLoose"];
    static readonly string[] WinchDefaults=["Home","PageUp","PageDown","Delete","F"];
    readonly int[] controls=WinchKeys.Select((id,i)=>PluginKeys.GetVirtualKey(id,"Keyboard::"+WinchDefaults[i])).ToArray();
    int previous=-1;
    readonly CarryInput carryInput=new();
    bool sawPause;
    long nextScan;
    readonly List<CubeBlockComponent> parked=new();
    Winch.Display[] lines=[];
    V? glow;
    internal static bool Foreground()
    {
        GetWindowThreadProcessId(GetForegroundWindow(),out var pid);
        return pid==Environment.ProcessId;
    }

    void WinchInput(WorldTransform view)
    {
        glow=null;
        lines=link?.Visible??[];
        if(link==null)return;
        long now=Environment.TickCount64;
        bool foreground=Foreground() && GetAsyncKeyState(0x09)>=0;
        int down=0;
        if(foreground)for(int i=0;i<controls.Length;i++)if(GetAsyncKeyState(controls[i])<0)down|=1<<i;
        if(link.InputPaused && !sawPause)carryInput.Ready(now,false,false);
        if(!carryInput.Ready(now,foreground,down==0 && GetAsyncKeyState(0x12)>=0))
        {
            previous=-1;
            sawPause=link.InputPaused=true;
            Interlocked.Exchange(ref link.Release,0);
            link.Camera=null;
            link.Feed=0;
            Interlocked.Exchange(ref link.Heartbeat,0);
            Interlocked.Exchange(ref link.Pending,null);
            return;
        }
        sawPause=link.InputPaused=false;
        link.Camera=link.Seated?null:new(view,now);
        var state=link.State;
        if(link.ShowingPanel)
        {
            previous=-1;
            link.Feed=0;
            Interlocked.Exchange(ref link.Heartbeat,now);
            return;
        }
        int rising=down&~previous;
        previous=down;
        bool alt=GetAsyncKeyState(0xA4)<0 && GetAsyncKeyState(0x10)>=0 && GetAsyncKeyState(0x11)>=0;
        link.Feed=alt?down switch {2=>-1,4=>1,_=>0}:0;
        Interlocked.Exchange(ref link.Heartbeat,now);
        if(link.Seated){link.Feed=0;return;}
        if(alt && (rising&8)!=0 && (state?.Mode==HookMode.Held || state?.Tip==RopeTip.Magnetic))
            Interlocked.Exchange(ref link.Release,1);
        else if(alt && rising==1 && down==1)Interlocked.Exchange(ref link.Pending,new Winch.Pick(view,now));
        else if(alt && rising==4 && down==4 && state?.Mode!=HookMode.Held)
            Interlocked.Exchange(ref link.Pending,new Winch.Pick(view,now,true));
        else if(rising==16 && down==16 && state?.Mode==HookMode.Held && CanPick() && WinchTerminal.CanGrab(Session) &&
            Winch.IsGuide(Aim(Session,view,out _,3)))
            link.QueueUse(new(view,now,TargetKind:Winch.Target.Guide));
        else if(rising==16 && down==16 && CanPick() && WinchTerminal.CanGrab(Session) &&
            (state is {Mode:HookMode.Held,Tip:not RopeTip.Hook} ||
             lines.Any(l=>l is {Tip:RopeTip.Auger,Mode:HookMode.Attached,B:{} p} && Winch.WithinReach(view,p))))
            link.QueueUse(new(view,now,TargetKind:Winch.Target.Surface));
        else if(rising==16 && down==16 && state is {Mode:HookMode.Held} &&
            CanPick() && WinchTerminal.CanGrab(Session) && !HookUse.HasAction(Session) &&
            Winch.Identify(Aim(Session,view,out _))?.Kind!=MountKind.TowPoint)
            Interlocked.Exchange(ref link.Release,2);
        if(now>=nextScan){
            nextScan=now+300;
            var target=Winch.Nearby(Session,view,parked);
            if(target!=null && !parked.Contains(target))parked.Add(target);
        }
        if(state?.Mode==HookMode.Held || !CanPick() || !WinchTerminal.CanGrab(Session))return;
        if(HookUse.HoveredDrum(Session) is {} hovered && !parked.Contains(hovered))parked.Add(hovered);
        double nearest=double.PositiveInfinity;
        Winch.Pick? pick=null;
        bool native=HookUse.HasAction(Session);
        foreach(var line in lines){
            if(line is {Mode:HookMode.Attached,Tip:RopeTip.Auger,B:{} point} && Winch.WithinReach(view,point)){
                glow=point;return;
            }
            if(native || line is not {Mode:HookMode.Loose,B:{} tip,A:{} mouth} ||
                !Winch.WithinReach(view,tip) || (tip-view.Position).Length()>=nearest)continue;
            nearest=(tip-view.Position).Length();
            glow=tip;
            pick=new(view,now,TargetKind:Winch.Target.Loose,Expected:mouth);
        }
        foreach(var block in parked){
            if(!CanGrabParked(block,view,out var tip) || (tip-view.Position).Length()>=nearest ||
                Match(block,lines,Local(block.Data.GetWorldTransform(),Winch.Identify(block)!.Offset)) is {Mode:not HookMode.Stowed})continue;
            if(native && !HookUse.Hovered(block))continue;
            nearest=(tip-view.Position).Length();
            glow=tip;
            pick=new(view,now,TargetKind:Winch.Target.Parked,Definition:block.Definition.Guid,Expected:tip);
        }
        if(native || pick==null)return;
        if(Aim(Session,view,out var ambiguous,nearest)!=null || ambiguous){glow=null;return;}
        if(rising==16 && down==16)link.QueueUse(pick);
    }

    bool CanGrabParked(CubeBlockComponent drum,WorldTransform view,out V point)
    {
        point=default;
        if(!Valid(drum) || drum.BuildProgress<1 || drum is not PowerableBlockComponent {Functional:true,Enabled:true,Supplied:true} || Winch.Identify(drum) is not {Kind:MountKind.Winch} fitting)return false;
        point=Winch.Parked(drum,fitting);
        if(!Winch.WithinReach(view,point) && !(HookUse.Hovered(drum) && (view.Position-point).Length()<=3))return false;
        var parts=Session.SessionComponents.Components;
        var player=parts.OfType<ClientPlayersSessionComponent>().FirstOrDefault();
        var permissions=parts.OfType<PermissionsSessionComponent>().FirstOrDefault();
        return player!=null && player.LocalPlayerIdentity.IsValid() &&
            permissions?.IsOwner(drum.Grid.Entity,player.LocalPlayerIdentity)==true;
    }

    void DrawWinches(WorldTransform view)
    {
        foreach(var line in lines)if(line.Mode!=HookMode.Stowed)DrawLine(view,line);
    }

    void DrawLine(WorldTransform view,Winch.Display state)
    {
        if(state.A is not {} a || state.B is not {} b || (a-view.Position).Length()>450)return;
        var color=state.Fraction>.8?new ColorSRGB(255,106,55):Cyan;

        if(state.Path is {Length:>1} samples)
        {
            V? axis=state.Axis??(state.Mode==HookMode.Held?WorldTransform.TransformDirection(V.UnitX,view):null);
            var inlet=axis is {} along?b-along*(.145*Winch.ModelScale(state.Diameter)):b;
            // Preserve a visible single-pixel trace when the actual 8/24/80 mm
            // diameter falls below pixel coverage or a material is unavailable.
            for(int i=1;i<samples.Length;i++)
            {
                var from=Point(samples[i-1]);var to=i==samples.Length-1?inlet:Point(samples[i]);
                if(!cableRenderer.Draw(from,to,state.Diameter) || (view.Position-from).Length()>state.Diameter*650 || state.Fraction>.8)
                    mesh!.AddLine(from,to,state.Fraction>.8?color:new ColorSRGB(250,184,59),true);
            }
        }
    }

    static V Point(Hax.Tethers.Vector3d v)=>new(v.X,v.Y,v.Z);
}
