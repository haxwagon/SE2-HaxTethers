using System.Collections.Concurrent;
using Hax.Tethers;
using Avalonia.Controls;
using Keen.Game2.Client.UI.Library.Controls.ContentControls;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.Scenes;
using Keen.VRage.Multiplayer.SecureIds;
using SE2Core;

namespace HaxTethers.Game;

internal sealed partial class BlockSection
{
    static readonly Guid Light=new("dc2f91e4-5f35-8256-9358-3f39c08f7ef3");
    static readonly Guid Heavy=new("4f1258f4-26aa-8132-9427-63a2af596be2");
    static readonly Guid Industrial=new("9f7d11fa-6fd3-52fa-9104-4ed7058dfaad");
    static bool Supports(Guid guid)=>guid==Light || guid==Heavy || guid==Industrial;
    static void Define(Feature f)=>f.Postfix(typeof(Scene),"Tick",typeof(BlockSection),nameof(ServerTick),args:[typeof(bool)]);

    sealed class Selection(EntityId id,Guid guid)
    {
        public readonly EntityId Id=id;
        public readonly Guid Guid=guid;
        public volatile string Summary="Reading winch…";
        public long Seen;
        internal volatile Settings? State;
        public volatile string Warning="";
    }
    sealed record Settings(double Min,double Max,double Goal,RopeTip Tip,bool Auto,bool Locked,int Reel);
    sealed record Request(Winch.Link Link,Selection Item,long Time,DrumAction? Action=null,RopeTip? Tip=null,Settings? Limits=null,int Field=-1);
    static readonly ConcurrentQueue<Request> pendingCommands=new();
    static Selection[]? current;
    Selection[]? panel;
    TextBlock? status,instruction;
    StackPanel? magnetic;
    Choice? automatic,tips,locks,reel;
    readonly List<SliderControl> sliders=new();
    bool updating;
    Control Create((EntityId Id,Guid Guid)[] blocks)
    {
        var items=panel=blocks.Select(b=>new Selection(b.Id,b.Guid)).ToArray();
        var item=items[0];
        var guid=item.Guid;
        var body=new StackPanel{Spacing=7};
        var spec=guid==Industrial?LineSpec.Industrial:guid==Heavy?LineSpec.Heavy:LineSpec.Light;
        body.Children.Add(Label(items.Length>1?$"Winches · {items.Length}":$"Winch   /   {spec.Diameter*1000:0} mm",19));
        if(items.All(i=>i.Guid==guid))body.Children.Add(Label($"{spec.RatedKg:N0} kg per line at 1 g · {spec.WorkingLoad/1000:F1} kN rated",14));
        body.Children.Add(status=Label(item.Summary));
        void Send(DrumAction? action=null,RopeTip? tip=null,Settings? settings=null,int field=-1)
        {
            if(Matches() && panel==items && Winch.Current is {} link && Instruments.Foreground())
                foreach(var drum in items){
                    if(drum.State is {} current &&
                        (tip==current.Tip || action==DrumAction.Lock&&current.Locked || action==DrumAction.Unlock&&!current.Locked ||
                         action==DrumAction.AutoOn&&current.Auto || action==DrumAction.AutoOff&&!current.Auto))continue;
                    pendingCommands.Enqueue(new(link,drum,Environment.TickCount64,action,tip,settings,field));
                }
        }
        sliders.Clear();
        tips=new Choice(body,"Tip",["Hook","Magnetic","Auger"],i=>Send(tip:(RopeTip)i));
        body.Children.Add(instruction=Label("",14));
        body.Children.Add(magnetic=new StackPanel{Spacing=5,IsVisible=false});
        automatic=new Choice(magnetic,"Auto-lock",["On","Off"],i=>Send(i==0?DrumAction.AutoOn:DrumAction.AutoOff));
        locks=new Choice(magnetic,"Magnet",["Lock","Unlock"],i=>Send(i==0?DrumAction.Lock:DrumAction.Unlock));
        reel=new Choice(body,"Reel",["In","Stop","Out"],i=>Send(i==0?DrumAction.ReelIn:i==1?DrumAction.Stop:DrumAction.ReelOut));
        body.Children.Add(Command("Go to length",()=>Send(DrumAction.GoTo)));
        void LengthSlider(string name,int index)
        {
            var caption=Label(name);
            var slider=new SliderControl{Minimum=index==1?10:1,Maximum=1000,Increment=1,Rounding=0,
                IsSnapToTickEnabled=true,TickFrequency=1,MinHeight=30,Name="PART_Slider",FormatString="{0:0}",IsEnabled=false};
            sliders.Add(slider);
            slider.ValueChanged+=(_,_)=>Guard(()=>{
                double value=Math.Max(.15,Math.Round(slider.Value)/10);
                caption.Text=$"{name}    {value:0.##} m";
                if(updating || panel!=items || !slider.IsEnabled || item.State is not {} state)return;
                // Preserve each drum's other limits. Apply the requested field independently.
                if(items.Length>1){
                    var requested=index==0?state with{Min=value}:index==1?state with{Max=value}:state with{Goal=value};
                    Send(settings:requested,field:index);
                    return;
                }
                double Read(int i)=>Math.Max(.15,Math.Round(sliders[i].Value)/10);
                var min=Read(0);var max=Read(1);
                if(min>max){if(index==0)min=max;else max=min;}
                var goal=Math.Clamp(Read(2),min,max);
                var changed=state with {Min=min,Max=max,Goal=goal};
                SetSliders(changed);
                Send(settings:changed,field:index);
            });
            TerminalRow.Add(body,caption,slider);
        }
        LengthSlider("Minimum length",0);
        LengthSlider("Maximum payout",1);
        LengthSlider("Target length",2);
        body.Children.Add(Label("Reeling continues after you leave. A tight line stops the drum. Attached lines keep at least 1 m.",14));
        return body;
    }
    void SetSliders(Settings state)
    {
        updating=true;
        try{
            double[] values=[state.Min,state.Max,state.Goal];
            for(int i=0;i<3;i++){
                sliders[i].Value=Math.Floor(values[i]*10+.0001);
                sliders[i].IsEnabled=true;
            }
        }finally{updating=false;}
    }
    void Refresh()
    {
        if(panel==null || status==null)return;
        var item=panel[0];
        var group=panel.Length>1;
        status.Text=group?$"{panel.Count(p=>p.State!=null)}/{panel.Length} ready · {panel.Count(p=>p.Warning!="")} warnings"+
            (panel.Any(p=>p.State!=item.State)?" · Mixed settings":""):item.Summary+item.Warning;
        if(item.State is {} state){
            bool mixed=panel.Any(p=>p.State?.Tip!=state.Tip);
            if(!sliders[0].IsEnabled)SetSliders(state);
            tips?.Show(Common(panel,i=>i.State is {} s?(int)s.Tip:-1));
            if(magnetic!=null)magnetic.IsVisible=!mixed && state.Tip==RopeTip.Magnetic;
            automatic?.Show(Common(panel,i=>i.State?.Auto==true?0:1));
            locks?.Show(Common(panel,i=>i.State?.Locked==true?0:1));
            reel?.Show(Common(panel,i=>i.State?.Reel??-1));
            if(instruction!=null)instruction.Text=mixed?"Mixed tips · stow all lines before changing tips":state.Tip switch{
                RopeTip.Magnetic=>"Lock to a built grid on contact. Auto-lock can catch a loose pad.",
                RopeTip.Auger=>"Press F at terrain to drill. Press F at the installed auger to unscrew it.",
                _=>"Press F at a matching tow point to attach or remove the hook."
            };
        }
        Interlocked.Exchange(ref item.Seen,Environment.TickCount64);
        Interlocked.Exchange(ref current,panel);
    }
    void Disconnect()
    {
        if(panel!=null)Interlocked.CompareExchange(ref current,null,panel);
        panel=null;status=null;sliders.Clear();
    }
    static void ServerTick(Scene __instance)
    {
        try { ServerTickCore(__instance); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(BlockSection), nameof(ServerTick), failure); }
    }

    static void ServerTickCore(Scene __instance)
    {
        var link=Winch.Current;
        if(link==null || link.Server.Scene!=__instance || link.Server.IsUnloading ||
            !__instance.IsCurrentThreadDCS())return;
        var panel=Volatile.Read(ref current);
        if(panel==null && pendingCommands.IsEmpty)return;
        long now=Environment.TickCount64;
        var ids=link.Server.SessionComponents.Components.OfType<SinglePlayerSecureEntityIdsSessionComponent>().SingleOrDefault();
        CubeBlockComponent? Resolve(Selection item){
            var b=ids?.TryGetEntity(item.Id,null)?.TryGet<CubeBlockComponent>();
            return b!=null && Instruments.Valid(link.Server,b) && b.Definition.Guid==item.Guid?b:null;
        }
        while(pendingCommands.TryDequeue(out var cmd)){
            if(cmd.Link!=link || now-cmd.Time>2000 || Resolve(cmd.Item) is not {} block)continue;
            var motor=Winch.Motor(block);
            var min=cmd.Field==0?Math.Min(cmd.Limits!.Min,motor.Maximum):motor.Minimum;
            var max=cmd.Field==1?Math.Max(cmd.Limits!.Max,motor.Minimum):motor.Maximum;
            bool ok=cmd.Limits!=null?Winch.Configure(link,block,min,max,cmd.Field==2?cmd.Limits.Goal:motor.Target):
                cmd.Tip is {} tip?Winch.ChooseTip(link,block,tip):
                cmd.Action is {} action && Winch.Run(link,block,action);
            cmd.Item.Warning=ok?"":cmd.Tip!=null?" · Stow the line before changing tips.":" · Check power, ownership and tip position.";
        }
        if(panel==null || now-Interlocked.Read(ref panel[0].Seen)>350)return;
        Interlocked.Exchange(ref link.PanelHeartbeat,now);
        foreach(var member in panel)RefreshMember(member);
        void RefreshMember(Selection panel){
        if(Resolve(panel) is not {} drum){panel.Summary="Winch unavailable";return;}
        var drive=Winch.Motor(drum);
        var (selected,auto)=Winch.Options(drum);
        WinchToolbar.Publish(link,panel.Id,selected);
        var (locked,reelMode)=Winch.PanelModes(link,drum);
        panel.State=new(drive.Minimum,drive.Maximum,drive.Target,selected,auto,locked,reelMode);
        var goal=drive.Destination is {} d?$"  →  {d:0.##} m":"";
        panel.Summary=(Winch.Status(link,drum)?.Text??"Stowed")+goal;
        }
    }
}
