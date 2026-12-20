using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using Hax.Tethers;
using Keen.Game2.Client.UI.TerminalScreen.ControlPanel;
using Keen.Game2.Client.UI.HUD.Toolbar.ToolbarTiles;
using Keen.Game2.Simulation.GameSystems.Toolbars;
using Keen.Game2.Simulation.GameSystems.Toolbars.Actions;
using Keen.Game2.Simulation.StreamedUI.Terminal.ControlPanel;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Toolbar;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Tools;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.Definitions;
using Keen.VRage.DCS.ObjectBuilders;
using Keen.VRage.Library.UI.PropertyInspector;
using Keen.VRage.Multiplayer.SecureIds;
using SE2Core;

namespace HaxTethers.Game;

// The native button action serializes just the declaring type and method name.
// Resolve only our own explicit buttons. Never register a new replicated type.
internal sealed class WinchButtons
{
    [Label("HaxTethers_ReelIn"),ActionIcon("ActionIconButton")] public void ReelIn(){}
    [Label("HaxTethers_ReelOut"),ActionIcon("ActionIconButton")] public void ReelOut(){}
    [Label("HaxTethers_Stop"),ActionIcon("ActionIconButton")] public void Stop(){}
    [Label("HaxTethers_GoTo"),ActionIcon("ActionIconButton")] public void GoTo(){}
    [Label("HaxTethers_Control"),ActionIcon("ActionIconTool")] public void Control(){}
    [Label("HaxTethers_Lock"),ActionIcon("ActionIconEnabled")] public void Lock(){}
    [Label("HaxTethers_Unlock"),ActionIcon("ActionIconEnabled")] public void Unlock(){}
    [Label("HaxTethers_AutoLock"),ActionIcon("ActionIconEnabled")] public void AutoLock(){}
    [Label("HaxTethers_AutoOn"),ActionIcon("ActionIconEnabled")] public void AutoOn(){}
    [Label("HaxTethers_AutoOff"),ActionIcon("ActionIconEnabled")] public void AutoOff(){}
}

[FeatureDeclarations]
internal static class WinchToolbar
{
    static readonly HashSet<Guid> composites=[
        new("43bcb233-fe3a-5993-bee6-113c9d53e69d"),new("6e0d019d-f7db-5062-a059-b4f53cad37ca"),
        new("20462e9e-e244-8649-8a1f-5657001527c8"),new("fe7b8fc7-56f7-88b0-b771-b5c8816f089f"),
        new("24cd08ea-908d-8404-91a2-8158731448d0"),new("743ffab6-b21b-821c-9999-d9bc296adb57")];
    static readonly Dictionary<string,MethodInfo> buttons=typeof(WinchButtons)
        .GetMethods(BindingFlags.Instance|BindingFlags.Public|BindingFlags.DeclaredOnly).ToDictionary(m=>m.Name);
    static readonly ConditionalWeakTable<Winch.Link,ConcurrentDictionary<EntityId,RopeTip>> known=new();
    internal static void Publish(Winch.Link link,EntityId id,RopeTip tip)=>known.GetOrCreateValue(link)[id]=tip;
    [ThreadStatic] static bool magnetic;
    [ThreadStatic] static bool single;
    public static void Declare()=>Feature.Define("Winch toolbar",f=>{
        var t=typeof(WinchToolbar);
        var edit=typeof(ControlPanelToolbarViewModel);
        f.Prefix(edit,"EditTile",t,nameof(One),args:[typeof(ControlPanelEntityViewModel),typeof(ToolbarTileViewModel)]);
        f.Prefix(edit,"EditTile",t,nameof(Group),args:[typeof(ControlPanelGroupModel),typeof(ToolbarTileViewModel)]);
        f.Postfix(edit,"EditTile",t,nameof(EndEdit),allOverloads:true);
        f.Postfix(typeof(StreamedControlPanelSessionComponent),"GetAvailableActions",t,nameof(Offer),
            args:[typeof(BlockToolsDefinition),typeof(EntityCompositeDefinition)]);
        f.Prefix(typeof(DetailModelButtonToolbarAction),"get_Method",t,nameof(Method));
        f.Prefix(typeof(DetailModelButtonToolbarAction),"TryRun",t,nameof(Run));
        f.Prefix(typeof(BlockToolbarServerComponent),"TrySetTile",t,nameof(BindTool),
            args:[typeof(ToolbarSelection),typeof(Entity),typeof(IToolbarAction)]);
        f.Postfix(typeof(PistonBlockToolComponent),"SetVelocityOnAllBlocks",t,nameof(Operate));
    });
    static bool IsMagnet(EntityId id)=>Winch.Current is {} link && known.TryGetValue(link,out var map) &&
        map.TryGetValue(id,out var tip) && tip==RopeTip.Magnetic;
    static void One(ControlPanelEntityViewModel block)
    {
        try { OneCore(block); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(WinchToolbar), nameof(One), failure); }
    }

    static void OneCore(ControlPanelEntityViewModel block){
        single=true;magnetic=IsMagnet(block.Model.EntityId);
    }
    static IEnumerable<EntityId> Members(ControlPanelGroupModel group)
    {
        foreach(var id in group.BlockIds)yield return id;
        foreach(var child in group.SubGroups)foreach(var id in Members(child))yield return id;
    }
    static void Group(ControlPanelGroupModel groupModel)
    {
        try { GroupCore(groupModel); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(WinchToolbar), nameof(Group), failure); }
    }

    static void GroupCore(ControlPanelGroupModel groupModel){
        single=false;magnetic=Members(groupModel).All(IsMagnet);
    }
    static void EndEdit()
    {
        try { EndEditCore(); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(WinchToolbar), nameof(EndEdit), failure); }
    }

    static void EndEditCore(){single=magnetic=false;}
    static void Offer(BlockToolsDefinition? tools,EntityCompositeDefinition block,List<IToolbarAction> __result)
    {
        try { OfferCore(tools, block, __result); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(WinchToolbar), nameof(Offer), failure); }
    }

    static void OfferCore(BlockToolsDefinition? tools,EntityCompositeDefinition block,List<IToolbarAction> __result)
    {
        if(!composites.Contains(block.Guid))return;
        foreach(var (name,method) in buttons){
            var action=Enum.Parse<DrumAction>(name);
            if(action==DrumAction.Control && (!single || tools==null || !tools.ToolPrefabs.ContainsKey(typeof(PistonBlockToolAction))))continue;
            if(action is >=DrumAction.Lock and <=DrumAction.AutoOff && !magnetic)continue;
            __result.Add(new DetailModelButtonToolbarAction(method));
        }
    }
    static bool Own(DetailModelButtonToolbarAction button)=>button.DetailModelType==typeof(WinchButtons).FullName;
    static bool Method(DetailModelButtonToolbarAction __instance,ref MethodInfo? __result)
    {
        try { return MethodCore(__instance, ref __result); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(WinchToolbar), nameof(Method), failure); return true; }
    }

    static bool MethodCore(DetailModelButtonToolbarAction __instance,ref MethodInfo? __result)
    {
        if(!Own(__instance))return true;
        __result=buttons.GetValueOrDefault(__instance.MethodName??"");
        return false;
    }
    static bool Run(DetailModelButtonToolbarAction __instance,Entity block,ref bool __result)
    {
        try { return RunCore(__instance, block, ref __result); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(WinchToolbar), nameof(Run), failure); return true; }
    }

    static bool RunCore(DetailModelButtonToolbarAction __instance,Entity block,ref bool __result)
    {
        if(!Own(__instance))return true;
        __result=Winch.Current is {} link && block.Scene==link.Server.Scene && block.TryGet<CubeBlockComponent>() is {} drum &&
            buttons.ContainsKey(__instance.MethodName??"") && Enum.TryParse<DrumAction>(__instance.MethodName,out var cmd) &&
            Winch.Run(link,drum,cmd);
        return false;
    }
    // Let SE2 assign a specific block before converting the button into a
    // hold-to-run tool. Picking a stock tool in the editor targets the kind.
    static void BindTool(Entity target,ref IToolbarAction action)
    {
        try { BindToolCore(target, ref action); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(WinchToolbar), nameof(BindTool), failure); }
    }

    static void BindToolCore(Entity target,ref IToolbarAction action)
    {
        if(action is DetailModelButtonToolbarAction {MethodName:nameof(WinchButtons.Control)} b && Own(b) &&
           Winch.Identify(target.TryGet<CubeBlockComponent>()) is {Kind:MountKind.Winch})
            action=new PistonBlockToolAction();
    }
    static void Operate(PistonBlockToolComponent __instance,bool active,bool extend)
    {
        try { OperateCore(__instance, active, extend); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(WinchToolbar), nameof(Operate), failure); }
    }

    static void OperateCore(PistonBlockToolComponent __instance,bool active,bool extend)
    {
        if(Winch.Current is not {} link || __instance.Entity.Scene!=link.Server.Scene ||
            !link.Server.Scene.IsCurrentThreadDCS())return;
        var command=extend?DrumAction.ReelIn:DrumAction.ReelOut;
        if(!active){Winch.EndTool(link,__instance,command);return;}
        if(!Instruments.Foreground())return;
        __instance.Entity.TryGet<BlockToolTargetsComponent>()?.EnumerateBlocks(entity=>{
            if(entity.TryGet<CubeBlockComponent>() is {} b && Winch.Identify(b) is {Kind:MountKind.Winch})
                Winch.Run(link,b,command,__instance);
        });
    }
}
