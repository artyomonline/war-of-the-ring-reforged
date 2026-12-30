using Godot;
using Reforged.Simulation;
/// <summary>--mission-auto: a helped player walks a mission through, so that its script is seen from beginning to end: its units are kept
/// whole and strike hard, go where the objectives point and then for whatever enemy is nearest. --raise=second:TYPE,... puts up buildings,
/// --visit=second:WAYPOINT,... sends the heroes somewhere first.</summary>
public partial class Main
{
    private readonly HashSet<int> _lessonPlans = [];
    /// <summary>What a lesson asks to see done, done as a person would: through the selection, the map, the powers' page.</summary>
    private void LessonDeeds(MissionRuntime mission,SimUnit[] own)
    {
        var world = _world!; var asked = mission.Awaited.Keys.ToArray(); int[] Of(MissionRuntime.Deed what) => [.. asked.Where(a => a.What == what).Select(a => a.Id)];
        int[] picks = Of(MissionRuntime.Deed.Pick),drops = Of(MissionRuntime.Deed.Drop);
        if (drops.Length > 0) _selected.Clear(); else if (picks.Length > 0) { _selected.Clear(); foreach (int id in picks) _selected.Add(id); }
        foreach (int id in Of(MissionRuntime.Deed.PickBuilding)) if (world.ConstructionSites.GetValueOrDefault(id) is { } site) SelectStructure(site.Obstacle,false);
        foreach (int plan in Of(MissionRuntime.Deed.Plan)) { _lessonPlans.Add(plan); if (own.FirstOrDefault(Hand) is { } builder && plan != 1) { _selected.Clear(); _selected.Add(builder.Id); } ChooseConstruction(mission.PlannedBuilding(plan)); GD.Print($"LESSON plans {plan}: {_constructionTargeting} {_status}"); }
        if (Of(MissionRuntime.Deed.Plan).Length == 0) ClearConstructionTargeting();
        if (Of(MissionRuntime.Deed.Scroll).Length > 0) _scrolledAt = world.Tick;
        foreach (int _ in Of(MissionRuntime.Deed.ScrollMap)) if (mission.Position(mission.Awaited[(MissionRuntime.Deed.ScrollMap,0)].Of) is { } to) { _focus = PositionOf(to.X,to.Z); _mapScrolledAt = world.Tick; }
        if (Of(MissionRuntime.Deed.OpenPowers).Length > 0) _commands.OpenGlobalAbilities();
        foreach (int id in Of(MissionRuntime.Deed.AimPower)) if (world.Rules.GlobalPowers.FirstOrDefault(p => p.Id == id) is { } power) { ChooseGlobalPower(power.Slot); GD.Print($"LESSON aims {power.Name}: {_pendingGlobalPower} {_status}"); }
        if (mission.Awaiting(97).Length > 0 && Of(MissionRuntime.Deed.AimPower).Length == 0 && Of(MissionRuntime.Deed.OpenPowers).Length == 0 && world.ActiveUnits.FirstOrDefault(u => u.Team == 1 && u.Present && u.Definition.Name == "UNIT_E_GOBLIN_SPEARMAN") is { } mark && world.GlobalPower(3,0) != null) foreach (var power in world.Rules.GlobalPowers.Where(p => p.Id == 4)) world.EnqueueGlobalPower(0,power.Slot,mark.Node,mark.X,mark.Z);
        var walkers = own.Where(u => !Hand(u)).Select(u => u.Id).ToArray(); if (walkers.Length == 0) return;
        if (mission.Awaiting(89).Length > 0) world.MissionOrder(0,walkers,OrderKind.Move,world.Navigation.Nearest(world.Navigation.Cell(own[0].X+4000,own[0].Z)));
        else if (mission.Awaiting(90).Length > 0) world.MissionOrder(0,walkers,OrderKind.AttackMove,world.Navigation.Nearest(world.Navigation.Cell(own[0].X-4000,own[0].Z)));
        foreach (var hero in own.Where(u => u.Definition.Name == "UNIT_G_HERO_FRODO"))
        {
            int slot = Array.FindIndex([.. hero.Definition.Abilities ?? []],a => a.Id == 7); if (slot < 0) continue;
            if (mission.Awaiting(76).Length > 0) world.EnqueueAbilityPurchase(0,hero.Id,slot);
            else if (mission.Awaiting(94).Length > 0 || mission.Awaiting(95).Length > 0) world.MissionUse(hero,7,null,null);
        }
    }
    /// <summary>--lesson: does what the tutorial asks: picks, plans, builds, gathers, trains.</summary>
    private void Lesson(MissionRuntime mission,SimUnit[] own)
    {
        var world = _world!; var workers = own.Where(u => Hand(u) && u.Present).ToArray(); string asks = $"units {string.Join(",",mission.Awaited.Keys.Select(k => k.What+":"+k.Id))} build {string.Join(",",mission.Awaiting(54))} train {string.Join(",",mission.Awaiting(93))} ore {mission.Awaiting(100).Length}";
        if (_autoSaid != asks) { _autoSaid = asks; GD.Print($"LESSON {world.Tick/20}s {asks}"); }
        LessonDeeds(mission,own);
        var hand = workers.FirstOrDefault() ?? own.FirstOrDefault(); if (hand == null) return;
        foreach (int type in mission.Awaiting(54).Concat(mission.AwaitedBuildings).Concat(_lessonPlans).Distinct())
        {
            string name = type switch { 1 => "BUILDING_E_TERRITORY_MARKER",12 => "BUILDING_E_WORKER_STRUCTURE",3 => "BUILDING_E_FOOD_STRUCTURE",2 => "BUILDING_E_TOWN_CENTER_LEVEL_1",6 => "BUILDING_E_BLACKSMITH",_ => mission.PlannedBuilding(type) ?? "" };
            if (name == "" || world.ConstructionSites.Values.Any(s => s.Team == 0 && s.Health > 0 && !s.Complete) || mission.Awaited.Keys.Any(k => k.What == MissionRuntime.Deed.Plan) || world.ConstructionSites.Values.Any(s => s.Team == 0 && s.Health > 0 && (s.Building ?? (world.SiteRules(s).Name)) == name)) continue; ConstructionSite? site;
            if (type is 3 or 6 or 15 or 18) { site = world.ConstructionSites.Values.Where(s => s.Building == null && s.Team < 0 && (world.Resources[s.Resource].Kind == ResourceKind.Food) == (type is 3 or 15)).OrderBy(s => { var p = world.SitePosition(s); return SimWorld.DistanceSquared(hand.X,hand.Z,p.X,p.Z); }).FirstOrDefault(); if (site != null) world.Enqueue(0,[.. workers.Select(u => u.Id)],OrderKind.Build,target: site.Id); }
            else { int step = world.ConstructionSites.Values.Count(s => s.Team == 0)*11000+9000; site = world.MissionRaise(name,0,hand.X+step*(type == 2 ? -1 : 1)/2,hand.Z+9000,false,0); }
            GD.Print($"LESSON {world.Tick/20}s raises {name} {site?.Id}"); break;
        }
        if (!world.ConstructionSites.Values.Any(s => s.Team == 0 && s.Health > 0 && !s.Complete)) for (int i = 0; i < workers.Length; i++) if (workers[i].Order == OrderKind.Idle)
            if (world.Resources.Values.Where(r => (r.Kind == ResourceKind.Ore) == (i%2 == 0)).OrderBy(r => SimWorld.DistanceSquared(r.X,r.Z,hand.X,hand.Z)).FirstOrDefault() is { } source) world.Enqueue(0,[workers[i].Id],OrderKind.Gather,target: source.Id);
        foreach (var (type,name) in new[] { (0x32,"UNIT_E_GOBLIN_SLAVE_MASTER"),(0x28,"UNIT_E_GOBLIN_SLAVE"),(0x31,"UNIT_E_GOBLIN_SPEARMAN"),(0xc,"UNIT_G_HERO_FRODO"),(7,"UNIT_G_GONDOR_SWORDSMAN"),(0,"UNIT_G_HUMAN_WORKER") })
            foreach (var producer in world.Producers.Values.Where(p => p.Team == 0 && p.Queue.Count == 0)) if (Array.IndexOf(producer.Units,name) is >= 0 and var slot && own.Count(u => u.Definition.Name == name) < (mission.Awaited.Count >= 0 && name.StartsWith("UNIT_G") ? 9 : 4)) { if (!world.CanTrain(0,producer.Id,slot,out string no)) { if (_autoSeen.Add(name+no)) GD.Print($"LESSON cannot train {name}: {no}"); } world.Enqueue(0,[],OrderKind.Train,slot,producer.Id); }
    }
    private Dictionary<int,List<string>>? _autoRaise,_autoVisit; private int _autoGoal = -1; private string _autoSaid = "";
    private static Dictionary<int,List<string>> AutoList(string key) => OS.GetCmdlineUserArgs().Where(a => a.StartsWith(key)).SelectMany(a => a[key.Length..].Split(',')).Select(p => p.Split(':'))
        .GroupBy(p => int.Parse(p[0])*20/20).ToDictionary(g => g.Key*20,g => g.Select(p => p[1]).ToList());
    /// <summary>The builders of either side.</summary>
    private static bool Hand(SimUnit unit) => unit.Definition.Name.EndsWith("WORKER") || unit.Definition.Name == "UNIT_E_GOBLIN_SLAVE";
    private void MissionAuto()
    {
        var world = _world!; var mission = _mission!; if (!OS.GetCmdlineUserArgs().Contains("--mission-auto")) return; if (OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--from=")) is { } since && world.Tick < int.Parse(since[7..])*20) return;
        _autoRaise ??= AutoList("--raise="); _autoVisit ??= AutoList("--visit=");
        if (world.Units.Count > 39 && _autoDumps > 0 && _autoDumps < 40 && _autoTrace++ < 30) { var u = world.Units[39]; GD.Print($"TRACE {world.Tick} foe {string.Join(" ",new[]{1,3,31}.Select(i => world.Units[i]).Select(f => f.Definition.Name[5..]+f.Id+"/"+f.Team+" "+f.Health+"hp inv "+f.Invincible+" at "+f.X/1000+","+f.Z/1000))} strike {u.AttackStartTick} {u.X},{u.Z} {u.Order} goal {u.Goal} path {u.Path.Count}/{u.Waypoint} next {(u.Waypoint < u.Path.Count ? u.Path[u.Waypoint] : -1)} transit {u.TransitNode} target {u.Target} blocked {u.BlockedTicks} avoid {u.AvoidanceTicks} free {u.FreeMovement} seg {u.GroundSegment} near {string.Join(" ",world.ActiveUnits.Where(o => o != u && o.Present && SimWorld.DistanceSquared(o.X,o.Z,u.X,u.Z) < 4000L*4000).Select(o => o.Definition.Name[5..]+o.Id+":"+o.Team))}"); }
        var own = world.ActiveUnits.Where(u => u.Team == 0 && u.Present).ToArray(); if (own.Length == 0) { if (OS.GetCmdlineUserArgs().Contains("--lesson") && world.Tick%100 == 0) Lesson(mission,own); return; }
        if (world.Tick%40 == 0 && OS.GetCmdlineUserArgs().Contains("--aggro")) { var hitFoes = world.ActiveUnits.Where(u => u.Team > 0 && u.Health > 0 && u.Present && own.Any(o => o.Target == u.Id && (o.Attacking || o.StrikeActive))).ToArray();
            if (hitFoes.Length > 0) { var h = hitFoes[0]; var near = world.ActiveUnits.Where(u => u.Team == h.Team && u.Health > 0 && u.Present).Select(u => (u,d:Math.Sqrt(SimWorld.DistanceSquared(u.X,u.Z,h.X,h.Z))/1000)).Where(x => x.d < 40).ToArray();
                string Band(double a,double b) { var z = near.Where(x => x.d >= a && x.d < b).ToArray(); return $"{a}-{b}m {z.Count(x => x.u.Target >= 0 || x.u.Goal >= 0)}/{z.Length}"; }
                GD.Print($"AGGRO {world.Tick/20.0:0}s hit {h.Definition.Name[5..]} team {h.Team} at {h.X/1000},{h.Z/1000}: "+Band(0,6)+" "+Band(6,10)+" "+Band(10,16)+" "+Band(16,25)+" "+Band(25,40)); } }
        bool honest = OS.GetCmdlineUserArgs().Contains("--honest"); if (world.Tick%20 == 0 && !honest) { foreach (var unit in own) unit.HealthMilli = unit.MaxHealth*1000L; foreach (var site in world.ConstructionSites.Values.Where(s => s.Team == 0 && s.Complete && s.Health > 0)) site.Health = world.SiteMaxHealth(site); }
        if (honest && world.Tick%100 == 0) GD.Print($"HONEST {world.Tick/20}s own {string.Join(" ",own.Where(u => !Hand(u)).GroupBy(u => u.Definition.Name[7..]).Select(g => g.Key+" "+string.Join("/",g.Select(u => u.Health*100/u.MaxHealth))))} | foes near {string.Join(" ",world.ActiveUnits.Where(u => u.Present && u.Team > 0 && world.Enemies(0,u.Team) && own.Any(o => SimWorld.DistanceSquared(o.X,o.Z,u.X,u.Z) < 16000L*16000)).GroupBy(u => u.Definition.Name[7..]).Select(g => g.Key+" "+string.Join("/",g.Select(u => u.Health*100/u.MaxHealth))))}");
        if (OS.GetCmdlineUserArgs().Contains("--lesson") && world.Tick%100 == 0) Lesson(mission,own);
        // --doom=second:hero|all: the player's heroes (or everything he has) fall, to see the defeat.
        if (OS.GetCmdlineUserArgs().FirstOrDefault(x => x.StartsWith("--doom=")) is { } doom && world.Tick >= int.Parse(doom[7..].Split(':')[0])*20 && world.Tick%20 == 0 && !mission.Cinematic)
        {
            bool all = doom.EndsWith("all"); var fallen = own.Where(u => all || u.Definition.Hero).ToArray(); foreach (var u in fallen) { u.Invincible = false; world.MissionHurt(u,100_000_000); }
            if (all) foreach (var site in world.ConstructionSites.Values.Where(s => s.Team == 0 && s.Health > 0).ToArray()) { var p = world.SitePosition(site); world.MissionBlast(1,p.X,p.Z,3000,0,100_000); }
            if (_autoSeen.Add("doom")) GD.Print($"DOOM {world.Tick/20}s {string.Join(" ",fallen.Select(u => u.Definition.Name[5..]+(u.Health > 0 ? "!alive" : "")))}"); return;
        }
        // The test's own buildings rise over whoever stands there: they step out.
        if (world.Tick%20 == 10) foreach (var unit in own) if (unit.Definition.Name == "UNIT_E_GOBLIN_SLAVE" && !world.Navigation.ForBody(unit.Definition.BodyRadiusMm,unit.Definition.BodyHeightMm).CanStand(unit.Node)) world.MissionPlace(unit,unit.X,unit.Z);
        if (_autoRaise.TryGetValue(world.Tick/20*20,out var raise)) { _autoRaise.Remove(world.Tick/20*20); foreach (string wanted in raise) { bool begun = wanted.Contains('!'); string name = wanted.Split('@')[0].TrimEnd('!'); var home = world.ConstructionSites.Values.FirstOrDefault(s => s.Team == 0 && s.Health > 0); var p = home != null ? world.SitePosition(home) : (own[0].X,own[0].Z); ConstructionSite? site;
            if (wanted.Contains('@') && _campaign!.Waypoints.FirstOrDefault(w => w.Name == wanted.Split('@')[1]) is { } spot) { p = (Mm(spot.Position[0]),Mm(spot.Position[1])); bool may = world.CanPlaceBuilding(0,name,world.Navigation.Cell(p.Item1,p.Item2),out string why,true); GD.Print($"AUTO may the player put {name} at {wanted}: {may} {why}"); }
            if (name.EndsWith("FOOD_STRUCTURE") || name.EndsWith("BLACKSMITH")) { bool food = name.EndsWith("FOOD_STRUCTURE"); site = world.ConstructionSites.Values.Where(s => s.Building == null && s.Team < 0 && (world.Resources[s.Resource].Kind == ResourceKind.Food) == food).OrderBy(s => { var q = world.SitePosition(s); return SimWorld.DistanceSquared(q.X,q.Z,p.Item1,p.Item2); }).FirstOrDefault(); if (site != null) world.MissionResourceBuilding(site.Resource,0); }
            else site = world.MissionRaise(name,0,p.Item1,p.Item2,!begun,0); GD.Print($"AUTO {world.Tick/20}s raised {name}: {site?.Id}"); } }
        if (_autoVisit.TryGetValue(world.Tick/20*20,out var visit))
        {
            _autoVisit.Remove(world.Tick/20*20);
            foreach (string name in visit)
            {
                var point = _campaign!.Waypoints.FirstOrDefault(w => w.Name == name); if (point == null) { GD.Print("AUTO no waypoint "+name); continue; }
                var who = own.Where(u => u.Definition.Hero).DefaultIfEmpty(own.First(u => !Hand(u))).ToArray();
                foreach (var hero in who) world.MissionPlace(hero,Mm(point.Position[0]),Mm(point.Position[1])); _autoGoal = world.Tick+300; GD.Print($"AUTO {world.Tick/20}s {who.Length} at {name}");
            }
        }
        if (OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--land=")) is { } land && world.Tick == int.Parse(land[7..])*20)
        {
            var nav = world.Navigation; var lead0 = own.FirstOrDefault(u => u.Definition.Hero) ?? own[0]; var body = nav.ForBody(lead0.Definition.BodyRadiusMm,lead0.Definition.BodyHeightMm);
            for (int pass = 0; pass < 2; pass++)
            {
                var graph = pass == 0 ? nav : body; var seen = new HashSet<int>();
                for (int n = graph.GroundCount; n < graph.NodeCount; n++)
                {
                    if (!graph.CanStand(n) || !seen.Add(n)) continue; var queue = new Queue<int>(); queue.Enqueue(n); var ground = new HashSet<int>(); int size = 0; long minX = long.MaxValue,maxX = 0,minZ = long.MaxValue,maxZ = 0; int lowY = int.MaxValue,highY = int.MinValue;
                    while (queue.TryDequeue(out int at)) { size++; var c = graph.Center(at); minX = Math.Min(minX,c.X); maxX = Math.Max(maxX,c.X); minZ = Math.Min(minZ,c.Z); maxZ = Math.Max(maxZ,c.Z); lowY = Math.Min(lowY,graph.NodeHeight(at)); highY = Math.Max(highY,graph.NodeHeight(at)); foreach (int next in graph.Neighbors(at)) if (next < graph.GroundCount) { if (graph.CanStand(next)) ground.Add(next); } else if (graph.CanStand(next) && seen.Add(next)) queue.Enqueue(next); }
                    if (size > 3) GD.Print($"DECK {(pass == 0 ? "bare" : lead0.Definition.Name)} {size} nodes x {minX/1000}-{maxX/1000} z {minZ/1000}-{maxZ/1000} y {lowY}-{highY} ground {ground.Count}: "+string.Join(" ",ground.GroupBy(g => graph.IsConnected(g,lead0.Node)).Select(g => (g.Key ? "ours" : "cut off")+" "+g.Count()+" near "+string.Join(";",g.Take(3).Select(c => c%graph.Width+","+c/graph.Width)))));
                }
            }
            if (OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--box=")) is { } box) { var b = box[6..].Split(',').Select(int.Parse).ToArray(); for (int z = b[1]; z < b[3]; z++) GD.Print("BOX "+z+" "+string.Concat(Enumerable.Range(b[0],b[2]-b[0]).Select(x => { int c = z*nav.Width+x; return !nav.Allowed[c] ? '#' : !nav.CanStand(c) ? 'x' : !body.CanStand(c) ? 'b' : body.IsConnected(c,lead0.Node) ? 'o' : '-'; }))); }
            for (int z = 0; z < nav.Height; z += 3) GD.Print("LAND "+z.ToString("000")+" "+string.Concat(Enumerable.Range(0,nav.Width/2).Select(x =>
            {
                int c = z*nav.Width+x*2; if (own.Any(u => Math.Abs(u.X/nav.CellSize-x*2) < 2 && Math.Abs(u.Z/nav.CellSize-z) < 2)) return '@'; if (world.PlacesOfPower.Any(p => Math.Abs(p.X/nav.CellSize-x*2) < 2 && Math.Abs(p.Z/nav.CellSize-z) < 2)) return 'P';
                return body.CanStand(c) ? body.IsConnected(c,lead0.Node) ? '.' : '-' : nav.CanStand(c) ? 'o' : '#';
            })));
        }
        if (OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--grid=")) is { } grid && world.Tick == int.Parse(grid.Split('=')[1].Split(',')[2])*20)
        {
            var at = grid.Split('=')[1].Split(','); int gx = int.Parse(at[0]),gz = int.Parse(at[1]); var nav = world.Navigation; var body = nav.ForBody(own[0].Definition.BodyRadiusMm,own[0].Definition.BodyHeightMm);
            for (int z = gz-14; z <= gz+14; z++) GD.Print("GRID "+z.ToString("000")+" "+string.Concat(Enumerable.Range(gx-20,41).Select(x => { int c = nav.Cell(x*nav.CellSize+nav.CellSize/2,z*nav.CellSize+nav.CellSize/2); return c < 0 ? ' ' : body.CanStand(c) ? '.' : nav.CanStand(c) ? 'o' : '#'; })));
            foreach (int id in nav.ObstacleIds.Where(nav.IsObstacleActive)) { int n = 0; for (int z = gz-6; z <= gz+6; z++) for (int x = gx-8; x <= gx+8; x++) if (nav.Cell(x*nav.CellSize,z*nav.CellSize) is >= 0 and var c && nav.ObstacleCovers(id,c)) n++; if (n > 0) GD.Print($"GRID obstacle {id} {_thingNames.GetValueOrDefault(id)} covers {n}"); }
        }
        if (world.Tick%4000 == 3900) foreach (var u in own.Where(u => u.Order == OrderKind.Move)) GD.Print($"FROZEN {u.Id} {u.Definition.Name[5..]} at {u.X/1000f:0.0},{u.Z/1000f:0.0} node {u.Node%world.Navigation.Width},{u.Node/world.Navigation.Width} goal {u.Goal%world.Navigation.Width},{u.Goal/world.Navigation.Width} path {u.Path.Count}/{u.Waypoint} transit {u.TransitNode} blocked {u.BlockedTicks} avoid {u.AvoidanceTicks} yield {u.YieldFor} hidden {u.Hidden} free {u.FreeMovement} seg {u.GroundSegment} ability {u.Casting} budget {u.MovementBudget} near {string.Join(" ",world.ActiveUnits.Where(o => o != u && o.Health > 0 && SimWorld.DistanceSquared(o.X,o.Z,u.X,u.Z) < 4000L*4000).Select(o => o.Definition.Name[5..]+"/"+o.Team+"@"+o.X/1000f+","+o.Z/1000f+" present "+o.Present+" hid "+o.Hidden+" inv "+o.Invincible+" foe "+world.Enemies(0,o.Team)+" sees "+world.CanSeeUnit(o.Team,u)+" "+o.Order))}");
        if (world.Tick%4000 == 3900) GD.Print($"OWN {world.Tick/20}s "+string.Join(" ",own.Select(u => $"{u.Definition.Name[5..]}{(u.Invincible ? "!" : "")}@{u.X/1000},{u.Z/1000}:{u.Order}{(world.Navigation.ForBody(u.Definition.BodyRadiusMm,u.Definition.BodyHeightMm) is var g && g.CanStand(u.Node) ? g.IsConnected(u.Node,own[0].Node) ? "" : "/apart" : "/stuck")}{(u.Definition.BodyRadiusMm > 500 ? "r"+u.Definition.BodyRadiusMm : "")}")));
        if (world.Tick%60 == 20 && world.ActiveUnits.FirstOrDefault(u => world.CanFree(0,u.Id) && u.Snare == Snare.Web && own.Any(o => o.Id != u.Id && o.Snare == Snare.None && SimWorld.DistanceSquared(o.X,o.Z,u.X,u.Z) < 900L*1000*1000)) is { } webbed)
        { var saviour = own.Where(o => o.Id != webbed.Id && o.Snare == Snare.None).MinBy(o => SimWorld.DistanceSquared(o.X,o.Z,webbed.X,webbed.Z))!; world.Enqueue(0,[saviour.Id],OrderKind.MissionFree,target: webbed.Id); GD.Print($"AUTO {world.Tick/20}s cuts {webbed.Definition.Name} free"); }
        if (world.Tick%1200 == 600) { var first = own.FirstOrDefault(u => u.Definition.Hero) ?? own[0]; GD.Print($"AUTO {world.Tick/20}s lead {first.Definition.Name} at {first.X/1000},{first.Z/1000} {first.Order} goal {first.Goal%world.Navigation.Width},{first.Goal/world.Navigation.Width} target {first.Target} transit {first.TransitNode} path {first.Path.Count}/{first.Waypoint} said {_autoWant} things "+string.Join(" ",mission.Things.Select(t => $"{t.Name}@{t.X/1000},{t.Z/1000}={t.HealthMilli/1000}{(t.OnlyType is { } o ? " only "+o : "")}"))); }
        if (mission.Cinematic || world.Tick%40 != 0) return;
        var hands = own.Where(u => Hand(u)).ToArray(); var raising = world.ConstructionSites.Values.FirstOrDefault(s => s.Team == 0 && s.Health > 0 && !s.Complete && s.Building != null);
        if (raising != null && hands.Length > 0) { foreach (var hand in hands.Where(u => u.Order != OrderKind.Build || u.OrderTarget != raising.Id)) world.MissionOrder(0,[hand.Id],OrderKind.Build,-1,raising.Id); if (hands.Any(u => { var p = world.SitePosition(raising); return SimWorld.DistanceSquared(u.X,u.Z,p.X,p.Z) < 15000L*15000; })) { raising.ProgressMicroTicks += world.SiteRules(raising).DurationTicks*10_000L; raising.Health = Math.Min(world.SiteRules(raising).MaxHealth,raising.Health+world.SiteRules(raising).MaxHealth/80); } }
        if (!honest) foreach (var hand in hands.Where(u => u.Definition.Name.EndsWith("WORKER"))) hand.Invincible = true;
        if (world.Tick%6000 == 0) GD.Print($"AUTO {world.Tick/20}s workers {hands.Length}: {string.Join(" ",hands.Select(h => h.X/1000+","+h.Z/1000+" "+h.Order))} weak {string.Join(" ",mission.Things.Where(t => t.OnlyType != null).Select(t => t.Name+"@"+t.X/1000+","+t.Z/1000+"="+t.HealthMilli/1000+(t.Safe ? "safe" : "")+t.OnlyType))}");
        if (world.Tick%200 == 0 && OS.GetCmdlineUserArgs().Contains("--tour")) foreach (var hand in hands) if (mission.Things.FirstOrDefault(t => !t.Broken && !t.Safe && t.OnlyType == hand.Definition.Name) is { } weak) { if (_autoSeen.Add("weak"+weak.Id)) GD.Print($"AUTO {world.Tick/20}s {hand.Definition.Name} to {weak.X/1000},{weak.Z/1000}"); mission.Batter(hand,MissionRuntime.ObjectHandle(weak.Id)); }
        var thrower = world.ConstructionSites.Values.FirstOrDefault(s => world.MissionCatapultReady(s.Id,0,out _));
        if (thrower != null && world.ConstructionSites.Values.Where(s => s.Health > 0 && s.Team > 0 && world.Enemies(0,s.Team)).OrderBy(s => s.Id).FirstOrDefault() is { } mark) { var p = world.SitePosition(mark); world.Enqueue(0,[],OrderKind.SetRallyPoint,world.Navigation.Cell(p.X,p.Z),thrower.Id); GD.Print($"AUTO {world.Tick/20}s throws at {world.SiteRules(mark).DisplayName} {mark.Health}"); }
        if ((raising?.Id ?? -1) != _autoRaising) { _autoRaising = raising?.Id ?? -1; GD.Print($"AUTO {world.Tick/20}s building {(raising == null ? "nothing" : world.SiteRules(raising).DisplayName)} with {hands.Length}"); }
        if (OS.GetCmdlineUserArgs().Contains("--hands")) return; // the army has another leader
        // --herd=second:TYPE@WAYPOINT keeps every unit of a kind walking to a point.
        foreach (var arg in OS.GetCmdlineUserArgs().Where(x => x.StartsWith("--herd=")))
        {
            var bits = arg[7..].Split(':','@'); if (world.Tick < int.Parse(bits[0])*20 || _campaign!.Waypoints.FirstOrDefault(w => w.Name == bits[2]) is not { } pen) continue;
            var flock = own.Where(u => u.Definition.Name == bits[1] && SimWorld.DistanceSquared(u.X,u.Z,Mm(pen.Position[0]),Mm(pen.Position[1])) > 4000L*4000 && (u.Order != OrderKind.Move || u.Goal < 0)).ToArray(); own = [.. own.Where(u => u.Definition.Name != bits[1])];
            if (flock.Length > 0) world.MissionOrder(0,[.. flock.Select(u => u.Id)],OrderKind.Move,world.MissionCell(flock[0],Mm(pen.Position[0]),Mm(pen.Position[1])));
        }
        var army = own.Where(u => !Hand(u)).ToArray(); if (army.Length == 0) return;
        if (!honest) foreach (var foe in world.ActiveUnits.Where(u => u.Present && world.Enemies(0,u.Team) && u.Team >= 0 && u.Team != 9 && !u.Invincible).ToArray())
            if (world.ActiveUnits.Any(u => u.Team == 0 && u.Present && SimWorld.DistanceSquared(u.X,u.Z,foe.X,foe.Z) < 14000L*14000)) world.MissionHurt(foe,150_000*(OS.GetCmdlineUserArgs().Contains("--might") ? 3 : 1));
        if (!honest) foreach (var site in world.ConstructionSites.Values.Where(s => s.Health > 0 && s.Team > 0 && world.Enemies(0,s.Team)).ToArray())
        { var p = world.SitePosition(site); if (army.Any(u => SimWorld.DistanceSquared(u.X,u.Z,p.X,p.Z) < 15000L*15000)) world.MissionBlast(0,p.X,p.Z,2000,0,900); }
        if (OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--power=")) is { } hold && world.Tick > int.Parse(hold[8..])*20)
        {
            var places = world.PlacesOfPower.ToArray();
            for (int i = 0; i < places.Length; i++)
            {
                if (world.Tick%1200 == 0) GD.Print($"AUTO {world.Tick/20}s place {places[i].Id} at {places[i].X/1000},{places[i].Z/1000} held by {places[i].Owner} contested {places[i].Contested} zone {places[i].RadiusMm} units {string.Join(" ",world.ActiveUnits.Where(u => u.Health > 0 && SimWorld.DistanceSquared(u.X,u.Z,places[i].X,places[i].Z) < 15000L*15000).GroupBy(u => u.Team).Select(g => g.Key+":"+g.Count()+"("+g.First().Definition.Name[5..]+")"))} nearest {army.Min(u => Math.Sqrt(SimWorld.DistanceSquared(u.X,u.Z,places[i].X,places[i].Z)))/1000:0.0} foes near {world.ActiveUnits.Count(u => u.Team > 0 && u.Present && SimWorld.DistanceSquared(u.X,u.Z,places[i].X,places[i].Z) < 20000L*20000)}");
                var keepers = army.Where(u => u.Id%places.Length == i).Where(u => SimWorld.DistanceSquared(u.X,u.Z,places[i].X,places[i].Z) > 6000L*6000 && (u.Order != OrderKind.AttackMove || u.Goal < 0)).ToArray();
                if (world.Tick%1200 == 0) foreach (var u in keepers.Take(4)) GD.Print($"   {u.Id} {u.Definition.Name[5..]} at {u.X/1000},{u.Z/1000} {u.Order} goal {u.Goal%world.Navigation.Width},{u.Goal/world.Navigation.Width} path {u.Path.Count}/{u.Waypoint} target {u.Target} cell {world.MissionCell(u,places[i].X,places[i].Z)%world.Navigation.Width},{world.MissionCell(u,places[i].X,places[i].Z)/world.Navigation.Width}");
                if (keepers.Length > 0) world.MissionOrder(0,[.. keepers.Select(u => u.Id)],OrderKind.AttackMove,world.MissionCell(keepers[0],places[i].X,places[i].Z));
                if (world.Tick%2400 == 0) foreach (var u in army.Where(u => u.Id%places.Length == i).Take(5)) GD.Print($"KEEP {world.Tick/20}s post {i} {u.Id} {u.Definition.Name[5..]} at {u.X/1000.0:0.0},{u.Z/1000.0:0.0} {u.Order} goal {u.Goal%world.Navigation.Width},{u.Goal/world.Navigation.Width} transit {u.TransitNode} path {u.Path.Count}/{u.Waypoint} target {u.Target} blocked {u.BlockedTicks} waiting {u.CombatWaiting} attacking {u.Attacking} returning {u.AttackMoveReturning} life {u.Health} inside {u.InsideSite} joined {(u.Goal >= 0 ? world.Navigation.ForBody(u.Definition.BodyRadiusMm,u.Definition.BodyHeightMm).IsConnected(u.Goal,u.Node) : null)} order {u.OrderDestination%world.Navigation.Width},{u.OrderDestination/world.Navigation.Width}");
            }
            if (places.Any(p => p.Owner != 0)) return;
        }
        if (world.Tick < _autoGoal) return;
        if (OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--split=")) is { } split && world.Tick > int.Parse(split[8..])*20)
        {
            var posts = world.PlacesOfPower.OrderBy(p => p.Id).ToArray();
            if (posts.Length > 0) for (int i = 0; i < posts.Length; i++)
            {
                var guard = army.Where(u => u.Id%posts.Length == i && u.Goal < 0 && SimWorld.DistanceSquared(u.X,u.Z,posts[i].X,posts[i].Z) > 4000L*4000).ToArray();
                if (guard.Length > 0) world.MissionOrder(0,[.. guard.Select(u => u.Id)],OrderKind.AttackMove,world.MissionCell(guard[0],posts[i].X,posts[i].Z));
            }
            if (world.Tick%1200 == 0) GD.Print($"AUTO {world.Tick/20}s holds "+string.Join(" ",posts.Select(p => p.Id+":"+p.Owner))+$" army {army.Length}");
            return;
        }
        var lead = army.FirstOrDefault(u => u.Definition.Hero) ?? army[0];
        var goals = mission.Objectives.Where(o => !o.Complete && o.Waypoint != 0).Select(o => (What: MissionText(o.Text),At: mission.Position(o.Waypoint))).Where(g => g.At != null && !world.PlacesOfPower.Any(p => p.Owner == 0 && SimWorld.DistanceSquared(p.X,p.Z,g.At.Value.X,g.At.Value.Z) < 15000L*15000)).ToArray();
        (string What,(int X,int Z) At)? goal = goals.Select(g => (g.What,g.At!.Value)).Where(g => SimWorld.DistanceSquared(lead.X,lead.Z,g.Item2.X,g.Item2.Z) > 6000L*6000).Cast<(string,(int,int))?>().FirstOrDefault();
        bool Way(int x,int z,int reach = 5) { var nav = world.Navigation.ForBody(lead.Definition.BodyRadiusMm,lead.Definition.BodyHeightMm); int from = nav.CanStand(lead.Node) ? lead.Node : nav.Nearest(lead.Node,radius: 6); int at = from < 0 ? -1 : nav.Nearest(Math.Max(0,nav.Cell(x,z)),connectedTo: from,radius: reach); return at >= 0; }
        if (goal is { } far && !Way(far.At.X,far.At.Z,14)) goal = null;
        // --brute=second: from then on the marks are left alone and whatever stands is razed.
        if (OS.GetCmdlineUserArgs().FirstOrDefault(x => x.StartsWith("--brute=")) is { } brute && world.Tick > int.Parse(brute[8..])*20) goal = null;
        // --prey=second:NAME hunts one of the map's named units.
        if (OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--plan="))?[7..].Split(',') is { Length: 4 } plan && world.Tick == int.Parse(plan[0])*20)
        {
            int cx = int.Parse(plan[1]),cz = int.Parse(plan[2]); var ways = world.Navigation.ForBody(int.Parse(plan[3]),1800);
            for (int z = cz+14; z >= cz-14; z--) GD.Print($"PLAN {z,3} "+string.Concat(Enumerable.Range(0,57).Select(k => { int x = (cx-14)*1000+k*500; return world.Units.FirstOrDefault(u => u.Health > 0 && Math.Abs(u.X-x) <= 250 && Math.Abs(u.Z-z*1000) <= 500) is { } u ? (char)('0'+u.Team) : ways.CanStand(world.Navigation.Cell(x,z*1000)) ? '.' : '#'; })));
            foreach (var u in world.Units.Where(u => u.Health > 0 && Math.Abs(u.X-cx*1000) < 14000 && Math.Abs(u.Z-cz*1000) < 14000)) GD.Print($"PLAN {u.Id} t{u.Team} {u.Definition.Name[5..]} r{u.Definition.BodyRadiusMm} at {u.X},{u.Z} {u.Order} goal {(u.Goal < 0 ? "-" : world.Navigation.Center(u.Goal).ToString())} path {u.Path.Count}/{u.Waypoint}");
        }
        if (world.Tick%1200 == 0 && OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--watch="))?[8..] is { } side) GD.Print($"WATCH {world.Tick/20}s "+string.Join(" ",world.Units.Where(u => u.Team == int.Parse(side) && u.Health > 0).Select(u => $"{u.Id}:{u.Definition.Name[5..]}@{u.X/1000},{u.Z/1000} {u.HealthMilli}/{u.MaxHealth} {u.Order}")));
        if (world.Tick%6000 == 0) GD.Print("NAMED "+string.Join(" ",_campaign!.Units.Where(u => u.Type.Contains("HERO")).Select(u => u.Name+"="+(_campaignUnits.TryGetValue(u.Id,out int hero) ? world.Units[hero] is var h ? $"{h.X/1000},{h.Z/1000} life {h.Health} present {h.Present} team {h.Team} inside {h.InsideSite}" : "" : "none"))));
        if (OS.GetCmdlineUserArgs().FirstOrDefault(x => x.StartsWith("--prey=")) is { } hunt && world.Tick > int.Parse(hunt[7..].Split(':')[0])*20 && _campaign!.Units.FirstOrDefault(u => u.Name.Replace(' ','_') == hunt.Split(':')[1]) is { } quarry && _campaignUnits.TryGetValue(quarry.Id,out int marked) && world.Units[marked] is { Health: > 0 } beast)
        { goal = ("UNIT "+quarry.Name,(beast.X,beast.Z)); if (world.Tick%600 == 0) GD.Print($"AUTO {world.Tick/20}s hunts {quarry.Name} at {beast.X/1000},{beast.Z/1000} life {beast.Health} inv {beast.Invincible} present {beast.Present} team {beast.Team} way {Way(beast.X,beast.Z,12)}"); }
        // What is left of a camp is finished before the walk goes on.
        if (OS.GetCmdlineUserArgs().Contains("--tour") && !OS.GetCmdlineUserArgs().Contains("--no-rest") && world.Tick%2400 < 1200 && world.ConstructionSites.Values.Where(s => s.Health > 0 && s.Team > 0 && world.Enemies(0,s.Team)).Select(s => (world.SiteRules(s).Name,At: world.SitePosition(s))).Where(s => SimWorld.DistanceSquared(lead.X,lead.Z,s.At.X,s.At.Z) < 35000L*35000 && Way(s.At.X,s.At.Z,12)).OrderBy(s => _autoCamp == s.At ? 0 : SimWorld.DistanceSquared(lead.X,lead.Z,s.At.X,s.At.Z)).Cast<(string,(int,int))?>().FirstOrDefault() is { } rest) { goal = rest; _autoCamp = world.Tick%1200 == 0 ? default : rest.Item2; }
        double Gap(int x,int z) => Math.Sqrt(SimWorld.DistanceSquared(lead.X,lead.Z,x,z));
        goal ??= world.ConstructionSites.Values.Where(s => s.Health > 0 && s.Team > 0 && world.Enemies(0,s.Team)).Select(s => (world.SiteRules(s).Name,world.SitePosition(s)))
            .Concat(world.ActiveUnits.Where(u => u.Present && u.Team > 0 && world.Enemies(0,u.Team) && !u.Invincible).Select(u => (u.Definition.Name,(u.X,u.Z)))).OrderBy(g => Gap(g.Item2.Item1,g.Item2.Item2)).Where(g => OS.GetCmdlineUserArgs().Contains("--jump") || Way(g.Item2.Item1,g.Item2.Item2,g.Item1.StartsWith("BUILD") ? 12 : 5)).Cast<(string,(int,int))?>().FirstOrDefault();
        if ((goal == null || Gap(goal.Value.At.X,goal.Value.At.Z) > 25000) && world.PlacesOfPower.Where(p => p.Owner != 0 && Way(p.X,p.Z,12)).OrderBy(p => Gap(p.X,p.Z)).FirstOrDefault() is { } power) goal = ("place of power "+power.Id,(power.X,power.Z));
        if (OS.GetCmdlineUserArgs().Contains("--tour") && !(OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--home=")) is { } homeAt && world.Tick > int.Parse(homeAt[7..])*20) && (goal == null || Gap(goal.Value.At.X,goal.Value.At.Z) > 40000))
        {
            var ground = world.Navigation.ForBody(lead.Definition.BodyRadiusMm,lead.Definition.BodyHeightMm);
            foreach (var thing in mission.Things.Where(t => !t.Broken && t.OnlyType == null && !t.Safe && Gap(t.X,t.Z) < 60000 && Way(t.X,t.Z,12) && _autoSeen.Add("thing"+t.Id))) { GD.Print($"AUTO {world.Tick/20}s breaks {thing.Name} at {thing.X/1000},{thing.Z/1000}"); foreach (var unit in army) mission.Batter(unit,MissionRuntime.ObjectHandle(thing.Id)); _autoGoal = world.Tick+600; return; }
            foreach (var w in _campaign!.Waypoints.Where(w => Gap(Mm(w.Position[0]),Mm(w.Position[1])) < 7000)) if (_autoSeen.Add(w.Name)) GD.Print($"AUTO {world.Tick/20}s passes {w.Name}");
            var next = _campaign.Waypoints.Where(w => !_autoSeen.Contains(w.Name) && !w.Name.Contains("CIN")).OrderBy(w => Gap(Mm(w.Position[0]),Mm(w.Position[1]))).FirstOrDefault(w => Way(Mm(w.Position[0]),Mm(w.Position[1])));
            if (next != null) goal = (next.Name,(Mm(next.Position[0]),Mm(next.Position[1])));
        }
        if (goal == null && world.Tick%2400 == 0) { var g = world.Navigation.ForBody(lead.Definition.BodyRadiusMm,lead.Definition.BodyHeightMm); GD.Print($"AUTO {world.Tick/20}s no goal; lead on node {lead.Node} stands {g.CanStand(lead.Node)} "); foreach (var st in world.ConstructionSites.Values.Where(st => st.Team > 0)) { var q = world.SitePosition(st); GD.Print($"AUTO site {st.Id} {world.SiteRules(st).Name} team {st.Team} enemy {world.Enemies(0,st.Team)} life {st.Health} at {q.X/1000},{q.Z/1000} way {Way(q.X,q.Z,12)}"); } }
        // Foes beyond a wall: as near as one gets, for the archers.
        if (goal == null && mission.Objectives.Count() >= 5 && OS.GetCmdlineUserArgs().Contains("--might")) goal = world.ActiveUnits.Where(u => u.Present && u.Team > 0 && world.Enemies(0,u.Team) && !u.Invincible).Select(u => (u.Definition.Name,(u.X,u.Z))).OrderBy(g => Gap(g.Item2.X,g.Item2.Z)).Cast<(string,(int,int))?>().FirstOrDefault();
        if (goal is not { } to) return;
        _autoWant = to.What+" "+to.At.X/1000+","+to.At.Z/1000;
        if (_autoSaid != to.What+to.At && !to.What.StartsWith("UNIT")) { _autoSaid = to.What+to.At; GD.Print($"AUTO {world.Tick/20}s to {to.What} at {to.At.X/1000},{to.At.Z/1000} from {lead.X/1000},{lead.Z/1000} with {army.Length}"); }
        if (world.Tick%1200 == 0) foreach (var u in world.ActiveUnits.Where(u => u.Team != 0 && u.Health > 0 && Gap(u.X,u.Z) < 9000)) GD.Print($"AUTO near {u.Id} {u.Definition.Name} team {u.Team} at {u.X/1000.0},{u.Z/1000.0} present {u.Present} hidden {u.Hidden} life {u.Health}/{u.Definition.MaxHealth} order {u.Order} target {u.Target} stand {world.Navigation.ForBody(u.Definition.BodyRadiusMm,u.Definition.BodyHeightMm).CanStand(u.Node)} joined {world.Navigation.ForBody(u.Definition.BodyRadiusMm,u.Definition.BodyHeightMm).IsConnected(u.Node,lead.Node)} seen {world.InSight(0,u.X,u.Z)} my {lead.Order}");
        var movers = army.Where(u => SimWorld.DistanceSquared(u.X,u.Z,to.At.X,to.At.Z) > (to.What.StartsWith("UNIT") || to.What.StartsWith("BUILD") ? 8000L*8000 : 3000L*3000) && (u.Order != OrderKind.AttackMove || u.Goal < 0 || world.Tick%400 == 0)).ToArray();
        if (movers.Length > 0) world.MissionOrder(0,[.. movers.Select(u => u.Id)],OrderKind.AttackMove,world.MissionCell(movers[0],to.At.X,to.At.Z));
        // What cannot be walked to is left to a jump, and said so.
        if (world.Tick%600 == 40) { if (_autoAt is { } was && was.Goal == _autoSaid && Math.Abs(was.X-lead.X)+Math.Abs(was.Z-lead.Z) < 4000 && Gap(to.At.X,to.At.Z) > 3500) { bool jump = OS.GetCmdlineUserArgs().Contains("--jump"); GD.Print($"AUTO {world.Tick/20}s stuck{(jump ? ", jumps" : "")} going to {to.What} at {to.At.X/1000},{to.At.Z/1000} from {lead.X/1000},{lead.Z/1000} order {lead.Order}"); if (_autoDumps++ < 3) foreach (var u in army) GD.Print($"DUMP {u.Id} {u.Definition.Name[5..]} at {u.X/1000f:0.0},{u.Z/1000f:0.0} node {u.Node%world.Navigation.Width},{u.Node/world.Navigation.Width} {u.Order} goal {u.Goal%world.Navigation.Width},{u.Goal/world.Navigation.Width} path {u.Path.Count}/{u.Waypoint} transit {u.TransitNode} target {u.Target} yield {u.YieldFor} cw {u.CombatWaiting} hidden {u.Hidden} inside {u.InsideSite} budget {u.MovementBudget} blocked {u.BlockedTicks} free {u.FreeMovement} start {u.AttackStartTick} held {u.HeldOrder} dazed {u.Dazed} goalok {world.Navigation.ForBody(u.Definition.BodyRadiusMm,u.Definition.BodyHeightMm).CanStand(u.Node)}"); if (!jump) _autoSeen.Add(to.What); if (jump) foreach (var unit in army) world.MissionPlace(unit,to.At.X,to.At.Z); } _autoAt = (_autoSaid,lead.X,lead.Z); }
    }
    private (int X,int Z) _autoCamp;
    private int _autoDumps,_autoTrace; private string _autoWant = ""; private readonly HashSet<string> _autoSeen = []; private (string Goal,int X,int Z)? _autoAt; private int _autoRaising = -2; private readonly HashSet<string> _autoCannot = [];
}
