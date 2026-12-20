using System.Runtime.InteropServices;
using Keen.Game2.Client.GameSystems.CameraSystems;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Core.Game.Utils;
using Keen.VRage.Core.Render;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Hax.Tethers;
using SE2Core;
using V=Keen.VRage.Library.Mathematics.Vector3D;

namespace HaxTethers.Game;

internal sealed partial class Instruments(Session session,IDebugDraw renderer,Session server,bool powered):IDisposable
{
    internal Session Session { get; }=session;
    internal bool Leaving;
    internal Session Server { get; }=server;
    internal bool Enabled { get; }=powered;
    readonly Winch.Link? link=powered?Winch.Open(session,server):null;
    readonly CableRenderer cableRenderer=new();
    MeshBuilder? mesh;
    readonly WeakComponentReference<CubeBlockComponent> firstRef=new(),secondRef=new();
    readonly WeakComponentReference<CubeGridComponent> firstGrid=new(),secondGrid=new();
    CubeBlockComponent? first {get=>firstRef.Component; set=>firstRef.Component=value;}
    CubeBlockComponent? second {get=>secondRef.Component; set=>secondRef.Component=value;}
    LineSpec size=LineSpec.Light;
    double? rest;
    string status="";
    long expires;
    static readonly string[] Bindings=["release","pick","lineSize","link"];
    const string Letters="XKYL";
    readonly int[] keys=Bindings.Select((id,i)=>PluginKeys.GetVirtualKey(id,"Keyboard::"+Letters[i])).ToArray();
    int held;
    readonly int lengthKey=PluginKeys.GetVirtualKey("restLength","Keyboard::J");
    readonly int modelKey=PluginKeys.GetVirtualKey("model","Keyboard::B");
    readonly int pinKey=PluginKeys.GetVirtualKey("pin","Keyboard::P");
    readonly int playKey=PluginKeys.GetVirtualKey("play","Keyboard::O");
    double ratio=1;
    bool incomplete;
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);

    static Vector3D Local(WorldTransform pose,V point)=>WorldTransform.Transform(point,pose);
    internal static bool Alive(Session session,Component? component)=>component?.Entity is { } entity &&
        ReferenceEquals(entity.Scene,session.Scene) && session.Scene.IsEntityAlive(entity.DEntity);
    internal static bool Valid(Session session,CubeBlockComponent? block)=>block!=null &&
        Alive(session,block) && !block.IsDestroyed && Alive(session,block.Grid) && !block.Grid.GridClosing;
    bool Valid(CubeBlockComponent? block)=>Valid(Session,block);
    static Vector3D Position(CubeBlockComponent b)=>b.Data.GetWorldTransform().Position;
    static readonly ColorSRGB White=new(255,252,211), Cyan=new(77,229,255);

    // Use the exact block intersection in each grid's local coordinates.
    // A short selection ray prevents choosing a distant grid across the scene.
    internal static CubeBlockComponent? Aim(Session world,WorldTransform view,out bool incomplete,double range=12)
    {
        incomplete=false;
        var end=Local(view,new(0,0,-range));
        CubeBlockComponent? best=null;
        double nearest=1.001;
        int count=0;
        foreach(var entity in world.GetEntitiesOfType<CubeGridComponent>())
        {
            if(++count>128){incomplete=true;return null;}
            var grid=entity.TryGet<CubeGridComponent>();
            if(grid==null || grid.GridClosing)continue;
            MatrixD transform=grid.Data.GetWorldTransform();
            var inverse=MatrixD.Invert(transform);
            var a=(Vector3)Vector3D.Transform(view.Position,inverse);
            var b=(Vector3)Vector3D.Transform(end,inverse);
            if(grid.TryGetClosestIntersectedBlock(a,b,out var t,out var block).HasValue &&
                t>=0 && t<nearest && Valid(world,block)) {nearest=t;best=block;}
        }
        return best;
    }

    void Notice(string text)
    {
        status=text; expires=Environment.TickCount64+4200;
        Log.Write(text);
    }

    void Input(WorldTransform view)
    {
        GetWindowThreadProcessId(GetForegroundWindow(),out var pid);
        if(pid!=Environment.ProcessId){held=-1;return;}
        if(GetAsyncKeyState(0xA4)>=0){held=0;return;} // Left Alt
        int down=0;
        if(GetAsyncKeyState(lengthKey)<0)down|=1<<13;
        if(GetAsyncKeyState(modelKey)<0)down|=1<<14;
        if(GetAsyncKeyState(pinKey)<0)down|=1<<15;
        if(GetAsyncKeyState(playKey)<0)down|=1<<16;
        for(int i=0;i<keys.Length;i++)if(GetAsyncKeyState(keys[i])<0)down|=1<<i;
        var pressed=down&~held;held=down;
        // Filter the rising edge only. Releasing a modifier while a key is held
        // must not trigger the corresponding action in another active plugin.
        int previewModifiers=(GetAsyncKeyState(0x10)<0?1:0)|(GetAsyncKeyState(0x11)<0?2:0);
        if(previewModifiers!=0)pressed&=~((1<<15)|(1<<16)|1);
        if(pressed==0)return;
        bool Hit(int i)=>(pressed&(1<<i))!=0;
        if(Hit(14))NextModel(GetAsyncKeyState(0x10)<0?-1:1);
        if(Hit(15) && model!=null){pinned=pinned.HasValue?null:view;Notice(pinned.HasValue?"Preview pinned · no collision":"Preview follows camera");}
        if(Hit(16) && model!=null)model.Toggle();
        if(Hit(13) && rest==null)
        {
            ratio=ratio==1?1.05:ratio>1?.99:1;
            Notice($"Survey rest length {ratio:P0} of current distance");
        }
        if(Hit(0))
        {
            first=second=null;rest=null;
            model=null;pinned=null;modelIndex=-1;
            Notice("HaxTethers · cleared");return;
        }
        if(Hit(1))
        {
            var selected=Aim(Session,view,out incomplete);
            if(selected==null)Notice("Aim at a block within 12 m");
            else if(first==null || second!=null){first=selected;firstGrid.Component=selected.Grid;second=null;rest=null;Notice("Selected A");}
            else if(first.Grid==selected.Grid)Notice("Select a different grid");
            else {second=selected;secondGrid.Component=selected.Grid;Notice("Selected B");}
        }
        if(Hit(2)){size=size==LineSpec.Light?LineSpec.Heavy:size==LineSpec.Heavy?LineSpec.Industrial:LineSpec.Light;rest=null;Notice($"{size.Diameter*1000:0} mm");}
        if(Hit(3) && first!=null && second!=null)
        {
            rest=rest==null?(Position(first)-Position(second)).Length()*ratio:null;
            if(rest.HasValue)SurveyLine.Select(first,second,size,rest.Value);
            Notice(rest.HasValue?"Survey line · forces disabled":"Released");
        }
        if(incomplete){Notice("Selection unavailable · survey exceeds 128 grids");incomplete=false;}
    }

    internal void Draw(CameraComponent camera)
    {
        var view=camera.Data.GetWorldTransform();
        if(!Valid(first) || first?.Grid!=firstGrid.Component){first=second=null;rest=null;firstGrid.Component=null;}
        if(!Valid(second) || second?.Grid!=secondGrid.Component){second=null;rest=null;secondGrid.Component=null;}
        Input(view);
        WinchInput(view);
        UpdateTips(view);
        bool hasLines=lines.Any(l=>l.Mode!=HookMode.Stowed && l.A!=null && l.B!=null);
        if(rest==null)SurveyLine.Clear();
        bool feedback=Environment.TickCount64<expires;
        if(model==null && first==null && !feedback && !hasLines)
        {
            cableRenderer.Begin();cableRenderer.End();
            mesh?.Dispose();mesh=null;return;
        }
        mesh??=renderer.MeshBuilderFactory.CreateMeshBuilder(MeshBuilder.Type.UI3D,0,4096,"HaxTethers");
        mesh.SetPrimitiveOffset(view.Position);
        mesh.UpdateEntityTransform(new WorldTransform(view.Position));
        cableRenderer.Begin();
        try{if(hasLines)DrawWinches(view);}
        finally{cableRenderer.End();}
        if(feedback)mesh.AddText(Local(view,new(0,-.34,-1)),status,White,.75f);
        if(first!=null)
        {
            var a=Position(first);
            mesh.AddText(a,"A",White,.8f,depth:true);
            if(second!=null)
            {
                var b=Position(second);
                mesh.AddText(b,"B",White,.8f,depth:true);
                if(rest is double length)
                {
                    mesh.AddLine(a,b,Cyan,true);
                    mesh.AddText((a+b)*.5,$"SURVEY   {size.Diameter*1000:0} mm   {(a-b).Length():F2} m / {length:F2} m   {SurveyLine.Reading}",Cyan,.65f);
                }
            }
        }
        if(model!=null)DrawModel(view);
        mesh.Commit();
    }

    public void Dispose()
    {
        if(link!=null)Winch.Close(link);
        DisposeTips();
        cableRenderer.Dispose();
        SurveyLine.Clear();
        firstRef.Dispose();secondRef.Dispose();
        firstGrid.Dispose();secondGrid.Dispose();
        var old=mesh;mesh=null;old?.Dispose();
    }
}
