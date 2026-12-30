using Godot;
using Reforged.Simulation;
/// <summary>--mission-smoke: reports what a campaign mission does as it runs. --shots saves pictures of its scenes to the reports folder.</summary>
public partial class Main
{
    private AiPlayer? _missionBot; private string _missionReported = "",_missionBuilt = "",_missionDone = "",_missionStones = ""; private int _missionShot;
    private readonly List<(int Cell,string What)> _proofSpots = []; private int _proofBuilder = -1,_proofSecond = -1,_proofHurt = -1; private string _proofSaid = ""; private long _proofOre;
    private void BuildProof(SimWorld world,int at)
    {
        if (world.Tick < at) return; const string camp = "BUILDING_G_HOUSE"; string building = world.PlaceableBuildings.FirstOrDefault(b => world.CanStartBuilding(0,b,out _) && !world.Placements[b].MustBeNear) ?? world.PlaceableBuildings.FirstOrDefault(b => world.CanStartBuilding(0,b,out _)) ?? camp;
        if (world.Tick == at)
        {
            var bank = world.Economies[0]; bank.FoodMilli = bank.OreMilli = 3_000_000; building = world.PlaceableBuildings.FirstOrDefault(b => world.CanStartBuilding(0,b,out _)) ?? camp;
            { var own = world.ActiveUnits.First(u => u.Team == 0 && u.Present); for (int k = 0; k < 2; k++) world.MissionSpawnForProof(0,"UNIT_G_DWARVEN_WORKER",own.X+k*1500,own.Z); }
            var hands = world.ActiveUnits.Where(u => u.Team == 0 && u.Present && world.Workers.ContainsKey(u.Definition.Name)).Take(2).ToArray(); if (hands.Length < 2) { GD.Print("BUILD no workers "+building); return; }
            long Far(int c) { var (x,z) = world.Navigation.Center(c); long dx = x-hands[0].X,dz = z-hands[0].Z; return dx*dx+dz*dz; }
            var free = Enumerable.Range(0,world.Navigation.GroundCount).Where(c => c%7 == 0 && world.Navigation.CanStand(c)).OrderBy(Far).ToArray();
            int near = free.FirstOrDefault(c => Far(c) > 8000L*8000 && world.CanPlaceBuilding(0,building,c,out _),-1),dark = free.FirstOrDefault(c => { var (x,z) = world.Navigation.Center(c); return !world.InSight(0,x,z) && Far(c) < 60000L*60000 && world.CanPlaceBuilding(0,building,c,out _); },-1);
            GD.Print($"BUILD cost {world.BuildingRules[building].OreCost} {world.BuildingRules[building].FoodCost}"); GD.Print($"BUILD {building} seen {near} unseen {dark} ore {bank.Ore}");
            int post = free.FirstOrDefault(c => Far(c) > 26000L*26000 && world.RaiseForProof(0,"BUILDING_G_TOWER",c),-1);
            if (post >= 0) { var (tx,tz) = world.Navigation.Center(post); var hurt = world.MissionSpawnForProof(0,"UNIT_G_DWARVEN_AXETHROWER",tx+4000,tz); var tower = world.ConstructionSites.Values.First(q => q.X == tx && q.Z == tz); if (hurt != null) { _proofHurt = hurt.Id; hurt.HealthMilli = 5000; world.Enqueue(0,[hurt.Id],OrderKind.ApproachStructure,target: tower.Id); } }
            _proofBuilder = hands[0].Id; _proofSecond = hands[1].Id;
            if (near >= 0) { _proofSpots.Add((near,building)); var (x,z) = world.Navigation.Center(near); int n = 0; foreach (var u in world.ActiveUnits.Where(u => u.Team == 0 && u.Present && u.Id != hands[1].Id).OrderBy(u => u.Id == hands[0].Id ? 0 : 1).Take(5)) { world.MissionPlaceForProof(u,x+(n%3-1)*900,z+(n/3)*900); n++; } world.Enqueue(0,[hands[0].Id],OrderKind.PlaceBuilding,near,world.PlaceableBuildings.IndexOf(building)); }
            if (dark >= 0) { _proofSpots.Add((dark,building)); world.Enqueue(0,[hands[1].Id],OrderKind.PlaceBuilding,dark,world.PlaceableBuildings.IndexOf(building)); }
        }
        if (_proofHurt >= 0 && (world.Tick-at)%100 == 0) { var h = world.Units[_proofHurt]; GD.Print($"HEAL t{world.Tick-at} inside {h.Garrisoned} health {h.HealthMilli}/{h.MaxHealth}"); }
        if (_proofSpots.Count == 0) return;
        string said = string.Join(" | ",_proofSpots.Select((s,i) => { var (x,z) = world.Navigation.Center(s.Cell); var site = world.ConstructionSites.Values.FirstOrDefault(q => q.Building == s.What && q.X == x && q.Z == z); var who = world.Units[i == 0 ? _proofBuilder : _proofSecond]; int inside = site == null ? -1 : world.ActiveUnits.Count(u => u.Team == 0 && u.Present && world.Navigation.ObstacleCovers(site.Obstacle,u.Node)); return $"{(site == null ? "none" : site.Complete ? "done" : "laid")} order {who.Order} inside {inside}"; }));
        if (_proofOre != world.Economies[0].OreMilli) { _proofOre = world.Economies[0].OreMilli; GD.Print($"BUILD ore t{world.Tick-at} {_proofOre} food {world.Economies[0].FoodMilli}"); } if (said != _proofSaid || (world.Tick-at)%60 == 0) { _proofSaid = said; GD.Print($"BUILD t{world.Tick-at} {said} ore {world.Economies[0].Ore} "+string.Join(' ',_proofSpots.Select((s,i) => { var (x,z) = world.Navigation.Center(s.Cell); var w = world.Units[i == 0 ? _proofBuilder : _proofSecond]; return $"{Math.Sqrt(((double)w.X-x)*(w.X-x)+((double)w.Z-z)*(w.Z-z))/1000:0.0}m"; }))); }
    }
    /// <summary>--area=x,z,distance[;...]: where the pointer finds a building, dots over the picture (white by a piece of it, yellow by its area).</summary>
    private async void AreaPictures(string wanted)
    {
        var world = _world!; RenderingServer.RenderLoopEnabled = true; SetPaused(true); int n = 0; _revealMap = true;
        foreach (string one in wanted.Split(';'))
        {
            var at = one.Split(',').Select(int.Parse).ToArray(); if (at[0] < 0) { var s = world.ConstructionSites.Values.Where(q => q.Building != null && q.Health > 0).OrderByDescending(q => q.Id).ElementAt(-1-at[0]); var (sx,sz) = world.SitePosition(s); _focus = PositionOf(sx,sz); GD.Print($"AREA {n} {world.SiteRules(s).Name} complete {s.Complete} angle {world.MissionAngles.GetValueOrDefault(s.Id)}"); } else _focus = PositionOf(at[0]*1000,at[1]*1000);
            _distance = at[2]; _zoomTarget = at[2]; UpdateCamera(); for (int i = 0; i < 6; i++) await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
            using var picture = GetViewport().GetTexture().GetImage(); picture.Convert(Image.Format.Rgb8); int pieces = 0,area = 0;
            for (int y = 6; y < picture.GetHeight()*7/10; y += 9) for (int x = 6; x < picture.GetWidth(); x += 9)
            {
                var spot = new Vector2(x,y)*GetViewport().GetVisibleRect().Size/new Vector2(picture.GetWidth(),picture.GetHeight()); if (StructureAt(spot) is not { } hit) continue; Vector3 o = _camera.ProjectRayOrigin(spot),d = _camera.ProjectRayNormal(spot); var g = _picker.Pick(new(-o.X,o.Y,o.Z),new(-d.X,d.Y,d.Z));
                bool byArea = Math.Abs(hit.Distance-(g == null ? float.PositiveInfinity : g.Distance+.03f)) < .0001f || !float.IsFinite(hit.Distance); if (byArea) area++; else pieces++; picture.FillRect(new(x-1,y-1,3,3),byArea ? Colors.Yellow : Colors.White);
            }
            picture.SavePng($"{ProofFolder.Path}/area-{n}.png"); GD.Print($"AREA {n} pieces {pieces} area {area}"); n++;
        }
        GetTree().Quit();
    }
    private static bool _areaShot;

    private static bool _menuShot;
    private async void MenuPicture()
    {
        RenderingServer.RenderLoopEnabled = true; OpenGameMenu();
        async Task Shot(string name) { for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(ProofFolder.Path+"/gm-"+name+".png"); }
        await Shot("1"); _gameMenu.RestartButton.EmitSignal(BaseButton.SignalName.Pressed); await Shot("2"); GD.Print($"MENU restart asked at tick {_world!.Tick}"); _gameMenu.RestartYesButton.EmitSignal(BaseButton.SignalName.Pressed);
    }

    private async void SettingsPicture()
    {
        RenderingServer.RenderLoopEnabled = true; OpenGameMenu(); _gameMenu.ShowSettings(); for (int i = 0; i < 4; i++) await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng(ProofFolder.Path+"/settings.png"); CloseGameMenu(); GD.Print("SETTINGS pictured");
    }
    private readonly Dictionary<string,float> _sway = [];
    private readonly List<(int Foe,int[] Team)> _nook = [];
    private readonly HashSet<int> _stonesDone = []; private readonly List<int> _wade = []; private int _wadeSpot;
    private string _missionPins = ""; private int _settingsShot,_pieces,_filmAt; private string _filmKey = "";
    private void ListenToMission()
    {
        if (_mission is not { } mission || !OS.GetCmdlineUserArgs().Contains("--mission-smoke")) return;
        if (mission.Listen == null) mission.Listen = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--listen=")) is { } wanted ? (name,values) => { if (wanted == "--listen=all" || wanted.Split('=')[1].Split(',').Any(w => name.Contains(w))) GD.Print($"CALL {_world!.Tick/20.0:0.0} {name}({string.Join(", ",values.Select(v => v > 0x1000000 ? v.ToString("x") : v.ToString()))})"); } : (_,_) => { };
    }
    private void StepMissionSmoke()
    {
        if (_mission is not { } mission || !OS.GetCmdlineUserArgs().Contains("--mission-smoke")) return;
        var world = _world!;
        if (At("--save-at=") is > 0 and var saveAt && !_saveTried)
        {
            var mine = world.ActiveUnits.Where(u => u.Team == 0 && u.Present).ToArray();
            if (world.Tick > 400 && world.Tick%300 == 0 && world.Tick < saveAt && !mission.Cinematic && mine.Length > 0) { var foe = world.ActiveUnits.Where(u => u.Team > 0 && u.Present).OrderBy(u => SimWorld.DistanceSquared(u.X,u.Z,mine[0].X,mine[0].Z)).FirstOrDefault(); if (foe != null) world.Enqueue(0,[.. mine.Select(u => u.Id)],OrderKind.AttackMove,world.Navigation.Cell(foe.X,foe.Z)); }
            if (world.Tick >= saveAt) { _saveTried = true; var kept = MakeSave(); if (kept.Setup.Map == "") kept = kept with { Setup = kept.Setup with { Map = _saveMap ??= OS.GetCmdlineUserArgs().First(a => a.StartsWith("--map="))[6..] } }; var again = System.Text.Json.JsonSerializer.Deserialize<MatchSave>(System.Text.Json.JsonSerializer.Serialize(kept))!; GD.Print($"MISSION saved at {world.Tick} with {again.Commands.Length} orders, may save {CanSave}"); LoadMatch(again); return; }
        }
        if (world.Tick%1200 == 0) { var r = world.Records.GetValueOrDefault(0); GD.Print($"FATE {world.Tick/20}s held {world.Economies[0].Fate} earned {world.Economies[0].FateEarned} next {world.FateProgressPercent(0)}% heroes {r?.HeroesSummoned}/{r?.HeroesLost} killed {r?.EnemiesKilled} lost {r?.UnitsLost} trained {r?.UnitsTrained} workers {r?.WorkersHired}"); }
        if (world.Tick == At("--who=")) { var lead = world.ActiveUnits.First(u => u.Team == 0 && u.Definition.Hero && u.Present); var nav = world.Navigation.ForBody(lead.Definition.BodyRadiusMm,lead.Definition.BodyHeightMm); foreach (var f in world.ActiveUnits.Where(u => u.Team > 0 && u.Present).Where(u => !nav.IsConnected(lead.Node,nav.Nearest(u.Node)) || u.Id == 5)) { var own = world.Navigation.ForBody(f.Definition.BodyRadiusMm,f.Definition.BodyHeightMm); var b = world.Units.First(u => u.Id == f.Id); GD.Print($"WHO {f.Id} {f.Definition.Name} {f.X},{f.Z},{f.Y} node {f.Node} own stands {own.CanStand(f.Node)} near {own.Nearest(f.Node,radius: 8)} order {f.Order} to lead {nav.IsConnected(lead.Node,nav.Nearest(f.Node))} lead stands {nav.CanStand(lead.Node)} path {nav.FindPath(lead.Node,nav.Nearest(f.Node)).Count} hidden {f.Hidden} seen {world.CanSeeUnit(0,f)}"); } }
        if (world.Tick == At("--take=")) { var goal = world.PlacesOfPower.OrderBy(q => q.Id).First(); foreach (var f in world.ActiveUnits.Where(u => u.Team > 0 && SimWorld.DistanceSquared(u.X,u.Z,goal.X,goal.Z) < 25000L*25000).ToArray()) f.HealthMilli = 0; foreach (var u in world.ActiveUnits.Where(u => u.Team == 0 && u.Definition.Attacks.Length > 0).ToArray()) world.MissionPlaceForProof(u,goal.X+5000,goal.Z); _focus = PositionOf(goal.X,goal.Z); UpdateCamera(); }
        // --stand=NAME@second,...: the player's fighters stand at a named point of the map from then on.
        foreach (string part in (OS.GetCmdlineUserArgs().FirstOrDefault(x => x.StartsWith("--stand="))?[8..] ?? "").Split(',',StringSplitOptions.RemoveEmptyEntries))
            if (part.Split('@') is [var spot,var when] && world.Tick == (int)(double.Parse(when,System.Globalization.CultureInfo.InvariantCulture)*20) && _campaign!.Waypoints.FirstOrDefault(p => p.Name == spot) is { Name: not null } named)
            { foreach (var u in world.ActiveUnits.Where(u => u.Team == 0 && u.Present && u.Snare == Snare.None && u.Definition.Attacks.Length > 0).ToArray()) world.MissionPlaceForProof(u,Mm(named.Position[0]),Mm(named.Position[1])); GD.Print($"STAND {spot} {named.Position[0]:0.0},{named.Position[1]:0.0}"); }
        if (world.Tick%200 == 0 && OS.GetCmdlineUserArgs().FirstOrDefault(x => x.StartsWith("--watch="))?[8..].Split(',').Select(int.Parse).ToArray() is [var wx,var wz,var wr])
            foreach (var u in world.ActiveUnits.Where(u => u.Present && SimWorld.DistanceSquared(u.X,u.Z,wx*1000,wz*1000) < (long)wr*wr*1_000_000)) GD.Print($"WATCH {world.Tick/20}s {u.Id} {u.Definition.Name} team {u.Team} at {u.X/1000},{u.Y/1000.0:0.0},{u.Z/1000} {u.Order} target {u.Target} site {u.SiteTarget} hp {u.Health}");
        if (OS.GetCmdlineUserArgs().FirstOrDefault(x => x.StartsWith("--break="))?[8..].Split('@') is [var frail,var hour])
        {
            var goal = mission.Things.FirstOrDefault(t => t.Name.Contains(frail) || (_campaign!.ObjectModels.GetValueOrDefault(t.Id) ?? "").Contains(frail)); int start = int.Parse(hour)*20;
            if (goal != null && world.Tick == start) { var men = world.ActiveUnits.Where(u => u.Team == 0 && u.Present && u.Snare == Snare.None && u.Definition.Attacks.Length > 0).ToArray(); foreach (var u in men) { u.Invincible = true; world.MissionPlaceForProof(u,goal.X,goal.Z-20000); } world.Enqueue(0,[.. men.Select(u => u.Id)],OrderKind.MissionPush,target: goal.Id); }
            if (goal != null && world.Tick >= start) { _focus = PositionOf(goal.X,goal.Z); _distance = 30; _zoomTarget = 30; _selectedStructure = goal.Id; UpdateCamera(); if (world.Tick%20 == 0) GD.Print($"BREAK {world.Tick/20}s {goal.Name} {goal.HealthMilli/1000}/{goal.MaxHealth}"); }
        }
        if (OS.GetCmdlineUserArgs().FirstOrDefault(x => x.StartsWith("--gaze="))?[7..].Split(',') is [var gazed,var afar] && _mission is { Cinematic: false } && _thingNames.FirstOrDefault(t => t.Value == gazed) is { Value: not null } seen && _campaign!.ObjectPlaces.TryGetValue(seen.Key,out var spot2))
        { _focus = PositionOf(Mm(spot2.X),Mm(spot2.Z)); _distance = float.Parse(afar); _zoomTarget = _distance; UpdateCamera(); if (world.Tick%200 == 0) { world.MissionReveals.Add((0,Mm(spot2.X),Mm(spot2.Z),40000)); GD.Print($"GAZE {gazed} {seen.Key} at {spot2.X:0},{spot2.Z:0}"); } }
        if (OS.GetCmdlineUserArgs().FirstOrDefault(x => x.StartsWith("--shatter="))?[10..].Split('@') is [var brittle,var moment] && world.Tick == int.Parse(moment)*20)
            foreach (var t in mission.Things.Where(t => (_campaign!.ObjectModels.GetValueOrDefault(t.Id) ?? "").Contains(brittle)).ToArray()) { GD.Print($"SHATTER {t.Id} {_campaign!.ObjectModels.GetValueOrDefault(t.Id)} {t.MaxHealth}"); mission.Harm(MissionRuntime.ObjectHandle(t.Id),long.MaxValue/4); }
        if (world.Tick%100 == 0 && OS.GetCmdlineUserArgs().Contains("--snares")) GD.Print($"SNARES {world.Tick/20}s "+string.Join(" ",world.Units.Where(u => u.Snare != Snare.None).GroupBy(u => (u.Snare,u.Health > 0)).Select(g => $"{g.Key.Snare}{(g.Key.Item2 ? "" : "+dead")}:{g.Count()}")));
        if (world.Tick == At("--go-home=")) foreach (var u in world.ActiveUnits.Where(u => u.Team == 0 && u.Definition.Attacks.Length > 0).ToArray()) world.MissionPlaceForProof(u,40000,20000);
        string pins = "marks "+string.Join(" ",mission.Markers.Select(m => $"{m}@{mission.Position(m)}"))+" aims "+string.Join(" ",mission.Objectives.Where(o => !o.Complete && o.Waypoint != 0).Select(o => $"{MissionText(o.Text)[..12]}@{mission.Position(o.Waypoint)}")); if (pins != _missionPins) { _missionPins = pins; GD.Print($"PINS {world.Tick/20.0:0.0}s {pins}"); }
        if (OS.GetCmdlineUserArgs().Contains("--navdump") && world.Tick == 5)
        {
            var nav = world.Navigation; var o = new System.Text.StringBuilder(); o.Append(nav.Width).Append(' ').Append(nav.Height).Append('\n');
            string Row(Func<int,bool> f) => string.Concat(Enumerable.Range(0,nav.GroundCount).Select(c => f(c) ? '1' : '0'));
            o.Append("base ").Append(Row(nav.CanStand)).Append('\n');
            foreach (var g in world.ActiveUnits.GroupBy(u => (u.Definition.BodyRadiusMm,u.Definition.BodyHeightMm))) { var b = nav.ForBody(g.Key.Item1,g.Key.Item2); o.Append($"body{g.Key.Item1}x{g.Key.Item2}:{g.First().Definition.Name} ").Append(Row(b.CanStand)).Append('\n'); }
            System.IO.File.WriteAllText(ProofFolder.Path+"/nav-"+_campaignMission!.Stem+".txt",o.ToString());
            var w = _installMap!.Map.World; foreach (var ob in _installMap.Map.Navigation.Obstacles) { var t = w.Placements.Objects.FirstOrDefault(q => q.ObjectId == ob.Id); GD.Print($"OBST {ob.Id} {t?.DatabaseTable} {t?.DatabaseName} at {t?.Position[0]:0.0},{t?.Position[1]:0.0} nodes {ob.Nodes.Count()}"); }
            GetTree().Quit(); return;
        }
        if (OS.GetCmdlineUserArgs().Contains("--nook"))
        {
            if (world.Tick == 1000)
            {
                foreach (var f in world.ActiveUnits.Where(u => u.Team > 0).ToArray()) f.HealthMilli = 0;
                foreach (var (x,z) in new[] { (143500,48500),(144500,46500),(145500,49500),(142500,49500),(150500,50500) }) { var foe = world.MissionSpawnForProof(1,"UNIT_E_GOBLIN_SPEARMAN",x,z)!; var team = new List<int>(); foreach (string k in new[] { "UNIT_G_DWARVEN_SHIELDBREAKER","UNIT_G_DWARVEN_AXETHROWER" }) team.Add(world.MissionSpawnForProof(0,k,158500,50500)!.Id); _nook.Add((foe.Id,[.. team])); }
            }
            foreach (var (foe,team) in _nook) { var f = world.Units[foe]; if (world.Tick == 1020) { GD.Print($"NOOK foe {foe} at {f.X/1000.0:0.0},{f.Z/1000.0:0.0} seen {world.CanSeeUnit(0,f)} mine-can-stand {world.Navigation.ForBody(624,1822).CanStand(f.Node)}"); foreach (var o in _nook) if (o.Foe != foe) { } world.Enqueue(0,team,OrderKind.Attack,target: foe); } if (world.Tick is 1022 or 1100 or 1500) GD.Print($"NOOK t{world.Tick} foe {foe} hp {f.Health}/{f.MaxHealth} "+string.Join(" ",team.Select(i => world.Units[i]).Select(u => $"{u.Definition.Name[15..]} {u.X/1000.0:0.0},{u.Z/1000.0:0.0} {u.Order} target {u.Target} goal {u.Goal} path {u.Path.Count}"))); }
            if (world.Tick == 1500) { GetTree().Quit(); return; }
        }
        if (OS.GetCmdlineUserArgs().FirstOrDefault(x => x.StartsWith("--meet=")) is { } meeting)
        {
            // --meet=ax,az,bx,bz,mode,count: two bands of friends change places through a narrow way (go), or the second rests there (rest), was told to hold (hold), or works as one with the first (one).
            var p = meeting[7..].Split(','); int M(int i) => (int)(float.Parse(p[i])*1000); string mode = p.Length > 4 ? p[4] : "go"; int each = p.Length > 5 ? int.Parse(p[5]) : 8;
            if (world.Tick == 1000)
            {
                foreach (var f in world.ActiveUnits.Where(u => u.Team > 0).ToArray()) f.HealthMilli = 0;
                for (int side = 0; side < 2; side++) for (int i = 0; i < each; i++) _wade.Add(world.MissionSpawnForProof(0,i%2 == 0 ? "UNIT_G_DWARVEN_SHIELDBREAKER" : "UNIT_G_DWARVEN_AXETHROWER",M(side*2),M(side*2+1))!.Id);
            }
            int[] first = [.. _wade.Take(each)],second = [.. _wade.Skip(each)];
            int far = p.Length > 7 ? world.Navigation.Cell(M(6),M(7)) : world.Navigation.Cell(M(2),M(3));
            if (world.Tick == 1005 && mode == "hold") world.Enqueue(0,second,OrderKind.HoldGround);
            if (world.Tick == 1010) { world.Enqueue(0,first,OrderKind.Move,far); if (mode == "go") world.Enqueue(0,second,OrderKind.Move,world.Navigation.Cell(M(0),M(1))); }
            if (world.Tick > 1010 && world.Tick%100 == 10)
            {
                string Tell(int[] band,int x,int z) => string.Join(' ',band.Select(i => world.Units[i]).Select(u => $"{Math.Sqrt(Math.Pow(u.X-x,2)+Math.Pow(u.Z-z,2))/1000:0}{(u.Goal >= 0 ? "" : ".")}"));
                int overlaps = _wade.SelectMany((a,i) => _wade.Skip(i+1).Select(b => (A: world.Units[a],B: world.Units[b]))).Count(q => Math.Pow(q.A.X-q.B.X,2)+Math.Pow(q.A.Z-q.B.Z,2) < Math.Pow((q.A.Definition.BodyRadiusMm+q.B.Definition.BodyRadiusMm)*.55,2));
                var (fx,fz) = world.Navigation.Center(far); GD.Print($"MEET t{world.Tick} first to go {Tell(first,fx,fz)} | second {(mode == "go" ? Tell(second,M(0),M(1)) : Tell(second,M(2),M(3)))} | within each other {overlaps}");
            }
            if (world.Tick == 1810) foreach (var u in _wade.Select(i => world.Units[i]).Where(u => u.Goal >= 0)) { string Spot(int n) { var (x,z) = world.Navigation.Center(n); return $"{x/1000.0:0.0},{z/1000.0:0.0}"; } GD.Print($"STUCK {u.Id} at {u.X/1000.0:0.0},{u.Z/1000.0:0.0} goal {Spot(u.Goal)} way {u.Waypoint}/{u.Path.Count} {string.Join(' ',u.Path.Skip(u.Waypoint).Take(4).Select(Spot))} stall {u.Stall} slip {u.SlipUntil-world.Tick} pinned {u.Pinned} blocked {u.BlockedTicks} free {u.FreeMovement} yield {u.YieldGoal} near {string.Join(' ',_wade.Select(i => world.Units[i]).Where(o => o.Id != u.Id && Math.Abs(o.X-u.X) < 1800 && Math.Abs(o.Z-u.Z) < 1800).Select(o => $"{o.Id}{(o.Goal >= 0 ? "" : ".")}({(o.X-u.X)/1000.0:0.0},{(o.Z-u.Z)/1000.0:0.0})"))}"); }
            if (world.Tick >= 2400) { GetTree().Quit(); return; }
        }
        if (OS.GetCmdlineUserArgs().Contains("--lost"))
        {
            // --lost: a foe slips out of sight behind the rocks while a squad comes for him.
            if (world.Tick == 1000)
            {
                foreach (var f in world.ActiveUnits.Where(u => u.Team > 0).ToArray()) f.HealthMilli = 0;
                _wade.Add(world.MissionSpawnForProof(1,"UNIT_E_GOBLIN_SPEARMAN",142500,64500)!.Id); for (int i = 0; i < 4; i++) _wade.Add(world.MissionSpawnForProof(0,i%2 == 0 ? "UNIT_G_DWARVEN_SHIELDBREAKER" : "UNIT_G_DWARVEN_AXETHROWER",150500,66500)!.Id);
            }
            if (world.Tick == 1010) world.Enqueue(0,[.. _wade.Skip(1)],OrderKind.Attack,target: _wade[0]); if (world.Tick == 1012) world.MissionPlace(world.Units[_wade[0]],131500,49500);
            if (world.Tick >= 1010 && world.Tick%40 == 10) { var f = world.Units[_wade[0]]; GD.Print($"LOST t{world.Tick} foe {f.X/1000.0:0.0},{f.Z/1000.0:0.0} hp {f.Health} seen {world.CanSeeUnit(0,f)} "+string.Join(" | ",_wade.Skip(1).Select(i => world.Units[i]).Select(u => $"{u.X/1000.0:0.0},{u.Z/1000.0:0.0} {u.Order} target {u.Target}"))); }
            if (world.Tick == 1600) { GetTree().Quit(); return; }
        }
        if (OS.GetCmdlineUserArgs().Contains("--gimli"))
        {
            if (world.Tick == 1000)
            {
                foreach (var f in world.ActiveUnits.Where(u => u.Team > 0).ToArray()) f.HealthMilli = 0;
                _wade.Add(world.MissionSpawnForProof(1,"UNIT_E_GOBLIN_SPEARMAN",145500,48500)!.Id); foreach (var (x,z) in new[] { (149500,50500),(150500,51500),(150500,49500) }) _wade.Add(world.MissionSpawnForProof(0,"UNIT_G_DWARVEN_AXETHROWER",x,z)!.Id); _wade.Add(world.MissionSpawnForProof(0,"UNIT_G_DWARVEN_SHIELDBREAKER",153500,50500)!.Id);
            }
            var foe = _wade.Count > 0 ? world.Units[_wade[0]] : null; if (foe != null) { foe.HealthMilli = foe.MaxHealth*1000L; foreach (int i in _wade.Skip(1)) world.Units[i].HealthMilli = world.Units[i].MaxHealth*1000L; }
            if (world.Tick == 1010) world.Enqueue(0,[.. _wade.Skip(1)],OrderKind.Attack,target: _wade[0]);
            if (world.Tick > 1010 && world.Tick%80 == 0) GD.Print($"GIMLI t{world.Tick} foe {foe!.X/1000.0:0.0},{foe.Z/1000.0:0.0} "+string.Join(" | ",_wade.Skip(1).Select(i => world.Units[i]).Select(u => $"{(u.Definition.IsRanged ? "ranged" : "MELEE")} {u.X/1000.0:0.0},{u.Z/1000.0:0.0} {u.Order} striking {u.Attacking} waiting {u.CombatWaiting} goal {u.Goal} path {u.Path.Count}")));
            if (world.Tick == 1500) { GetTree().Quit(); return; }
        }
        // --wade: a few soldiers cross the first shallow water the map has.
        if (OS.GetCmdlineUserArgs().Contains("--wade") && world.Tick >= 1000)
        {
            if (world.Tick == 1000)
            {
                bool Wet(int c) { var (x,z) = world.Navigation.Center(c); float d = WaterFace(x/1000f,z/1000f)-GroundAt(-x/1000f,z/1000f); return d is > .15f and < 1.2f; } int w = world.Navigation.Width;
                int spot = Enumerable.Range(0,world.Navigation.GroundCount).FirstOrDefault(c => c%3 == 0 && world.Navigation.CanStand(c) && Wet(c) && c+8 < world.Navigation.GroundCount && Wet(c+6) && world.Navigation.CanStand(c+6) && Wet(c+3),-1); GD.Print($"WADE spot {spot}"); if (spot < 0) { GetTree().Quit(); return; }
                var (sx,sz) = world.Navigation.Center(spot); foreach (string kind in new[] { "UNIT_G_DWARVEN_AXETHROWER","UNIT_G_DWARVEN_SHIELDBREAKER","UNIT_G_ROHAN_RIDER","UNIT_E_TROLL_BONECLEAVER" }) if (world.MissionSpawnForProof(0,kind,sx,sz) is { } one) _wade.Add(one.Id); _wadeSpot = spot; _speed = 1;
            }
            if (world.Tick%60 == 10) world.Enqueue(0,_wade,OrderKind.Move,_wadeSpot+(world.Tick/60%2 == 0 ? 0 : 7)); var (fx,fz) = world.Navigation.Center(_wadeSpot+3); _focus = PositionOf(fx,fz); _distance = 14; UpdateCamera();
            if (world.Tick >= 1055) RenderingServer.RenderLoopEnabled = true; if (world.Tick == 1100) Picture(ProofFolder.Path+"/wade.png"); if (world.Tick == 1130) { GD.Print($"WADE effects {_wading.Count} "+string.Join(",",_wading.Values.Select(v => v.Effect+(v.Node == null ? "-" : "+")))+$" sounds {_audio.EffectsPlayed}"); GetTree().Quit(); }
        }
        if (OS.GetCmdlineUserArgs().Contains("--stones"))
        {
            if (world.Tick == 1000) { foreach (var b in mission.Boulders) if (world.MissionSpawnForProof(0,"UNIT_G_DWARVEN_SHIELDBREAKER",(int)(b.X*1000)+2500,(int)(b.Z*1000)) is { } pusher) mission.Push(b,pusher); }
            foreach (var b in mission.Boulders) if (b.Rolling && world.Tick%10 == 0 || b.Broken && _stonesDone.Add(b.Id)) GD.Print($"STONE {b.Name} {(world.Tick-1000)/20.0:0.0}s at {b.X:0},{b.Y:0.0},{b.Z:0} fell {b.StartY-b.Y:0.0} speed {Math.Sqrt(b.SpeedX*b.SpeedX+b.SpeedZ*b.SpeedZ):0.0} went {b.Travelled:0}{(b.Broken ? " BROKE" : "")}");
        }
        ListenToMission(); ProofStep(); PickStep(); CrowdStep(); CampStep(); PassStep(); RazeStep(); SceneStep(); SeatStep(); BuildStep(); CaptureStep(); MouseStep(); FlagStep(); PerfStep(); ArmStep(); LineStep(); LeafStep();
        string now = $"scene {mission.Cinematic} camera {mission.CameraPoint} line {mission.Speech?.Actor}/{mission.Speech?.Line} objectives {mission.Objectives.Count}/{mission.Objectives.Count(o => o.Complete)} hints {mission.Hints.Count} ended {mission.Ended}/{mission.Won} error {mission.Error}";
        if (now != _missionReported) { _missionReported = now; GD.Print($"MISSION {world.Tick/20.0:0.0}s {now}"); }
        if (world.AiPlayers.Remove(PlayerTeam,out var held)) _missionBot = held; // it may not act during the opening scene
        if (_missionBot != null && !mission.Cinematic && world.Tick > 40) world.AiPlayers[PlayerTeam] = _missionBot;
        if (world.Tick%1200 == 0 && _missionBot != null) GD.Print($"MISSION bot {_missionBot.Status} food {world.Economies[0].Food} ore {world.Economies[0].Ore}\n  "+string.Join("\n  ",_missionBot.Journal.Entries.TakeLast(4).Select(e => e.Kind+" "+e.Text)));
        if (world.Tick%1200 == 0) GD.Print($"MISSION {world.Tick/20}s sides "+string.Join(" ",world.Units.GroupBy(u => u.Team).OrderBy(g => g.Key).Select(g => $"{g.Key}: {g.Count(u => u.Health > 0)}/{g.Count()}"))+" buildings "+string.Join(" ",world.ConstructionSites.Values.Where(s => s.Team >= 0).GroupBy(s => s.Team).Select(g => $"{g.Key}: {g.Count()}")));
        if (world.Tick == 40) GD.Print("UNCASTABLE "+string.Join("; ",Reforged.Install.PackCombat.Uncastable)+" HEROES "+string.Join("; ",_rules.Units.Values.Where(d => d.Name.Contains("HERO") || d.Name.Contains("BOMBER") || d.Name.Contains("BOSS")).Select(d => d.Name+":"+string.Join(",",(d.Abilities ?? []).Select(q => q.Name)))));
        if (OS.GetCmdlineUserArgs().Contains("--wounds") && world.Tick%200 == 0) foreach (var u in world.ActiveUnits.Where(u => u.Team != 0 && u.HealthMilli < u.MaxHealth*950L)) GD.Print($"WOUND t{world.Tick} {u.Id} {u.Definition.Name} team {u.Team} {u.HealthMilli/1000}/{u.MaxHealth} at {u.X/1000},{u.Z/1000}");
        if (world.Tick == 40) GD.Print($"LEVEL {world.MissionDifficulty} alarm {world.CampAlarm} values {Reforged.Formats.Balance101.Applied} foes "+string.Join(", ",world.ActiveUnits.Where(u => u.Team > 0 && world.Enemies(0,u.Team)).GroupBy(u => u.Definition.Name).Take(3).Select(g => $"{g.Key[5..]} {g.First().Health}/{g.First().MaxHealth} of {g.First().Definition.MaxHealth}"))+" own "+string.Join(", ",world.ActiveUnits.Where(u => u.Team == 0).Take(1).Select(u => $"{u.Health}/{u.MaxHealth} of {u.Definition.MaxHealth}")));
        if (world.Tick is 40 or 6000) GD.Print("SIDES "+string.Join(" ; ",Enumerable.Range(0,8).Where(t => world.ActiveUnits.Any(u => u.Team == t) || world.OwnsBuilding(t)).Select(t => $"{t}: {string.Join(",",world.ActiveUnits.Where(u => u.Team == t).Select(u => u.Definition.Name[5..]).Distinct().Take(3))} foes {string.Concat(Enumerable.Range(0,8).Where(o => world.Enemies(t,o)))}")));
        if (world.Tick == 40 && int.TryParse(OS.GetCmdlineUserArgs().FirstOrDefault(x => x.StartsWith("--thing="))?[8..],out int thing)) GD.Print($"THING {thing} {_thingNames.GetValueOrDefault(thing)} model {_campaign!.ObjectModels.GetValueOrDefault(thing)}"); if (world.Tick == 40 && OS.GetCmdlineUserArgs().FirstOrDefault(x => x.StartsWith("--model="))?[8..] is { } shape) { _installModels!.Value.Models.Name("models/campaign/probe.glb",shape); var w = ReadWork("models/campaign/probe.glb"); foreach (var (id,st) in w.States) GD.Print($"STATE {id} {st.Name} clip {st.Clip} effects {string.Join(",",st.Effects)}"); foreach (var (e,j,v,_) in w.Attached) GD.Print($"ATTACHED effect {e} joint {j} at {v}"); }
        if (world.Tick%400 == 39) GD.Print($"UNIT EFFECT PLACE {string.Join("; ",_unitModelEffects.Where(e => e.Value.Effects.Running > 0).Take(3).Select(e => $"{_views[e.Key].Root.GlobalPosition} {string.Join(" ",Descendants(_views[e.Key].Root).OfType<MultiMeshInstance3D>().Take(3).Select(m => m.GlobalPosition+"x"+m.GlobalBasis.Scale.X+(m.IsVisibleInTree() ? "" : "hidden")))}"))}"); if (world.Tick%400 == 39) GD.Print($"UNIT EFFECTS {world.Tick} {string.Join("; ",_unitModelEffects.Where(e => e.Value.Effects.Running > 0).Select(e => $"{world.Units[e.Key].Definition.Name}:{e.Value.Effects.Running}").GroupBy(x => x).Select(g => $"{g.Key}x{g.Count()}"))} none: {string.Join(",",_unitModelEffects.Where(e => e.Value.Effects.Running == 0).Select(e => world.Units[e.Key].Definition.Name).Distinct())}");
        if (world.Tick == 41 && OS.GetCmdlineUserArgs().Contains("--marks")) { foreach (var (name,id) in _thingNames.Select(t => (t.Value,t.Key)).Where(t => t.Value.Contains("TOWER"))) GD.Print($"MARK thing {name} {id} {_campaign!.ObjectModels.GetValueOrDefault(id)}"); foreach (var w in _campaign!.Waypoints) GD.Print($"MARK way {w.Kind} {w.Name} {string.Join(",",w.Position.Select(p => p.ToString("0.0")))}"); }
        if (world.Tick == 41) { var db = _installModels!.Value.Db["Dialogue"]; if (_campaignMission!.Epilogue >= 0 && db.Get(_campaignMission.Epilogue) is { } last && MissionSpeechBytes(last.Int("Actor"),last.Int("Line")) is { } said) GD.Print($"EPILOGUE voice {AudioStreamOggVorbis.LoadFromBuffer(said)?.GetLength()} chars {(Reforged.Presentation.GameText.TryRef(_campaignMission.EpilogueSymbol) ?? "").Length}"); }
        if (world.Tick == 640) GD.Print($"RIDER {string.Join(" ",world.ActiveUnits.Where(u => u.Definition.Name.Contains("BLACK_RIDER")).Select(u => UnitPosition(u)))} camera {_camera.Position}");
        if (OS.GetCmdlineUserArgs().Contains("--finite") && world.Tick is >= 15600 and < 16100) foreach (var n in Descendants(this).OfType<Node3D>()) if (!n.Transform.IsFinite()) { GD.Print($"UNFINITE {world.Tick} {n.GetPath()} {n.Transform} parent {n.GetParent()?.GetType().Name} mesh {(n as MeshInstance3D)?.Mesh?.ResourceName}"); break; }
        foreach (string raised in OS.GetCmdlineUserArgs().Where(x => x.StartsWith("--raise-event="))) if (raised[14..].Split(',') is { Length: 4 } early && world.Tick == int.Parse(early[0])*20) mission.Raise(uint.Parse(early[1]),uint.Parse(early[2]),early[3][0] == '@' ? MissionRuntime.WaypointHandle(_campaign!.Waypoints.FindIndex(w => w.Name == early[3][1..])) : uint.Parse(early[3]));
        if (world.Tick == 30 && OS.GetCmdlineUserArgs().Contains("--thing-effects")) foreach (var lamp in _campaign!.ObjectModels.Values.Distinct().Order()) { string f = $"models/campaign/thing_{lamp.ToLowerInvariant()}.glb"; try { _installModels!.Value.Models.Name(f,lamp); var w = ReadWork(f); if (w.Attached.Length > 0) GD.Print($"THINGFX {lamp} {string.Join(",",w.Attached.Select(x => x.Effect))} idle {string.Join(",",w.States.GetValueOrDefault(0)?.Effects ?? [])} states {string.Join(",",w.States.Keys)}"); } catch (Exception e) { GD.Print($"THINGFX {lamp} fails {e.Message}"); } }
        if (OS.GetCmdlineUserArgs().Contains("--ways") && world.Tick == 20)
        {
            // Every way the original's one walkers' grid joins, against what each body here can walk.
            var nav = world.Navigation; int home = nav.Nearest(world.ActiveUnits.First(u => u.Team == 0).Node); var marks = _campaign!.Waypoints.Select(w => (w.Name,Node: nav.LevelNode(Mm(w.Position[0]),Mm(w.Position[1]),Mm(w.Position[2])))).Where(w => w.Node >= 0 && nav.Nearest(w.Node,radius: 6) is >= 0 and var n && nav.IsConnected(n,home)).ToArray();
            foreach (var body in world.Rules.Units.Values.Where(u => u.Name.StartsWith("UNIT_")).GroupBy(u => (u.BodyRadiusMm,u.BodyHeightMm)).OrderBy(g => g.Key.BodyRadiusMm))
            {
                if (!nav.HasBody(body.Key.BodyRadiusMm,body.Key.BodyHeightMm)) continue; var g2 = nav.ForBody(body.Key.BodyRadiusMm,body.Key.BodyHeightMm); int from = g2.Nearest(home,radius: 12); var lost = marks.Where(m => g2.Nearest(m.Node,radius: 8) is var n && (n < 0 || from < 0 || !g2.IsConnected(n,from))).Select(m => m.Name).ToArray();
                if (lost.Length > 0) GD.Print($"WAYS {body.Key.BodyRadiusMm}/{body.Key.BodyHeightMm} loses {lost.Length}/{marks.Length}: {string.Join(",",body.Select(u => u.Name[5..]))} :: {string.Join(" ",lost.Take(12))}");
            }
        }
        if (OS.GetCmdlineUserArgs().FirstOrDefault(x => x.StartsWith("--joined=")) is { } joined && world.Tick == int.Parse(joined[9..])*20)
        {
            var one = world.ActiveUnits.OrderByDescending(u => u.Definition.Hero).First(u => u.Team == 0 && u.Health > 0); var body = world.Navigation.ForBody(one.Definition.BodyRadiusMm,one.Definition.BodyHeightMm); var man = world.Navigation.ForBody(world.ActiveUnits.First(u => u.Team == 0 && !u.Definition.Hero && u.Health > 0).Definition.BodyRadiusMm,1800 > 0 ? world.ActiveUnits.First(u => u.Team == 0 && !u.Definition.Hero && u.Health > 0).Definition.BodyHeightMm : 0);
            foreach (var w in _campaign!.Waypoints) { int x = Mm(w.Position[0]),z = Mm(w.Position[1]),at = world.Navigation.LevelNode(x,z,Mm(w.Position[2])); GD.Print($"JOINED {w.Name} {x/1000},{z/1000} h {w.Position[2]:0} {(at >= world.Navigation.GroundCount ? "deck" : "ground")} stands {body.CanStand(at)} reach {(body.Nearest(at,radius: 6) is >= 0 and var near && body.IsConnected(near,one.Node))} man {(man.Nearest(at,radius: 6) is >= 0 and var other && man.IsConnected(other,one.Node))}"); }
        }
        world.FightersCarryOn = !OS.GetCmdlineUserArgs().Contains("--old-fight");
        if (world.Tick%10 == 0)
            foreach (var u in world.ActiveUnits.Where(u => u.Team == PlayerTeam && u.Present && u.Definition.Attacks.Length > 0 && u.Order is OrderKind.Attack or OrderKind.AttackMove or OrderKind.Idle && world.ActiveUnits.Any(f => f.Present && world.Enemies(f.Team,u.Team) && world.CanSeeUnit(u.Team,f) && (long)(f.X-u.X)*(f.X-u.X)+(long)(f.Z-u.Z)*(f.Z-u.Z) < 12000L*12000)))
            { _fightAll++; if (!u.Attacking && !u.Moving && !u.StrikeActive) { _fightIdle++; if (u.CombatWaiting) _fightWait++; var why = $"{u.Definition.Name[7..]} {u.Order}{(u.Target >= 0 ? " aims" : "")}{(u.OrderTarget >= 0 ? " ordered" : "")}{(u.CombatTrafficQueued ? " queued" : "")}{(u.CombatWaiting ? " waits" : "")}{(u.Goal >= 0 ? " goal" : "")}{(u.IdleGuardReturning ? " returning" : "")}{(u.Dazed != null ? " dazed" : "")}{(world.Tick-u.AttackStartTick < 60 ? " struck" : "")}"; _fightWhy[why] = _fightWhy.GetValueOrDefault(why)+1; } }
        if (OS.GetCmdlineUserArgs().Contains("--human") && world.Tick%20 == 0 && _mission is { Cinematic: false })
        {
            // Orders as a player gives them: everyone near is told to attack one enemy; the next order comes only when all stand.
            var mine = world.ActiveUnits.Where(u => u.Team == PlayerTeam && u.Present && u.Definition.Attacks.Length > 0 && !u.Definition.Name.EndsWith("WORKER")).ToArray();
            foreach (var u in mine) { var foe = world.ActiveUnits.Where(f => f.Present && world.Enemies(f.Team,PlayerTeam) && world.CanSeeUnit(PlayerTeam,f)).OrderBy(f => Math.Pow(f.X-u.X,2)+Math.Pow(f.Z-u.Z,2)).FirstOrDefault(); if (foe == null || Math.Pow(foe.X-u.X,2)+Math.Pow(foe.Z-u.Z,2) > 18000.0*18000 || world.Tick < _humanNext) continue;
                var squad = mine.Where(m => Math.Pow(m.X-u.X,2)+Math.Pow(m.Z-u.Z,2) < 16000.0*16000).Select(m => m.Id).ToArray(); world.Enqueue(PlayerTeam,squad,OrderKind.Attack,target: foe.Id); _humanNext = world.Tick+300; break; }
        }
        if (world.Tick%1000 == 0) GD.Print($"FIGHT {world.Tick} near foes {_fightAll} standing {_fightIdle} of them waiting for a place {_fightWait} || {string.Join("; ",_fightWhy.OrderByDescending(w => w.Value).Take(12).Select(w => w.Key+" x"+w.Value))}");
        if (world.Tick == 40) GD.Print($"VISUALS {string.Join(",",_elvenVisuals.Keys.Order())} healing {_healingLayers.Length}");
        if (world.Tick == 40) GD.Print("BALANCE "+string.Join(", ",world.Techniques.Where(t => t.Name.EndsWith("TARGET_PRACTICE") || t.Name.EndsWith("UNSTOPPABLE_FORCE")).Select(t => $"{t.Name[10..]} {t.FoodCost}/{t.OreCost}"))+" towers "+string.Join(", ",world.Defenses.Select(b => $"{b.Key} {b.Value.RangeMm}")));
        foreach (var bot in world.AiPlayers.Values.Where(a => a.Team != 0 && world.Tick%(world.Tick < 9000 ? 1000 : 4000) == 0)) GD.Print($"BOT {world.Tick/20}s team {bot.Team} level {bot.Personality.Difficulty} style {bot.Profile.Style} citadels {bot.Profile.MaxCitadels} held {bot.AttacksHeld} barred {bot.Barred?.Count} {bot.Status} bank {world.Economies[bot.Team].Food}/{world.Economies[bot.Team].Ore}\n  "+string.Join("\n  ",bot.Journal.Entries.TakeLast(8).Select(e => e.Kind+" "+e.Text))+"\n  units "+string.Join(",",world.ActiveUnits.Where(u => u.Team == bot.Team && u.Health > 0).GroupBy(u => u.Definition.Name).Select(g => g.Key[5..]+"x"+g.Count()))+" buildings "+string.Join(",",world.ConstructionSites.Values.Where(b => b.Team == bot.Team).Select(b => world.SiteRules(b).Name[9..]+(b.Complete ? "" : "?")+"@"+world.SitePosition(b).X/1000+"/"+world.SitePosition(b).Z/1000)));
        MissionBuilder(); MissionArmy(); MissionAuto(); MissionMarshal(); CampTest(At("--camp-test="));
        int At(string name) => int.TryParse(OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith(name))?[name.Length..],out int at) ? at*20 : -1;
        if (world.Tick == At("--raze=")) { foreach (var site in world.ConstructionSites.Values.Where(s => s.Team == 1 && s.Health > 0).ToArray()) world.MissionBuildingHealth(site,0); foreach (var unit in world.ActiveUnits.Where(u => u.Team > 0)) unit.HealthMilli = 0; }
        if (world.Tick == At("--wipe=")) { foreach (var site in world.ConstructionSites.Values.Where(s => s.Team == 0 && s.Health > 0).ToArray()) world.MissionBuildingHealth(site,0); foreach (var unit in world.ActiveUnits.Where(u => u.Team == 0)) unit.HealthMilli = 0; }
        if (OS.GetCmdlineUserArgs().Contains("--push") && world.Tick%400 == 0 && world.Tick >= 1000)
        {
            var stone = mission.Boulders.FirstOrDefault(b => !b.Rolling && !b.Broken); var walkers = world.ActiveUnits.Where(u => u.Team == 0 && u.Present && u.Health > 0 && u.Order is OrderKind.Idle or OrderKind.Stop).ToArray();
            if (stone != null && walkers.Length > 0) { if (OS.GetCmdlineUserArgs().Contains("--push-near")) world.MissionPlaceForProof(walkers[0],(int)(stone.X*1000),(int)(stone.Z*1000)+(OS.GetCmdlineUserArgs().Contains("--low") ? -3000 : 3000)); world.Enqueue(0,[walkers[0].Id],OrderKind.MissionPush,target: stone.Id); GD.Print($"MISSION {world.Tick/20}s push {stone.Name} at ({stone.X:0},{stone.Y:0},{stone.Z:0}) by {walkers[0].Definition.Name} at ({walkers[0].X/1000},{walkers[0].Z/1000})"); }
        }
        string stones = string.Join(" ",mission.Boulders.Select(b => b.Name+(b.Broken ? $" broken ({b.X:0},{b.Y:0},{b.Z:0})" : b.Rolling ? " rolling" : "")));
        if (stones != _missionStones) { if (_missionStones != "") GD.Print($"MISSION {world.Tick/20.0:0.0}s stones {stones} orcs {world.ActiveUnits.Count(u => u.Team > 0 && u.Health > 0)} camp {world.ConstructionSites.Values.Where(s => s.Team == 1).Sum(s => Math.Max(0,s.Health))}"); _missionStones = stones; }
        if (OS.GetCmdlineUserArgs().Contains("--select-shots"))
        {
            void Pick(string unit) { _selected.Clear(); foreach (var u in world.ActiveUnits.Where(u => u.Definition.Name == unit && (u.Team == 0 || unit.EndsWith("CAPTAIN"))).Take(2)) { _selected.Add(u.Id); _focus = PositionOf(u.X,u.Z); } UpdateCamera(); }
            if (world.Tick == 1000) Pick("UNIT_G_DWARVEN_WORKER"); if (world.Tick == 1040) Picture(ProofFolder.Path+"/sel-worker.png");
            if (world.Tick == 1080) { _revealMap = true; Pick("UNIT_E_ORC_CAPTAIN"); } if (world.Tick == 1120) Picture(ProofFolder.Path+"/sel-captain.png");
        }
        string built = string.Join(",",world.ConstructionSites.Values.Where(s => s.Team == 0 && s.Complete && s.Health > 0).Select(s => world.SiteRules(s).DisplayName).Order());
        if (built != _missionBuilt) { _missionBuilt = built; GD.Print($"MISSION {world.Tick/20}s built {built}"); }
        string done = string.Join(", ",mission.Objectives.Where(o => o.Complete).Select(o => MissionText(o.Text)));
        if (done != _missionDone) { _missionDone = done; GD.Print($"MISSION {world.Tick/20}s done {done}"); }
        if (Proof("end-at") is { } over && !mission.Ended && world.Tick >= int.Parse(over)*20) mission.EndForProof(!OS.GetCmdlineUserArgs().Contains("--lost"));
        if (mission.Ended) { GD.Print($"MISSION {world.Tick/20}s OVER won {mission.Won}"); if (OS.GetCmdlineUserArgs().Contains("--end-shot")) { if (!_ending) { _ending = true; if (OS.GetCmdlineUserArgs().Contains("--report")) ReportPictures(); else EndPicture(); } } else GetTree().Quit(0); return; }
        // --lay-proof=second: a building ordered onto ground in sight where one's own people stand, the builder too, and one out of sight.
        if (Proof("lay-proof") is { } raise) BuildProof(world,int.Parse(raise)*20);
        if (OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--under=")) is { } under && world.Tick == int.Parse(under[8..])*20)
        {
            var eye = _camera.GlobalPosition; var way = -_camera.GlobalBasis.Z; var spot = eye+way*((eye.Y-world.Navigation.GroundHeight(Mm(-eye.X),Mm(eye.Z))/1000f)/Math.Max(.05f,-way.Y));
            foreach (var m in Descendants(GetNode(".")).OfType<MeshInstance3D>().Where(m => m.IsVisibleInTree())) { var box = m.GlobalTransform*m.GetAabb(); if (box.Size.Y < 6 && box.Size.X > 3 && box.Grow(2).HasPoint(spot with { Y = box.GetCenter().Y }) && Math.Abs(box.GetCenter().Y-spot.Y) < 8) GD.Print($"UNDER {m.GetPath()} box {box} material {(m.GetActiveMaterial(0) as Material)?.ResourceName}"); }
            GD.Print($"UNDER spot {spot}");
        }
        if (mission.Cinematic && mission.Speech != null && world.Tick > 2000 && OS.GetCmdlineUserArgs().Contains("--end-shot") && _endScene++ == 6) Picture(ProofFolder.Path+"/end-scene.png");
        int until = int.Parse(OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--until="))?[8..] ?? "120");
        if (world.Tick == until*20) { foreach (var o in mission.Objectives) GD.Print($"MISSION objective {(o.Complete ? "done" : "open")} {(o.Parent < 0 ? "" : "  ")}{MissionText(o.Text)} [{o.Text:x}] at {mission.Position(o.Waypoint)}"); GD.Print("MISSION unanswered "+string.Join(", ",mission.Unanswered.Select(p => p.Key+" x"+p.Value))); GetTree().Quit(mission.Error == null ? 0 : 1); }
    }
}
public partial class Main
{
    private static bool _saveTried; private static string? _saveMap;
    private static readonly int[] MissionShots = [3,14,24,28,33,38,46,60];
    private SimUnit[] _eggs = [];
    /// <summary>--ticks=: pictures so many ticks after the first moment of --at.</summary>
    private int[] ShotTicks => OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--ticks=")) is { } at ? [.. at[8..].Split(',').Select(t => Shots[0]*20+int.Parse(t))] : [.. Shots.Select(s => s*20)];
    private int[] Shots => OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--at=")) is { } at ? [.. at[5..].Split(',').Select(int.Parse)] : MissionShots;
    /// <summary>--mission-shots: a picture at each of these seconds.</summary>
    private bool _objectivesPictured;
    private readonly Dictionary<string,int> _fightWhy = []; private int _humanNext;
    private int _fightAll,_fightIdle,_fightWait;
    private int _fxShown = -1; private readonly HashSet<string> _fxNames = []; private readonly HashSet<int> _fxLoops = [];
    private async void MissionPictures()
    {
        if (_mission is { Cinematic: false } calm && OS.GetCmdlineUserArgs().Contains("--show-stone") && !calm.Ended)
        {
            if (_selected.Count == 0) { foreach (var u in _world!.ActiveUnits.Where(u => u.Team == 0 && u.Present)) _selected.Add(u.Id); var lead = _world.ActiveUnits.First(u => u.Team == 0 && u.Present && u.Definition.Hero); _focus = PositionOf(lead.X,lead.Z); UpdateCamera(); }
            if (_world!.Tick%100 == 0) { int x = (int)(-_focus.X*1000),z = (int)(_focus.Z*1000); calm.CatapultShots.Add(new(_world.Tick,_world.Tick+20,x+3000,z+6000,x+45000,z,2,false)); }
        }
        if (_mission != null && OS.GetCmdlineUserArgs().Contains("--mission-shots")) RenderingServer.RenderLoopEnabled = _menuShot || _areaShot || _ending || ObjectivesOpen || _mission.Cinematic && _world!.Tick > 1300 && OS.GetCmdlineUserArgs().Contains("--scene-shots") || _missionShot >= ShotTicks.Length || _world!.Tick >= ShotTicks[_missionShot]-30 || _world.Tick < 6; // Draws only near a picture.
        // --look-post=N,distance: the Nth blighted building there is.
        if (_mission is { Cinematic: false } && Proof("look-post")?.Split(',') is { Length: 2 } sore && _world!.ConstructionSites.Values.Where(q => q.Team > 0 && q.Building != null && (_world.SiteRules(q).Name.Contains("TERRITORY") || _world.SiteRules(q).Name.Contains("_E_"))).Skip(int.Parse(sore[0])).FirstOrDefault() is { } post) { var (px,pz) = _world.SitePosition(post); _focus = PositionOf(px,pz); _distance = int.Parse(sore[1]); _zoomTarget = _distance; }
        if (_mission is { Cinematic: false } && OS.GetCmdlineUserArgs().FirstOrDefault(x => x.StartsWith("--look="))?[7..].Split(',') is { } look) { _focus = PositionOf(int.Parse(look[0])*1000,int.Parse(look[1])*1000); if (look.Length > 2) { _distance = int.Parse(look[2]); _zoomTarget = _distance; } }
        // --hover=slot: the pointer on the hero's ability; --cast=slot: he uses it at the first picture.
        if (_mission is { Cinematic: false } && OS.GetCmdlineUserArgs().FirstOrDefault(x => x.StartsWith("--hover=")) is { } hover && _world!.ActiveUnits.FirstOrDefault(u => u.Team == 0 && u.Present && u.Definition.Hero) is { } leader)
        { _selected.Clear(); _selected.Add(leader.Id); _commands.HoverProof = int.Parse(hover[8..]); _focus = UnitPosition(leader); }
        if (_mission is { Cinematic: false } && _world!.Tick == Shots[0]*20-20 && OS.GetCmdlineUserArgs().FirstOrDefault(x => x.StartsWith("--cast=")) is { } cast && _world.ActiveUnits.FirstOrDefault(u => u.Team == 0 && u.Present && u.Definition.Hero) is { } caster)
        {
            int slot = int.Parse(cast[7..]); int n = 0; foreach (var foe in _world.ActiveUnits.Where(u => u.Team > 0 && _world.Enemies(0,u.Team) && u.Present).Take(6).ToArray()) { _world.MissionPlace(foe,caster.X+(int)(4000*Math.Cos(n)),caster.Z+(int)(4000*Math.Sin(n))); n++; }
            if (caster.Ability(slot) is { } used) { caster.PurchasedAbilities?.Add(used.Id); _world.EnqueueAbility(0,[caster.Id],slot,used.SelfCast ? caster.Id : _world.ActiveUnits.First(u => u.Team > 0 && u.Present).Id); GD.Print("CAST "+used.Name); }
        }
        if (Proof("area") is { } spots && _mission is not { Cinematic: true } && _world!.Tick > int.Parse(Proof("area-at") ?? "0")*20 && !_areaShot) { _areaShot = true; AreaPictures(spots); }
        // --menu-shot: the in-game menu, its Restart question, and what Yes does.
        if (OS.GetCmdlineUserArgs().Contains("--menu-shot") && _mission is not { Cinematic: true } && _world!.Tick > 200 && !_menuShot) { _menuShot = true; GD.Print("MENU shot at "+_world.Tick); MenuPicture(); }
        // --settings-shot[=hidden|everyone]: the settings page, then the field by that rule with one's own chosen.
        if (OS.GetCmdlineUserArgs().FirstOrDefault(x => x.StartsWith("--settings-shot=")) is { } rule && _mission is { Cinematic: false } && _world!.Tick > 560)
        {
            if (!_gameMenu.Visible && _settingsShot++ == 0) { var s = _settings.Copy(); s.BarsOf = Enum.Parse<GameSettings.BarRule>(rule[16..],true); s.ButtonKeys = false; UseSettings(s); foreach (var u in _world!.ActiveUnits.Where(u => u.Team == 0 && u.Present).Take(2)) _selected.Add(u.Id); }
            if (_settingsShot == 1) { _settingsShot = 2; SettingsPicture(); }
        }
        // --pieces=x0,z0,x1,z1: what the scenery holds there, in map metres.
        if (_world!.Tick >= 41 && _pieces++ == 0 && OS.GetCmdlineUserArgs().FirstOrDefault(x => x.StartsWith("--pieces="))?[9..].Split(',').Select(int.Parse).ToArray() is { Length: 4 } zone && _scenery != null)
            foreach (var m in Descendants(_scenery).OfType<MeshInstance3D>().Where(m => m.Mesh != null)) { var b = m.GlobalTransform*m.GetAabb(); if (-b.End.X > zone[2] || -b.Position.X < zone[0] || b.Position.Z > zone[3] || b.End.Z < zone[1]) continue;
                string at = ""; for (Node? n = m; n != null && n != _scenery; n = n.GetParent()) at = n.Name+"/"+at; GD.Print($"PIECE {at} x {-b.End.X:0.0}..{-b.Position.X:0.0} z {b.Position.Z:0.0}..{b.End.Z:0.0} y {b.Position.Y:0.0}..{b.End.Y:0.0} vis {m.IsVisibleInTree()} mat {(m.GetActiveMaterial(0) is { } mt ? mt.ResourceName : "")}"); }
        // --scene-shots: a picture of every shot of every scene after the opening, slowly.
        if (OS.GetCmdlineUserArgs().Contains("--scene-shots") && _world!.Tick > 1300)
        {
            if (_mission is { Cinematic: true } film)
            {
                _speed = 4; string key = film.CameraPoint+"/"+film.Speech?.Line; if (key != _filmKey) { _filmKey = key; _filmAt = _world.Tick+22; }
                if (_filmAt > 0 && _world.Tick >= _filmAt) { _filmAt = _world.Tick+60; GetViewport().GetTexture().GetImage().SavePng($"{ProofFolder.Path}/fs-{_campaignMission!.Stem[..4]}-{_world.Tick/20}.png"); }
            }
            else { if (_filmKey != "") { _filmKey = ""; _filmAt = 0; } _speed = 8; }
        }
        // --sway: how far each walking model strays from where its unit is, in metres (a smooth walk stays put).
        if (OS.GetCmdlineUserArgs().Contains("--sway"))
        {
            foreach (var u in _world!.ActiveUnits.Where(u => u.Present && u.Moving)) if (_views.TryGetValue(u.Id,out var view) && Descendants(view.Root).OfType<Skeleton3D>().FirstOrDefault() is { } bones)
            { int hip = -1; for (int b = 0; b < bones.GetBoneCount() && hip < 0; b++) if (bones.GetBoneName(b).ToString().Contains("Pelvis")) hip = b; if (hip < 0) continue; var at = view.Root.GlobalBasis.Inverse()*(bones.GlobalTransform*bones.GetBoneGlobalPose(hip).Origin-view.Root.GlobalPosition); float d = new Vector2(at.X,at.Z).Length(); _sway[u.Definition.Name] = Math.Max(_sway.GetValueOrDefault(u.Definition.Name),d); }
            if (_world.Tick%200 == 0) GD.Print("SWAY "+string.Join(" ",_sway.Select(p => $"{p.Key[7..]} {p.Value:0.00}")));
        }
        // --behind: units of every side step behind the buildings that stand, to be seen through them.
        if (OS.GetCmdlineUserArgs().Contains("--behind") && _mission is { Cinematic: false } && _world!.Tick%20 == 10)
        {
            var walkers = _world.ActiveUnits.Where(u => u.Present).OrderBy(u => u.Team == 1 ? 0 : 1).ThenBy(u => u.Id).Take(24).ToArray(); int n = 0; var back = -_camera.GlobalBasis.Z; back.Y = 0; back = back.Normalized();
            foreach (var site in _world.ConstructionSites.Values.Where(s => s.Health > 0 && s.Building != null).OrderBy(s => { var p = _world.SitePosition(s); var f = PositionOf(p.X,p.Z)-_focus; return f.LengthSquared(); }).Take(8)) { var p = _world.SitePosition(site); for (int k = 0; k < 3 && n < walkers.Length; k++) _world.MissionPlace(walkers[(n*7)%walkers.Length],p.X-(int)(back.X*(1800+k*900)),p.Z+(int)(back.Z*(1800+k*900))); n++; }
        }
        if (_mission is { Cinematic: true } && OS.GetCmdlineUserArgs().Contains("--no-scene") && _world!.Tick%20 == 10) _world.Enqueue(PlayerTeam,[],OrderKind.MissionSkip);
        if (_mission is { Cinematic: false } && _world!.Tick >= Shots[0]*20-(OS.GetCmdlineUserArgs().Contains("--fx-once") ? 8 : 70) && OS.GetCmdlineUserArgs().FirstOrDefault(x => x.StartsWith("--fx=")) is { } fxs)
        {
            // --fx=ids: each effect in turn, once, in a row by the camera's focus, every four seconds of play.
            var ids = fxs[5..].Split(','); if (OS.GetCmdlineUserArgs().Contains("--near")) { _distance = 14; _zoomTarget = 14; } if (_fxShown < 0 || !OS.GetCmdlineUserArgs().Contains("--fx-once") && _world!.Tick >= _fxShown+60) { _fxShown = _world!.Tick; int n = 0; foreach (string id in ids) { bool loop = id.EndsWith('L'); var spot = _focus+new Vector3((n%5-2f)*_distance*.2f,0,(n/5-1f)*_distance*.23f); n++; spot.Y = _world.Navigation.GroundHeight((int)(-spot.X*1000),(int)(spot.Z*1000))/1000f; int number = int.Parse(id.TrimEnd('L')); if (_fxNames.Add(id)) GD.Print($"FX {id}\n{Effects()!.Describe(number)}"); if (_fxNames.Add(id+"*")) AddChild(new Label3D { Text = id,FontSize = 24,PixelSize = .02f,NoDepthTest = true,Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,Position = spot+new Vector3(0,-.2f,2) }); if (!loop) PlaySpellEffect(number,-1,spot); else if (!_fxLoops.Contains(number) && Effects()!.Create(number,TeamColor(1)) is { } lasting) { _fxLoops.Add(number); AddChild(lasting); lasting.Position = spot; } } }
        }
        if (_mission is { Cinematic: false } && OS.GetCmdlineUserArgs().Contains("--brawl") && _fxShown < 0 && _world!.Tick >= Shots[0]*20-50)
        {
            // --brawl: the player's own and as many enemies face to face by the camera's focus.
            _fxShown = _world.Tick; int x = (int)(-_focus.X*1000),z = (int)(_focus.Z*1000); var mine = _world.ActiveUnits.Where(u => u.Present && u.Team == PlayerTeam && u.Definition.MaxHealth > 0).OrderBy(u => u.Definition.Hero ? 0 : 1).Take(8).ToArray(); var foes = _world.ActiveUnits.Where(u => u.Present && _world.Enemies(PlayerTeam,u.Team)).GroupBy(u => u.Definition.Name).SelectMany(g => g.Take(3)).Take(8).ToArray();
            for (int i = 0; i < mine.Length; i++) _world.MissionPlace(mine[i],x-5000+i*1500,z-900); for (int i = 0; i < foes.Length; i++) _world.MissionPlace(foes[i],x-5000+i*1500,z+900); GD.Print($"BRAWL {string.Join(" ",mine.Select(u => u.Definition.Name))} against {string.Join(" ",foes.Select(u => u.Definition.Name))}");
        }
        if (_mission is { Cinematic: false } && OS.GetCmdlineUserArgs().Contains("--eggs") && _world!.Tick >= Shots[0]*20-40)
        {
            // --eggs: four spiders by the camera's focus: an egg that grows, one ripe, one hatched and one killed at the first picture.
            int x = (int)(-_focus.X*1000),z = (int)(_focus.Z*1000); var spiders = _world.Units.Where(u => u.Health > 0 && u.Definition.Name == "UNIT_E_GIANT_SPIDER").Take(4).ToArray();
            if (_fxShown < 0) { _fxShown = _world.Tick; for (int i = 0; i < spiders.Length; i++) { _world.MissionSnare(spiders[i],i == 0 || i == 3 ? Snare.EggGrowing : Snare.EggRipe); _world.MissionPlace(spiders[i],x-6000+i*4000,z); } GD.Print($"EGGS {spiders.Length}"); _eggs = spiders; foreach (var part in Descendants(_views[spiders[0].Id].Root).OfType<MeshInstance3D>().Where(p => p.Mesh != null)) GD.Print($"EGGPART {part.GetPath()} {Reforged.Rendering.ClassicLighting.Source(part.GetActiveMaterial(0))?.ResourceName}"); }
            else if (_world.Tick == Shots[0]*20) { _world.MissionStrike(_eggs[2],1); _world.MissionStrike(_eggs[3],100000); } if (_eggs.Length > 3 && _world.Tick == Shots[0]*20+30) foreach (var part in Descendants(_views[_eggs[3].Id].Root).OfType<MeshInstance3D>().Where(p => p.Mesh != null && p.IsVisibleInTree())) GD.Print($"EGGLEFT {part.GetParent().Name} {part.GetAabb()} {part.GlobalPosition}");
            if (_eggs.Length > 3) GD.Print($"EGG {_world.Tick} "+string.Join(" | ",_eggs.Select(u => $"{u.Snare} {u.HealthMilli/1000} {_views[u.Id].Clip} {_views[u.Id].State} strike {u.StrikeActive} size {_views[u.Id].Sized:0.00}")));
        }
        if (_mission is { Cinematic: false } && OS.GetCmdlineUserArgs().Contains("--mark") && _fxShown < 0 && _world!.Tick >= Shots[0]*20-4)
        {
            // --mark: the "go here" mark at several places round the camera's focus.
            _fxShown = _world.Tick; for (int n = 0; n < 15; n++) { var spot = _focus+new Vector3((n%5-2f)*_distance*.2f,0,(n/5-1f)*_distance*.23f); spot.Y = _world.Navigation.GroundHeight((int)(-spot.X*1000),(int)(spot.Z*1000))/1000f; ShowMoveMark(spot); _moveMark = null; }
        }
        if (_mission != null && ObjectivesOpen && OS.GetCmdlineUserArgs().Contains("--show-objectives") && !_objectivesPictured)
        { _objectivesPictured = true; RenderingServer.RenderLoopEnabled = true; for (int tab = 0; tab < 3; tab++) { ShowObjectivesPage(tab); await ToSignal(GetTree().CreateTimer(.4),SceneTreeTimer.SignalName.Timeout); await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng($"{ProofFolder.Path}/obj-{tab}.png"); } CloseObjectives(); }
        if (_mission is { Cinematic: false } && OS.GetCmdlineUserArgs().FirstOrDefault(x => x.StartsWith("--aim=")) is { } aim && !_constructionTargeting && _world!.Tick > Shots[0]*20-60)
        {
            // --aim=BUILDING,dx,dz: a building held over the ground so many metres off the first worker.
            var parts = aim[6..].Split(','); var worker = _world.ActiveUnits.First(u => u.Team == PlayerTeam && u.Present && _world.Workers.ContainsKey(u.Definition.Name)); _selected.Clear(); _selected.Add(worker.Id); _focus = UnitPosition(worker); UpdateCamera(); ChooseConstruction(parts[0]);
            _pointerPosition = _camera.UnprojectPosition(_focus+new Vector3(-float.Parse(parts[1]),0,float.Parse(parts[2]))); _pointerInWindow = _windowFocused = true;
        }
        if (_mission == null || !OS.GetCmdlineUserArgs().Contains("--mission-shots") || _missionShot >= ShotTicks.Length || _world!.Tick < ShotTicks[_missionShot]) return;
        if (_testNotes) GD.Print("STAND "+string.Join(" ",_world.Units.Where(u => u.Health > 0 && Math.Abs(u.X-226000) < 12000 && Math.Abs(u.Z-23000) < 12000).Take(14).Select(u => $"{u.Id}:{u.Definition.Name[7..]}t{u.Team}:{u.Order}@{u.X},{u.Z}/{UnitPosition(u).X:0.0},{UnitPosition(u).Z:0.0}/{_views.GetValueOrDefault(u.Id)?.Root.Position}")));
        string name = $"{ProofFolder.Path}/ms-{_mission.Stem[..4]}-{(ShotTicks[_missionShot]%20 == 0 ? ShotTicks[_missionShot]/20 : ShotTicks[_missionShot]):00}.png"; _missionShot++; await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(name);
        if (_missionShot == ShotTicks.Length) GetTree().Quit(0);
    }
}
public partial class Main
{
    /// <summary>--mission-build: raises what the mission asks for with its own workers, by ordinary orders.</summary>
    private void MissionBuilder()
    {
        var world = _world!; if (!OS.GetCmdlineUserArgs().Contains("--mission-build") || _mission!.Cinematic || world.Tick%100 != 0 || world.Tick < 1000) return;
        if (world.ConstructionSites.Values.Any(s => s.Team == 0 && !s.Complete && s.Health > 0)) return;
        foreach (string kind in new[] { "Mill","Foundry" })
        {
            var home = world.ConstructionSites.Values.First(s => s.Team == 0 && s.Health > 0 && world.SiteRules(s).Name.StartsWith("BUILDING_G_TOWN")); var (cx,cz) = world.SitePosition(home);
            if (world.ConstructionSites.Values.Any(s => s.Team == 0 && s.Complete && s.Health > 0 && world.SiteRules(s).DisplayName == kind)) continue;
            var site = world.ConstructionSites.Values.Where(s => s.Building == null && !s.Complete && (world.Resources[s.Resource].Kind == ResourceKind.Food) == (kind == "Mill"))
                .OrderBy(s => { var p = world.SitePosition(s); return Math.Pow(p.X-cx,2)+Math.Pow(p.Z-cz,2); }).FirstOrDefault();
            var crew = world.ActiveUnits.Where(u => u.Team == 0 && u.Present && u.Definition.Name.EndsWith("WORKER")).ToArray(); if (site == null || crew.Length == 0) return;
            if (!crew.Any(u => u.Order == OrderKind.Build)) world.Enqueue(0,[.. crew.Select(u => u.Id)],OrderKind.Build,target: site.Id); return;
        }
        foreach (string name in new[] { "BUILDING_G_DWARF_BARRACKS","BUILDING_G_TOWER","BUILDING_G_SKILLS_STRUCTURE","BUILDING_G_TOWN_CENTER_LEVEL_2","BUILDING_G_WORKER_STRUCTURE" })
        {
            bool camp = name.EndsWith("WORKER_STRUCTURE"); if (camp && world.PopulationUsed(0)+6 < world.PopulationCapacity(0)) continue;
            if (!camp && world.ConstructionSites.Values.Any(s => s.Team == 0 && s.Complete && s.Health > 0 && world.SiteRules(s).Name == name)) continue;
            var home = world.ConstructionSites.Values.FirstOrDefault(s => s.Team == 0 && s.Health > 0 && world.SiteRules(s).Name.StartsWith("BUILDING_G_TOWN_CENTER")); if (home == null) return;
            if (name.EndsWith("LEVEL_2")) { world.Enqueue(0,[home.Id],OrderKind.Upgrade,target: home.Id); return; }
            if (!world.CanStartBuilding(0,name,out string why)) { if (world.Tick%1200 == 0) GD.Print($"MISSION builder {name}: {why}"); continue; }
            var worker = world.ActiveUnits.FirstOrDefault(u => u.Team == 0 && u.Present && u.Definition.Name.EndsWith("WORKER") && u.Order != OrderKind.PlaceBuilding); if (worker == null) return;
            var (hx,hz) = world.SitePosition(home);
            for (int r = 10000; r < 45000; r += 3000)
                for (int a = 0; a < 24; a++)
                {
                    int cell = world.Navigation.Cell(hx+(int)(r*Math.Cos(a*Math.PI/12)),hz+(int)(r*Math.Sin(a*Math.PI/12)));
                    if (cell >= 0 && world.CanPlaceBuilding(0,name,cell,out _) && world.Navigation.ForBody(worker.Definition.BodyRadiusMm,worker.Definition.BodyHeightMm).Nearest(cell,radius: 4) >= 0 && _tried.Add((name,cell)))
                    { world.Enqueue(0,[worker.Id],OrderKind.PlaceBuilding,cell,world.PlaceableBuildings.IndexOf(name)); GD.Print($"MISSION {world.Tick/20}s lays {name}"); return; }
                }
        }
    }
    private readonly HashSet<(string,int)> _tried = [];
    private bool _marching; private readonly Dictionary<int,int> _jobs = [];
    /// <summary>--mission-army: trains workers and fighters by ordinary orders and leads them against the camp, building by building.</summary>
    private void MissionArmy()
    {
        var world = _world!; if (!OS.GetCmdlineUserArgs().Contains("--mission-army") || _mission!.Cinematic || world.Tick%60 != 0 || world.Tick < 1000) return;
        var own = world.ActiveUnits.Where(u => u.Team == 0 && u.Present && u.Health > 0).ToArray(); int workers = own.Count(u => u.Definition.Name.EndsWith("WORKER"));
        var army = own.Where(u => !u.Definition.Name.EndsWith("WORKER")).ToArray(); string reasons = "";
        var hands = world.ActiveUnits.Where(u => u.Team == 0 && u.Health > 0 && u.Definition.Name.EndsWith("WORKER")).ToArray();
        bool building = !_mission.Objectives.Any(o => o.Complete && o.Text == 1096);
        foreach (var producer in world.Producers.Values.Where(p => p.Team == 0))
            for (int slot = 0; slot < producer.Units.Length; slot++)
            {
                bool worker = producer.Units[slot].EndsWith("WORKER"); if (worker ? hands.Length >= 7 : building && army.Length > 8) continue; if (producer.Queue.Count > 1) break;
                if (world.CanTrain(0,producer.Id,slot,out string why)) { world.Enqueue(0,[],OrderKind.Train,slot,producer.Id); _trained[producer.Units[slot]] = _trained.GetValueOrDefault(producer.Units[slot])+1; break; }
                reasons += $" {producer.Units[slot]}: {why};";
            }
        var mines = world.ConstructionSites.Values.Where(s => s.Team == 0 && s.Complete && s.Building == null).ToArray();
        foreach (int gone in _jobs.Keys.Where(id => hands.All(u => u.Id != id)).ToArray()) _jobs.Remove(gone);
        if (mines.Length > 0) foreach (var hand in hands.Where(u => u.Present && u.Order is OrderKind.Idle or OrderKind.Gather))
        {
            var least = mines.MinBy(m => _jobs.Values.Count(j => j == m.Resource)*100+(world.Resources[m.Resource].Kind == ResourceKind.Food ? world.Economies[0].Food : world.Economies[0].Ore)/4)!.Resource;
            bool idle = hand.Order == OrderKind.Idle; if (_jobs.TryGetValue(hand.Id,out int job) && !idle && (job == least || (hand.Id+world.Tick/60)%20 != 0)) continue;
            if (!_jobs.ContainsKey(hand.Id) || !idle) _jobs[hand.Id] = least; world.Enqueue(0,[hand.Id],OrderKind.Gather,target: _jobs[hand.Id]);
        }
        if (army.Length >= 20) _marching = true; if (army.Length < 9) _marching = false;
        var centre = army.FirstOrDefault(); if (world.Tick%2400 == 0) GD.Print($"MISSION army {army.Length} workers {hands.Length} pop {world.PopulationUsed(0)}/{world.PopulationCapacity(0)} food {world.Economies[0].Food} ore {world.Economies[0].Ore} marching {_marching} trained {string.Join(", ",_trained.Select(t => t.Key[7..]+" "+t.Value))}");
        if (!_marching || centre == null) return;
        // The whole army goes to the enemy building nearest its middle, and tears it down once there.
        int mx = (int)army.Average(u => (double)u.X),mz = (int)army.Average(u => (double)u.Z); double Gap((int X,int Z) p) => Math.Sqrt(Math.Pow(p.X-mx,2)+Math.Pow(p.Z-mz,2));
        var foe = world.ConstructionSites.Values.Where(s => s.Team == 1 && s.Health > 0).OrderBy(s => Gap(world.SitePosition(s))).FirstOrDefault(); if (_foe != foe?.Id) { _foe = foe?.Id ?? -1; _sent.Clear(); }
        var at = foe != null ? world.SitePosition(foe) : world.ActiveUnits.Where(u => u.Team == 1 && u.Health > 0).Select(u => (u.X,u.Z)).OrderBy(Gap).FirstOrDefault(); bool near = foe != null && Gap(at) < 14000;
        var free = army.Where(u => u.Order is OrderKind.Idle or OrderKind.Stop || _sent.Add(u.Id)).Select(u => u.Id).ToArray(); if (free.Length == 0) return;
        world.Enqueue(0,free,near ? OrderKind.AttackStructure : OrderKind.AttackMove,near ? -1 : world.MissionCell(army[0],at.X,at.Z),near ? foe!.Id : -1);
        GD.Print($"MISSION {world.Tick/20}s {free.Length} of {army.Length} {(near ? "attack" : "march on")} {(foe != null ? world.SiteRules(foe).DisplayName : "units")} ({at.X/1000},{at.Z/1000}) from ({mx/1000},{mz/1000})");
    }
    private bool _ending; private int _endScene;
    private async void Picture(string file) { await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(file); }
    /// <summary>--end-shot --report: walks what follows a mission (box, epilogue, credits, the report's pages) and pictures each into --out=.</summary>
    private static bool _reportContinued;
    private async void ReportPictures()
    {
        RenderingServer.RenderLoopEnabled = true; string into = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--out="))?[6..] ?? "/tmp"; var clock = System.Diagnostics.Stopwatch.StartNew(); var seen = new HashSet<string>(); int shot = 0;
        async Task Shot(string name) { await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng($"{into}/{++shot}-{name}.png"); GD.Print("REPORT "+name); }
        async Task Frames(int n) { for (int k = 0; k < n; k++) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); }
        while (clock.Elapsed.TotalSeconds < 200)
        {
            await Frames(1); if (_missionEnd == null) continue;
            if (_missionEnd.GetNodeOrNull("OutcomeBox") is { } box && seen.Add("box")) { await Frames(4); await Shot("box"); ((TextureButton)box.FindChild("OK",true,false)).EmitSignal(BaseButton.SignalName.Pressed); }
            if (_missionEnd.GetNodeOrNull<Control>("Epilogue") is { } tale && seen.Add("epilogue")) { await Frames(60); await Shot("epilogue"); tale.EmitSignal(Control.SignalName.GuiInput,new InputEventMouseButton { Pressed = true }); }
            if (_missionEnd.GetNodeOrNull<Control>("Credits") is { } roll && seen.Add("credits")) { for (int k = 0; k < 4; k++) { await Frames(k == 0 ? 40 : 120); if (IsInstanceValid(roll) && !roll.IsQueuedForDeletion()) await Shot("credits"); } if (IsInstanceValid(roll) && !roll.IsQueuedForDeletion()) roll.EmitSignal(Control.SignalName.GuiInput,new InputEventMouseButton { Pressed = true }); }
            if (_missionReport is { } report)
            {
                foreach (var row in report.Rows) GD.Print($"REPORT ROW {row.Name} evil {row.Evil} score {row.Score} award {row.Award} deeds {string.Join(",",row.Deeds)}");
                await Frames(12); await Shot("report-early"); await Frames(90); for (int p = 0; p < 4; p++) { report.Turn(p); await Frames(3); await Shot("report-"+p); }
                break;
            }
        }
        GD.Print("REPORT done after "+string.Join(",",seen));
        if (OS.GetCmdlineUserArgs().Contains("--continue")) { _reportContinued = true; ContinueCampaign(); } else GetTree().Quit(0);
    }
    private async void EndPicture() { RenderingServer.RenderLoopEnabled = true; for (int n = 0; n < 3; n++) { for (int i = 0; i < (n == 0 ? 30 : 60); i++) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); GetViewport().GetTexture().GetImage().SavePng($"{ProofFolder.Path}/end-{n}.png"); } GetTree().Quit(0); }
    private int _foe = -1; private readonly HashSet<int> _sent = [];
    private readonly Dictionary<string,int> _trained = [];
}
public partial class Main
{
    /// <summary>--campaign-shots: the menu's Campaign, the film, the mission's loading and its opening, with a picture of each.</summary>
    private static int _campaignStep; private double _campaignWait; private FilmPlayer? _filmSeen;
    private async void CampaignPictures(double delta)
    {
        if (!OS.GetCmdlineUserArgs().Contains("--campaign-shots") || _loading) return;
        _campaignWait += delta; async Task Shot(string name) { await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng($"{ProofFolder.Path}/cs-{name}.png"); }
        if (_campaignStep == 0 && _mainMenu is { Visible: true } && _campaignWait > 3) { _campaignStep = 1; _campaignWait = 0; OpenCampaign(OS.GetCmdlineUserArgs().Contains("--evil")); }
        else if (_campaignStep == 1 && _campaignWait > 2) { _campaignStep = 2; _campaignWait = 0; await Shot("campaign"); GD.Print("CAMPAIGN briefing "+(_installModels!.Value.Db["Dialogue"].Get(_campaignScreen!.Missions[0].Prologue) is { } l ? SoundMilliseconds(MissionSpeechBytes(l.Int("Actor"),l.Int("Line")) ?? [0]) : -1)+" ms; "+string.Join(", ",_campaignScreen.Missions.Select(m => m.Script))); _campaignScreen!.Start(); }
        else if (_campaignStep == 2 && _campaignWait > 45) { _campaignStep = 3; _campaignWait = 0; _filmSeen = Descendants(this).OfType<FilmPlayer>().FirstOrDefault(); GD.Print($"CAMPAIGN film {_filmSeen != null} at {_filmSeen?.Position():0.0}"); await Shot("film"); Input.ParseInputEvent(new InputEventKey { Keycode = Key.Escape,Pressed = true }); }
        else if (_campaignStep == 3 && _mission != null && _world!.Tick > 60) { _campaignStep = 4; GD.Print("CAMPAIGN mission runs"); await Shot("opening"); GetTree().Quit(0); }
    }

    private (int X,int Z,int Team,int From,int[] Camp)? _camp;
    /// <summary>--camp-test=S: at that second the player's units appear 16 m off the largest enemy camp and attack it; says how many of the camp answer.</summary>
    private void CampTest(int at)
    {
        var world = _world!; if (at < 0 || world.Tick < at || _mission!.Cinematic && _camp == null) return;
        if (_camp == null)
        {
            var foes = world.ActiveUnits.Where(u => u.Team > 0 && u.Present && world.Enemies(0,u.Team)).ToArray(); if (foes.Length == 0) return;
            double Gap(SimUnit a,int x,int z) => Math.Sqrt(SimWorld.DistanceSquared(a.X,a.Z,x,z))/1000;
            var heart = foes.MaxBy(f => foes.Count(o => o.Team == f.Team && Gap(o,f.X,f.Z) < 18) )!; var mine = world.ActiveUnits.Where(u => u.Team == 0 && u.Present && !world.Workers.ContainsKey(u.Definition.Name)).ToArray();
            _camp = (heart.X,heart.Z,heart.Team,world.Tick,[.. foes.Where(o => o.Team == heart.Team && Gap(o,heart.X,heart.Z) < 25).Select(o => o.Id)]);
            foreach (var unit in mine) { unit.Invincible = true; world.MissionPlace(unit,heart.X+16000,heart.Z); }
            world.Enqueue(0,[.. mine.Select(u => u.Id)],OrderKind.AttackMove,world.Navigation.Cell(heart.X,heart.Z)); return;
        }
        var (_,_,_,from,camp) = _camp.Value; int age = world.Tick-from; if (age%40 != 0 || age > 400) return;
        var alive = camp.Select(id => world.Units[id]).Where(u => u.Health > 0).ToArray();
        GD.Print($"CAMP {_mission!.Stem} +{age/20}s team {_camp.Value.Team} camp {camp.Length} alive {alive.Length} fighting {alive.Count(u => u.Target >= 0)} standing {alive.Count(u => u.Target < 0 && u.Goal < 0)}");
        if (age is 200 or 320) foreach (var u in alive.Where(u => u.Target < 0)) GD.Print($"IDLE +{age/20} {u.Definition.Name} order {u.Order} goal {u.Goal} back {u.IdleGuardReturning} from-heart {Math.Sqrt(SimWorld.DistanceSquared(u.X,u.Z,_camp.Value.X,_camp.Value.Z))/1000:0} nearest {world.ActiveUnits.Where(m => m.Team == 0 && m.Present).Min(m => Math.Sqrt(SimWorld.DistanceSquared(u.X,u.Z,m.X,m.Z)))/1000:0.0}");
        if (age == 400) GetTree().Quit(0); if (age == 400) GetTree().Quit(0);
    }
}
