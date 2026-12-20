using System.Reflection;
using System.Runtime.Loader;
internal static class ToolbarCheck
{
    internal static void Run(Assembly asm,Type hooks,string folder)
    {
        var harmony=AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(folder,"0Harmony.dll"));
        var type=harmony.GetType("HarmonyLib.Harmony")!;
        var h=Activator.CreateInstance(type,"hax.toolbar.check")!;
        var method=harmony.GetType("HarmonyLib.HarmonyMethod")!;
        var patch=type.GetMethods().Single(m=>m.Name=="Patch" && m.GetParameters().Length>=5);
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
        const string root="Keen.Game2.";
        const string sim=root+"Simulation.";
        const string edit=root+"Client.UI.TerminalScreen.ControlPanel.ControlPanelToolbarViewModel";
        const string button=sim+"GameSystems.Toolbars.Actions.DetailModelButtonToolbarAction";
        static Type Game(string name)=>AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType(name)).OfType<Type>().Single();
        foreach(var (name,target,first,handler,position) in new[]{
            (edit,"EditTile","ControlPanelEntityViewModel","One",1),
            (edit,"EditTile","ControlPanelGroupModel","Group",1),
            (edit,"EditTile","ControlPanelEntityViewModel","EndEdit",2),
            (edit,"EditTile","ControlPanelGroupModel","EndEdit",2),
            (sim+"StreamedUI.Terminal.ControlPanel.StreamedControlPanelSessionComponent","GetAvailableActions","EntityCompositeDefinition","Offer",2),
            (button,"get_Method","","Method",1),
            (button,"TryRun","","Run",1),
            (sim+"WorldObjects.CubeBlocks.Toolbar.BlockToolbarServerComponent","TrySetTile","Entity","BindTool",1),
            (sim+"WorldObjects.CubeBlocks.Tools.PistonBlockToolComponent","SetVelocityOnAllBlocks","","Operate",2)
        }){
            var original=Game(name).GetMethods(flags).Single(m=>m.Name==target && (first=="" ||
                (handler!="BindTool" || m.GetParameters().Length==3) && m.GetParameters().Any(p=>p.ParameterType.Name==first)));
            var hm=Activator.CreateInstance(method,new object[]{hooks.GetMethod(handler,flags)!});
            object?[] args=new object?[patch.GetParameters().Length];args[0]=original;args[position]=hm;
            patch.Invoke(h,args);
        }
        var buttonType=Game(button);
        var marker=asm.GetType("HaxTethers.Game.WinchButtons")!;
        int count=0;
        foreach(var action in marker.GetMethods(BindingFlags.Instance|BindingFlags.Public|BindingFlags.DeclaredOnly)){
            var tile=Activator.CreateInstance(buttonType,action);
            var resolved=buttonType.GetProperty("Method")!.GetValue(tile);
            if(!Equals(action,resolved))throw new Exception($"Toolbar method failed: {action.Name}");
            count++;
        }
        Console.WriteLine($"PASS 9 native toolbar patches, {count} winch actions");
    }
}
