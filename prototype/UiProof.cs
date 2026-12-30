using Godot;
using Reforged.Simulation;

/// <summary>--ui-proof (with --mission-smoke): walks the console and the building mode through their looks and pictures each into the temporary folder ("ui")</summary>
public partial class Main
{
    private int _proof = -1,_proofAt,_flagAt;
    /// <summary>--crowd-perf (with --profile): a hundred of the player's units under the eye, set on by a foe's thirty; the profile tells what a frame costs.</summary>
    private int _perfAt = -1,_perfFrames;
    private void PerfStep()
    {
        if (!OS.GetCmdlineUserArgs().Contains("--crowd-perf") || _mission is not { Cinematic: false }) return; var world = _world!; if (world.Tick < 1000) { RenderingServer.RenderLoopEnabled = world.Tick < 6; return; }
        _speed = 1; RenderingServer.RenderLoopEnabled = true;
        if (_perfAt < 0)
        {
            _perfAt = world.Tick; var one = world.ActiveUnits.First(u => u.Team == 0 && u.Present); int foe = world.ActiveUnits.Where(u => u.Team > 0 && world.Enemies(0,u.Team)).Select(u => u.Team).FirstOrDefault(1);
            string[] kinds = ["UNIT_G_DWARVEN_AXETHROWER","UNIT_G_DWARVEN_SHIELDBREAKER","UNIT_G_DWARVEN_WORKER"]; for (int i = 0; i < 95; i++) world.MissionSpawnForProof(0,kinds[i%3],one.X,one.Z);
            for (int i = 0; i < 30; i++) world.MissionSpawnForProof(foe,"UNIT_E_ORC_SLASHER",one.X+14000,one.Z);
            _focus = PositionOf(one.X,one.Z); UpdateCamera(); foreach (var u in world.ActiveUnits.Where(u => u.Team == 0 && u.Present).Take(40)) _selected.Add(u.Id); GD.Print($"PERF units {world.ActiveUnits.Count()}"); SimProfiler.Take();
        }
        if (world.Tick > _perfAt+(int.TryParse(Proof("crowd-perf-for"),out int most) ? most : 200)) { if (_perfAt == int.MaxValue-9999) return; Picture(ProofFolder.Path+"/perf.png"); foreach (var part in SimProfiler.Take().Take(40)) GD.Print($"COST {part.Name} {part.Ms/Math.Max(1,_perfFrames):0.000} ms a frame, {part.Calls} calls"); GD.Print($"COST frames {_perfFrames}"); GetTree().Quit(); } _perfFrames++;
        if (_perfFrames == 1) { RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(),true); }
        // What the picture itself takes: whole, then without one thing after another.
        int turn = _perfFrames/14; if (_perfFrames%14 == 0)
        {
            var units = _views.Values.Where(v => v.Shown).Select(v => v.Root).ToArray(); var sun = Descendants(GetNode(".")).OfType<DirectionalLight3D>().ToArray(); var skins = units.SelectMany(u => Descendants(u).OfType<MeshInstance3D>()).Where(m => m.IsVisibleInTree()).ToArray();
            GD.Print($"DRAW {(turn-1) switch { 0 => "whole",1 => "no shadows",2 => "no overlays",3 => "no units",_ => "no scenery" }} calls {Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame)} objects {Performance.GetMonitor(Performance.Monitor.RenderTotalObjectsInFrame)} triangles {Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame)} cpu {RenderingServer.ViewportGetMeasuredRenderTimeCpu(GetViewport().GetViewportRid()):0.0} setup {RenderingServer.GetFrameSetupTimeCpu():0.0} | shown units {units.Length} meshes {skins.Length} surfaces {skins.Sum(m => m.Mesh?.GetSurfaceCount() ?? 0)} skinned {skins.Count(m => m.Skin != null)} overlays {skins.Count(m => m.MaterialOverlay != null)} nextpass {skins.Sum(m => Enumerable.Range(0,m.Mesh?.GetSurfaceCount() ?? 0).Count(i => m.GetActiveMaterial(i)?.NextPass != null))} nodes {GetTree().GetNodeCount()}");
            if (turn == 1) foreach (var l in sun) { GD.Print($"DRAW reach {l.DirectionalShadowMaxDistance} {l.DirectionalShadowMode} distance {_distance}"); l.ShadowEnabled = false; } if (turn == 2) foreach (var m in skins) { m.MaterialOverlay = null; } if (turn == 3) foreach (var u in units) u.Scale = Vector3.Zero; if (turn == 4 && _scenery != null) _scenery.Visible = false;
        }
    }
    /// <summary>--catapult-proof: the Ancient Catapult nearly whole with workers at it, then what its panel, its look and its throw are like, into the temporary folder ("ct").</summary>
    private int _armAt = -1,_armShot,_armPhase;
    private void ArmStep()
    {
        if (!OS.GetCmdlineUserArgs().Contains("--catapult-proof") || _mission is not { Cinematic: false } mission) return; var world = _world!; if (world.Tick < 1100) { RenderingServer.RenderLoopEnabled = world.Tick < 6; return; }
        var arm = world.ConstructionSites.Values.First(s => s.Building == SimWorld.CatapultName); var (x,z) = world.SitePosition(arm);
        void Shot(string name) { RenderingServer.RenderLoopEnabled = true; Picture($"{ProofFolder.Path}/ct/{_armShot++:00}-{name}.png"); GD.Print($"ARM {world.Tick} {name} team {arm.Team} complete {arm.Complete} health {arm.Health} ready {world.MissionCatapultReady(arm.Id,0,out int s)} {s}"); }
        if (_armAt < 0)
        {
            _armAt = world.Tick; _speed = 4; GD.Print($"ARM first team {arm.Team} complete {arm.Complete} health {arm.Health}"); for (int i = 0; i < 14; i++) world.MissionSpawnForProof(0,"UNIT_G_DWARVEN_WORKER",x+18000,z);
            arm.Team = 0; arm.Health = Math.Max(arm.Health,7600); world.Enqueue(0,[.. world.ActiveUnits.Where(u => u.Team == 0 && u.Present && u.Definition.Name.EndsWith("WORKER")).TakeLast(14).Select(u => u.Id)],OrderKind.Build,-1,arm.Id);
        }
        int since = world.Tick-_armAt; RenderingServer.RenderLoopEnabled = since%100 > 90; if (since%100 < 95) _armShown = false; if (since%100 >= 96 && !_armShown) { _armShown = true; _focus = PositionOf(x,z); _distance = 40; _zoomTarget = 40; UpdateCamera(); if (arm.Team == 0 && _selectedStructure != arm.Obstacle) { _selected.Clear(); _selectedStructure = arm.Obstacle; } Shot(arm.Complete ? "whole" : "raising"); }
        if (_armPhase == 0 && world.MissionCatapultReady(arm.Id,0,out _) && since > 200)
        {
            _armPhase = 1; var mark = world.ConstructionSites.Values.Where(s => s.Team > 0 && s.Health > 0 && world.Enemies(0,s.Team)).OrderBy(s => s.Id).First(); var (mx,mz) = world.SitePosition(mark); _armMark = mark.Id; _armFired = world.Tick; GD.Print($"ARM throws at {world.SiteRules(mark).Name} {mark.Health}, explored {world.IsExplored(0,mx,mz)}"); world.MissionReveals.Add((0,mx,mz,20000)); ChooseCatapult(); GD.Print($"ARM pending {_pendingCatapult}"); CancelTargeting();
        }
        if (_armPhase == 1 && world.Tick == _armFired+40) { var mark = world.ConstructionSites[_armMark]; var (mx,mz) = world.SitePosition(mark); world.Enqueue(0,[],OrderKind.SetRallyPoint,world.Navigation.Cell(mx,mz),arm.Id); _armPhase = 2; }
        if (_armPhase == 2 && world.Tick-_armFired is > 210 and < 330 && world.Tick%10 == 0)
        {
            var fell = mission.CatapultShots.LastOrDefault(c => !c.Up && c.Size > 1); if (fell != null) { _speed = 1; RenderingServer.RenderLoopEnabled = true; _armShown = true; _focus = PositionOf(fell.X,fell.Z); _distance = 40; _zoomTarget = 40; UpdateCamera(); Shot($"fall{world.Tick-fell.Tick}"); }
        }
        if (_armPhase == 2 && world.Tick > _armFired+430) { GD.Print($"ARM mark stands {world.ConstructionSites.ContainsKey(_armMark)} reload {world.MissionReload.GetValueOrDefault(arm.Id)-world.Tick}"); _armPhase = 3; }
        if (since > 1700) GetTree().Quit();
    }
    private bool _armShown; private int _armMark,_armFired;
    /// <summary>--queue-proof: a stronghold's line from order to end, a cancel's refund, and a demolition's.</summary>
    private int _lineAt = -1; private string _lineWas = "";
    private void LineStep()
    {
        if (!OS.GetCmdlineUserArgs().Contains("--queue-proof") || _mission is not { Cinematic: false }) return; var world = _world!; if (world.Tick < 1000) return; var bank = world.Economies[0]; var seat = world.ConstructionSites.Values.Where(s => s.Team == 0 && s.Complete).OrderByDescending(s => world.SiteMaxHealth(s)).FirstOrDefault(); if (seat == null) { GD.Print("LINE the seat is gone"); GetTree().Quit(); return; }
        string Now() => $"food {bank.FoodMilli/1000} ore {bank.OreMilli/1000} units {world.ActiveUnits.Count(u => u.Team == 0 && u.Present)} at {world.SiteRules(seat).Name} line {string.Join(" ",seat.Works.Select(w => w.Name.Split('_')[^1]))}";
        if (_lineAt < 0) { _lineAt = world.Tick; bank.FoodMilli = bank.OreMilli = 900_000; GD.Print("LINE start "+Now()); world.Enqueue(0,[],OrderKind.Train,0,seat.Id); world.Enqueue(0,[],OrderKind.Upgrade,-1,seat.Id); for (int i = 0; i < 7; i++) world.Enqueue(0,[],OrderKind.Train,0,seat.Id); }
        if (world.Tick == _lineAt+40) { world.Enqueue(0,[],OrderKind.CancelTraining,6,seat.Id); world.Enqueue(0,[],OrderKind.CancelTraining,5,seat.Id); }
        string now = Now(); if (now != _lineWas) { _lineWas = now; GD.Print($"LINE {(world.Tick-_lineAt)/20.0:0.0}s {now}"); }
        if (world.Tick > _lineAt+100 && seat.Works.Count == 0 && _lineAt >= 0) { GD.Print("LINE demolish"); world.Enqueue(0,[],OrderKind.Demolish,target: seat.Id); _lineAt = world.Tick; }
    }
    /// <summary>--tree-proof: three of the player's units behind a leafy tree; the tree before and after, into the temporary folder ("ui")</summary>
    private int _leafAt = -1;
    private void LeafStep()
    {
        if (!OS.GetCmdlineUserArgs().Contains("--tree-proof") || _mission is not { Cinematic: false }) return; var world = _world!; if (world.Tick < 1000) { RenderingServer.RenderLoopEnabled = world.Tick < 6; return; }
        _speed = 1; if (_leafAt < 0)
        {
            _leafAt = world.Tick; var own = world.ActiveUnits.Where(u => u.Team == 0 && u.Present).Take(3).ToArray(); var from = own[0]; var tree = ThinTrees().Values.SelectMany(l => l).Distinct().OrderBy(t => t.Meshes[0].GlobalPosition.DistanceTo(PositionOf(from.X,from.Z))).First(); var at = tree.Meshes[0].GlobalPosition;
            GD.Print($"LEAF {tree.Meshes[0].Name} least {tree.Least} at {at}"); _focus = at; UpdateCamera(); var away = (at-_camera.GlobalPosition) with { Y = 0 }; away = away.Normalized(); int n = 0;
            foreach (var unit in own) { var p = at+away*4+new Vector3(away.Z,0,-away.X)*(n++*2-2); int cell = world.Navigation.Nearest(world.Navigation.Cell((int)(-p.X*1000),(int)(p.Z*1000)),radius: 40); var (x,z) = world.Navigation.Center(cell); world.MissionPlaceForProof(unit,x,z); }
        }
        if (world.Tick == _leafAt+3) Picture(ProofFolder.Path+"/ui/tree-0.png"); if (world.Tick == _leafAt+20) Picture(ProofFolder.Path+"/ui/tree-1.png"); if (world.Tick == _leafAt+60) Picture(ProofFolder.Path+"/ui/tree-2.png"); if (world.Tick > _leafAt+66) GetTree().Quit(); RenderingServer.RenderLoopEnabled = true;
    }
    /// <summary>--flag-proof: the player's largest building close by, twenty pictures a second into the temporary folder ("fl").</summary>
    private void FlagStep()
    {
        if (!OS.GetCmdlineUserArgs().Contains("--flag-proof")) return; if (_mission is not { Cinematic: false } || _world!.Tick < 1000) { RenderingServer.RenderLoopEnabled = _world!.Tick < 6; return; }
        _speed = 1; RenderingServer.RenderLoopEnabled = true; if (_flagAt == 0) { var seat = _world.ConstructionSites.Values.Where(s => s.Team == 0).OrderByDescending(s => _world.SiteMaxHealth(s)).First(); var (x,z) = _world.SitePosition(seat); _focus = PositionOf(x,z); UpdateCamera(); }
        if (_flagAt++ > 30) Picture($"{ProofFolder.Path}/fl/{_flagAt-31:000}.png"); if (_flagAt > 72) GetTree().Quit();
    }
    private void ProofStep()
    {
        if (!OS.GetCmdlineUserArgs().Contains("--ui-proof") || _mission is not { Cinematic: false } mission || _world!.Tick < 1000) { if (OS.GetCmdlineUserArgs().Contains("--ui-proof")) RenderingServer.RenderLoopEnabled = _world!.Tick < 6; return; }
        _speed = 1; var world = _world; if (_proofAt++ % 12 == 11) { Picture($"{ProofFolder.Path}/ui/{_proof:00}.png"); return; }
        RenderingServer.RenderLoopEnabled = _proofAt%12 >= 8; if (_proof == 18 && _proofAt%12 == 8) ShowGroundCommandFeedback(_focus); if (_proofAt%12 != 1) return; _proof++; if (_proof > 22) { GetTree().Quit(); return; }
        var bank = world.Economies[0]; bank.FoodMilli = bank.OreMilli = 900_000; var seat = world.ConstructionSites.Values.Where(s => s.Team == 0).OrderByDescending(s => world.SiteRules(s).Name.Contains("TOWN_CENTER")).First(); var (cx,cz) = world.SitePosition(seat);
        void Take(Func<SimUnit,bool> which,int most = 99) { _selected.Clear(); _selectedStructure = null; foreach (var u in world.ActiveUnits.Where(u => u.Team == 0 && u.Present && which(u)).Take(most)) _selected.Add(u.Id); }
        void Aim(int x,int z) { _focus = PositionOf(x,z); UpdateCamera(); _pointerPosition = _camera.UnprojectPosition(PositionOf(x,z)); _pointerInWindow = true; }
        bool dark = EvilTeam(PlayerTeam); string camp = dark ? "BUILDING_E_ORC_BARRACKS" : "BUILDING_G_WORKER_STRUCTURE"; GD.Print($"PROOF {_proof} tick {world.Tick}");
        switch (_proof)
        {
            case 0: Take(u => world.IsBuilder(u),1); _focus = PositionOf(cx,cz); UpdateCamera(); break;
            case 1:
                ChooseConstruction(camp); int open = Enumerable.Range(0,400).Select(i => world.Navigation.Cell(cx+(int)(Math.Cos(i*.7)*(9000+i*40)),cz+(int)(Math.Sin(i*.7)*(9000+i*40)))).FirstOrDefault(c => c >= 0 && world.CanPlaceBuilding(0,camp,c,out _,true));
                var (ox,oz) = world.Navigation.Center(open); Aim(ox,oz); break;
            case 2: Aim(cx+7000,cz); break;
            case 3: Aim(cx+27000,cz); break;
            case 4: ChooseConstruction(dark ? "BUILDING_E_BLACKSMITH" : "BUILDING_G_BLACKSMITH"); var ore = world.Resources.Values.Where(r => r.Kind == ResourceKind.Ore).OrderBy(r => SimWorld.DistanceSquared(r.X,r.Z,cx,cz)).First(); Aim(ore.X,ore.Z); break;
            case 5: CancelTargeting(); Take(_ => false); _selectedStructure = seat.Obstacle; Aim(cx,cz); break;
            case 6: Take(_ => true); break;
            case 7: FocusCard(world.ActiveUnits.Where(u => u.Team == 0).OrderByDescending(u => u.Definition.Name.Contains(dark ? "SLASHER" : "AXETHROWER")).First().Id); break;
            case 8: Take(u => world.IsBuilder(u)); break;
            case 9: bank.Fate = 3; Take(_ => true); break;
            case 10: bank.Fate = 11; break;
            case 11:
                foreach (var r in world.Resources.Values.OrderBy(r => SimWorld.DistanceSquared(r.X,r.Z,cx,cz)).Take(3))
                { Aim(r.X,r.Z); var at = _pointerPosition; var said = new List<string>(); for (int dy = -60; dy <= 40; dy += 20) for (int dx = -40; dx <= 40; dx += 20) { _pointerPosition = at+new Vector2(dx,dy); UpdatePointerHover(); said.Add(HoverCursor()?[..3] ?? "-"); } GD.Print($"POINT {r.Kind} {string.Join(' ',said)}"); }
                break;
            case 12: case 13: case 14:
                CancelTargeting(); Take(_ => true); if (_proof == 12) { int hurt = 0; foreach (var u in world.ActiveUnits.Where(u => u.Team == 0 && u.Present)) if (hurt++%3 == 0) u.HealthMilli = u.HealthMilli*2/5; if (world.Producers.TryGetValue(seat.Id,out var maker) && maker.Units.Length > 0) for (int s = 0; s < 3; s++) world.Enqueue(0,[],OrderKind.Train,s,seat.Id); }
                { var set = _settings.Copy(); set.BarsOf = (GameSettings.BarRule)(_proof-12); UseSettings(set); } Aim(cx,cz); _pointerInWindow = false; break;
            case 15: foreach (var t in world.Techniques) if (world.NeverLearned(0,t.Name)) GD.Print($"POINT never {t.Name} at {t.Building} needs {t.Prerequisite} after {t.Previous}"); else GD.Print($"POINT open {t.Name} at {t.Building} needs {t.Prerequisite}");
                { var set = _settings.Copy(); set.BarsOf = GameSettings.BarRule.Wounded; UseSettings(set); } break;
            case 16: Take(_ => false); _selectedStructure = seat.Obstacle; Aim(cx,cz); _pointerInWindow = false; for (int s = 0; s < 3; s++) world.Enqueue(0,[],OrderKind.Train,0,seat.Id); world.Enqueue(0,[],OrderKind.Upgrade,-1,seat.Id); world.Enqueue(0,[],OrderKind.Train,0,seat.Id); break;
            case 17: _selectedStructure = seat.Obstacle; GD.Print($"PROOF works {string.Join(" ",seat.Works.Select(w => w.Kind+":"+w.Name))}"); ChooseDemolish(); break;
            case 18: CancelTargeting(); Take(_ => true,3); { int cell = Enumerable.Range(0,world.Navigation.GroundCount).Where(c => world.Navigation.CanStand(c)).OrderBy(c => { var (x,z) = world.Navigation.Center(c); return Math.Abs(SimWorld.DistanceSquared(x,z,cx,cz)-70000L*70000); }).First(); var (x,z) = world.Navigation.Center(cell); Aim(x,z); _pointerInWindow = false; ShowGroundCommandFeedback(PositionOf(x,z)); } break;
            case 19: Take(_ => false); foreach (var c in Enumerable.Range(0,400).Select(i => world.Navigation.Cell(cx+(int)(Math.Cos(i*.7)*(9000+i*40)),cz+(int)(Math.Sin(i*.7)*(9000+i*40))))) if (c >= 0 && world.CanPlaceBuilding(0,"BUILDING_G_WORKER_STRUCTURE",c,out _,true) && world.RaiseForProof(0,"BUILDING_G_WORKER_STRUCTURE",c)) { var made = world.ConstructionSites.Values.Last(); made.Complete = false; made.Health = world.SiteMaxHealth(made)/2; _selectedStructure = made.Obstacle; Aim(made.X,made.Z); _pointerInWindow = false; break; } break;
            case 20: _gameMenu.Open(_commands.Art,_settings,_commands.ScalePercent,true); _gameMenu.ShowSettings(); break;
            case 21: _gameMenu.Close(); _missionEnd = new Control(); _missionLayer!.AddChild(_missionEnd); _missionEnd.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect); TellOutcome("You have been defeated!",() => { }); break;
            case 22: break;
            default: GetTree().Quit(); break;
        }
    }
}

public partial class Main
{
    /// <summary>--seat-proof: how deep the ground bites into buildings where the player may place them, by the middle's height and as they are seated now.</summary>
    private void SeatStep()
    {
        if (!OS.GetCmdlineUserArgs().Contains("--seat-proof") || _world!.Tick != 1000) return; var world = _world;
        foreach (string name in world.PlaceableBuildings)
        {
            var rule = world.Placements[name]; int n = 0; float was = 0,now = 0,worstWas = 0,worstNow = 0,gap = 0;
            for (int cell = 0; cell < world.Navigation.GroundCount; cell += 7)
            {
                if (world.PlacementFootprint(name,cell) is not { } plot || world.CoveredCells(plot).Any(c => !world.Navigation.CanStand(c) || world.BuildingGround is { } g && !g[c])) continue;
                var (x,z) = world.Navigation.Center(cell); float middle = PositionOf(x,z).Y,seat = BuildingSeat(name,x,z).Y,top = rule.Polygon.Max(p => world.Navigation.GroundHeight(x+p.X*9/10,z+p.Z*9/10))/1000f,low = rule.Polygon.Min(p => world.Navigation.GroundHeight(x+p.X*9/10,z+p.Z*9/10))/1000f;
                n++; was += Math.Max(0,top-middle); now += Math.Max(0,top-seat); worstWas = Math.Max(worstWas,top-middle); worstNow = Math.Max(worstNow,top-seat); gap = Math.Max(gap,seat-_modelBases.GetValueOrDefault(name)-low);
            }
            if (n > 0) GD.Print($"SEAT {name} spots {n} sunk {was/n:0.00} -> {now/n:0.00} worst {worstWas:0.0} -> {worstNow:0.0} base {_modelBases.GetValueOrDefault(name):0.0} worst gap under {gap:0.0}");
        }
        GetTree().Quit();
    }

    /// <summary>--pick-proof: a double click takes its kind on the screen only; a card's double click brings the view to its unit; a card held takes the view along.</summary>
    private int _pickAt = -1,_pickStep,_pickOne; private Vector2 _pickPoint;
    private void PickStep()
    {
        if (!OS.GetCmdlineUserArgs().Contains("--pick-proof") || _mission is not { Cinematic: false }) return; var world = _world!; if (world.Tick < 1000) { RenderingServer.RenderLoopEnabled = world.Tick < 6; return; } _speed = 1;
        if (_pickAt < 0)
        {
            _pickAt = world.Tick; var lead = world.ActiveUnits.First(u => u.Team == 0 && u.Present); const string kind = "UNIT_G_GONDOR_SWORDSMAN"; for (int i = 0; i < 4; i++) world.MissionSpawnForProof(0,kind,lead.X+i*1500,lead.Z);
            _pickOne = world.MissionSpawnForProof(0,kind,lead.X,lead.Z)!.Id; world.MissionSpawnForProof(0,"UNIT_G_DWARVEN_AXETHROWER",lead.X+3000,lead.Z+2000); return;
        }
        int since = world.Tick-_pickAt; if (since < 10*(_pickStep+1)) return; var one = world.Units[_pickOne]; int far = world.ActiveUnits.Count(u => u.Team == 0 && u.Definition.Name == one.Definition.Name && u.Present);
        void Say(string what) => GD.Print($"PICK {_pickStep} {what}: selected {_selected.Count} of {far} of the kind, view {_focus.DistanceTo(UnitPosition(one)):0.0} m from him");
        switch (_pickStep++)
        {
            case 0: _focus = UnitPosition(one); _distance = 26; _zoomTarget = 26; UpdateCamera(); break;
            case 1: world.MissionPlaceForProof(world.ActiveUnits.First(u => u.Team == 0 && u.Id != one.Id && u.Definition.Name == one.Definition.Name),one.X-60000,one.Z); break;
            case 2: { var at = _camera.UnprojectPosition(UnitPosition(one)+Vector3.Up); Click(at); Say("one click"); Click(at,doubleClick: true); Say("double click"); break; }
            case 3: Say("after it"); _focus += new Vector3(-30,0,20); UpdateCamera(); Say("view moved off"); break;
            case 4: if (_commands.CardAt(_pickOne) is { } card) { Click(card); Say("a card's click"); if (_commands.CardAt(_pickOne) is { } same) Click(same,doubleClick: true); Say("a card's double click"); } else Say("NO CARD"); break;
            case 5: _focus += new Vector3(-30,0,20); UpdateCamera(); Say("off again"); world.Enqueue(0,[_pickOne],OrderKind.Move,world.Navigation.Cell(one.X+20000,one.Z)); if (_commands.CardAt(_pickOne) is { } held) { _pickPoint = held; Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left,Pressed = true,Position = held,GlobalPosition = held }); } break;
            case 6: Press(_pickPoint); Say("pressed "+Input.IsMouseButtonPressed(MouseButton.Left)); break;
            case 7: case 8: case 9: case 10: Say("held"); break;
            case 11: Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left,Pressed = false,Position = _pickPoint,GlobalPosition = _pickPoint }); break;
            case 12: case 13: Say("let go"); break;
            case 14: GetTree().Quit(); break;
        }
    }
}
