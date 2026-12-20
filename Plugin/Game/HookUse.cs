using System.Reflection;
using Keen.Game2.Client.GameSystems.Interaction;
using Keen.Game2.Client.UI.HUD.Interaction;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Localization;
using Keen.VRage.Library.Utils;
using SE2Core;
using Hax.Tethers;

namespace HaxTethers.Game;

[FeatureDeclarations]
internal static class HookUse
{
    static Feature use=null!;
    static FieldInfo? cached;
    static volatile WeakReference<HookAction>? hovering;
    static volatile WeakReference<InteractorEntityComponent>? occupied;
    internal static bool HasAction(Session client)=>occupied!=null && occupied.TryGetTarget(out var source)
        && source.Entity.Scene==client.Scene && source.UseActionAvailable;
    public static void Declare()=>use=Feature.Define("Winch hover actions",f=>
    {
        var type=typeof(InteractorEntityComponent);
        cached=f.NeedField(type,"_useAction");
        f.Postfix(type,"TryCreateUseAction",typeof(HookUse),nameof(Replace));
        f.Postfix(type,"ProcessDummies",typeof(HookUse),nameof(Refresh));
    });

    internal static bool Hovered(CubeBlockComponent block)=>hovering!=null && hovering.TryGetTarget(out var action) &&
        action.Active && action.Entity==block.Entity;
    internal static CubeBlockComponent? HoveredDrum(Session client)
    {
        if(hovering==null || !hovering.TryGetTarget(out var action) || !action.Active ||
            action.Entity.Scene!=client.Scene || action.ModelDummy.Name!="HaxWinchGrab")return null;
        return action.Entity.TryGet<CubeBlockComponent>();
    }

    // ProcessDummies retains an existing action for the same dummy, even when
    // the drum or the held end changes state without the user looking away.
    static void Refresh(InteractorEntityComponent __instance)
    {
        try { RefreshCore(__instance); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(HookUse), nameof(Refresh), failure); }
    }

    static void RefreshCore(InteractorEntityComponent __instance)
    {
        if(__instance.UseActionAvailable && (occupied==null || !occupied.TryGetTarget(out var old) || old!=__instance))
            occupied=new(__instance);
        if(cached?.GetValue(__instance) is HookAction action)action.UpdateHint();
    }

    static void Replace(ref UseAction? __result)
    {
        try { ReplaceCore(ref __result); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(HookUse), nameof(Replace), failure); }
    }

    static void ReplaceCore(ref UseAction? __result)
    {
        if(__result is not UseTerminalAction src || src.ModelDummy.Name is not ("HaxWinchGrab" or "HaxTowAttach") ||
            Winch.Identify(src.Entity.TryGet<CubeBlockComponent>()) is not {} part)return;
        bool attach=part.Kind==MountKind.TowPoint;
        if(src.ModelDummy.Name!=(attach?"HaxTowAttach":"HaxWinchGrab"))return;
        __result=new HookAction(src,part);
    }

    sealed class HookAction(UseTerminalAction src,Winch.Hardware part)
        :UseTerminalAction(src.ModelDummy,src.Entity,src.Interactor,src.Definition)
    {
        string? last;
        internal bool Active=>_hint!=null;
        bool CanUse(Winch.Display? state)=>part.Kind==MountKind.TowPoint ?
            Occupied()?state?.Mode!=HookMode.Held:state is {Mode:HookMode.Held,Tip:RopeTip.Hook} && state.Diameter==part.Size.Diameter :
            state?.Mode!=HookMode.Held && !Occupied();

        bool Occupied()
        {
            if(Winch.Current is not {} link || Entity.TryGet<CubeBlockComponent>() is not {} block ||
                !Instruments.Valid(link.Client,block))return true;
            var mouth=Keen.VRage.Core.WorldTransform.Transform(part.Offset,block.Data.GetWorldTransform());
            if(part.Kind==MountKind.TowPoint)
                return Instruments.Match(block,link.Visible,mouth,true) is { Mode:HookMode.Attached,Tip:RopeTip.Hook };
            return Instruments.Match(block,link.Visible,mouth) is {Mode:not HookMode.Stowed};
        }

        internal void UpdateHint()
        {
            if(_hint==null)return;
            bool ready=CanUse(Winch.Current?.State);
            string key=part.Kind==MountKind.TowPoint ?
                ready?(Occupied()?"HaxTethers_Unhook":"HaxTethers_AttachHook"):Occupied()?"HaxTethers_Occupied":"HaxTethers_NeedHook" :
                ready?"HaxTethers_GrabHook":"HaxTethers_AlreadyDeployed";
            if(key==last)return;
            _hint.Text=Singleton<TextManager>.Instance.GetText(LocKey.FromString(key));
            last=key;
        }

        protected override void PopulateHint(InteractionHintScreenViewModel hint)
        {
            base.PopulateHint(hint);
            hovering=new(this);
            last=null;
            use.Run(UpdateHint);
        }
        public override void InteractSecondaryStart()=>OpenTerminal(Definition.PrimaryScreen);
        public override void InteractPrimaryStart()=>use.Run(()=>{
            long now=Environment.TickCount64;
            if(Winch.Current is not {} link || link.InputPaused || link.Seated || link.State is {Mode:HookMode.Held,Tip:not RopeTip.Hook} || link.ShowingPanel || !Instruments.CanPick() ||
                !WinchTerminal.CanGrab(link.Client) || link.Camera is not {} camera || now-camera.Time>250 ||
                !CanUse(link.State) || Entity.TryGet<CubeBlockComponent>() is not {} block ||
                !Instruments.Valid(link.Client,block))return;
            link.QueueUse(new(camera.View,now,TargetKind:Winch.Target.Native,Definition:block.Definition.Guid,
                Expected:block.Data.GetWorldTransform().Position));
        });
    }
}

internal sealed partial class Instruments
{
    internal static bool CanPick()=>Foreground() && GetAsyncKeyState(0x12)>=0 &&
        GetAsyncKeyState(0x11)>=0 && GetAsyncKeyState(0x10)>=0;
}
