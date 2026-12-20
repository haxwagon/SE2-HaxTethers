using System.Reflection;
using Keen.Game2.Client.UI.TerminalScreen.ControlPanel;
using Keen.Game2.Simulation.StreamedUI.Terminal.ControlPanel.BlockDetails;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Serialization;
using Keen.VRage.UI.Shared.ObjectInspector.Core;
using SE2Core;

namespace HaxTethers.Game;

internal sealed partial class BlockSection
{
    // The small rear connector supplies a conveyor. Its parking option doesn't
    // control the rope brake and must not make P detach the rear connection.
    static FieldInfo? models,parking;
    static void DefineParking()
    {
        Feature.Define("Winch parking exclusion",f=>{
            var alignment=typeof(MechanicalBlockCounterpartAlignmentComponent);
            parking=f.NeedField(alignment,"_useForParking");
            f.Postfix(alignment,"Init",typeof(BlockSection),nameof(InitializeBrake));
            f.Prefix(alignment,"set_UseForParking",typeof(BlockSection),nameof(GuardBrake));
        });
        Feature.Define("Winch property list",f=>{
            models=f.NeedField(typeof(TerminalInspectorViewModel),"_models");
            f.Prefix(typeof(ObjectInspectorViewModel),"InjectMember",typeof(BlockSection),nameof(ShowMember),
                args:[typeof(MemberReference)]);
        });
    }
    static bool Drum(MechanicalBlockCounterpartAlignmentComponent component)=>
        component.Entity.TryGet<CubeBlockComponent>() is {} block && Supports(block.Definition.Guid);
    static void InitializeBrake(MechanicalBlockCounterpartAlignmentComponent __instance)
    {
        if(Drum(__instance))parking!.SetValue(__instance,false);
    }
    static void GuardBrake(MechanicalBlockCounterpartAlignmentComponent __instance,ref bool value)
    {
        if(value && Drum(__instance))value=false;
    }
    static bool ShowMember(ObjectInspectorViewModel __instance,MemberReference member)
    {
        if(__instance is not TerminalInspectorViewModel || member.MemberInfo.DeclaringType!=typeof(MechanicalBlockAlignmentDetailModel) ||
            member.MemberInfo.Name!=nameof(MechanicalBlockAlignmentDetailModel.UseForParking))return true;
        if(models?.GetValue(__instance) is not System.Collections.IEnumerable items)return true;
        bool winch=false;
        foreach(var model in items.OfType<BlockVisualsBlockDetailModel>()){
            if(model.BlockDefinition is not {} definition || !Supports(definition.Guid))return true;
            winch=true;
        }
        return !winch;
    }
}
