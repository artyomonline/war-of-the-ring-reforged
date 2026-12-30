using Godot;
using Reforged.Simulation;

/// <summary>--build-proof=BUILDING (with --mission-smoke): a worker is told to raise the building on spot after spot the game shows as open, with friends standing on
/// every second one; whatever does not start is told. Each foundation comes down again before the next.</summary>
public partial class Main
{
    private List<int>? _plots; private int _plot = -1,_plotAt,_plotGood; private int[] _plotCrowd = [];
    private void BuildStep()
    {
        if (Proof("build-proof") is not { } building || _mission is not { Cinematic: false } || _world!.Tick < 1000) return; var world = _world; var bank = world.Economies[0]; bank.FoodMilli = bank.OreMilli = 900_000;
        if (_plots == null)
        {
            foreach (var s in world.ConstructionSites.Values) GD.Print($"PLOT site {world.SiteRules(s).Name} team {s.Team} at {world.SitePosition(s).X/1000},{world.SitePosition(s).Z/1000} complete {s.Complete}");
            foreach (var s in world.ConstructionSites.Values.Where(s => s.Team >= 0 && s.Building != null && s.Building.StartsWith("BUILDING_G_"))) s.Team = 0;
            foreach (var s in world.ConstructionSites.Values.Where(s => s.Team == 5 && s.Building != null).ToArray()) if (s.Building!.EndsWith("TOWER")) s.Team = 0; else world.MissionBuildingHealth(s,0);
            // --build-near=x,z,NAME;...: what stands already.
            foreach (var part in (Proof("build-near") ?? "").Split(';',StringSplitOptions.RemoveEmptyEntries)) { var v = part.Split(','); int at = world.Navigation.Cell(int.Parse(v[0])*1000,int.Parse(v[1])*1000); bool up = false; for (int r = 0; r < 12 && !up; r++) up = world.RaiseForProof(0,v[2],at+r*2) || world.RaiseForProof(0,v[2],at+r*2*world.Navigation.Width); GD.Print($"PLOT raised {v[2]} {up}"); }
            var home = world.ConstructionSites.Values.LastOrDefault(s => s.Team == 0); if (home != null && !world.ActiveUnits.Any(u => u.Team == 0 && u.Present && world.MayPlace(u,building))) world.MissionSpawnForProof(0,world.Workers.Keys.First(k => k.Contains("_G_")),world.SitePosition(home).X,world.SitePosition(home).Z);
            GD.Print($"PLOT may start {world.CanStartBuilding(0,building,out string why)} {why}; radii {string.Join(" ",world.PlacementRadiusMm)}");
        }
        var worker = world.ActiveUnits.Where(u => u.Team == 0 && u.Present && world.MayPlace(u,building)).OrderBy(u => u.Id).FirstOrDefault(); if (worker == null) return;
        if (_plots == null)
        {
            _plots = []; int step = int.Parse(Proof("build-step") ?? "9"); foreach (var u in world.ActiveUnits.Where(u => u.Team == 0 && u.Present && u.Id != worker.Id)) world.Enqueue(0,[u.Id],OrderKind.Stop);
            for (int cell = 0; cell < world.Navigation.GroundCount; cell += step) if (world.CanPlaceBuilding(0,building,cell,out _,ignoreUnits: true)) _plots.Add(cell);
            var made = new List<int>(); for (int i = 0; i < 12; i++) if (world.MissionSpawnForProof(0,i < 6 ? "UNIT_G_DWARVEN_AXETHROWER" : "UNIT_G_DWARVEN_SHIELDBREAKER",worker.X,worker.Z) is { } one) made.Add(one.Id); _plotCrowd = [.. made]; GD.Print($"PLOT {_plots.Count} open spots for {building}");
        }
        if (_plot >= 0)
        {
            var (x,z) = world.Navigation.Center(_plots[_plot]); var laid = world.ConstructionSites.Values.FirstOrDefault(s => s.Team == 0 && !s.Complete && s.X == x && s.Z == z && s.Building == building); int waited = world.Tick-_plotAt;
            if (laid != null && waited >= 0 && laid.ProgressMicroTicks > 0)
            {
                if (_plotLaid < 0) _plotLaid = world.Tick; if (world.Tick-_plotLaid < 60) return;
                int within = _plotCrowd.Select(id => world.Units[id]).Count(u => !world.Navigation.CanStand(u.Node)); if (within > 0) GD.Print($"PLOT {_plot} {within} friends still within after 3 s"); _plotLaid = -1; _plotGood++; world.Enqueue(0,[worker.Id],OrderKind.CancelConstruction,target: laid.Id);
            }
            else if (waited < 1200 && (worker.Order != OrderKind.Idle || waited < 5)) return;
            else GD.Print($"PLOT {_plot} FAILED at {x/1000.0:0.0},{z/1000.0:0.0} after {waited} worker {worker.X/1000.0:0.0},{worker.Z/1000.0:0.0} {worker.Order} goal {worker.Goal} crowd {_plot%2}");
        }
        if (++_plot >= _plots.Count) { GD.Print($"PLOT done {_plotGood} of {_plots.Count}"); GetTree().Quit(); return; }
        int next = _plots[_plot]; _plotAt = world.Tick; _plotLaid = -1; if (_plot%2 == 1) world.Enqueue(0,_plotCrowd,OrderKind.Move,next); world.Enqueue(0,[worker.Id],OrderKind.PlaceBuilding,next,world.PlaceableBuildings.IndexOf(building),false);
    }
    private int _plotLaid = -1;
}

public partial class Main
{
    /// <summary>--capture-proof=x,z,siteX,siteZ: a hero who captures is sent, by a click, at a foe's tower that was seen once and lies in the grey.</summary>
    private int _captor = -1,_scout = -1,_capFrom;
    private void CaptureStep()
    {
        if (Proof("capture-proof") is not { } wanted || _mission is not { Cinematic: false } || _world!.Tick < 1000) return; var world = _world; if (_capFrom == 0) _capFrom = world.Tick; int now = world.Tick-_capFrom+1000; var n = wanted.Split(',').Select(v => int.Parse(v)*1000).ToArray();
        var site = world.ConstructionSites.Values.Where(s => s.Building != null && s.Health > 0).OrderBy(s => SimWorld.DistanceSquared(s.X,s.Z,n[2],n[3])).First();
        if (now == 1000) { _scout = world.MissionSpawnForProof(0,"UNIT_G_DWARVEN_AXETHROWER",n[2],n[3]-14000)!.Id; _captor = world.MissionSpawnForProof(0,"UNIT_G_HERO_GIMLI",n[0],n[1])!.Id; GD.Print($"CAPTURE {site.Building} team {site.Team} at {site.X/1000},{site.Z/1000}"); }
        var gimli = _captor >= 0 ? world.Units[_captor] : null; if (gimli == null) return; gimli.HealthMilli = gimli.MaxHealth*1000L; var ability = gimli.Definition.Abilities!.First(a => a.Kind == AbilityKind.Capture);
        if (now < 1040) { world.Economies[0].Fate = 20; if (now == 1010) world.EnqueueAbilityPurchase(0,_captor,ability.Slot); }
        if (now == 1040) world.Units[_scout].HealthMilli = 0; if (now < 1140) return;
        if (now == 1140)
        {
            var nav = world.Navigation.ForBody(gimli.Definition.BodyRadiusMm,gimli.Definition.BodyHeightMm); for (int z = 200; z >= 120; z -= 2) { string row = $"CAPMAP {z,4} "; for (int x = 120; x < 192; x++) { int c = world.Navigation.Cell(x*1000+500,z*1000+500); row += c < 0 ? ' ' : !nav.CanStand(c) ? '#' : nav.IsConnected(c,gimli.Node) ? '.' : 'o'; } GD.Print(row); }
            GD.Print($"CAPROAD {string.Join(" ",_campaign!.Roadblocks.Select(r => $"{r.Key}:{world.Navigation.IsObstacleActive(Reforged.Install.PackMap.RoadblockBase+r.Key)}:row{r.Value[0].Row}:{r.Value[0].From%256}"))}");
            _focus = PositionOf(site.X,site.Z); UpdateCamera(); var at = _camera.UnprojectPosition(PositionOf(site.X,site.Z)+Vector3.Up*2); _pendingAbilityCaster = _captor; _pendingAbilitySlot = ability.Slot; _orders.Begin(OrderKind.UseAbility);
            GD.Print($"CAPTURE sight {SightOf(site)} structure under the click {StructureAt(at)?.Id} is {site.Obstacle} valid {world.ValidCaptureTarget(gimli,ability,site.Id)} ready {gimli.AbilityReadyAt[ability.Slot] <= world.Tick}"); TargetAbility(at); GD.Print("CAPTURE says "+_status);
        }
        if (now%40 == 2) GD.Print($"CAPTURE t{world.Tick} {gimli.Order} at {gimli.X/1000.0:0.0},{gimli.Z/1000.0:0.0} goal {gimli.Goal} site team {site.Team}"); if (site.Team == 0 || now > 2400) GetTree().Quit();
    }
}
