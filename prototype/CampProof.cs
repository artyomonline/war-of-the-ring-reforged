using Godot;
using Reforged.Simulation;

/// <summary>--camp-proof=x,z,fromx,fromz (metres, with --mission-smoke): a mixed squad is told once to strike the nearest foe's building there; who of it and of the
/// camp stands idle is counted. --pass-proof=x,z;x,z;...: a squad walks the map's narrow places by one order each, and who stays behind is counted.</summary>
public partial class Main
{
    private int[] _band = []; private int _bandAt,_bandLeg = -1,_bandIdle,_bandTicks,_bandFrom; private readonly Dictionary<int,(int X,int Z,int Still)> _bandLast = [];
    private static string? Proof(string name) => OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--"+name+"="))?[(name.Length+3)..];
    private void CampStep()
    {
        if (Proof("camp-proof") is not { } wanted || _mission is not { Cinematic: false } || _world!.Tick < 1000) return; var world = _world; var n = wanted.Split(',').Select(v => int.Parse(v)*1000).ToArray();
        if (_band.Length == 0)
        {
            var made = new List<int>(); for (int i = 0; i < 14; i++) if (world.MissionSpawnForProof(0,i < 8 ? "UNIT_G_DWARVEN_AXETHROWER" : "UNIT_G_DWARVEN_SHIELDBREAKER",n[2],n[3]) is { } one) made.Add(one.Id); _band = [.. made]; _bandAt = world.Tick+40; return;
        }
        if (world.Tick < _bandAt) return; var mine = _band.Select(id => world.Units[id]).ToArray(); foreach (var u in mine) if (u.Health > 0) u.HealthMilli = u.MaxHealth*1000L;
        var sites = world.ConstructionSites.Values.Where(s => s.Team > 0 && s.Health > 0 && world.Enemies(0,s.Team) && SimWorld.DistanceSquared(world.SitePosition(s).X,world.SitePosition(s).Z,n[0],n[1]) < 45000L*45000).ToArray();
        var foes = world.ActiveUnits.Where(u => u.Team > 0 && u.Present && world.Enemies(0,u.Team) && SimWorld.DistanceSquared(u.X,u.Z,n[0],n[1]) < 45000L*45000).ToArray();
        if (world.Tick == _bandAt)
        {
            var first = sites.OrderBy(s => SimWorld.DistanceSquared(world.SitePosition(s).X,world.SitePosition(s).Z,mine[0].X,mine[0].Z)).First(); world.Enqueue(0,_band,OrderKind.AttackStructure,target: first.Id);
            GD.Print($"CAMP {world.SiteRules(first).Name} of {sites.Length} buildings, {foes.Length} foes"); return;
        }
        bool Near(SimUnit u) => foes.Any(f => world.CanSeeUnit(0,f) && SimWorld.DistanceSquared(u.X,u.Z,f.X,f.Z) < 16000L*16000) || sites.Any(s => SimWorld.DistanceSquared(u.X,u.Z,world.SitePosition(s).X,world.SitePosition(s).Z) < 16000L*16000);
        int idle = mine.Count(u => u.Present && u.Order == OrderKind.Idle && u.Target < 0 && u.SiteTarget < 0 && u.Goal < 0 && Near(u)); if (mine.Any(u => u.Attacking)) { _bandIdle += idle; _bandTicks += mine.Count(u => u.Present); }
        if (world.Tick%100 == 0) GD.Print($"CAMP {(world.Tick-_bandAt)/20}s mine {mine.Count(u => u.Present)} striking {mine.Count(u => u.Attacking)} idle {idle} | foes {foes.Length} fighting {foes.Count(f => f.Target >= 0)} idle {foes.Count(f => f.Target < 0 && f.Order == OrderKind.Idle)} | buildings {sites.Length} spread {(int)Math.Sqrt(mine.Max(u => SimWorld.DistanceSquared(u.X,u.Z,mine[0].X,mine[0].Z)))/1000}m");
        if ((world.Tick-_bandAt)/20 is 115 or 160 && (world.Tick-_bandAt)%20 == 0) foreach (var u in mine.Where(u => u.Present && !u.Attacking)) GD.Print($"CAMP TELL {u.Id} {u.Definition.Name[7..]} at {u.X/1000.0:0.0},{u.Z/1000.0:0.0} {u.Order} target {u.Target} site {u.SiteTarget} goal {(u.Goal < 0 ? "-" : world.Navigation.Center(u.Goal).ToString())} way {u.Waypoint}/{u.Path.Count} wait {u.CombatWaiting} moving {u.Moving} stall {u.Stall} held {u.HeldTicks} slip {u.SlipUntil-world.Tick} blocked {u.BlockedTicks} pinned {u.Pinned} plan {world.Tick-u.SiegePlanTick} near {string.Join(" ",mine.Where(o => o != u && Math.Abs(o.X-u.X) < 1500 && Math.Abs(o.Z-u.Z) < 1500).Select(o => $"{o.Id}{(o.Attacking ? "*" : "")}({(o.X-u.X)/1000.0:0.0},{(o.Z-u.Z)/1000.0:0.0})"))}");
        if (sites.Length == 0 && foes.Length == 0 || world.Tick > _bandAt+20*200) { GD.Print($"CAMP done in {(world.Tick-_bandAt)/20}s, buildings left {sites.Length}, foes left {foes.Length}, idle share {100.0*_bandIdle/Math.Max(1,_bandTicks):0.0}%"); GetTree().Quit(); }
    }
    private readonly Dictionary<int,string> _traces = [];
    private void PassStep()
    {
        if (Proof("pass-proof") is not { } wanted || _mission is not { Cinematic: false } || _world!.Tick < 1000) return; var world = _world; var legs = wanted.Split(';').Select(p => p.Split(',').Select(v => int.Parse(v)*1000).ToArray()).ToArray();
        foreach (var f in world.ActiveUnits.Where(u => u.Team > 0).ToArray()) f.HealthMilli = 0; foreach (var s in world.ConstructionSites.Values.Where(s => s.Team > 0)) { s.DefenseCooldown = 100; }
        if (_band.Length == 0)
        {
            var made = new List<int>(); for (int i = 0; i < 24; i++) if (world.MissionSpawnForProof(0,i%2 == 0 ? "UNIT_G_DWARVEN_AXETHROWER" : "UNIT_G_DWARVEN_SHIELDBREAKER",legs[0][0],legs[0][1]) is { } one) made.Add(one.Id); _band = [.. made,.. world.ActiveUnits.Where(u => u.Team == 0 && u.Definition.Hero).Select(u => u.Id)]; _bandAt = world.Tick+60; _bandLeg = 0; return;
        }
        var mine = _band.Select(id => world.Units[id]).Where(u => u.Present).ToArray(); foreach (var u in mine) u.HealthMilli = u.MaxHealth*1000L;
        foreach (var u in mine) { var was = _bandLast.GetValueOrDefault(u.Id,(u.X,u.Z,0)); bool moved = Math.Abs(u.X-was.Item1)+Math.Abs(u.Z-was.Item2) > 30; _bandLast[u.Id] = (u.X,u.Z,moved ? 0 : was.Item3+1); if (!moved && was.Item3 == 40 && _bandLeg > 0 && SimWorld.DistanceSquared(u.X,u.Z,legs[_bandLeg][0],legs[_bandLeg][1]) > 14000L*14000) GD.Print($"PASS   {(world.Tick-_bandFrom)/20.0:0.0}s stuck {u.Id} {u.Definition.Name[7..]} at {u.X/1000.0:0.0},{u.Z/1000.0:0.0} h {u.Y/1000.0:0.0} order {u.Order} goal {u.Goal} way {u.Waypoint}/{u.Path.Count} transit {u.TransitNode} near {mine.Count(o => o != u && SimWorld.DistanceSquared(o.X,o.Z,u.X,u.Z) < 1500L*1500)}"); }
        if (_bandLeg == 2 && Proof("trace") != null) foreach (var u in mine.Skip(10).Take(4)) { string now = $"{u.Order}/{u.Goal}/yf{u.YieldFor}/rest{u.ReturningToRest}/ma{u.MarchAnchor}/{Math.Sqrt(u.MarchSpread)/1000:0}/n{u.Path.Count}"; if (_traces.GetValueOrDefault(u.Id) != now) { _traces[u.Id] = now; if (world.Navigation.GroundCount > 0) { var g = u.Goal >= 0 ? world.Navigation.Center(u.Goal) : (0,0); GD.Print($"PASS T {(world.Tick-_bandFrom)/20.0:0.0} {u.Id} at {u.X/1000.0:0.0},{u.Z/1000.0:0.0} {now} goal at {g.Item1/1000},{g.Item2/1000}"); } } }
        if (world.Tick < _bandAt) return;
        if (_bandLeg > 0)
        {
            if (world.Refused is { Count: > 0 } no) { GD.Print($"PASS {_bandLeg} refused {no.Count}: "+string.Join("; ",no.Take(6))); no.Clear(); var far = mine.Where(u => u.Goal >= 0 && world.Navigation.Center(u.Goal) is var g && SimWorld.DistanceSquared(g.X,g.Z,legs[_bandLeg][0],legs[_bandLeg][1]) > 14000L*14000).ToArray(); GD.Print($"PASS   goals far off {far.Length}"); }
            var (tx,tz) = (legs[_bandLeg][0],legs[_bandLeg][1]); bool all = mine.All(u => u.Goal < 0 || _bandLast[u.Id].Still > 200); if (!all && world.Tick < _bandFrom+20*120) return;
            var behind = mine.Where(u => SimWorld.DistanceSquared(u.X,u.Z,tx,tz) > 14000L*14000).ToArray(); GD.Print($"PASS {_bandLeg} to {tx/1000},{tz/1000} in {(world.Tick-_bandFrom)/20}s left behind {behind.Length} "+string.Join(" ",behind.Select(u => $"{u.Id}@{u.X/1000},{u.Z/1000}/{u.Order}/{u.Goal}")));
        }
        if (++_bandLeg >= legs.Length) { GetTree().Quit(); return; }
        int goal = world.Navigation.Nearest(world.Navigation.Cell(legs[_bandLeg][0],legs[_bandLeg][1])); world.Enqueue(0,_band,OrderKind.Move,goal); _bandFrom = world.Tick; _bandAt = world.Tick+20; world.Refused = [];
    }
}
