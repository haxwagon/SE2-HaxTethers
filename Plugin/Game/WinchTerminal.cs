using System.Reflection;
using Keen.Game2.Client.UI.InGame;
using Keen.VRage.Core.Game.Systems;
using SE2Core;

namespace HaxTethers.Game;

// The winch lives in BlockSection. Ignore pickup shortcuts while menus own input.
[FeatureDeclarations]
internal static class WinchTerminal
{
    static FieldInfo? menu,terminal;
    public static void Declare()=>Feature.Define("Winch input guard",f=>{
        menu=f.NeedField(typeof(SessionInGameUISessionComponent),"_inGameMenuScreen");
        terminal=f.NeedField(typeof(SessionInGameUISessionComponent),"_terminalScreen");
    });
    internal static bool CanGrab(Session session)
    {
        var ui=session.SessionComponents.Components.OfType<SessionInGameUISessionComponent>().FirstOrDefault();
        return ui!=null && menu!=null && terminal!=null && menu.GetValue(ui)==null && terminal.GetValue(ui)==null;
    }
}
