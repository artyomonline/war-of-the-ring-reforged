using Godot;
using Reforged.Simulation;
/// <summary>--mission-marshal: an unhelped test player. The built-in bot keeps the economy (when there is one), the marshal leads the army as
/// one body: strikes what is near, falls back to mend, waits for numbers, then goes where the objectives point. It measures how hard a mission is.</summary>
public partial class Main
{
    private enum March { Go,Rest,Muster }
    private March _march = March.Muster; private (int X,int Z)? _marshalHome; private (int X,int Z,int Since)? _marshalAt; private readonly Dictionary<(int,int),int> _marshalShun = []; private int _marchSince,_marshalFell,_marshalWas; private string _marshalSaid = ""; private readonly Dictionary<int,int> _marshalKeep = [];
    private void MissionMarshal()
    {
        var world = _world!; var mission = _mission!; if (!OS.GetCmdlineUserArgs().Contains("--mission-marshal")) return;
        foreach (var ai in world.AiPlayers.Values) if (ai.Team == 0) ai.EconomyOnly = true;
        if (mission.Cinematic || world.Tick%20 != 0) return;
        var army = world.ActiveUnits.Where(u => u.Team == 0 && u.Present && u.Health > 0 && !Hand(u)).ToArray(); if (army.Length == 0) return;
        if (army.Length < _marshalWas) _marshalFell += _marshalWas-army.Length; _marshalWas = army.Length;
        static double Far(SimUnit u,int x,int z) => Math.Sqrt(SimWorld.DistanceSquared(u.X,u.Z,x,z));
        double Worth(IEnumerable<SimUnit> of) => of.Sum(u => (double)u.Health*Math.Max(1,u.Definition.DpsMilli)*(1+u.Definition.ArmorMilli/10000.0));
        // The body of the army: the unit with the most of its own around it.
        var lead = army.OrderByDescending(u => army.Count(o => Far(o,u.X,u.Z) < 14000)).ThenBy(u => u.Id).First();
        var foes = world.ActiveUnits.Where(u => u.Present && u.Health > 0 && u.Team > 0 && world.Enemies(0,u.Team) && !u.Invincible && u.Definition.DpsMilli > 0).ToArray();
        var home = world.ConstructionSites.Values.Where(s => s.Team == 0 && s.Health > 0 && s.Complete).OrderBy(s => world.SiteRules(s).Name.Contains("CENTER") ? 0 : 1).ThenBy(s => s.Id).Select(s => ((int X,int Z)?)world.SitePosition(s)).FirstOrDefault();
        var close = foes.Where(f => army.Any(u => Far(u,f.X,f.Z) < 13000)).ToArray(); var together = army.Where(u => Far(u,lead.X,lead.Z) < 14000+army.Length*250).ToArray();
        if (world.Tick%2400 == 0) GD.Print($"PURSE {world.Tick/20}s food {world.Economies[0].Food} ore {world.Economies[0].Ore} hands {world.ActiveUnits.Count(u => u.Team == 0 && Hand(u))} army {army.Length} stands {string.Join(" ",world.ConstructionSites.Values.Where(s => s.Team == 0 && s.Health > 0).GroupBy(s => world.SiteRules(s).Name[11..]+(s.Complete ? "" : "~")).Select(g => g.Key+"x"+g.Count()))} | {world.AiPlayers.GetValueOrDefault(0)?.Status}");
        void Order(IEnumerable<SimUnit> who,OrderKind kind,int x,int z) { var go = who.Where(u => u.Order != kind || u.Goal < 0 && u.Target < 0 || world.Tick%200 == 0).Where(u => Far(u,x,z) > 3000).ToArray(); if (go.Length > 0) world.MissionOrder(0,[.. go.Select(u => u.Id)],kind,world.MissionCell(go[0],x,z)); }
        if (NetNumber("tell-at",-1) is var tell and > 0 && world.Tick/20 >= tell && world.Tick/20 < tell+3 && world.Tick%20 == 0) foreach (var u in army) GD.Print($"TELL {world.Tick} {u.Id} {u.Definition.Name[7..]} at {u.X/1000.0:0.0},{u.Z/1000.0:0.0} {u.Order} target {u.Target} site {u.SiteTarget} striking {u.Attacking} goal {(u.Goal < 0 ? "-" : world.Navigation.Center(u.Goal).ToString())} way {u.Waypoint}/{u.Path.Count} moving {u.Moving} wait {u.CombatWaiting} held {u.HeldTicks} stall {u.Stall} slip {u.SlipUntil-world.Tick} blocked {u.BlockedTicks} pinned {u.Pinned} plan {world.Tick-u.SiegePlanTick} ignored {u.AttackMoveIgnoredSite} back {u.AttackMoveReturning}");
        void Say(string what) { if (_marshalSaid != what) { _marshalSaid = what; GD.Print($"MARSHAL {world.Tick/20}s {what} | army {army.Length} fell {_marshalFell} at {lead.X/1000},{lead.Z/1000} foes {foes.Length}"); } }
        double mean = together.Average(u => (double)u.Health/u.MaxHealth); bool camp = world.Producers.Values.Any(p => p.Team == 0) || world.ActiveUnits.Any(u => u.Team == 0 && (Hand(u) || u.Definition.Name.EndsWith("SLAVE_MASTER"))); if (camp && home == null) home = _marshalHome ??= (lead.X,lead.Z);
        var frail = army.Where(u => u.Definition.Hero && u.Health*100 < u.MaxHealth*(_marshalKeep.ContainsKey(u.Id) ? 70 : 35)).ToArray();
        foreach (int id in _marshalKeep.Keys.ToArray()) if (!frail.Any(f => f.Id == id)) _marshalKeep.Remove(id); foreach (var f in frail) _marshalKeep[f.Id] = 1;
        if (close.Length > 0)
        {
            // Everyone who is free joins the fight; a hero near death steps behind the others.
            var foe = close.OrderBy(f => together.Min(u => Far(u,f.X,f.Z))).First();
            foreach (var hero in frail.Where(h => army.Length > frail.Length && close.Any(f => Far(h,f.X,f.Z) < 12000))) { var from = close.OrderBy(f => Far(hero,f.X,f.Z)).First(); double d = Math.Max(1,Far(hero,from.X,from.Z)); if (world.Tick%40 == 0) world.MissionOrder(0,[hero.Id],OrderKind.Move,world.MissionCell(hero,hero.X+(int)((hero.X-from.X)*9000/d),hero.Z+(int)((hero.Z-from.Z)*9000/d))); }
            Order(army.Where(u => !frail.Contains(u) && u.Target < 0),OrderKind.AttackMove,foe.X,foe.Z); return;
        }
        if (_march != March.Rest && (mean < .55 || frail.Length > 0)) { _march = March.Rest; _marchSince = world.Tick; }
        if (_march == March.Rest)
        {
            Say($"rests at {mean:0.00}"); if (mean > .88 && frail.Length == 0 || world.Tick-_marchSince > 20*150) { _march = March.Muster; _marchSince = world.Tick; }
            else { if (camp) Order(army,OrderKind.Move,home!.Value.X,home.Value.Z); else Order(army.Where(u => Far(u,lead.X,lead.Z) > 9000),OrderKind.Move,lead.X,lead.Z); return; }
        }
        var ground = world.Navigation.ForBody(lead.Definition.BodyRadiusMm,lead.Definition.BodyHeightMm); int start = ground.CanStand(lead.Node) ? lead.Node : ground.Nearest(lead.Node,radius: 6);
        bool Way(int x,int z,int reach) => start >= 0 && ground.Nearest(Math.Max(0,world.Navigation.Cell(x,z)),connectedTo: start,radius: reach) >= 0;
        // A goal that the army has stood before for a minute and a half is left alone for five.
        foreach (var old in _marshalShun.Where(k => k.Value < world.Tick).Select(k => k.Key).ToArray()) _marshalShun.Remove(old);
        bool Shunned(int x,int z) => _marshalShun.ContainsKey((x/6000,z/6000));
        (string What,int X,int Z)? goal = null; bool guard = mission.Objectives.Any(o => !o.Complete && MissionText(o.Text) is var t && (t.Contains("Protect") || t.Contains("Defend")));
        foreach (var o in mission.Objectives.Where(o => !o.Complete && o.Waypoint != 0)) if (mission.Position(o.Waypoint) is { } at && !Shunned(at.X,at.Z) && Far(lead,at.X,at.Z) > 7000 && Way(at.X,at.Z,14) && !world.PlacesOfPower.Any(p => p.Owner == 0 && SimWorld.DistanceSquared(p.X,p.Z,at.X,at.Z) < 15000L*15000)) { goal = (MissionText(o.Text),at.X,at.Z); break; }
        var stands = world.ConstructionSites.Values.Where(s => s.Health > 0 && s.Team > 0 && world.Enemies(0,s.Team)).Select(s => (What: world.SiteRules(s).Name,At: world.SitePosition(s))).Select(s => (s.What,s.At.X,s.At.Z)).Concat(foes.Select(f => (f.Definition.Name,f.X,f.Z))).OrderBy(s => Far(lead,s.Item2,s.Item3)).ToArray();
        var near = stands.FirstOrDefault(s => !Shunned(s.Item2,s.Item3) && (!guard || home is not { } h || SimWorld.DistanceSquared(h.X,h.Z,s.Item2,s.Item3) < 45000L*45000) && Way(s.Item2,s.Item3,12)); if (near.Item1 != null && (goal == null || Far(lead,near.Item2,near.Item3) < 28000)) goal = near;
        if (goal == null && world.PlacesOfPower.Where(p => p.Owner != 0 && Way(p.X,p.Z,12)).OrderBy(p => Far(lead,p.X,p.Z)).FirstOrDefault() is { } power) goal = ("place of power",power.X,power.Z);
        if (goal == null && _campaign!.Waypoints.Where(w => !_autoSeen.Contains(w.Name) && !w.Name.Contains("CIN")).OrderBy(w => Far(lead,Mm(w.Position[0]),Mm(w.Position[1]))).FirstOrDefault(w => Way(Mm(w.Position[0]),Mm(w.Position[1]),5)) is { } next) { if (Far(lead,Mm(next.Position[0]),Mm(next.Position[1])) < 6000) _autoSeen.Add(next.Name); goal = (next.Name,Mm(next.Position[0]),Mm(next.Position[1])); }
        if (foes.Length == 0 && mission.Objectives.FirstOrDefault(o => !o.Complete && o.Waypoint != 0) is { } last && mission.Position(last.Waypoint) is { } end) { Say("everyone to "+MissionText(last.Text)); if (world.Tick%200 == 0) world.MissionOrder(0,[.. world.ActiveUnits.Where(u => u.Team == 0 && u.Present).Select(u => u.Id)],OrderKind.Move,world.MissionCell(lead,end.X,end.Z)); return; }
        if (guard && camp && near.Item1 == null) { Say("guards"); Order(army,OrderKind.AttackMove,home!.Value.X,home.Value.Z); return; }
        if (goal is not { } to) return;
        if (_marshalAt is not { } mark || Math.Abs(mark.X-lead.X)+Math.Abs(mark.Z-lead.Z) > 5000 || _march != March.Go) _marshalAt = (lead.X,lead.Z,world.Tick); else if (world.Tick-mark.Since > 1800) { _marshalShun[(to.X/6000,to.Z/6000)] = world.Tick+6000; _marshalAt = null; GD.Print($"MARSHAL {world.Tick/20}s cannot reach {to.What} {to.X/1000},{to.Z/1000} from {lead.X/1000},{lead.Z/1000}"); }
        double theirs = Worth(foes.Where(f => Far(f,to.X,to.Z) < 24000)),ours = Worth(together);
        if (camp && army.Length < 55 && world.Tick-_marchSince < 20*600 && (ours < theirs*(_march == March.Go ? .6 : 1.5) || _march != March.Go && army.Length < 24)) { _march = March.Muster; Say("musters for "+to.What); Order(army,OrderKind.AttackMove,home!.Value.X,home.Value.Z); return; }
        if (army.Any(u => Far(u,lead.X,lead.Z) is > 16000 and < 60000 && u.Goal >= 0) && world.Tick%800 < 500) { Order(army.Where(u => Far(u,lead.X,lead.Z) > 9000),OrderKind.AttackMove,lead.X,lead.Z); return; }
        Say($"goes to {to.What} {to.X/1000},{to.Z/1000}"); if (_march == March.Muster) { _march = March.Go; _marchSince = world.Tick; } Order(army,OrderKind.AttackMove,to.X,to.Z);
    }
}
