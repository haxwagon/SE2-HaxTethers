using System.Reflection;
using Keen.VRage.Core.Game.Systems;
using Keen.Game2.Client.WorldObjects.CubeGrids;
using Keen.Game2.Client.WorldObjects.CubeBlocks.Render;
using Keen.Game2.Client.GameSystems.CameraSystems;
using Keen.Game2.Client.GameSystems.GPS;
using Keen.VRage.Core.Render;
using Keen.VRage.DCS.Scenes;
using SE2Core;

namespace HaxTethers.Game;

// The display samples input. Only the server scene may advance a physical line.
[FeatureDeclarations]
internal static class Hooks
{
    static Feature display=null!, towing=null!;
    static readonly object Gate=new();
    static FieldInfo? camera,draw;
    static Instruments? current;
    static bool fired;
    internal static FieldInfo? MountRenderer;
    // Explicit children must leave the render queue before the engine removes a grid root.
    static void BeforeUnload(Session __instance)
    {
        try { BeforeUnloadCore(__instance); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(Hooks), nameof(BeforeUnload), failure); }
    }

    static void BeforeUnloadCore(Session __instance)
    {
        // Dispose cancels the lifetime before the first root leaves the scene.
        if(!__instance.IsUnloading)return;
        lock(Gate){
            if(current==null || current.Session!=__instance)return;
            var old=current;
            current=null;
            old.Leaving=true;
            old.Dispose();
        }
    }
    static void BeforeGridRemoval(GridRenderComponent __instance)
    {
        try { BeforeGridRemovalCore(__instance); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(Hooks), nameof(BeforeGridRemoval), failure); }
    }

    static void BeforeGridRemovalCore(GridRenderComponent __instance)
    {
        lock(Gate)current?.ReleaseRender(__instance,null);
    }
    static void BeforeBlockRemoval(BlockRenderComponent __instance)
    {
        try { BeforeBlockRemovalCore(__instance); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(Hooks), nameof(BeforeBlockRemoval), failure); }
    }

    static void BeforeBlockRemovalCore(BlockRenderComponent __instance)
    {
        lock(Gate)current?.ReleaseRender(null,__instance);
    }

    public static void Declare()
    {
        display=Feature.Define("HaxTethers instruments",f=>{
            f.Prefix(typeof(Session),nameof(Session.RemoveEntityFromScene),typeof(Hooks),nameof(BeforeUnload),
                args:[typeof(Keen.VRage.DCS.Components.Entity)]);
            f.Prefix(typeof(GridRenderComponent),"OnBeforeRemovedFromScene",typeof(Hooks),nameof(BeforeGridRemoval),args:Type.EmptyTypes);
            f.Prefix(typeof(BlockRenderComponent),"Destroy",typeof(Hooks),nameof(BeforeBlockRemoval),args:Type.EmptyTypes);
            MountRenderer=Bind.Field(typeof(BlockRenderComponent),"_renderer",out _);
            var type=typeof(GPSMarkerRenderSessionComponent);
            camera=f.NeedField(type,"_cameraComponent");
            draw=f.NeedField(type,"_debugDraw");
            f.Postfix(typeof(GPSMarkerRenderSessionComponent),"DrawHUDMarkers",typeof(Hooks),nameof(Render));
        });
        Feature.Define("Server tether measurements",f=>
            f.Postfix(typeof(Scene),"Tick",typeof(SurveyLine),nameof(SurveyLine.Tick),args:[typeof(bool)]),display);
        towing=Feature.Define("Powered winch",f=>
            f.Postfix(typeof(Scene),"Tick",typeof(Winch),nameof(Winch.Tick),args:[typeof(bool)]),display);

    }

    public static void Tick()
    {
        BlockContent.Check();
        lock(Gate)
        if(current!=null && (display==null || !display.On || current.Session!=Sessions.Client ||
            current.Server!=Sessions.Server || current.Enabled!=(towing?.On==true)))
        {
            var old=current;
            current=null;
            try { old.Dispose(); }
            catch(Exception e){Log.Write($"Display cleanup failed: {e.Message}");}
        }
    }

    private static void Render(GPSMarkerRenderSessionComponent __instance)
    {
        try { RenderCore(__instance); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(Hooks), nameof(Render), failure); }
    }

    private static void RenderCore(GPSMarkerRenderSessionComponent __instance)
    {
        lock(Gate)Draw(__instance);
    }

    private static void Draw(GPSMarkerRenderSessionComponent __instance)
    {
        var client=Sessions.Client;
        if(client==null || client.IsUnloading || Sessions.Server==null || !ReferenceEquals(client.SessionComponents,__instance.Entity)
           || camera?.GetValue(__instance) is not CameraComponent view
           || !Instruments.Alive(client,view)
           || draw?.GetValue(__instance) is not IDebugDraw renderer) return;
        if(!fired){Log.Write("Hax Tethers controls ready.");fired=true;}
        if(current?.Session!=client || current.Server!=Sessions.Server)
        {
            current?.Dispose();
            current=new Instruments(client,renderer,Sessions.Server,towing?.On==true);
        }
        current.Draw(view);
    }
}
