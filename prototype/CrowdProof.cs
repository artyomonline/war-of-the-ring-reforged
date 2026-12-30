using Godot;
using Reforged.Simulation;

/// <summary>--crowd-proof (with --mission-smoke): a big mixed squad marches, turns and fights, and what holds its members up is counted.</summary>
public partial class Main
{
    private int _crowdStep,_crowdAt,_crowdStood,_crowdTurned,_crowdWalked,_crowdMute; private int[] _crowd = []; private readonly Dictionary<int,(int X,int Z,int Dx,int Dz)> _crowdLast = []; private readonly HashSet<int> _crowdStarted = [];
    private long _crowdStrikes; private int _razeStep,_razeFrom = -1,_razeId = -1; private string _razeName = "";
    /// <summary>--raze-proof=N: how long N dwarves need for each kind of Orc building, from their first blow.</summary>
    private void RazeStep()
    {
        if (OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--raze-proof=")) is not { } wanted || _mission is not { Cinematic: false } || _world!.Tick < 1000) return; var world = _world; int count = int.Parse(wanted[13..]);
        if (_crowd.Length == 0) { foreach (var u in world.ActiveUnits.Where(u => u.Team > 0).ToArray()) u.HealthMilli = 0; var made = new List<int>(); for (int i = 0; i < count; i++) if (world.MissionSpawnForProof(0,i%2 == 0 ? "UNIT_G_DWARVEN_AXETHROWER" : "UNIT_G_DWARVEN_SHIELDBREAKER",30000,20000) is { } one) made.Add(one.Id); _crowd = [.. made]; return; }
        if (_razeId >= 0 && world.ConstructionSites.TryGetValue(_razeId,out var site) && site.Health > 0)
        {
            int full = world.SiteRules(site).MaxHealth; if (_razeFrom < 0 && site.Health < full) _razeFrom = world.Tick; if (world.Tick%100 == 0) GD.Print($"RAZE   {_razeName} {site.Health}/{full} striking {_crowd.Count(id => world.Units[id].Attacking)}"); return;
        }
        if (_razeId >= 0) GD.Print($"RAZED {_razeName} in {(world.Tick-_razeFrom)/20.0:0.0}s by {count}"); _razeFrom = -1;
        var kinds = world.ConstructionSites.Values.Where(s => s.Team == 1 && s.Health > 0).GroupBy(s => world.SiteRules(s).Name).OrderBy(g => g.Key).Select(g => g.First()).ToArray(); var next = kinds.FirstOrDefault(s => !_razedKinds.Contains(world.SiteRules(s).Name)); if (next == null) { GetTree().Quit(); return; }
        _razeName = world.SiteRules(next).Name; _razedKinds.Add(_razeName); _razeId = next.Id; var (fx,fz) = world.SitePosition(next); foreach (int id in _crowd) { world.Units[id].HealthMilli = world.Units[id].MaxHealth*1000L; world.MissionPlaceForProof(world.Units[id],fx-9000,fz); } world.Enqueue(0,_crowd,OrderKind.AttackStructure,target: next.Id);
    }
    private readonly HashSet<string> _razedKinds = [];
    private static readonly int _crowdQueue = OS.GetCmdlineUserArgs().Contains("--queue4") ? 4 : 3;
    private void CrowdStep()
    {
        if (!OS.GetCmdlineUserArgs().Contains("--crowd-proof") || _mission is not { Cinematic: false } || _world!.Tick < 1000) return; var world = _world;
        var seat = world.ConstructionSites.Values.First(s => s.Team == 0 && world.SiteRules(s).Name.Contains("TOWN_CENTER")); var (cx,cz) = world.SitePosition(seat);
        if (_crowd.Length == 0)
        {
            foreach (var u in world.ActiveUnits.Where(u => u.Team > 0).ToArray()) if (SimWorld.DistanceSquared(u.X,u.Z,cx,cz) < 90000L*90000) u.HealthMilli = 0;
            var made = new List<int>(); for (int i = 0; i < 26; i++) if (world.MissionSpawnForProof(0,i%2 == 0 ? "UNIT_G_DWARVEN_AXETHROWER" : "UNIT_G_DWARVEN_SHIELDBREAKER",cx+9000,cz+2000) is { } one) made.Add(one.Id);
            _crowd = [.. made,.. world.ActiveUnits.Where(u => u.Team == 0 && u.Definition.Attacks.Length > 0 && !world.IsBuilder(u) && !made.Contains(u.Id)).Select(u => u.Id)]; _crowdAt = world.Tick+100; return;
        }
        if (world.Tick < _crowdAt) return; var mine = _crowd.Select(id => world.Units[id]).Where(u => u.Present).ToArray();
        // Where to: points of the map ever farther, there and back.
        int[] away = [30000,12000,45000,20000,60000,8000];
        if (world.Tick == _crowdAt || world.Tick >= _crowdAt+900 || world.Tick > _crowdAt+60 && mine.All(u => u.Goal < 0 && u.Target < 0) && _crowdStep <= away.Length)
        {
            if (world.Tick > _crowdAt || _crowdStep > 0)
            {
                var strays = mine.Count(u => u.Goal >= 0); GD.Print($"CROWD {_crowdStep} ticks {world.Tick-_crowdAt} walked {_crowdWalked} stood {_crowdStood} turned {_crowdTurned} never answered {mine.Length-_crowdStarted.Count} still going {strays} overlaps {Overlaps(mine)} strikes {_crowdStrikes}"); foreach (var u in mine.Where(u => u.Goal >= 0 && !_crowdStarted.Contains(u.Id) || !_crowdStarted.Contains(u.Id) || strays < 3 && u.Goal >= 0)) { var g = u.Goal >= 0 ? world.Navigation.Center(u.Goal) : (0,0); GD.Print($"CROWDSTUCK {u.Id} {u.Definition.Name[7..]} {u.Order} at {u.X},{u.Z} node {u.Node} transit {u.TransitNode} goal {g} path {u.Waypoint}/{u.Path.Count} free {u.FreeMovement} yield {u.YieldFor} blocked {u.BlockedTicks} stall {u.Stall} slip {u.SlipUntil-world.Tick} waiting {u.CombatWaiting} target {u.Target} stand {world.Navigation.ForBody(u.Definition.BodyRadiusMm,u.Definition.BodyHeightMm).CanStand(u.Node)} near {string.Join(" ",world.ActiveUnits.Where(o => o != u && o.Present && SimWorld.DistanceSquared(o.X,o.Z,u.X,u.Z) < 1200L*1200).Select(o => o.Id+":"+o.Team+":"+o.Order))}"); }
            }
            if (_crowdStep > away.Length+1) { GetTree().Quit(); return; }
            _crowdWalked = _crowdStood = _crowdTurned = 0; _crowdStarted.Clear(); _crowdLast.Clear(); _crowdStrikes = 0; _crowdAt = world.Tick;
            if (_crowdStep < away.Length)
            {
                var nav = world.Navigation.ForBody(mine[0].Definition.BodyRadiusMm,mine[0].Definition.BodyHeightMm); int home = nav.Nearest(mine[0].Node),best = -1; long gap = long.MaxValue;
                for (int a = 0; a < 48; a++) { int c = world.Navigation.Cell(cx+(int)(Math.Cos(a*.131)*away[_crowdStep]),cz+(int)(Math.Sin(a*.131)*away[_crowdStep])); if (c < 0) continue; int n = nav.Nearest(c,radius: 6); if (n < 0 || !nav.IsConnected(n,home)) continue; var p = nav.FindPath(home,n); if (p.Count == 0) continue; long d = Math.Abs(p.Count-away[_crowdStep]/1000L*3); if (d < gap) { gap = d; best = n; } }
                world.Enqueue(0,mine.Select(u => u.Id),OrderKind.Move,best);
            }
            else
            {
                var foe = world.ConstructionSites.Values.Where(s => s.Team == 1 && s.Health > 0).OrderBy(s => SimWorld.DistanceSquared(world.SitePosition(s).X,world.SitePosition(s).Z,mine[0].X,mine[0].Z)).ElementAt(_crowdStep-away.Length); foe.Health = 100000; GD.Print("CROWD razes "+world.SiteRules(foe).Name);
                var (fx,fz) = world.SitePosition(foe); if (OS.GetCmdlineUserArgs().Contains("--near")) foreach (var u in mine) world.MissionPlaceForProof(u,fx-14000,fz);
                world.Enqueue(0,mine.Select(u => u.Id),OrderKind.AttackStructure,target: foe.Id);
            }
            _crowdStep++; return;
        }
        if (_crowdQueue == 4 && _crowdStep == 4 && world.Tick == _crowdAt+500) foreach (var u in mine.Where(u => u.X is > 26000 and < 33000 && u.Z is > 137000 and < 144000)) GD.Print($"CNEAR {u.Id} at {u.X/1000.0:0.00},{u.Z/1000.0:0.00} goal {(u.Goal < 0 ? "-" : world.Navigation.Center(u.Goal).ToString())} next {(u.Waypoint < u.Path.Count ? world.Navigation.Center(u.Path[u.Waypoint]).ToString() : "-")} node {world.Navigation.Center(u.Node)} transit {(u.TransitNode < 0 ? "-" : world.Navigation.Center(u.TransitNode).ToString())} seg {u.GroundSegment} moving {u.Moving} held {u.HeldTicks} slip {u.SlipUntil-world.Tick} shove {u.ShoveUntil-world.Tick} by {u.ShovedBy} seq {u.OrderSequence}");
        if (OS.GetCmdlineUserArgs().Contains("--crowd-tell") && _crowdStep == _crowdQueue && world.Tick > _crowdAt+300 && world.Tick < _crowdAt+420 && world.Tick%4 == 0) GD.Print($"CQUEUE +{world.Tick-_crowdAt} "+string.Join(" ",mine.Where(u => u.Goal >= 0 && (_crowdQueue == 4 || u.X < 34000)).OrderByDescending(u => u.X).Take(7).Select(u => $"{u.Id}@{u.X/1000.0:0.0},{u.Z/1000.0:0.0}{(u.Moving ? ">" : "")}[n{world.Navigation.Center(u.Node).X/1000}t{(u.TransitNode < 0 ? "-" : (world.Navigation.Center(u.TransitNode).X/1000).ToString())} s{Math.Max(0,u.SlipUntil-world.Tick)} b{u.BlockedTicks}{(world.Tick < u.ShoveUntil ? "shoved" : "")}]")));
        if (OS.GetCmdlineUserArgs().Contains("--crowd-tell") && world.Tick == _crowdAt+500) foreach (var u in mine.Where(u => u.Goal >= 0)) GD.Print($"CTELL {_crowdStep} {u.Id} at {u.X/1000.0:0.00},{u.Z/1000.0:0.00} goal {world.Navigation.Center(u.Goal)} next {(u.Waypoint < u.Path.Count ? world.Navigation.Center(u.Path[u.Waypoint]).ToString() : "-")} way {u.Waypoint}/{u.Path.Count} free {u.FreeMovement} moving {u.Moving} held {u.HeldTicks} slip {u.SlipUntil-world.Tick} pinned {u.Pinned} blocked {u.BlockedTicks} order {u.Order}");
        foreach (var u in mine)
        {
            if (u.Attacking || u.StrikeActive) _crowdStrikes++;
            if (_crowdLast.TryGetValue(u.Id,out var was))
            {
                int dx = u.X-was.X,dz = u.Z-was.Z; bool moved = dx*dx+dz*dz > 400; if (moved) _crowdStarted.Add(u.Id);
                if (u.Goal >= 0) { if (moved) _crowdWalked++; else _crowdStood++; } if (moved && (long)dx*was.Dx+(long)dz*was.Dz < 0) _crowdTurned++;
                _crowdLast[u.Id] = (u.X,u.Z,moved ? dx : was.Dx,moved ? dz : was.Dz);
            }
            else _crowdLast[u.Id] = (u.X,u.Z,0,0);
        }
    }
    private int Overlaps(SimUnit[] all) { int n = 0; for (int i = 0; i < all.Length; i++) for (int j = i+1; j < all.Length; j++) if (SimWorld.DistanceSquared(all[i].X,all[i].Z,all[j].X,all[j].Z) < 600L*600) n++; return n; }
}
public partial class Main
{
    private readonly Dictionary<int,(int X,int Z,int Dx,int Dz,int Turns,int Stood)> _walkers = [];
    /// <summary>--scene-proof: in scenes, who turned about or stood while still on his way.</summary>
    private void SceneStep()
    {
        if (!OS.GetCmdlineUserArgs().Contains("--scene-proof") || _mission is not { } mission) return; var world = _world!;
        if (mission.Cinematic) foreach (var u in world.ActiveUnits.Where(u => u.Present && (u.Goal >= 0 || _walkers.ContainsKey(u.Id))))
        {
            var was = _walkers.GetValueOrDefault(u.Id,(u.X,u.Z,0,0,0,0)); int dx = u.X-was.Item1,dz = u.Z-was.Item2; bool moved = dx*dx+dz*dz > 400;
            _walkers[u.Id] = (u.X,u.Z,moved ? dx : was.Item3,moved ? dz : was.Item4,was.Item5+(moved && (long)dx*was.Item3+(long)dz*was.Item4 < 0 ? 1 : 0),was.Item6+(!moved && u.Goal >= 0 ? 1 : 0));
        }
        else if (_walkers.Count > 0) { GD.Print($"SCENE {world.Tick/20}s walkers {_walkers.Count} turned {_walkers.Values.Sum(w => w.Turns)} stood {_walkers.Values.Sum(w => w.Stood)} worst "+string.Join(" ",_walkers.OrderByDescending(w => w.Value.Turns*5+w.Value.Stood).Take(4).Select(w => $"{world.Units[w.Key].Definition.Name[7..]}:{w.Value.Turns}/{w.Value.Stood}"))); _walkers.Clear(); }
    }
}
