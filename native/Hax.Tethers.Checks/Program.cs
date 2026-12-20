using Hax.Tethers;

const double dt = 1d / 60;
var zero = default(Vector3d);
var x = new Vector3d(1, 0, 0);
var y = new Vector3d(0, 1, 0);
var z = new Vector3d(0, 0, 1);
var a = new GridSample(new(new(), new(), new()), false, zero, zero, zero, zero);
var b = new GridSample(new(new(), new(), new()), false, x*11, x*11, zero, zero);
GridTether Light() => new(a.Mount, b.Mount, LineSpec.Light, 10);
GridTether Heavy() => new(a.Mount, b.Mount, LineSpec.Heavy, 10);
GridSample Span(double length) => b with { Anchor = x*length, CenterOfMass = x*length };

int total = 0, passed = 0;
void Test(string name, Action check)
{
    total++;
    try { check(); passed++; Console.WriteLine($"PASS {name}"); }
    catch (Exception e) { Console.Error.WriteLine($"FAIL {name} {e}"); }
}

static void Require(bool ok)
{
    if (!ok) throw new Exception("Assertion failed");
}
static void Near(double actual, double expected)
{
    if (!(Math.Abs(actual - expected) <= 1e-8+Math.Abs(expected)*1e-12))
        throw new Exception($"Expected {expected}, got {actual}");
}
static void Vector(Vector3d actual, Vector3d expected) => Near((actual - expected).Length, 0);
static void Reject(Action build)
{
    try { build(); }
    catch (ArgumentException) { return; }
    throw new Exception("Invalid input accepted");
}
static void NoWrite(GridStep result, LineState state)
{
    Require(result.WriteCount == 0 && result.Line.State == state);
    Near(result.Line.Tension, 0);
    Vector(result.Line.ImpulseA, default);
}

Test("only live mounts on different grids and bodies", () =>
{
    Reject(() => new GridTether(default, b.Mount, LineSpec.Light, 10));
    Reject(() => new GridTether(a.Mount, b.Mount with { Grid = a.Mount.Grid }, LineSpec.Light, 10));
    Reject(() => new GridTether(a.Mount, b.Mount with { Body = a.Mount.Body }, LineSpec.Heavy, 10));
    foreach (var length in new[] { 0d, -1, double.PositiveInfinity, double.NaN })
        Reject(() => new Tether(LineSpec.Light, length));
});
Test("slack including coincident mounts and rapid separation", () =>
{
    foreach (double span in new[] { 0d, 9d, 10d })
        NoWrite(Light().Step(0, dt, a, Span(span) with { LinearVelocity = x*100 }), LineState.Slack);
});
Test("11 m span and 10 m rest, impulse scales once with dt", () =>
{
    foreach (double seconds in new[] { dt, dt/2, 2*dt })
    {
        var r = Light().Step(1, seconds, a, b);
        Near(r.Line.Tension, 9810);
        Require(r.WriteCount == 2);
        Vector(r.A!.Value.Linear, x*(9810*seconds));
        Vector(r.B!.Value.Linear, -x*(9810*seconds));
        Vector(r.A.Value.Angular, zero);
    }
});
Test("separating motion increases tension, lateral motion ignored", () =>
{
    var moving = b with { LinearVelocity = x*2 + y*20 };
    Near(Light().Step(0, dt, a, moving).Line.Tension, 17658);
    Near(Heavy().Step(0, dt, a, moving).Line.Tension, 176580);
});
Test("closing motion cannot push", () =>
    NoWrite(Light().Step(0, dt, a, b with { LinearVelocity = -x*4 }), LineState.Slack));
Test("Excess extension snaps light line, shorter span holds on heavy", () =>
{
    var light = Light();
    var r = light.Step(0, dt, a, Span(20));
    NoWrite(r, LineState.Snapped);
    Near(r.Line.Load, 98100);
    NoWrite(light.Step(1, dt, a, b), LineState.Snapped);
    Near(Heavy().Step(0, dt, a, Span(12)).Line.Tension, 196200);
    Near(LineSpec.Light.Diameter, 0.008);
    Near(LineSpec.Heavy.Diameter, 0.024);
});
Test("inclusive break loads", () =>
{
    var r = Light().Step(0, dt, a, Span(15));
    Near(r.Line.Load, 49050);
    NoWrite(r, LineState.Snapped);
    r = Heavy().Step(0, dt, a, Span(15));
    Near(r.Line.Load, 490500);
    NoWrite(r, LineState.Snapped);
});
Test("static bodies contribute no motion and receive no writes", () =>
{
    var station = a with { IsStatic = true, LinearVelocity = x*20 };
    var r = Light().Step(0, dt, station, b);
    Require(r.A == null && r.B.HasValue);
    Vector(r.B!.Value.Linear, -x*(LineSpec.Light.Spring*dt));
    Require(Light().Step(0, dt, station, b with { IsStatic = true }).WriteCount == 0);
});
Test("angular velocity contributes at the mount and torque uses COM", () =>
{
    var rotating = a with { CenterOfMass = -y, AngularVelocity = z*2 };
    Vector(rotating.AtAnchor.Velocity, -x*2);
    var r = Light().Step(0, dt, rotating, b);
    Near(r.Line.SeparationSpeed, 2);
    Vector(r.A!.Value.Angular, -z*(17658*dt));
});
Test("linear and angular momentum balance at displaced mounts", () =>
{
    var left = a with { Anchor = y + z };
    var right = b with { Anchor = b.Anchor - y };
    var r = Light().Step(0, dt, left, right);
    var i = r.A!.Value;
    var j = r.B!.Value;
    Vector(i.Linear + j.Linear, zero);
    Vector(i.Angular + j.Angular + Vector3d.Cross(left.CenterOfMass, i.Linear)
        + Vector3d.Cross(right.CenterOfMass, j.Linear), zero);
});
Test("release under load is terminal", () =>
{
    var line = Light();
    Require(line.Step(0, dt, a, b).WriteCount == 2);
    line.Release();
    NoWrite(line.Step(1, dt, a, b), LineState.Released);
});
Test("lost endpoint cannot reconnect", () =>
{
    var line = Light();
    NoWrite(line.Step(0, dt, a, null), LineState.EndpointLost);
    NoWrite(line.Step(1, dt, a, b), LineState.EndpointLost);
});
Test("same-cell replacement and split disconnect", () =>
{
    NoWrite(Light().Step(0, dt, a, b with { Mount = b.Mount with { Block = new() } }), LineState.BlockChanged);
    NoWrite(Light().Step(0, dt, a with { Mount = a.Mount with { Grid = new() } }, b), LineState.BodyChanged);
    NoWrite(Light().Step(0, dt, a, b with { Mount = b.Mount with { Body = new() } }), LineState.BodyChanged);
});
Test("nonfinite input and overflow fail both sides", () =>
{
    foreach (var seconds in new[] { -1d, 0d, double.NaN, double.PositiveInfinity, double.MaxValue })
        NoWrite(Light().Step(0, seconds, a, b), LineState.InvalidSample);
    NoWrite(Light().Step(0, dt, a with { Anchor = x*double.NaN }, b), LineState.InvalidSample);
    NoWrite(Light().Step(0, dt, a, b with { CenterOfMass = y*double.MaxValue }), LineState.InvalidSample);
});
Test("duplicate and reordered ticks fail closed", () =>
{
    foreach (long tick in new[] { 9L, 10L })
    {
        var line = Light();
        Require(line.Step(10, dt, a, b).WriteCount == 2);
        NoWrite(line.Step(tick, dt, a, b), LineState.OutOfSequence);
    }
});
Test("world teardown drops the line", () =>
{
    var line = Light();
    line.EndWorld();
    NoWrite(line.Step(0, dt, a, b), LineState.WorldEnded);
});

TetherSession Attached()
{
    var session = new TetherSession();
    Require(session.Select(a.Mount, LineSpec.Light));
    Require(!session.Select(a.Mount, LineSpec.Light));
    Require(!session.Attach(LineSpec.Heavy, 10));
    Require(session.Select(b.Mount, LineSpec.Light));
    Require(!session.Attach(LineSpec.Light, double.NaN));
    Require(session.Attach(LineSpec.Light, 10));
    Require(!session.Attach(LineSpec.Heavy, 10));
    return session;
}

Test("selection requires explicit attachment and each pair is consumed once", () =>
{
    var session = Attached();
    Require(session.TakePair(0, a, b) == null);
    session.Sample(0, dt, a, b);
    Require(session.TakePair(0, a, b)?.WriteCount == 2);
    Require(session.TakePair(0, a, b) == null);
    session.Reset();
    Require(session.State == LineState.Detached && session.A == null && session.B == null);
});
Test("replacement between sampling and commit cancels both writes", () =>
{
    var session = Attached();
    session.Sample(1, dt, a, b);
    Require(session.TakePair(1, a, b with { Mount = b.Mount with { Block = new() } }) == null);
    Require(session.State == LineState.BlockChanged);
    Require(session.TakePair(1, a, b) == null);
});
Test("static transition and stale tick cancel pending writes", () =>
{
    var session = Attached();
    session.Sample(1, dt, a, b);
    Require(session.TakePair(1, a with { IsStatic = true }, b) == null);
    Require(session.State == LineState.InvalidSample);
    session = Attached();
    session.Sample(1, dt, a, b);
    Require(session.TakePair(2, a, b) == null);
    Require(session.State == LineState.OutOfSequence);
});
Test("release and unload cancel pending writes", () =>
{
    var session = Attached();
    session.Sample(0, dt, a, b);
    session.Release();
    Require(session.TakePair(0, a, b) == null && session.State == LineState.Released);
    session = Attached();
    session.Sample(0, dt, a, b);
    session.EndWorld();
    session.Reset();
    Require(session.TakePair(0, a, b) == null && session.State == LineState.WorldEnded);
    Require(session.A == null && session.B == null && !session.Select(a.Mount, LineSpec.Light));
});
Test("coasting point masses conserve momentum and dissipate energy", () =>
{
    // Numerical fixture only. No position integration belongs in the SE2 adapter.
    foreach (var profile in new[] { LineSpec.Light, LineSpec.Heavy, LineSpec.Industrial })
    foreach (int hz in new[] { 30, 60, 120 })
    foreach (double mass in new[] { 100d, 1000d, 10000d })
    {
        var line = new GridTether(a.Mount, b.Mount, profile, 10);
        var left = a with {InverseMass=1/mass};
        var right = b with {InverseMass=1/(2*mass)};
        for (int tick = 0; tick < hz; tick++)
        {
            var r = line.Step(tick, 1d/hz, left, right);
            Require(line.Connected);
            var va = left.LinearVelocity + (r.A?.Linear ?? zero)*(1/mass);
            var vb = right.LinearVelocity + (r.B?.Linear ?? zero)*(1/(2*mass));
            Vector(va*mass + vb*(2*mass), zero);
            var pa = left.Anchor + va*(1d/hz);
            var pb = right.Anchor + vb*(1d/hz);
            left = left with { Anchor = pa, CenterOfMass = pa, LinearVelocity = va };
            right = right with { Anchor = pb, CenterOfMass = pb, LinearVelocity = vb };
            var stretch = Math.Max(0, (pa - pb).Length - 10);
            var twiceEnergy = mass*(Vector3d.Dot(va,va) + 2*Vector3d.Dot(vb,vb))
                + profile.Spring*stretch*stretch;
            Require(twiceEnergy <= profile.Spring + 1e-8);
        }
        Require(left.Anchor.X > 0 && right.Anchor.X < 11);
    }
});

Test("full-turn swivel and independent elevation", () =>
{
    var swivel = new Swivel();
    for (int i = 0; i <= 720; i++)
    {
        double angle = i*Math.PI/180;
        swivel = swivel.Aim(new(Math.Sin(angle), -Math.Cos(angle), 1));
        Near(swivel.Azimuth, angle);
        Near(swivel.Elevation, Math.PI/4);
    }
    Near(swivel.Aim(z).Azimuth, 2*Math.Tau);
    Near(swivel.Aim(-z).Elevation, -Math.PI/2);
    Require(swivel.Aim(default) == swivel);
});
Test("bare mounts can accept another rope only on explicit attachment", () =>
{
    var session = Attached();
    session.Sample(0, dt, a, b);
    session.DetachRope();
    Require(session.A == a.Mount && session.B == b.Mount && session.Profile == null);
    Require(session.TakePair(0,a,b) == null && session.Sample(1,dt,a,b).State == LineState.Detached);
    Require(!session.Attach(LineSpec.Heavy,10));
    Require(session.Attach(LineSpec.Light,10));
    Near(session.Sample(2,dt,a,b).Tension,9810);
    Require(session.TakePair(2,a,b)?.WriteCount == 2);
    session.DetachRope();
    Require(session.Attach(LineSpec.Light,10));
    Require(session.Sample(3,dt,a,b with { Mount = b.Mount with { Block = new() } }).State == LineState.BlockChanged);
    session.DetachRope();
    Require(!session.Attach(LineSpec.Heavy,10));
});

Test("both keyed quick-connect sizes reject cross-mating", () =>
{
    foreach (var size in new[] { LineSpec.Light, LineSpec.Heavy })
    {
        var other = size == LineSpec.Light ? LineSpec.Heavy : LineSpec.Light;
        var session = new TetherSession();
        Require(session.Select(a.Mount,size));
        Require(!session.Select(b.Mount,other));
        Require(session.Select(b.Mount,size));
        Require(!session.Attach(other,10));
        Require(session.Attach(size,10));
        Near(session.Sample(1,dt,a,b).Tension,size.Spring);
        session.DetachRope();
        Require(session.SocketSize == size && !session.Attach(other,10));
        Require(session.Attach(size,10));
        session.Reset();
        Require(session.SocketSize == null);
    }
});

var winch = b with { Mount = b.Mount with { Kind = MountKind.Winch } };
var roller = a with { Mount = new(new(),new(),new(),MountKind.Guide), Anchor = y*2 };
Test("guide redirects a continuous line without a service endpoint", () =>
{
    Require(!roller.Mount.HasRearPort && a.Mount.HasRearPort && winch.Mount.HasRearPort);
    var s = new TetherSession();
    Require(!s.Select(roller.Mount,LineSpec.Light));
    Require(s.Select(a.Mount,LineSpec.Light) && s.Select(winch.Mount,LineSpec.Light));
    Require(s.ThreadGuide(roller.Mount,LineSpec.Light) && s.Attach(LineSpec.Light,10));
    var step = s.Sample(1,dt,a,winch,roller);
    Near(step.Extension,2 + Math.Sqrt(125) - 10);
    var pair = s.TakePair(1,a,winch,roller)!.Value;
    Require(s.Connected && pair.WriteCount == 3);
    Vector(pair.A!.Value.Linear + pair.B!.Value.Linear + pair.Guide!.Value.Linear, zero);
    Require(s.Sample(2,dt,a,winch,null).State == LineState.EndpointLost && !s.Connected);
});
var owner = new Lifetime();
var port = new Lifetime();
var suit = new CharacterSample(owner,new Point(x*11,zero),Mobility.Jetpack,true,true);
Test("both line sizes feed at the drum and disconnect only at the tow point", () =>
{
    Require(a.Mount.CanQuickRelease && !winch.Mount.CanQuickRelease && !roller.Mount.CanQuickRelease);
    foreach (var size in new[] {LineSpec.Light,LineSpec.Heavy})
    {
        var s = new TetherSession();
        Require(s.Select(winch.Mount,size) && s.Select(a.Mount,size) && s.Attach(size,10));
        var feed = new DrumFeed(winch.Mount,-1,1,9.99,10.25);
        s.Sample(1,dt,winch,a,feed:feed);
        Near(s.RestLength,9.99);
        s.Sample(2,dt,winch,a,feed:feed with {Source=a.Mount,Speed=1});
        Near(s.RestLength,9.99);
        s.Sample(3,dt,winch,a,feed:feed with {Speed=2});
        Near(s.RestLength,9.99);
        s.Sample(4,.5,winch,a,feed:feed with {Speed=1});
        Near(s.RestLength,10.25);
        Require(!s.DisconnectAt(winch.Mount) && !s.DisconnectAt(roller.Mount) && s.Connected);
        Require(s.DisconnectAt(a.Mount) && !s.Connected && s.TakePair(4,winch,a)==null);
    }
});
Test("suit line feeds through the winch with independent suit release", () =>
{
    var h = new Harness(winch.Mount,owner,LineSpec.Light,LineSpec.Light,10);
    h.Sample(1,dt,winch,suit,feed:new(winch.Mount,-.6,1,1,20));
    Near(h.RestLength,9.99);
    h.QuickRelease();
    Require(!h.Connected);
});
Test("guide keeps accessible latch and heavy controls scale without enlarging rear port", () =>
{
    var latch = new KeeperReading(roller.Mount, KeeperPosition.Closed, true, true, true);
    Require(latch.RetainsLine && latch.Request(true,0)==KeeperMotion.Lift);
    Require(latch.Request(true,1)==KeeperMotion.Hold);
    foreach (var kind in Enum.GetValues<MountKind>())
    {
        var light = MountLayout.For(kind,LineSpec.Light);
        var heavy = MountLayout.For(kind,LineSpec.Heavy);
        Require(heavy.Width>light.Width && heavy.ControlScale>light.ControlScale);
        Require(heavy.RearPort==light.RearPort && heavy.RearPort==(kind==MountKind.Guide?null:.5));
    }
});
var work = new Work(1,owner,new(),new(),HandTool.Weld,Guid.NewGuid(),3);
var route = new ToolRoute(a.Mount,port,new(),owner,true,true,true,true,true,true,5,5);
Harness Tow()
{
    var harness = new Harness(a.Mount,owner,LineSpec.Light,LineSpec.Light,10);
    harness.EnableTools(port);
    return harness;
}
Test("on-foot and jetpack pull, independent tool disable, quick release", () =>
{
    Reject(() => new Harness(roller.Mount,owner,LineSpec.Light,LineSpec.Light,10));
    foreach (var mode in new[] { Mobility.Walking, Mobility.Jetpack })
    {
        var h = Tow();
        var person = suit with { Mode = mode };
        h.DisableTools();
        h.Sample(1,dt,a,person);
        var pull = h.Take(1,a,person)!.Value;
        Vector(pull.PlayerImpulse,-x*(LineSpec.Light.Spring*dt));
        Vector(pull.Ship!.Value.Linear + pull.PlayerImpulse, zero);
        Require(h.Service == null && h.Take(1,a,person) == null);
        h.Sample(2,dt,a,person);
        h.QuickRelease();
        Require(h.Take(2,a,person) == null && !h.Connected);
    }
});
Test("seat, death, respawn, disconnect, controller loss and snap sever service", () =>
{
    foreach (var person in new[] { suit with {Mode = Mobility.Seated}, suit with {Mode = Mobility.Dead},
        suit with {Mode = Mobility.Disconnected}, suit with {Owner = new()},
        suit with {ControllerVerified = false}, suit with {Harness = new(x*30,zero)} })
    {
        var h = Tow();
        var tools = h.Service!;
        h.Sample(1,dt,a,person);
        Require(!h.Connected && h.Service == null && h.Take(1,a,person) == null);
        Require(tools.Execute(work,_ => throw new Exception()) == WorkResult.Blocked);
    }
});
Test("weld pulls consumed parts, grinder returns recovered parts exactly once", () =>
{
    var h = Tow();
    var tx = new FixtureTransaction(work,route);
    Require(h.Service!.Execute(work,_ => tx) == WorkResult.Committed && tx.Ship == 2 && tx.Disposed);
    Require(h.Service.Execute(work,_ => throw new Exception()) == WorkResult.Duplicate);
    var grind = work with {Sequence=2, Action=HandTool.Grind, Amount=2};
    var back = new FixtureTransaction(grind,route with {Stock=tx.Ship});
    Require(h.Service.Execute(grind,_ => back) == WorkResult.Committed && back.Ship == 4 && back.Disposed);
});
Test("tool refuses bad route, wrong work, empty stock, full cargo and unknown transaction", () =>
{
    foreach (var bad in new[] {route with { Stock=0 }, route with { Powered=false }, route with { Live=false },
        route with { Owner=new() }, route with { Port=new() }, route with { Authorized=false },
        route with { Reachable=false }, route with { FiltersAllow=false }, route with { SmallPortCompatible=false }})
    {
        var tx = new FixtureTransaction(work,bad);
        Require(Tow().Service!.Execute(work,_ => tx) == WorkResult.RolledBack && tx.Disposed && !tx.Wrote);
    }
    var grind = work with {Action=HandTool.Grind};
    var full = new FixtureTransaction(grind, route with {Space=0});
    Require(Tow().Service!.Execute(grind,_ => full) == WorkResult.RolledBack && !full.Wrote);
    var mismatch = new FixtureTransaction(work with {Amount=1},route);
    Require(Tow().Service!.Execute(work,_ => mismatch) == WorkResult.RolledBack && !mismatch.Wrote);
    Require(Tow().Service!.Execute(work,null) == WorkResult.Blocked);
});
Test("sever during final route check rolls back work and inventory", () =>
{
    var h = Tow();
    var tx = new FixtureTransaction(work,route,h.QuickRelease);
    Require(h.Service!.Execute(work,_ => tx) == WorkResult.RolledBack);
    Require(tx.Disposed && !tx.Wrote && tx.Ship == 5 && !h.Connected);
});

Test("reel one winch at a time and hold both lines against a lateral load", () =>
{
    foreach(var size in new[]{LineSpec.Light,LineSpec.Heavy,LineSpec.Industrial}){
        var left=a with {Mount=a.Mount with {Kind=MountKind.Winch},Anchor=-x};
        var right=a with {Mount=left.Mount with {Block=new()},Anchor=x};
        var west=b with {IsStatic=true,Anchor=-x*11};
        var east=b with {IsStatic=true,Anchor=x*11,Mount=new(new(),new(),new())};
        var one=new TetherSession();var two=new TetherSession();
        Require(one.Select(left.Mount,size) && one.Select(west.Mount,size) && one.Attach(size,12));
        Require(two.Select(right.Mount,size) && two.Select(east.Mount,size) && two.Attach(size,11));
        double f1=0,f2=0;
        for(int i=1;i<=150;i++){
            var u=i<=90?-1.5:0;
            var v=i>90 && i<=140?-1.5:0;
            f1=one.Sample(i,dt,left,west,feed:new(left.Mount,u,1.5,1,100)).Load;
            f2=two.Sample(i,dt,right,east,feed:new(right.Mount,v,1.5,1,100)).Load;
            Require(one.Connected && two.Connected);
            if(i<=90)Near(two.RestLength,11);
            else Near(one.RestLength,9.75);
        }
        Near(two.RestLength,9.75);
        Near(f1,.25*size.Spring);
        Near(f2,f1);
        // A gust imparts a rightward velocity. Only the dynamic ship takes impulses.
        left=left with {LinearVelocity=x*.2};right=right with {LinearVelocity=x*.2};
        one.Sample(601,dt,left,west);two.Sample(601,dt,right,east);
        var p=one.TakePair(601,left,west)!.Value;var q=two.TakePair(601,right,east)!.Value;
        Require(p.B==null && q.B==null && (p.A!.Value.Linear+q.A!.Value.Linear).X<0);
        Require(one.Sample(602,dt,left,west with {Anchor=x*-90}).State==LineState.Snapped);
        Require(two.Sample(602,dt,right,east).Tension>0 && two.Connected);
        Require(two.DisconnectAt(east.Mount));
    }
});

Test("winch control cycle with anchored drum, payout and release", () =>
{
    foreach(var size in new[]{ LineSpec.Light, LineSpec.Heavy })
    {
        var drum=a with { IsStatic=true, Mount=a.Mount with { Kind=MountKind.Winch } };
        var target=Span(8);
        var winch=new TetherSession();
        Require(winch.Select(drum.Mount,size));
        Require(!winch.Select(target.Mount,size==LineSpec.Light?LineSpec.Heavy:LineSpec.Light));
        Require(winch.Select(target.Mount,size) && winch.Attach(size,8));
        var feed=new DrumFeed(drum.Mount,-1.5,1.5,1,100);
        var pulling=winch.Sample(1,dt,drum,target,feed:feed);
        Near(winch.RestLength,7.975);
        Require(pulling.Tension>0);
        var pair=winch.TakePair(1,drum,target);
        Require(pair is { A:null,B:not null } && pair.Value.B.Value.Linear.X<0);
        Require(winch.TakePair(1,drum,target)==null);
        winch.Sample(2,dt,drum,target,feed:feed with { Speed=1.5 });
        Near(winch.RestLength,8);
        Require(winch.Sample(3,dt,drum,target,feed:feed with { Speed=1.5 }).State==LineState.Slack);
        Require(winch.DisconnectAt(target.Mount));
        Require(!winch.Connected && winch.TakePair(3,drum,target)==null);
    }
});

Test("dispense in space, stop, reel to fairlead and stay stowed", () =>
{
    var hook=new LooseEnd();
    for(int i=0;i<60;i++)hook.Step(x,zero,zero,null,1,dt);
    Near(hook.Length,LooseEnd.Stop+LooseEnd.Speed);
    Vector(hook.Offset,x*hook.Length);
    hook.Step(x,zero,zero,null,0,dt);
    Vector(hook.Offset,x*hook.Length);
    for(int i=0;i<62;i++)hook.Step(x,zero,zero,null,-1,dt);
    Require(hook.Mode==HookMode.Stowed);
    Vector(hook.Offset,x*LooseEnd.Stop);
});
Test("carried hook accumulates slack, drops, swings under gravity and can be picked up", () =>
{
    var hook=new LooseEnd();
    hook.Grab();
    hook.Step(x,zero,zero,x*6,0,dt);
    hook.Step(x,zero,zero,x*3,0,dt);
    Near(hook.Length,6);
    hook.Drop(hook.Offset,hook.Length);
    for(int i=0;i<200;i++)
    {
        hook.Step(x,zero,-y*9.8,null,0,dt);
        Require(hook.Offset.Length<=6.000001);
    }
    Require(hook.Mode==HookMode.Loose && hook.Offset.Y<0);
    hook.Grab();
    hook.Step(x,zero,zero,x*2,0,dt);
    Vector(hook.Offset,x*2);
    hook.Step(x,zero,zero,x*101,0,dt);
    Require(hook.Mode==HookMode.Loose);
});
Test("grabbing uses loose endpoint ray and range, independent of drum", () =>
{
    Require(LooseEnd.Hit(y*3,x,y*3+x*8,.18));
    Require(!LooseEnd.Hit(y*3,x,x*8,.18));
    Require(!LooseEnd.Hit(z,x,z-x,.18));
    Require(!LooseEnd.Hit(z,x,z+x*13,.18));
});
Test("focus loss holds the connector until explicit release, then it floats in vacuum", () =>
{
    var end=new LooseEnd();
    end.Grab();
    end.Step(x,zero,zero,x*4,0,dt);
    for(int i=0;i<120;i++)end.Step(x,zero,-y*9.8,null,0,dt);
    Require(end.Mode==HookMode.Held);
    Vector(end.Offset,x*4);
    end.Step(x,zero,zero,x*3,0,dt);
    end.Drop(end.Offset,end.Length);
    for(int i=0;i<120;i++)end.Step(x,zero,zero,null,0,dt);
    Require(end.Mode==HookMode.Loose);
    Vector(end.Offset,x*3);
    Near(end.Length,4);
    end.Grab();
    Require(end.Mode==HookMode.Held);
});
Test("release carries hand velocity through vacuum and gravity, preserving tangential motion", () =>
{
    var tip=new LooseEnd();
    tip.Grab();
    tip.Step(x,zero,zero,x*10,0,dt);
    tip.ResetHandSample();
    for(int i=0;i<=30;i++)tip.Step(x,zero,zero,x*(2+2*i*dt),0,dt);
    var start=tip.Offset;
    tip.LetGo();
    for(int i=0;i<30;i++)tip.Step(x,zero,zero,null,0,dt);
    Require(Math.Abs((tip.Offset-start).X-60*dt)<.005);
    tip.Drop(x*4,4,y*2);
    tip.Step(x,zero,-z*9.81,null,0,dt);
    Require(tip.Offset.Y>0 && tip.Offset.Z<0 && tip.Offset.Length<=4.000001);
});
Test("a repeated camera frame on a moving ship cannot kick the released hook", () =>
{
    var tip=new LooseEnd();
    tip.Grab();
    tip.Step(x,x*100,zero,y*5,0,dt,handFrame:1);
    tip.Step(x,x*100,zero,y*5-x*(100*dt),0,dt,handFrame:1);
    tip.Step(x,x*100,zero,y*5,0,dt,handFrame:2);
    tip.LetGo();
    tip.Step(x,x*100,zero,null,0,dt);
    Vector(tip.Offset,y*5);
});
Test("per-drum cap prevents further payout without instant shortening", () =>
{
    var tip=new LooseEnd();
    for(int i=0;i<360;i++)tip.Step(x,zero,zero,null,1,dt,3.5);
    Near(tip.Length,3.5);
    tip.Step(x,zero,zero,null,1,dt,2);
    Near(tip.Length,3.5);
    tip.Step(x,zero,zero,null,-1,dt,2);
    Near(tip.Length,3.5-LooseEnd.Speed*dt);
    tip.Grab();
    tip.Step(x,zero,zero,x*4,0,dt,2);
    Require(tip.Mode==HookMode.Loose && tip.Length<3.5);
});
Test("manual feed drops held hook and stays within spool capacity", () =>
{
    var hook=new LooseEnd();hook.Grab();
    hook.Step(x,zero,zero,x*99,0,dt);
    for(int i=0;i<80;i++)hook.Step(x,zero,zero,x*99,1,dt);
    Require(hook.Mode==HookMode.Loose);
    Near(hook.Length,LooseEnd.Capacity);
});
Test("taut cable stays pinned at moving anchors in a large world", () =>
{
    var cable=new CableSpan();
    for(int i=0;i<30;i++)
    {
        var p=x*1e8+y*i;
        var path=cable.Step(p,p+z*10,y*60,-y*9.81,9,.004,dt);
        Vector(path[0],p);Vector(path[^1],p+z*10);
        for(int j=0;j<path.Length;j++)Vector(path[j],p+z*(10d*j/(path.Length-1)));
    }
});
Test("slack settles under gravity and moves when the drum accelerates", () =>
{
    var cable=new CableSpan();
    Vector3d[] line=[];
    for(int i=0;i<240;i++)line=cable.Step(zero,x*4,zero,-y*9.81,5,.012,dt);
    double length=0;
    for(int i=1;i<line.Length;i++)length+=(line[i]-line[i-1]).Length;
    Require(Math.Abs(length-5)<.05 && line[line.Length/2].Y<-.9);
    var shifted=cable.Step(z*.1,x*4+z*.1,z*6,-y*9.81,5,.012,dt);
    Require(shifted[shifted.Length/2].Z<.08);
    Vector(line[0],zero);Vector(shifted[^1],x*4+z*.1);
});
Test("reel, pay out, contact budget and stow preserve endpoints", () =>
{
    var cable=new CableSpan();
    int probes=0;
    Vector3d Contact(Vector3d from,Vector3d to,double radius)
    {
        probes++;
        return to.Y<-.5?to with {Y=-.5}:to;
    }
    var path=cable.Step(zero,x*4,zero,-y*9.81,6,.004,dt,Contact);
    Require(path.All(p=>p.Y>=-.5) && probes>0);
    for(int i=0;i<400;i++)
    {
        probes=0;
        double length=100-Math.Abs(i-200)*.49;
        path=cable.Step(zero,x*(length*.9),zero,-y*9.81,length,.004,dt,Contact);
        Require(probes<=16 && path.Length<=CableSpan.MaxSegments+1 && path.All(p=>p.IsFinite));
        Vector(path[0],zero);Vector(path[^1],x*(length*.9));
    }
    cable.Reset();
    path=cable.Step(zero,x*LooseEnd.Stop,zero,zero,LooseEnd.Stop,.004,dt);
    Vector(path[^1],x*LooseEnd.Stop);
});
Test("loose end contacts respect spool length and do not move a held hook", () =>
{
    var end=new LooseEnd();end.Drop(-y*2,2);end.Contact(-y);
    Vector(end.Offset,-y);end.Contact(-y*4);Vector(end.Offset,-y);
    end.Grab();end.Contact(x);Vector(end.Offset,-y);
});
Test("Tips can only be changed when stowed. No cross-target fallback",()=>{
    var tip=new TipControl();
    Require(tip.Tip==RopeTip.Hook && tip.Accepts(TipSurface.TowPoint));
    foreach(var t in Enum.GetValues<RopeTip>()){
        Require(!tip.Choose(t,HookMode.Held) && !tip.Choose(t,HookMode.Loose) && !tip.Choose(t,HookMode.Attached));
        Require(tip.Choose(t,HookMode.Stowed));
        foreach(var surface in Enum.GetValues<TipSurface>())
            Require(tip.Accepts(surface)==((int)surface==(int)t+1));
    }
});
Test("Magnet unlock cooldown and manual mode",()=>{
    var tip=new TipControl();
    tip.Choose(RopeTip.Magnetic,HookMode.Stowed);
    Require(!tip.CanAutoLock(HookMode.Loose));
    tip.ToggleAuto();
    Require(tip.CanAutoLock(HookMode.Loose) && !tip.CanAutoLock(HookMode.Held));
    tip.Release();
    for(int i=0;i<179;i++)tip.Step(dt);
    Require(!tip.CanAutoLock(HookMode.Loose));
    tip.Step(dt);tip.Step(dt);
    Require(tip.CanAutoLock(HookMode.Loose));
});
Test("Auger takes 3 seconds each way and interrupted removal stays anchored",()=>{
    var tip=new TipControl();
    tip.Choose(RopeTip.Auger,HookMode.Stowed);
    Require(!tip.BeginDrill(HookMode.Loose) && tip.BeginDrill(HookMode.Held));
    for(int i=0;i<179;i++)Require(!tip.Step(dt));
    Require(tip.Step(dt));Near(tip.Depth,1);
    Require(tip.BeginDrill(HookMode.Attached));
    for(int i=0;i<90;i++)tip.Step(dt);
    Near(tip.Depth,.5);Require(!tip.Step(dt,false));Near(tip.Depth,1);
    Require(tip.BeginDrill(HookMode.Attached));
    for(int i=0;i<179;i++)Require(!tip.Step(dt));
    Require(tip.Step(dt));Near(tip.Depth,0);
});
Test("Reeling a strap over cargo stalls and holds until payout",()=>{
    foreach(var profile in new[]{LineSpec.Light,LineSpec.Heavy}){
        var strap=new Strap(profile,13);
        Point[] p=[new(-x*5,zero),new(-x*2+y*3,zero),new(x*2+y*3,zero),new(x*5,zero)];
        for(int i=0;i<200;i++)strap.Step(p,dt,-1,100);
        double held=strap.RestLength;
        var pulls=strap.Step(p,dt,-1,100);
        Require(strap.Stalled && !strap.Snapped && strap.Load>0);
        Near(strap.RestLength,held);
        Require((pulls[1]+pulls[2]).Y<0 && (pulls[0]+pulls[3]).Y>0);
        Near((pulls[0]+pulls[1]+pulls[2]+pulls[3]).Length,0);
        strap.Step(p,dt,1,100);
        Require(!strap.Stalled && strap.RestLength>held);
    }
});
Test("Third hull crossing a taut rope deflects it and both towing ships react",()=>{
    var start=-x*6;var finish=x*6;
    var line=new Strap(LineSpec.Heavy,12);
    double top=-.1;
    bool Hit(Vector3d a,Vector3d b)=>a.X<1 && b.X>-1 && Math.Min(a.Y,b.Y)<=top && Math.Max(a.Y,b.Y)>=top-2;
    Require(!Hit(start,finish));
    top+=.25;
    Require(Hit(start,finish));
    Require(HullRoute.Wrap(start,finish,-x,x,y,.012,Hit,out var left,out var right));
    Require(left.Y>top && right.Y>top && !Hit(start,left) && !Hit(left,right) && !Hit(right,finish));
    Point[] path=[new(start,zero),new(left,y*2),new(right,y*2),new(finish,zero)];
    var j=line.Step(path,dt,0,100);
    Require(j[0].Y>0 && j[3].Y>0 && j[1].Y<0 && j[2].Y<0);
    Near((j[0]+j[1]+j[2]+j[3]).Length,0);
    Near(Enumerable.Range(0,4).Select(i=>Vector3d.Cross(path[i].Position,j[i])).Aggregate(zero,(a,b)=>a+b).Length,0);
    var samples=HullRoute.Subdivide([start,left,right,finish]);
    Require(samples.Length<=CableSpan.MaxSegments+1 && samples.Contains(left) && samples.Contains(right));
});
Test("Overloaded crossing snaps without applying an impulse",()=>{
    var line=new Strap(LineSpec.Light,2);
    var j=line.Step([new(-x,zero),new(y*10,y*20),new(x,zero)],dt,0,100);
    Require(line.Snapped && j.All(p=>p==default));
});
Test("8, 24 and 80 mm winches lift their rated load vertically at 1 g",()=>{
    foreach(var (spec,kg) in new[]{(LineSpec.Light,1000d),(LineSpec.Heavy,10000d),(LineSpec.Industrial,100000d)}){
        Near(spec.RatedKg,kg);
        var line=new Strap(spec,15);
        double position=16,velocity=0;
        for(int i=0;i<240;i++){
            var loads=line.Step([new(zero,zero),new(-y*position,-y*velocity,1/kg)],dt,-1,100);
            Require(!line.Stalled && !line.Snapped);
            velocity+=9.81*dt-loads[1].Y/kg;
            position+=velocity*dt;
        }
        Require(position<11 && velocity<0);
    }
});
Test("Three vertical lines share 300 tonnes, unequal geometry changes each load",()=>{
    var size=LineSpec.Industrial;
    var lines=Enumerable.Range(0,3).Select(_=>new Strap(size,10)).ToArray();
    double Sum(double[] lengths){
        double total=0;
        for(int i=0;i<3;i++)total+=lines[i].Step([new(zero,zero),new(-y*lengths[i],zero)],dt,0,100)[1].Y/dt;
        return total;
    }
    Near(Sum([11,11,11]),300000*9.81);
    foreach(var line in lines)Near(line.Load,981000);
    Near(Sum([11.5,11,10.5]),300000*9.81);
    Require(lines[0].Load>lines[1].Load && lines[1].Load>lines[2].Load);
    lines[0].Step([new(zero,zero),new(-y*11.5,zero)],dt,-1,100);
    Require(lines[0].Stalled && !lines[1].Stalled);
});
Test("Routed free end reels along two edges and parks",()=>{
    var loose=new LooseEnd();
    var bends=new List<Vector3d>{x*2,x*2+y*3};
    loose.Drop(x*4+y*3,7);
    for(int i=0;i<300;i++){
        loose.Step(x,zero,zero,null,-1,dt,bends:bends);
        if(loose.RemainingBends<bends.Count)bends.RemoveRange(loose.RemainingBends,bends.Count-loose.RemainingBends);
        if(loose.Length>5)Near(loose.Offset.Y,3);
        else if(loose.Length>2)Near(loose.Offset.X,2);
        else Near(loose.Offset.Y,0);
        Near(Strap.Distance(new[]{zero}.Concat(bends).Append(loose.Offset).ToArray()),loose.Length);
    }
    Require(loose.Mode==HookMode.Stowed && bends.Count==0);
});
Test("Motor reaches exact bounds and target, including focus-independent operation",()=>{
    var control=new DrumControl();
    control.Configure(.15,5,2.2);
    var tip=new LooseEnd();
    foreach(var (cmd,target) in new[]{(DrumAction.ReelOut,5d),(DrumAction.GoTo,2.2),(DrumAction.ReelIn,.15)}){
        control.Start(cmd,tip.Length);
        for(int i=0;i<250;i++){
            var feed=control.Direction(tip.Length,false);
            tip.Step(x,zero,zero,null,feed,dt,control.Upper,minimum:control.Lower(false));
            control.Finish(tip.Length,false,false);
        }
        Near(tip.Length,target);Require(control.Destination==null);
    }
    control.Start(DrumAction.ReelOut,.15,true);
    Require(control.Momentary);control.Stop();Require(control.Direction(.15,false)==0);
    control.Start(DrumAction.ReelIn,4);
    control.Finish(3.9,true,true);Require(control.Direction(3.9,true)==0);
});
Test("Alt-Tab waits for released keys and a clean frame",()=>{
    var input=new CarryInput();
    Require(input.Ready(0,true,true));
    Require(!input.Ready(1,false,false) && !input.Ready(50,true,true));
    Require(!input.Ready(600,true,false) && !input.Ready(601,true,true));
    Require(input.Ready(602,true,true));
});
Test("Slack bows under gravity on both sides of a contact",()=>{
    var cable=new RoutedSpan();
    Vector3d[] waypoints=[zero,x*5,x*10];
    var points=cable.Step(waypoints,zero,-y*9.81,12,.04,dt);
    for(int i=1;i<70;i++)points=cable.Step(waypoints,zero,-y*9.81,12,.04,dt);
    Require(points.Contains(x*5) && points[0]==zero && points[^1]==x*10);
    Require(points.Any(p=>p.X<5 && p.Y<-.1) && points.Any(p=>p.X>5 && p.Y<-.1));
    var taut=cable.Step(waypoints,zero,-y*9.81,9,.04,dt);
    Require(taut.All(p=>p.Y==0) && taut.Contains(x*5));
});
Test("Repeated bends preserve every contact and stay inside sample budget",()=>{
    var cable=new RoutedSpan();
    var path=Enumerable.Range(0,Strap.MaxBends+2).Select(i=>x*(4*i)+y*(i%2)).ToArray();
    var points=cable.Step(path,zero,-y*9.81,100,.04,dt);
    Require(points.Length<=CableSpan.MaxSegments+1 && path.All(points.Contains));
});
Test("An obstructed attachment holds length and permits controlled payout",()=>{
    var line=new Strap(LineSpec.Heavy,8);
    Point[] points=[new(zero,zero),new(x*9,zero)];
    line.Step(points,dt,0,100);Require(line.Load>0);
    line.Obstructed(dt,false,100);Near(line.Load,0);Near(line.RestLength,8);
    line.Obstructed(dt,true,8.01);Near(line.RestLength,8.01);
    line.Step(points,dt,0,100);Require(line.Load>0 && !line.Snapped);
});
Test("A winch at its minimum can still release slack under load",()=>{
    var line=new Strap(LineSpec.Light,1.01);
    Point[] points=[new(zero,zero),new(x*1.55,zero)];
    line.Step(points,dt,-1,10);Near(line.RestLength,1);
    for(int i=0;i<30;i++)line.Step(points,dt,1,2);
    Near(line.Load,0);Require(!line.Stalled);
});
Test("Angled bridle loses vertical capacity and opposing pulls cancel",()=>{
    var left=new Strap(LineSpec.Light,9);
    var right=new Strap(LineSpec.Light,9);
    var a=left.Step([new(-x*8+y*6,zero),new(zero,zero)],dt,0,100);
    var b=right.Step([new(x*8+y*6,zero),new(zero,zero)],dt,0,100);
    Near((a[1]+b[1]).Y/dt,2*.6*9810);
    Near((a[1]+b[1]).X,0);
});
Test("Three powered drums lift one moving load in sequence",()=>{
    var drums=Enumerable.Range(0,3).Select(_=>new Strap(LineSpec.Industrial,15)).ToArray();
    double mass=300000,position=16,velocity=0;
    for(int tick=0;tick<180;tick++){
        velocity+=9.81*dt;
        foreach(var line in drums){
            var pull=line.Step([new(zero,zero),new(-y*position,-y*velocity,1/mass)],dt,-1,100);
            Require(!line.Stalled && !line.Snapped);
            velocity-=pull[1].Y/mass;
        }
        position+=velocity*dt;
    }
    Require(position<12 && velocity<0);
});
Test("A held tip releases only after an actual out-of-reach hand sample",()=>{
    var tip=new LooseEnd();tip.Grab();
    tip.Step(x,zero,zero,y*2,0,dt,4,handFrame:1);
    for(int i=0;i<120;i++)tip.Step(x,zero,zero,null,0,dt,4);
    Require(tip.Mode==HookMode.Held && tip.Offset==y*2);
    tip.Step(x,zero,zero,y*5,0,dt,4,handFrame:2);
    Require(tip.Mode==HookMode.Loose && tip.Offset.Length<=4);
});
Test("Light off-centre cargo limits both reactions together",()=>{
    var line=new Strap(LineSpec.Industrial,8);
    var pull=line.Step([new(zero,zero),new(x*9,zero)],dt,0,100);
    var scale=Math.Min(Strap.ImpulseScale(10,.2),Strap.ImpulseScale(.01,8));
    Near(scale,.125);
    Near((pull[0]*scale+pull[1]*scale).Length,0);
    Near(Strap.ImpulseScale(1.5,.1),1);
    Near(Strap.ImpulseScale(10,.2),.2);
});
Test("Sliding a bend through an endpoint keeps the strap attached",()=>{
    var line=new Strap(LineSpec.Heavy,8);
    var pull=line.Step([new(zero,zero),new(x*9,zero),new(x*9,zero)],dt,0,100);
    Near((pull[0]+pull[1]+pull[2]).Length,0);
    Require(line.Load>0 && !line.Snapped);
    line.Step([new(zero,zero),new(zero,zero)],dt,0,100);
    Near(line.Load,0);
});
Test("Motor slows at the torque limit without masking an external overload",()=>{
    foreach(var spec in new[]{LineSpec.Light,LineSpec.Heavy,LineSpec.Industrial}){
        foreach(var step in new[]{1d/30,1d/60,1d/120}){
            var line=new Strap(spec,15);
            for(int i=0;i<4/step;i++){
                line.Step([new(zero,zero),new(x*16,zero)],step,-1,100);
                Require(line.Load<=spec.StallLoad+1e-5);
            }
            Require(line.Stalled && !line.Snapped && line.Load>.99*spec.StallLoad);
            var length=line.RestLength;
            line.Step([new(zero,zero),new(x*17,zero)],step,0,100);
            Near(line.RestLength,length);
            Require(line.Load>spec.StallLoad && !line.Snapped);
            line.Step([new(zero,zero),new(x*21,zero)],step,0,100);
            Require(line.Snapped);
        }
    }
});
Test("All nine heads swivel through a full circle with fixed bases",()=>{
    foreach(var size in new[]{LineSpec.Light,LineSpec.Heavy,LineSpec.Industrial})
    foreach(var kind in Enum.GetValues<MountKind>()){
        var rig=new MountMotion(kind,size);
        foreach(var angle in Enumerable.Range(0,25).Select(i=>Math.Tau*i/24)){
            var direction=rig.Forward*Math.Cos(angle)+Vector3d.Cross(rig.Up,rig.Forward)*Math.Sin(angle);
            for(int i=0;i<100;i++)rig.Aim(direction,true,dt);
            Require(Vector3d.Dot(rig.Direction(rig.Pose),direction)>.99999);
            Vector(rig.Transform(x,rig.Pose,0),x);
            Vector(rig.Transform(rig.Trunnion,rig.Pose),rig.Transform(rig.Trunnion,rig.Pose,1));
        }
    }
});
Test("Tilt has hard stops, obstruction and slack hold the bearing",()=>{
    foreach(var kind in Enum.GetValues<MountKind>()){
        var rig=new MountMotion(kind,LineSpec.Light);
        for(int i=0;i<90;i++)rig.Aim(rig.Up,true,dt);
        Require(Math.Abs(rig.Pose.Pitch-rig.Limit)<.001);
        var before=rig.Pose;
        for(int i=0;i<45;i++){
            rig.Aim(-rig.Up,false,dt);
            rig.Aim(-rig.Up,true,dt,_=>false);
        }
        Require(before==rig.Pose);
        // A reversible guide has two equivalent orientations at the pole.
        // Include a forward component so the downward target is unambiguous.
        for(int i=0;i<100;i++)rig.Aim(rig.Forward-rig.Up,true,dt);
        Require(Math.Abs(rig.Pose.Pitch+rig.Limit)<.001);
    }
});
Test("Heavier winches turn more slowly and take the short way through the yaw seam",()=>{
    double last=double.PositiveInfinity;
    foreach(var size in new[]{LineSpec.Light,LineSpec.Heavy,LineSpec.Industrial}){
        var rig=new MountMotion(MountKind.Winch,size);
        rig.Aim(x,true,dt);
        Require(Math.Abs(rig.Pose.Yaw)<last); last=Math.Abs(rig.Pose.Yaw);
        for(int i=0;i<150;i++)rig.Aim(y-x*.01,true,dt);
        for(int i=0;i<150;i++){
            rig.Aim(y+x*.01,true,dt);
            Require(Vector3d.Dot(y,rig.Direction(rig.Pose))>.999);
        }
    }
});
Test("Drum feed only rotates the spool and changes sign on retrieval",()=>{
    var rig=new MountMotion(MountKind.Winch,LineSpec.Heavy);
    var mouth=new Vector3d(.125,-.101,-.085);
    rig.Spin(rig.Radius*Math.PI/2);
    Near(rig.Pose.Roll,Math.PI/2);
    Vector(rig.Transform(mouth,rig.Pose),mouth);
    Vector(rig.Transform(rig.Rotor,rig.Pose,3),rig.Rotor);
    rig.Spin(-rig.Radius*Math.PI/2);Near(rig.Pose.Roll,0);
    for(int i=0;i<100;i++)rig.Aim(x,true,dt);
    Require((rig.Transform(mouth,rig.Pose)-mouth).Length>.25);
});
Test("Guide bisects both legs and a moving fairlead preserves a free tip",()=>{
    Vector(MountMotion.GuideTangent(-x*4,z*8),x+z);
    var tip=new LooseEnd();tip.Drop(x*4,6);
    var move=y*.4+x*.1;tip.ShiftOrigin(move);
    Vector(move+tip.Offset,x*4);Near(tip.Length,6);
});
Test("Contact cannot spend line twice behind a guide",()=>{
    var tip=new LooseEnd();tip.Drop(x*4+y,5);
    tip.Contact(y*3,[x*4]);
    Near((tip.Offset-x*4).Length,1);
});
Console.WriteLine($"{passed}/{total} tether checks passed.");
return passed == total ? 0 : 1;

// Offline transaction double. It does not touch the game.
sealed class FixtureTransaction(Work work, ToolRoute route, Action? beforeCommit = null) : IToolTransaction
{
    private int reads;
    public Work ActualWork => work;
    public bool Wrote { get; private set; }
    public bool Disposed { get; private set; }
    public long Ship { get; private set; } = route.Stock;
    public ToolRoute ReadRoute()
    {
        if (++reads == 2) beforeCommit?.Invoke();
        return route;
    }
    public bool CommitTogether(long delta)
    {
        if (Wrote || Disposed || delta != work.ShipDelta) return false;
        Ship += delta;
        return Wrote = true;
    }
    public void Dispose() => Disposed = true;
}
