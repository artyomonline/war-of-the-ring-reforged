namespace Reforged.Simulation;

/// <summary>A mission's war party: its members, what it was sent against, and the orders it still has.</summary>
public sealed class MissionParty(uint id,int team,bool charge)
{
    public sealed record Step(int Type,OrderKind Kind,uint Target,int Radius);
    public uint Id { get; } = id;
    public int Team { get; } = team;
    public bool Charge { get; } = charge;
    public List<int> Members { get; } = [];
    public List<Step> Orders { get; } = [];
    /// <summary>What it does when it has no orders left.</summary>
    public Step? Goal { get; set; }
    public bool Waits { get; set; }
    public bool Had { get; set; }
    public int OrderedAt { get; set; } = -1;
}

/// <summary>A place units keep coming from while it runs.</summary>
public sealed class MissionGenerator(int team,string unit,uint at,int interval,int low,int high)
{
    public int Team { get; } = team;
    public string Unit { get; } = unit;
    public uint At { get; } = at;
    public int Interval { get; } = Math.Max(1,interval);
    public int Low { get; } = low;
    public int High { get; } = high;
    public List<int> Alive { get; } = [];
    public bool Running { get; set; }
    public bool Filling { get; set; } = true;
    public int NextTick { get; set; }
    /// <summary>0 a path, 3 a player to attack, 4 a point to defend.</summary>
    public int Mode { get; set; } = -1;
    public List<uint> Path { get; } = [];
    public int Player { get; set; }
    public int Radius { get; set; }
    public bool Deleted { get; set; }
}

public sealed partial class MissionRuntime
{
    private readonly HashSet<uint> _muted = [];
    private readonly List<(uint Kind,uint A,uint B,int From,Func<int,bool> Test)> _tests = [];
    private readonly List<(int Tick,int Order,uint Id)> _systemTimers = [];
    private readonly SortedDictionary<uint,MissionParty> _armies = [];
    private uint _nextArmy;
    private readonly List<MissionGenerator> _generators = [];
    private readonly List<List<int>> _groups = [];
    private readonly Dictionary<int,int> _lost = []; private readonly Dictionary<(int,int),int> _lostTo = []; private readonly HashSet<int> _counted = [];
    private readonly List<(int Tick,int Team,int X,int Z,int Reach)> _shots = [];
    private readonly SortedDictionary<int,(int Follow,int X,int Z)> _guards = [];
    private readonly SortedDictionary<int,(int Tick,int Gear)> _casts = [];
    private int _scriptTimer = -1;

    /// <summary>Clips a script plays on its units: the source animation state, since when, and whether it repeats.</summary>
    public SortedDictionary<int,(int State,int Tick,bool Loop)> Poses { get; } = [];
    /// <summary>The state a script plays on a thing of the map (the gates of Dol Guldur), since when, and whether it repeats.</summary>
    public SortedDictionary<uint,(int State,int Tick,bool Loop)> ObjectPoses { get; } = [];
    /// <summary>Objects with a second look (the tower of Minas Ithil and Minas Morgul): from which share of it to which, since when, how long.</summary>
    public SortedDictionary<uint,(double From,double To,int Tick,int Ms)> SecondLooks { get; } = [];
    public double SecondLook(uint thing,double tick) => SecondLooks.TryGetValue(thing,out var f) ? f.Ms <= 0 ? f.To : f.From+(f.To-f.From)*Math.Clamp((tick-f.Tick)*1000/SimWorld.TicksPerSecond/f.Ms,0,1) : 0;
    public int RightPortraitActor { get; private set; } = -1;
    public bool RightPortraitShown { get; private set; }
    /// <summary>The unit whose portrait it is: it is shown as it stands on the field (the caught ranger in his cocoon).</summary>
    public int PortraitUnit { get; private set; } = -1;
    public int RightPortraitUnit { get; private set; } = -1;
    public int Boundary { get; private set; } = -1;
    public (float Left,float Right,float Bottom,float Top)? CameraLimits => Boundary >= 0 && Boundary < _data.Boundaries.Count ? _data.Boundaries[Boundary].Limits : _data.Boundaries.Where(b => b.Name == "DEFAULT_CAMERA_BOUNDARY").Select(b => ((float,float,float,float)?)b.Limits).FirstOrDefault();
    public List<(int Tick,int Kind,string Unit)> Voices { get; } = [];
    public List<(int Tick,float Seconds,float Strength)> Shakes { get; } = [];
    public List<(int Tick,uint Thing,float Seconds,int Times)> Flashes { get; } = [];
    public SortedDictionary<(uint Thing,int Gear),(int X,int Z,int PerSecond)> Burning { get; } = [];
    public int ScriptTimerTick => _scriptTimer;
    public List<(int Tick,string Text)> Messages { get; } = [];
    public List<(int Tick,int Effect,int X,int Z,int Serial)> Effects { get; } = [];
    public HashSet<int> StoppedEffects { get; } = [];
    private int _effectSerial;
    public List<CatapultStone> CatapultShots { get; } = [];
    /// <summary>One stone of the Ancient Catapult in the air between two moments: going up off its arm, or coming down on the field.</summary>
    public readonly record struct CatapultStone(int Tick,int Until,int X,int Z,int FromX,int FromZ,float Size,bool Up);
    /// <summary>BuildingSetCatapultInNoWaitMode: the stones of a scene fall at once.</summary>
    private bool _catapultWaits = true;
    public int FollowUnit { get; private set; } = -1;
    public (int Team,int Kind)? Techs { get; private set; }
    /// <summary>Walls the map can put up and take down, by number (SetRoadblockPassability).</summary>
    public Action<int,bool>? Roadblock { get; set; }
    /// <summary>Sides the game's own opponent should run, once a script lets it train and build.</summary>
    public SortedDictionary<int,HashSet<string>> Opponents { get; } = [];

    /// <summary>For tests: an event of the script's before its time.</summary>
    public void Raise(uint kind,uint a,uint b) => _events.Enqueue((kind,a,b));
    /// <summary>The last figures of the conditions of one kind the script still waits for.</summary>
    public int[] Awaiting(uint kind) => [.. _tests.Where(t => t.Kind == kind).Select(t => (int)t.B)];
    private void When(uint kind,uint a,uint b,Func<int,bool> test) => _tests.Add((kind,a,b,_world.Tick,test));
    private static bool Compare(double value,double to,int how) => how switch { 0 => Math.Abs(value-to) < 1e-6, 1 => value < to, 2 => value <= to, 3 => value > to, 4 => value >= to, _ => false };
    private static double Share(SimUnit unit) => unit.HealthMilli/Math.Max(1.0,unit.MaxHealth*1000.0);
    private double Share(ConstructionSite site) => site.Health/(double)Math.Max(1,_world.SiteMaxHealth(site));
    private IEnumerable<SimUnit> Side(int team,int type = -1) { string? name = type < 0 ? null : _data.UnitType(type); return _world.ActiveUnits.Where(u => u.Team == team && u.Health > 0 && (type < 0 || u.Definition.Name == name)); }
    private IEnumerable<ConstructionSite> Sites(int team,int type = -1) { string? name = type < 0 ? null : _data.BuildingType(type); return _world.ConstructionSites.Values.Where(s => s.Team == team && s.Health > 0 && (type < 0 || _world.SiteRules(s).Name == name)).OrderBy(s => s.Id); }
    private static bool Resting(SimUnit unit) => unit.Order is OrderKind.Idle or OrderKind.Stop or OrderKind.HoldGround && unit.OrderQueue.Count == 0 && unit.Goal < 0 && unit.Target < 0;
    private IEnumerable<SimUnit> Close(int team,uint where,double metres,int type = -1)
        => Position(where) is not { } at ? [] : Side(team,type).Where(u => u.Present && Near(u,at.X,at.Z,(long)(metres*1000))).OrderBy(u => SimWorld.DistanceSquared(u.X,u.Z,at.X,at.Z)).ThenBy(u => u.Id);
    private IEnumerable<ConstructionSite> CloseSites(int team,uint where,double metres,int type = -1)
        => Position(where) is not { } at ? [] : Sites(team,type).Where(s => { var p = _world.SitePosition(s); double reach = metres*1000+s.RadiusMm; return SimWorld.DistanceSquared(p.X,p.Z,at.X,at.Z) <= reach*reach; })
            .OrderBy(s => { var p = _world.SitePosition(s); return SimWorld.DistanceSquared(p.X,p.Z,at.X,at.Z); });

    private sealed class Round { public List<uint> Points { get; } = []; public int At = -1,Order = -2; public bool Run; }
    private readonly SortedDictionary<int,Round> _routes = [];
    /// <summary>Those sent round and round go on to the next point once they stand at one, unless somebody has told them otherwise.</summary>
    private void Patrol()
    {
        foreach (var (id,round) in _routes.ToArray())
        {
            var unit = _world.Units[id]; if (unit.Health <= 0 || round.Order != -2 && unit.OrderSequence != round.Order) { _routes.Remove(id); continue; }
            if (unit.Snare != Snare.None || round.Order != -2 && !Resting(unit)) continue;
            round.At = (round.At+1)%round.Points.Count; if (Position(round.Points[round.At]) is not { } next) continue;
            if (round.Points.Count == 1) { _world.MissionOrder(unit.Team,[id],OrderKind.Patrol,_world.MissionCell(unit,next.X,next.Z)); if (!round.Run) _world.MissionWalk(); _routes.Remove(id); continue; }
            if (Near(unit,next.X,next.Z,2500) && round.Order == -2) { round.At = 1; if (Position(round.Points[1]) is { } second) next = second; }
            _world.MissionOrder(unit.Team,[id],OrderKind.AttackMove,_world.MissionCell(unit,next.X,next.Z)); if (!round.Run) _world.MissionWalk(); round.Order = unit.OrderSequence;
        }
    }

    private void Send(SimUnit? unit,OrderKind kind,uint where,bool queued = false,bool run = true)
    {
        if (unit is not { Health: > 0 } || Position(where) is not { } to) return;
        _guards.Remove(unit.Id); _world.MissionOrder(unit.Team,[unit.Id],kind,_world.MissionPlaceOfOwn(unit,_world.MissionCell(unit,to.X,to.Z)),queued: queued); if (!run) _world.MissionWalk();
    }
    private void Strike(SimUnit? unit,uint target,bool queued = false)
    {
        if (unit is not { Health: > 0 }) return; _guards.Remove(unit.Id);
        if (UnitOf(target) is { Health: > 0 } foe)
        {
            // A script may send a unit at one its side is at peace with, or does not see yet: that one sees its foe a moment later.
            _world.MissionOrder(unit.Team,[unit.Id],_world.Enemies(unit.Team,foe.Team) ? OrderKind.Attack : OrderKind.ForceAttack,-1,foe.Id,queued);
            if (!queued) { _strikes.RemoveAll(s => s.Unit == unit.Id); if (unit.OrderTarget != foe.Id) _strikes.Add((unit.Id,foe.Id,_world.Tick+20)); }
        }
        else if (SiteOf(target) is { Health: > 0 } site) _world.MissionOrder(unit.Team,[unit.Id],OrderKind.AttackStructure,-1,site.Id,queued);
        else if (Thing(target) is { Broken: false }) Batter(unit,target);
        else Send(unit,OrderKind.AttackMove,target,queued);
    }
    private void Hunt(SimUnit? unit,int player) { if (unit is { Health: > 0 }) { _guards.Remove(unit.Id); _world.MissionAssault(unit.Team,[unit.Id],player); } }

    // ---- What goes on by itself --------------------------------------------------------------------------------------

    private readonly List<(int Unit,int Foe,int Until)> _strikes = [];
    private void ObserveMore(int tick)
    {
        _world.MissionPaces();
        foreach (var strike in _strikes.ToArray())
        {
            var unit = _world.Units[strike.Unit]; var foe = _world.Units[strike.Foe]; if (unit.Health <= 0 || foe.Health <= 0 || tick > strike.Until || unit.OrderTarget == foe.Id) { _strikes.Remove(strike); continue; }
            _world.MissionOrder(unit.Team,[unit.Id],_world.Enemies(unit.Team,foe.Team) ? OrderKind.Attack : OrderKind.ForceAttack,-1,foe.Id);
        }
        foreach (var timer in _systemTimers.Where(t => t.Tick <= tick).OrderBy(t => t.Tick).ThenBy(t => t.Order).ToArray()) { _systemTimers.Remove(timer); _events.Enqueue((1,timer.Id,0)); }
        if (tick%4 == 0) foreach (var unit in _world.Units) if (unit.Health <= 0 && _counted.Add(unit.Id) && !Removed.Contains(unit.Id)) _lost[unit.Team] = _lost.GetValueOrDefault(unit.Team)+1;
        foreach (var shot in _shots.Where(s => s.Tick <= tick).ToArray())
        {
            _shots.Remove(shot); _world.MissionBlast(shot.Team,shot.X,shot.Z,shot.Reach,CatapultHarm,CatapultHarm); if (shot.Reach < CatapultGreat) continue;
            foreach (var thing in _data.Things.Where(t => SimWorld.DistanceSquared(t.X,t.Z,shot.X,shot.Z) < 9000L*9000)) Harm(ObjectHandle(thing.Id),2_000_000); Sounds.Add((tick,91));
        }
        foreach (var (unit,egg) in _world.Freed) { uint handle = UnitHandle(unit); if (egg) _events.Enqueue((106,handle,0)); else if (_wantsFreed.Remove(handle)) _events.Enqueue((65,handle,0)); }
        _world.Freed.Clear();
        if (tick%10 == 0) foreach (var (_,fire) in Burning) foreach (var near in _world.ActiveUnits.Where(u => u.Present && u.Team >= 0 && (u.Team == 0 || !_world.Enemies(0,u.Team)) && Near(u,fire.X,fire.Z,20_000)).ToArray()) _world.MissionHurt(near,fire.PerSecond*500L);
        if (tick%10 == 0) { foreach (var generator in _generators) Generate(generator,tick); foreach (var army in _armies.Values.ToArray()) March(army,tick); Patrol(); Escort(); BreakThings(tick); Borrow(); }
        foreach (var test in _tests.ToArray()) if (tick > test.From && (tick+test.From)%3 == 0 && test.Test(tick)) { _tests.Remove(test); _events.Enqueue((test.Kind,test.A,test.B)); }
        foreach (var (id,pose) in Poses.Where(p => _world.Units[p.Key] is var u && (u.Health <= 0 || _world.Tick > p.Value.Tick+10 && (u.Moving || u.StrikeActive))).ToArray()) Poses.Remove(id);
    }
    private readonly HashSet<uint> _wantsFreed = [];

    /// <summary>The game's own opponent takes over a side whose script lets it build, harvest and train.</summary>
    private void Borrow()
    {
        foreach (var (team,may) in Opponents)
        {
            if (_world.AiPlayers.TryGetValue(team,out var playing)) { playing.AttacksHeld = _held.Contains(team); playing.Barred = _barred.GetValueOrDefault(team); }
            bool runs = may.Contains("Training") && (may.Contains("Building") || may.Contains("Harvesting"));
            if (runs == _world.AiPlayers.ContainsKey(team)) continue;
            if (!runs) { _world.AiPlayers.Remove(team); continue; }
            if (_world.MissionOpponent?.Invoke(team,Profiles.GetValueOrDefault(team)) is { } ai) _world.AiPlayers[team] = ai;
        }
    }
    private readonly HashSet<int> _held = []; private readonly Dictionary<int,HashSet<string>> _barred = [];
    /// <summary>How the script wants a side's opponent to play: the difficulty 0-2, the alphas in percent, the switches 0 or 1.</summary>
    public SortedDictionary<int,SortedDictionary<string,int>> Profiles { get; } = [];
    private void Profile(int team,string what,int value)
    {
        if (!Profiles.TryGetValue(team,out var profile)) Profiles[team] = profile = new(StringComparer.Ordinal);
        if (profile.TryGetValue(what,out int now) && now == value) return; profile[what] = value;
        // A side already playing starts over with the new manner; what it owns stays its own.
        if (_world.AiPlayers.ContainsKey(team) && team != 0 && _world.MissionOpponent?.Invoke(team,profile) is { } ai) _world.AiPlayers[team] = ai;
    }
    private void May(int team,string what,bool on) { if (team == 0) return; if (!Opponents.TryGetValue(team,out var may)) Opponents[team] = may = []; if (on) may.Add(what); else may.Remove(what); }

    private void Generate(MissionGenerator g,int tick)
    {
        if (g.Deleted) return;
        g.Alive.RemoveAll(id => _world.Units[id].Health <= 0);
        if (g.Running)
        {
            if (g.Alive.Count >= g.High) g.Filling = false; else if (g.Alive.Count <= g.Low) g.Filling = true;
            if (g.Filling && tick >= g.NextTick && Position(g.At) is { } at)
            {
                g.NextTick = tick+g.Interval;
                if (_world.MissionSpawn(g.Team,g.Unit,at.X,at.Z) is { } made) { g.Alive.Add(made.Id); foreach (uint point in g.Path) Send(made,OrderKind.AttackMove,point,point != g.Path[0]); }
            }
        }
        if (g.Mode == 3 && tick%60 == 0) foreach (int id in g.Alive) if (Resting(_world.Units[id])) Hunt(_world.Units[id],g.Player);
        if (g.Mode == 4 && g.Path.Count > 0 && Position(g.Path[0]) is { } post && tick%60 == 0)
            foreach (int id in g.Alive) if (Resting(_world.Units[id]) && !Near(_world.Units[id],post.X,post.Z,g.Radius)) Send(_world.Units[id],OrderKind.AttackMove,g.Path[0]);
    }

    /// <summary>Units told to guard another one keep near it.</summary>
    private void Escort()
    {
        foreach (var (id,guard) in _guards.ToArray())
        {
            var unit = _world.Units[id]; if (unit.Health <= 0) { _guards.Remove(id); continue; }
            if (guard.Follow >= 0 && _world.Units[guard.Follow] is { Present: true } ward && Resting(unit) && !Near(unit,ward.X,ward.Z,7000))
                _world.MissionOrder(unit.Team,[unit.Id],OrderKind.AttackMove,_world.MissionCell(unit,ward.X,ward.Z));
        }
    }

    private void March(MissionParty army,int tick)
    {
        army.Members.RemoveAll(id => _world.Units[id].Health <= 0 || _world.Units[id].Team != army.Team);
        if (army.Members.Count == 0) return; army.Had = true;
        var units = army.Members.Select(id => _world.Units[id]).Where(u => u.Present).ToArray(); if (units.Length == 0) return;
        if (army.Orders.Count > 0 && army.OrderedAt >= 0 && Finished(army,army.Orders[0],units,tick)) { if (army.Orders[0].Type == 6) army.Orders.Add(army.Orders[0]); army.Orders.RemoveAt(0); army.OrderedAt = -1; }
        var step = army.Orders.Count > 0 ? army.Orders[0] : army.Waits ? null : army.Goal; if (step == null) return;
        bool fresh = army.OrderedAt < 0; if (!fresh && tick-army.OrderedAt < 3*SimWorld.TicksPerSecond) return;
        var idle = fresh ? units : [.. units.Where(Resting)]; if (idle.Length == 0) return; army.OrderedAt = tick;
        if (step.Type != 0 && step.Kind is OrderKind.Guard or OrderKind.AttackMove && step.Type != 0 && Position(step.Target) is { } together)
        {
            // They go as one, so that they do not all want the same spot.
            var far = idle.Where(u => !Near(u,together.X,together.Z,step.Kind == OrderKind.Guard ? 9000 : 6000)).ToArray(); if (far.Length == 0) return;
            foreach (var unit in far) _guards.Remove(unit.Id);
            _world.MissionOrder(army.Team,[.. far.Select(u => u.Id)],OrderKind.AttackMove,_world.MissionCell(far[0],together.X,together.Z)); return;
        }
        if (step.Type == 0) { foreach (var unit in idle) _guards.Remove(unit.Id); _world.MissionAssault(army.Team,[.. idle.Select(u => u.Id)],(int)step.Target); return; }
        foreach (var unit in idle)
        {
            if (step.Type == 0) Hunt(unit,(int)step.Target);
            else if (step.Kind == OrderKind.Guard) { if (Position(step.Target) is { } post && !Near(unit,post.X,post.Z,9000)) Send(unit,OrderKind.AttackMove,step.Target); }
            else if (step.Kind == OrderKind.Attack) Strike(unit,step.Target);
            else if (Position(step.Target) is { } to && !Near(unit,to.X,to.Z,6000)) Send(unit,step.Kind,step.Target);
        }
    }
    private bool Finished(MissionParty army,MissionParty.Step step,SimUnit[] units,int tick) => step.Type switch
    {
        2 or 6 => Position(step.Target) is not { } to || units.Count(u => Near(u,to.X,to.Z,9000))*2 > units.Length || tick-army.OrderedAt > 60 && units.All(Resting) && units.Any(u => Near(u,to.X,to.Z,20000)),
        3 => UnitOf(step.Target) is not { Health: > 0 } && SiteOf(step.Target) is not { Health: > 0 } && Thing(step.Target) is not { Broken: false },
        _ => false,
    };
    private void Give(uint party,MissionParty.Step step,bool append) { if (!_armies.TryGetValue(party,out var army)) return; if (!append) army.Orders.Clear(); army.Orders.Add(step); army.Waits = false; if (army.Orders.Count == 1) army.OrderedAt = -1; }

    // ---- The rest of the script's calls ------------------------------------------------------------------------------

    private uint? AnswerMore(string name,uint a)
    {
        uint U(int n) => _cpu.Read32(a+4u*(uint)n); int I(int n) => (int)U(n); float F(int n) => _cpu.ReadFloat(a+4u*(uint)n); bool B(int n) => (U(n)&0xff) != 0;
        void Out(int n,uint value) => _cpu.Write32(U(n),value); void OutF(int n,double value) => _cpu.WriteFloat(U(n),(float)value);
        SimUnit? Unit(int n) => UnitOf(U(n)); ConstructionSite? Site(int n) => SiteOf(U(n));
        int Percent(float share) => (int)Math.Round(share*100);
        uint First(SimUnit? unit) => unit == null ? None : UnitHandle(unit.Id);
        uint FirstSite(ConstructionSite? site) => site == null ? None : BuildingHandle(site.Id);
        MissionGenerator? Generator(int n) => I(n) >= 0 && I(n) < _generators.Count ? _generators[I(n)] : null;
        IEnumerable<SimUnit> Group(int n) => I(n) >= 0 && I(n) < _groups.Count ? _groups[I(n)].Select(id => _world.Units[id]).Where(u => u.Health > 0) : [];
        switch (name)
        {
            // What to be told of
            case "RegisterCountdownSystemTimer": _systemTimers.Add((_world.Tick+Ticks(F(1)),_timerOrder++,U(0))); return 0;
            case "RegisterUnitHealthAbovePercentage": { uint u = U(0); double v = F(1); int from = 100; When(8,u,(uint)Percent(F(1)) is var p && F(1) > 1 ? (uint)(int)F(1) : p,_ => UnitOf(u) is { Health: > 0 } x && Share(x)*from >= (v > 1 ? v : v*100)); return 0; }
            case "RegisterUnitHealthBelowPercentage": { uint u = U(0); double v = F(1); When(9,u,F(1) > 1 ? (uint)(int)F(1) : (uint)Percent(F(1)),_ => UnitOf(u) is { Health: > 0 } x && Share(x)*100 < (v > 1 ? v : v*100)); return 0; }
            case "RegisterBuildingHealthAbovePercentage": { uint u = U(0); double v = F(1); When(16,u,F(1) > 1 ? (uint)(int)F(1) : (uint)Percent(F(1)),_ => SiteOf(u) is { Health: > 0 } x && Share(x)*100 >= (v > 1 ? v : v*100)); return 0; }
            case "RegisterBuildingHealthBelowPercentage": { uint u = U(0); double v = F(1); When(17,u,F(1) > 1 ? (uint)(int)F(1) : (uint)Percent(F(1)),_ => SiteOf(u) is { Health: > 0 } x && Share(x)*100 < (v > 1 ? v : v*100)); return 0; }
            case "RegisterObjectHealthBelowPercentage": { uint u = U(0); double v = F(1); When(74,u,(uint)(int)F(1),_ => _broken.Contains(u) || Thing(u) is { } h && h.HealthMilli/10.0/h.MaxHealth < (v > 1 ? v : v*100)); return 0; }
            case "RegisterObjectDestroyed": { uint u = U(0); if (!_data.Boulders.Any(b => ObjectHandle(b.Id) == u)) Weak(u); When(47,u,0,_ => _broken.Contains(u) || _data.Boulders.Any(b => ObjectHandle(b.Id) == u && b.Broken)); return 0; }
            case "RegisterUnitIdle": { uint u = U(0); int from = _world.Tick; if (_tests.Any(t => t.Kind == 10 && t.A == u)) return 0; /* asked twice on every answer, it would double without end */ When(10,u,0,t => t > from+10 && UnitOf(u) is { Health: > 0 } x && Resting(x)); return 0; }
            case "RegisterUnitNearWaypoint": { uint u = U(0),w = U(1); double r = I(2); When(38,u,w,_ => UnitOf(u) is { Present: true } x && Position(w) is { } p && Near(x,p.X,p.Z,(long)(r*1000))); return 0; }
            case "RegisterUnitTypeNearWaypoint": { int type = I(0),count = I(1); uint w = U(2); double r = I(3); When(39,(uint)type,w,_ => Enumerable.Range(0,10).Sum(team => Close(team,w,r,type).Count()) >= count); return 0; }
            case "RegisterNumUnitsNearWaypoint": { int count = I(0),team = I(1),how = I(5),type = I(6); uint w = U(2); double r = F(3); When(40,w,U(4),_ => Compare(Close(team,w,r,type).Count(),count,how)); return 0; }
            case "RegisterNumBuildingsNearWaypoint": { int count = I(0),team = I(1),how = I(4),type = I(5); uint w = U(2); double r = F(3); When(41,U(0),w,_ => Compare(CloseSites(team,w,r,type).Count(s => s.Complete),count,how)); return 0; }
            case "RegisterNumUnitsOnSide": { int team = I(0),count = I(1),how = I(3),type = I(4); When(43,U(0),U(2),_ => Compare(Side(team,type).Count(),count,how)); return 0; }
            case "RegisterNumUnitsLost": { int team = I(0),count = I(1),how = I(2); When(29,U(0),U(1),_ => Compare(_lost.GetValueOrDefault(team),count,how)); return 0; }
            case "RegisterAllBuildingsDead": { int team = I(0); When(22,U(0),0,_ => !Sites(team).Any()); return 0; }
            case "RegisterAllUnitsDead": { int team = I(0); When(23,U(0),0,_ => !Side(team).Any()); return 0; }
            case "RegisterUnitInLOS": { uint u = U(0); int team = I(1); When(25,u,U(1),_ => UnitOf(u) is { Present: true } x && _world.InSight(team,x.X,x.Z)); return 0; }
            case "RegisterBuildingInLOS": { uint u = U(0); int team = I(1); When(26,u,U(1),_ => SiteOf(u) is { } x && _world.SitePosition(x) is var p && _world.InSight(team,p.X,p.Z)); return 0; }
            case "RegisterUnitNearPlayerUnit": { uint u = U(0); int team = I(1); double r = F(2); When(59,u,U(1),_ => UnitOf(u) is { Present: true } x && Side(team).Any(o => o.Present && o != x && Near(o,x.X,x.Z,(long)(r*1000)))); return 0; }
            case "RegisterPlayerVisibleNearWaypoint": { int team = I(0); uint w = U(1); double r = F(2); When(81,U(0),w,_ => Close(team,w,r).Any()); return 0; }
            case "RegisterBuildingHasBeenFullyConstructed": { uint u = U(0); When(72,u,0,_ => SiteOf(u) is { Complete: true,Health: > 0 }); return 0; }
            case "RegisterBuildingTypeIsConstructing": { int team = I(0),type = I(1); When(54,U(0),U(1),_ => Sites(team,type).Any(s => (!s.Complete || _data.Stem.Contains("Tutorial")))); return 0; }
            case "RegisterTechniqueLearned": { int team = I(0); string? t = _data.Technique(I(1)); if (t != null && !_world.HasResearched(team,t)) When(50,U(1),U(0),_ => _world.HasResearched(team,t)); return 0; }
            case "RegisterBattleGearLearned": { int team = I(0),gear = I(1); When(76,U(0),U(1),_ => Side(team).Any(u => _world.MissionAbility(u,gear) is { Purchasable: true } x && u.PurchasedAbilities.Contains(x.Id) && !_given.Contains((u.Id,gear)))); return 0; }
            case "RegisterBattleGearReady": { uint u = U(0); int gear = I(1); When(79,u,U(1),t => UnitOf(u) is { Health: > 0 } x && (_world.MissionAbility(x,gear) is not { } ability || x.AbilityReadyAt[ability.Slot] <= t)); return 0; }
            case "RegisterAIWarPartyDisbanded": { uint p = U(1); When(77,U(0),p,_ => !_armies.TryGetValue(p,out var x) || x.Members.Count == 0 || x.Members.All(id => _world.Units[id].Health <= 0)); return 0; }
            case "RegsiterAIWarPartyHasCompletedOrder": { uint p = U(1); int type = I(2); When(84,p,U(2),_ => _armies.TryGetValue(p,out var x) && x.Had && x.Orders.All(o => o.Type != type)); return 0; }
            case "RegisterAIWarPartyAverageHealthReached": { uint p = U(1); int size = Math.Max(1,I(2)),how = I(4); double v = F(3); When(85,p,(uint)Percent(F(3)),_ => _armies.TryGetValue(p,out var x) && x.Had && x.Members.Any(id => _world.Units[id].Health > 0) && Compare(x.Members.Sum(id => Share(_world.Units[id]))/size,v,how)); return 0; }
            case "RegisterPlayerLostPlaceOfPowerAtObject": { int team = I(0); uint o = U(1); When(69,U(0),o,_ => _world.PlacesOfPower.Any(p => ObjectHandle(p.Id) == o && p.Owner != team)); return 0; }
            case "RegisterRangerFreedFromWeb": _wantsFreed.Add(U(0)); return 0;
            case "RegisterUnitBurstFromEggSac": return 0; // told of every one that hatches
            case "RegisterTotalFoodStored": { int team = I(0),v = I(1); When(31,U(0),U(1),_ => _world.Economies.GetValueOrDefault(team)?.FoodMilli >= v*1000L); return 0; }
            case "RegisterTotalOreStored": { int team = I(0),v = I(1); When(32,U(0),U(1),_ => _world.Economies.GetValueOrDefault(team)?.OreMilli >= v*1000L); return 0; }
            case "RegisterPlayerMiningOre": { int team = I(0); When(100,U(0),0,_ => Side(team).Any(u => u.Order == OrderKind.Gather && u.CargoKind == ResourceKind.Ore && u.CargoMilli > 0)); return 0; }
            case "RegisterUnitTrainingStartedForType": { int team = I(0); string? t = _data.UnitType(I(1)); When(93,U(0),U(1),_ => _world.Producers.Values.Any(p => p.Team == team && p.Queue.Any(q => q.Unit == t))); return 0; }
            case "RegisterUnitSelected": if (UnitOf(U(0)) is { } picked) Await(Deed.Pick,picked.Id,U(0)); return 0;
            case "RegisterUnitDeselected": if (UnitOf(U(0)) is { } dropped) Await(Deed.Drop,dropped.Id,U(0)); return 0;
            case "RegisterBuildingSelected": if (SiteOf(U(0)) is { } pickedSite) Await(Deed.PickBuilding,pickedSite.Id,U(0)); return 0;
            case "RegisterBuildingPlacementStartedForType": Await(Deed.Plan,I(0),U(0)); return 0;
            case "RegisterPlayerScrolledWithKeyboard": Await(Deed.Scroll,0,0); return 0;
            case "RegisterPlayerScrolledMinimapWaypoint": Await(Deed.ScrollMap,0,U(0)); return 0;
            case "RegisterFatePowerTargettingStartedForType": Await(Deed.AimPower,I(0),U(0)); return 0;
            case "RegisterFatePowersActivated": Await(Deed.OpenPowers,0,0); return 0;
            case "GameCameraResetUserScrollWithKeyboardFlag": ScrollForgotten = _world.Tick; return 0;
            case "GameCameraResetUserClickOnMinimapFlag": MapForgotten = _world.Tick; return 0;
            case "GameCameraDisableScrolling": CameraHeld = true; return 0;
            case "GameCameraEnableScrolling": CameraHeld = false; return 0;
            case "UnitDeselectAll": Dropped++; return 0;
            case "RegisterUnitHasRunOrder": { uint u = U(0); When(89,u,0,_ => UnitOf(u) is { Health: > 0,Order: OrderKind.Move,Goal: >= 0 }); return 0; }
            case "RegisterUnitHasAttackMoveOrder": { uint u = U(0); When(90,u,0,_ => UnitOf(u) is { Health: > 0,Order: OrderKind.AttackMove }); return 0; }
            case "RegisterPlayerHarvestingFood": { int team = I(0); When(101,U(0),0,_ => Side(team).Any(u => u.Order == OrderKind.Gather && u.CargoKind == ResourceKind.Food && u.CargoMilli > 0)); return 0; }
            case "RegisterTotalWorkersHired": { int team = I(0),n = I(1),how = I(2); When(98,U(0),U(1),_ => Compare(Trained(team,true),n,how)); return 0; }
            case "RegisterTotalSoldiersTrained": { int team = I(0),n = I(1),how = I(2); When(99,U(0),U(1),_ => Compare(Trained(team,false),n,how)); return 0; }
            case "RegisterBattleGearActivated": { uint u = U(0); When(94,u,U(1),_ => UnitOf(u) is { Health: > 0,RingActive: true }); return 0; }
            case "RegisterBattleGearDeactivated": { uint u = U(0); When(95,u,U(1),_ => UnitOf(u) is { Health: > 0,RingActive: false }); return 0; }
            case "RegisterUnitAffectedBySpellType": { uint u = U(0); When(97,u,U(1),t => UnitOf(u) is { Health: > 0 } x && x.BlindUntil > _world.Tick); return 0; }
            case "EnableGlobalSpellType": if (I(0) == 0) { if (B(2)) _world.BarredPowers.Remove(I(1)); else _world.BarredPowers.Add(I(1)); } return 0;
            case "GlobalSpellGetCost": Out(1,(uint)(_world.Rules.GlobalPowers.FirstOrDefault(p => p.Id == I(0))?.FateCost ?? 0)); return 0;
            case "ResourceGetPower": Out(1,(uint)(_world.Economies.GetValueOrDefault(I(0))?.Fate ?? 0)); return 0;
            case "BuildingApplyBuildTimeMultiplier": _world.BuildHaste = Math.Clamp(1/Math.Max(.05,F(0)),.1,20); return 0;
            case "ObjectCreate":
            {
                if (_data.ObjectType?.Invoke(I(0)) is not { } kindName || !kindName.StartsWith("OBJECT_PLACE_OF_POWER") || Position(U(3)) is not { } stand) { Out(2,None); return 0; }
                int id = 40000+RaisedPlaces.Count; _world.AddPlaceOfPower(id,kindName,stand.X,stand.Z); RaisedPlaces.Add((id,F(4))); Out(2,ObjectHandle(id)); return 0;
            }
            case "RegisterPrevKeyEvent": case "RegisterNextKeyEvent": return 0; // the tutorial's, and the authors' own skipping keys
            case "ClearAllEvents": { uint kind = U(0); _tests.RemoveAll(t => t.Kind == kind); if (kind == 0) _timers.Clear(); return 0; }
            case "EnableScriptEventType": if (B(1)) _muted.Remove(U(0)); else _muted.Add(U(0)); return 0;

            case "RegisterUnitNearUnit": { uint u = U(0),o = U(1); double r = F(2); When(58,u,o,_ => UnitOf(u) is { Present: true } x && UnitOf(o) is { Present: true } y && Near(x,y.X,y.Z,(long)(r*1000))); return 0; }
            case "RegisterScriptTimerCompleted": When(82,0,0,t => _scriptTimer >= 0 && t >= _scriptTimer); return 0;
            case "RegisterScriptTimerHasSpecificTimeRemaining": { int ms = I(0); When(105,U(0),0,t => _scriptTimer >= 0 && (_scriptTimer-t)*1000L/SimWorld.TicksPerSecond <= ms); return 0; }
            case "PlayerIsUnitInLOS": return Unit(1) is { Present: true } spotted && _world.InSight(I(0),spotted.X,spotted.Z) ? 1u : 0;
            case "PlayerIsWaypointInLOS": return Position(U(1)) is { } viewed && _world.InSight(I(0),viewed.X,viewed.Z) ? 1u : 0;

            // Units
            case "UnitGroupClear": _group.Clear(); return 0;
            case "UnitGroupAddUnit": if (Unit(0) is { } grouped) _group.Add(grouped.Id); return 0;
            case "UnitGroupMoveWaypoint": foreach (int id in _group) Send(_world.Units[id],OrderKind.Move,U(0),B(3),run: B(1)); return 0;
            case "UnitMoveToUnit": Send(Unit(0),OrderKind.Move,U(1),B(3),run: B(2)); return 0;
            case "UnitBattleGearHasBattleGear": return Unit(0) is { Health: > 0 } armed && _world.MissionAbility(armed,I(1)) is { } had && armed.AbilityPurchased(had) ? 1u : 0;
            case "UnitBattleGearIsUnitValidTarget": return Unit(0) is { Health: > 0 } aiming && Unit(2) is { Present: true } aimed && Near(aiming,aimed.X,aimed.Z,25000) ? 1u : 0;
            case "UnitBattleGearActivateTargetLocation": if (Unit(0) is { } caster3 && Position(U(2)) is { } ground3) _world.MissionUse(caster3,I(1),null,ground3); return 0;
            case "KillAllUnitsForPlayer": foreach (var unit in Side(I(0)).ToArray()) { unit.Invincible = false; unit.HealthMilli = 0; } return 0;
            case "UnitIsUnitAlive": return Unit(0) is { Health: > 0 } ? 1u : 0;
            case "UnitGetHealth": OutF(1,Unit(0) is { Health: > 0 } h1 ? h1.HealthMilli/1000.0 : 0); return 0;
            case "UnitGetPosition": if (Position(U(0)) is { } where) { OutF(1,SourceX(where.X)); OutF(2,where.Z/1000.0); } return 0;
            case "UnitGetType": { int type = -1; if (Unit(0) is { } typed) for (int i = 0; i < 200; i++) if (_data.UnitType(i) == typed.Definition.Name) { type = i; break; } Out(1,(uint)type); return 0; }
            case "UnitGetTotalUnitsOnSide": case "PlayerGetCurrentPopulation": Out(1,(uint)(name[0] == 'U' ? Side(I(0)).Count() : _world.PopulationUsed(I(0)))); return 0;
            case "UnitGetFirstUnitOfType": Out(2,First(Side(I(0),I(1)).OrderBy(u => u.Id).FirstOrDefault())); return 0;
            case "UnitGetFirstUnitNearWaypoint": Out(3,First(Close(I(1),U(0),F(2)).FirstOrDefault())); return 0;
            case "UnitGetFirstUnitOfTypeNearWaypoint": Out(4,First(Close(I(2),U(1),F(3),I(0)).FirstOrDefault())); return 0;
            case "UnitGetUnitCost": { var rule = _data.UnitType(I(0)) is { } n1 ? _world.ProductionRules.GetValueOrDefault(n1) : null; Out(1,(uint)(rule?.FoodCost ?? 0)); Out(2,(uint)(rule?.OreCost ?? 0)); Out(3,(uint)(rule?.FateCost ?? 0)); return 0; }
            case "UnitKill": if (Unit(0) is { Health: > 0 } victim) { victim.Invincible = false; victim.HealthMilli = 0; } return 0;
            case "UnitKillAll": foreach (var unit in Side(I(0),I(1)).ToArray()) { unit.Invincible = false; unit.HealthMilli = 0; } return 0;
            case "DeleteAllUnitsForPlayer": foreach (var unit in Side(I(0)).ToArray()) Remove(unit); return 0;
            case "UnitHide": if (Unit(0) is { Health: > 0 } hiding) _world.MissionHide(hiding,B(1)); return 0;
            case "UnitSetInvincible": if (Unit(0) is { } safe) safe.Invincible = B(1); return 0;
            case "UnitChangePlayer": if (Unit(0) is { Health: > 0 } turned) { _world.MissionMorph(turned,null,I(1)); foreach (var army in _armies.Values) army.Members.Remove(turned.Id); } return 0;
            case "ConvertPlayer": { int from = I(0),to = I(1); foreach (var unit in Side(from).ToArray()) _world.MissionMorph(unit,null,to); foreach (var site in Sites(from).ToArray()) _world.MissionHandOver(site,to); return 0; }
            case "UnitCreateAtLocation": Out(2,_data.UnitType(I(0)) is { } atType && _world.MissionSpawn(I(1),atType,WorldX(F(3)),(int)(F(4)*1000)) is { } landed ? UnitHandle(landed.Id) : None); return 0;
            case "UnitCreateOnBuilding": case "UnitCreateAtBuilding": Out(2,_data.UnitType(I(0)) is { } onType && Position(U(3)) is { } onPlace && _world.MissionSpawn(I(1),onType,onPlace.X,onPlace.Z) is { } stood ? UnitHandle(stood.Id) : None); return 0;
            case "UnitMoveWaypointExactLocation": case "UnitMoveWaypointOnBuilding": Send(Unit(0),OrderKind.Move,U(1),B(4),run: B(2)); return 0;
            case "UnitSetWaypointOnBuilding": if (Unit(0) is { Health: > 0 } up && Position(U(1)) is { } top) _world.MissionPlace(up,top.X,top.Z); return 0;
            case "UnitMoveToBuilding": if (Unit(0) is { Health: > 0 } visitor && Position(U(1)) is { } door) _world.MissionOrder(visitor.Team,[visitor.Id],OrderKind.Move,_world.MissionCell(visitor,door.X,door.Z)); return 0;
            case "UnitMoveAllUnitsInRadiusWaypoint": foreach (var unit in Close(I(0),U(1),F(2)).ToArray()) Send(unit,OrderKind.Move,U(3),run: B(4)); return 0;
            case "UnitAttackUnit": case "UnitAdvAttackUnit": case "UnitAdvAttackBuilding": Strike(Unit(0),U(1)); return 0;
            case "UnitAttackObject": case "BatteringRamAttackObject": if (Unit(0) is { } breaker) Batter(breaker,U(1)); return 0;
            case "UnitAttackPlayerUnit": Hunt(Unit(0),I(1)); return 0;
            case "UnitGuardUnit": if (Unit(0) is { } keeper && Unit(1) is { } ward) _guards[keeper.Id] = (ward.Id,0,0); return 0;
            case "UnitGuardBuilding": Send(Unit(0),OrderKind.Guard,U(1),run: B(2)); return 0;
            case "UnitStandGuard": if (Unit(0) is { Health: > 0 } sentry && !B(2)) _world.MissionOrder(sentry.Team,[sentry.Id],OrderKind.Stop); return 0;
            case "UnitSetIdle": if (Unit(0) is { Health: > 0 } resting) { Poses.Remove(resting.Id); _world.MissionOrder(resting.Team,[resting.Id],OrderKind.Stop); } return 0;
            case "UnitGarrisonBuilding": if (Unit(0) is { Health: > 0 } manning && Site(1) is { } tower) _world.MissionGarrison(manning,tower); return 0;
            case "UnitSetExperienceLevel": if (Unit(0) is { } veteran) _world.MissionLevel(veteran,I(1)); return 0;
            case "UnitAddCarriedOre": if (Unit(0) is { Health: > 0 } bearer) { bearer.CargoKind = ResourceKind.Ore; bearer.CargoMilli = (long)(F(1)*1000); } return 0;
            case "UnitConstructBuilding": if (Unit(0) is { Health: > 0 } builder && Site(1) is { } works) _world.MissionOrder(builder.Team,[builder.Id],OrderKind.Build,-1,works.Id,B(3)); return 0;
            case "UnitPlaceWarpost": if (Unit(0) is { Health: > 0 } planter && Position(U(1)) is { } spot) _world.MissionPlant(planter,SimWorld.WarpostName,spot.X,spot.Z); return 0;
            case "UnitPlayAnimationOnce": if (Unit(0) is { Health: > 0 } acting) Poses[acting.Id] = (I(1),_world.Tick,false); return 0;
            case "UnitPlayAnimationLooped": if (Unit(0) is { Health: > 0 } repeating) Poses[repeating.Id] = (I(1),_world.Tick,true); return 0;
            case "UnitPlayAnimation": if (Unit(0) is { Health: > 0 } playing) Poses[playing.Id] = (I(1),_world.Tick,I(2) != 0); return 0;
            // Someone who is to come into the picture: from too far away he is first set down at the second point, and from there he walks (or runs) to the first (0x4cc88a).
            case "UnitPrepareUnitForFramedCinematicShot": if (Unit(0) is { Health: > 0 } framed && Position(U(1)) is { } stage) { if (!Near(framed,stage.X,stage.Z,(long)(F(2)*1000)) && Position(U(3)) is { } offstage) _world.MissionPlace(framed,offstage.X,offstage.Z); Send(framed,OrderKind.Move,U(1),B(6),run: B(4)); } return 0;

            // Spiders and webs
            case "UnitSetRangerCaughtInWeb": if (Unit(0) is { Health: > 0 } caught) _world.MissionSnare(caught,Snare.Web); return 0;
            case "UnitSetSpiderInTreeWaiting": if (Unit(0) is { Health: > 0 } perched) _world.MissionSnare(perched,Snare.TreeWaiting); return 0;
            case "UnitSetSpiderInTreeNotWaiting": if (Unit(0) is { Health: > 0 } lurking) _world.MissionSnare(lurking,Snare.Tree); return 0;
            case "UnitMakeSpiderDescendFromTree": if (Unit(0) is { Health: > 0,Snare: Snare.Tree or Snare.TreeWaiting } dropping) _world.MissionSnare(dropping,Snare.Descending); return 0;
            case "UnitSetSpiderInEggSac": if (Unit(0) is { Health: > 0 } laid) _world.MissionSnare(laid,Snare.Egg); return 0;
            case "UnitStartSpiderGestating": if (Unit(0) is { Health: > 0 } growing) _world.MissionSnare(growing,Snare.EggGrowing); return 0;
            case "UnitIsUnitInEggSac": return Unit(0) is { Health: > 0,InEgg: true } ? 1u : 0;

            // Abilities
            case "UnitBattleGearGiveBattleGear": if (Unit(0) is { } gifted && _world.MissionAbility(gifted,I(1)) is { } gift) { gifted.PurchasedAbilities.Add(gift.Id); _given.Add((gifted.Id,I(1))); } return 0;
            case "UnitBattleGearRemoveBattleGear": if (Unit(0) is { } stripped && _world.MissionAbility(stripped,I(1)) is { } gone) stripped.PurchasedAbilities.Remove(gone.Id); return 0;
            case "UnitBattleGearActivate": if (Unit(0) is { } caster) _world.MissionUse(caster,I(1),null,null); return 0;
            case "UnitBattleGearActivateTargetUnit": if (Unit(0) is { } caster2) _world.MissionUse(caster2,I(1),Unit(2),null); return 0;
            case "PlayerPurchaseBattleGear": foreach (var hero in Side(I(0)).ToArray()) if (_world.MissionAbility(hero,I(1)) is { } bought) { hero.PurchasedAbilities.Add(bought.Id); _given.Add((hero.Id,I(1))); } return 0;
            case "PlayerAddTechnique": if (_data.Technique(I(1)) is { } taught) _world.MissionTechnique(I(0),taught); return 0;

            // Groups
            case "ScriptGroupCreateGroup": _groups.Add([]); Out(0,(uint)(_groups.Count-1)); return 0;
            case "ScriptGroupAddUnit": if (I(0) >= 0 && I(0) < _groups.Count && Unit(1) is { } joined) _groups[I(0)].Add(joined.Id); return 0;
            case "ScriptGroupAttackPlayer": foreach (var unit in Group(0).ToArray()) Hunt(unit,I(1)); return 0;
            case "ScriptGroupMoveToWaypoint": foreach (var unit in Group(0).ToArray()) Send(unit,OrderKind.Move,U(1),B(4),run: B(2)); return 0;
            case "ScriptGroupHideUnits": foreach (var unit in Group(0).ToArray()) _world.MissionHide(unit,B(1)); return 0;
            case "ScriptGroupGuard": case "ScriptGroupInitialize": case "ScriptGroupUnitKilled": return 0;

            // Units that keep coming
            case "UnitGeneratorCreate": if (_data.UnitType(I(2)) is not { } bred) return None; _generators.Add(new(I(1),bred,U(0),Ticks(F(4)),I(5),I(6))); return (uint)(_generators.Count-1);
            case "UnitGeneratorStart": if (Generator(0) is { } g1) g1.Running = true; return 0;
            case "UnitGeneratorStop": if (Generator(0) is { } g2) g2.Running = false; return 0;
            case "UnitGeneratorDelete": if (Generator(0) is { } g3) { g3.Running = false; g3.Deleted = true; } return 0;
            case "UnitGeneratorSetModeAttackPlayer": if (Generator(0) is { } g4) { g4.Mode = 3; g4.Player = I(1); } return 0;
            case "UnitGeneratorSetModeDefendWaypoint": if (Generator(0) is { } g5) { g5.Mode = 4; g5.Path.Clear(); g5.Path.Add(U(1)); g5.Radius = (int)(F(2)*1000); } return 0;
            case "UnitGeneratorSetModeMoveWaypoint": if (Generator(0) is { } g6) { g6.Mode = 0; if (!B(4)) g6.Path.Clear(); g6.Path.Add(U(1)); } return 0;

            // War parties
            case "CreateAssaultWarParty": case "CreateChargeWarParty": case "CreateRaidingWarParty": { uint id = Parties+_nextArmy++; _armies[id] = new(id,I(0),name == "CreateChargeWarParty"); Out(1,id); return 0; }
            case "AddUnitToWarParty": if (_armies.TryGetValue(U(1),out var party) && Unit(2) is { Health: > 0 } member) { party.Members.Add(member.Id); party.Had = true; if (party.OrderedAt >= 0) party.OrderedAt = -1; } return 0;
            case "DeployWarPartyToPlayerID": Aim(U(1),new(0,OrderKind.AttackMove,U(2),0)); return 0;
            case "DeployWarPartyToBuilding": case "DeployWarPartyToObject": Aim(U(1),new(3,OrderKind.Attack,U(2),0)); return 0;
            case "DeployWarPartyToWayPoint": Aim(U(1),new(2,OrderKind.AttackMove,U(2),0)); return 0;
            case "AIWarPartyMoveToWaypoint": case "AIWarPartyConvergeWaypoint": Give(U(1),new(2,OrderKind.AttackMove,U(2),0),B(5)); return 0;
            case "AIWarPartyPatrol": Give(U(1),new(6,OrderKind.AttackMove,U(2),0),B(5)); return 0;
            case "AIWarPartyAttackBuilding": case "AIWarPartyAttackObject": Give(U(1),new(3,OrderKind.Attack,U(2),0),B(5)); return 0;
            case "AIWarPartyAttackWithFocus": Give(U(1),new(2,OrderKind.AttackMove,U(2),(int)(F(3)*1000)),B(6)); return 0;
            case "AIWarPartyGuardWaypoint": case "AIWarPartyGuardUnit": case "AIWarPartyGuardObject": Give(U(1),new(5,OrderKind.Guard,U(2),0),B(5)); return 0;
            case "AIWarPartyClearOrders": if (_armies.TryGetValue(U(1),out var cleared)) { cleared.Orders.Clear(); cleared.OrderedAt = -1; } return 0;
            case "AIWarPartyWaitForOrders": if (_armies.TryGetValue(U(1),out var waiting)) waiting.Waits = true; return 0;
            case "AIWarPartyDeleteWarParty": _armies.Remove(U(1)); return 0;
            case "AIWarPartyGetNumUnits": Out(2,(uint)(_armies.TryGetValue(U(1),out var counted) ? counted.Members.Count(id => _world.Units[id].Health > 0) : 0)); return 0;

            // Buildings
            case "BuildingCreateBuildingAtWaypoint": return _data.BuildingType(I(0)) is { } raised && Position(U(2)) is { } ground ? FirstSite(_world.MissionRaise(raised,I(1),ground.X,ground.Z,B(4),F(3))) : None;
            case "BuildingCreateBuilding": return _data.BuildingType(I(0)) is { } reared ? FirstSite(_world.MissionRaise(reared,I(1),WorldX(F(2)),(int)(F(3)*1000),B(5),F(4))) : None;
            case "BuildingGetNumBuildingsNearWaypoint": Out(3,(uint)CloseSites(I(0),U(1),F(2)).Count(s => s.Complete)); return 0;
            case "BuildingDeleteBuilding": if (Site(0) is { } torn) _world.MissionRemoveSite(torn); return 0;
            case "BuildingDeleteAll": foreach (var site in Sites(I(0)).ToArray()) _world.MissionRemoveSite(site); return 0;
            case "BuildingChangePlayer": if (Site(0) is { } handed) _world.MissionHandOver(handed,I(1)); return 0;
            case "BuildingGetPlayerID": return (uint)(Site(0)?.Team ?? -1);
            case "BuildingSetInvincible": if (Site(0) is { } solid) solid.Invincible = B(1); return 0;
            case "BuildingGetFirstBuildingOfType": Out(2,FirstSite(Sites(I(0),I(1)).FirstOrDefault())); return 0;
            case "BuildingGetFirstBuildingOfTypeNearWaypoint": Out(4,FirstSite(CloseSites(I(2),U(1),Math.Max(3,F(3)),I(0)).FirstOrDefault() ?? CloseSites(I(2),U(1),12,I(0)).FirstOrDefault())); return 0;
            case "BuildingGetNumBuildingsOfType": Out(2,(uint)Sites(I(0),I(1)).Count(s => s.Complete)); return 0;
            case "BuildingGetNumBuildingsOfTypeConstructing": Out(2,(uint)Sites(I(0),I(1)).Count(s => !s.Complete)); return 0;
            case "BuildingGetNumUnitsOfTypeTraining": { string? t = _data.UnitType(I(1)); Out(2,(uint)_world.Producers.Values.Where(p => p.Team == I(0)).Sum(p => p.Queue.Count(q => q.Unit == t))); return 0; }
            case "BuildingGetBuildingCost": { var rule = _data.BuildingType(I(0)) is { } n2 ? _world.BuildingRules.GetValueOrDefault(n2) ?? _world.FactionConstructionRules.Values.FirstOrDefault(r => r.Name == n2) : null; Out(1,(uint)(rule?.FoodCost ?? 0)); Out(2,(uint)(rule?.OreCost ?? 0)); return 0; }
            case "BuildingGetAttachedResourceID": Out(1,Site(0) is { Resource: >= 0 } mill ? ObjectHandle(mill.Resource) : None); return 0;
            case "BuildingSetContainedResource": if (Site(0) is { Resource: >= 0 } over) _world.MissionStock(over.Resource,(long)(F(1)*1000),false); return 0;
            case "BuildingSetCatapultInNoWaitMode": _catapultWaits = !B(0); return 0;
            case "BuildingFireCatapult": if (Position(U(1)) is { } mark) FireCatapult(U(0),mark.X,mark.Z); return 0;
            case "BuildingEnableTechnique": Switch(DisabledTechniques,_data.Technique(I(1)),B(2)); return 0;
            case "BuildingEnableLOS": if (Site(0) is { } shown) { var p = _world.SitePosition(shown); _world.MissionReveals.Add((0,p.X,p.Z,_world.SiteSightMm(shown))); } return 0;
            case "GetCameraBoundaryID": { int found = _data.Boundaries.FindIndex(b => b.Name == Text(U(0))); uint number = found < 0 ? None : (uint)found; if (_cpu.Arguments > 1) Out(1,number); return number; }
            case "LimitAIBuildings": Limits[(I(0),_data.BuildingType(I(1)) ?? "")] = I(2); return 0;

            // Objects
            case "ObjectSetContainedFood": case "ObjectSetContainedOre": if (Stock(U(0)) is { } full) _world.MissionStock(full,(long)(F(1)*1000),false); return 0;
            case "ObjectAddFood": case "ObjectAddOre": if (Stock(U(0)) is { } more) _world.MissionStock(more,(long)(F(1)*1000),true); return 0;
            case "ObjectGetFood": case "ObjectGetOre": OutF(1,Stock(U(0)) is { } left ? _world.Resources[left].RemainingMilli/1000.0 : 0); return 0;
            case "ObjectKillObject": Break(U(0)); return 0;
            case "ObjectDeleteObject": DeletedObjects.Add(U(0)); Break(U(0)); return 0;
            case "ObjectSetDestroyable": if (Weak(U(0)) is { } weak) weak.Safe = !B(1); return 0;
            case "ObjectSetDestroyableByUnitType": if (Weak(U(0)) is { } only) only.OnlyType = _data.UnitType(I(1)); return 0;
            case "ObjectInitMeshes": SecondLooks[U(0)] = (F(1),F(1),_world.Tick,0); return 0;
            case "ObjectStartCrossFade": SecondLooks[U(0)] = (SecondLook(U(0),_world.Tick),F(2),_world.Tick,Math.Max(1,I(1))); return 0;
            case "ObjectPlayAnimation": ObjectPoses[U(0)] = (I(1),_world.Tick,B(2)); return 0;
            case "ObjectCreateObject": { int px = WorldX(F(2)),pz = (int)(F(3)*1000); RaisedThings.Add((I(0),px,pz)); return None; }
            // The player sees by the thing for as long as the script says (the watchers of Cirith Ungol, the torches of Helm's Deep).
            case "ObjectEnableLOS": if (Position(U(0)) is { } eye) Eyes[U(0)] = (eye.X,eye.Z,_data.Traits.TryGetValue((int)(U(0)-Objects),out var seer) ? seer.SightMm : 30000); return 0;
            case "ObjectDisableLOS": Eyes.Remove(U(0)); return 0;
            case "ObjectEnableScriptedEffectAttachments": if (B(1)) Kindled.Add(U(0)); else Kindled.Remove(U(0)); return 0;
            case "ObjectSetObjectCorruption": return 0;

            // Sides, stores and sight
            case "ResourceAddFood": if (_world.Economies.GetValueOrDefault(I(0)) is { } e1) e1.FoodMilli = Math.Min(e1.FoodCapacityMilli,e1.FoodMilli+I(1)*1000L); return 0;
            case "ResourceAddOre": if (_world.Economies.GetValueOrDefault(I(0)) is { } e2) e2.OreMilli = Math.Min(e2.OreCapacityMilli,e2.OreMilli+I(1)*1000L); return 0;
            case "ResourceAddPower": if (_world.Economies.GetValueOrDefault(I(0)) is { } e3) e3.Fate += I(1); return 0;
            case "ResourceSetPower": if (_world.Economies.GetValueOrDefault(I(0)) is { } e4) e4.Fate = I(1); return 0;
            case "ResourceGetFood": Out(1,(uint)((_world.Economies.GetValueOrDefault(I(0))?.FoodMilli ?? 0)/1000)); return 0;
            case "ResourceGetOre": Out(1,(uint)((_world.Economies.GetValueOrDefault(I(0))?.OreMilli ?? 0)/1000)); return 0;
            case "PlayerRevealLOSAtPosition": _world.MissionReveals.Add((I(0),WorldX(F(1)),(int)(F(2)*1000),I(4)*1000)); return 0;
            case "PlayerRevealLOSAtWaypoint": if (Position(U(1)) is { } lit) _world.MissionReveals.Add((I(0),lit.X,lit.Z,I(2)*1000)); return 0;
            case "ShareLOS": { int x = I(0),y = I(1); if (x != y) _world.MissionShared[(Math.Min(x,y),Math.Max(x,y))] = B(2); return 0; }
            case "DisableFogOfWar": _world.MissionSeesAll = true; return 0;
            case "ResetShroud": _world.MissionReveals.Clear(); _world.Reshroud(0); return 0;
            case "PlayerGetNumUnitsLostByPlayer": Out(2,(uint)_lost.GetValueOrDefault(I(0))); return 0;
            case "PlayerSetPopulationCapacity": _world.MissionPopulation[I(0)] = I(1); return 0;
            case "SetRoadblockPassability": Roadblock?.Invoke(I(0),B(1)); return 0;
            case "EnableAITraining": May(I(0),"Training",B(1)); return 0;
            case "EnableAIBuilding": May(I(0),"Building",B(1)); return 0;
            case "EnableAIHarvesting": May(I(0),"Harvesting",B(1)); return 0;
            case "EnableAIFighting": May(I(0),"Fighting",B(1)); if (B(1)) _held.Remove(I(0)); else _held.Add(I(0)); return 0;
            case "EnableAIExpansion": Profile(I(0),"Expansion",B(1) ? 1 : 0); return 0;
            case "EnableAIUnitTraining": { if (!_barred.TryGetValue(I(0),out var barred)) _barred[I(0)] = barred = []; Switch(barred,_data.UnitType(I(1)),B(2)); return 0; }

            // Scenes
            case "GetWaypoint": if (Position(U(0)) is { } wp) { OutF(1,SourceX(wp.X)); OutF(2,wp.Z/1000.0); OutF(3,_world.Navigation.GroundHeight(wp.X,wp.Z)/1000.0); } return 0;
            case "GameCameraMoveToBuilding": if (Position(U(0)) is { } b1) Focus = (b1.X,b1.Z,_world.Tick); return 0;
            case "GameCameraScrollToWayPoint": case "GameCameraMoveToWaypoint": if (Position(U(0)) is { } b2) Focus = (b2.X,b2.Z,_world.Tick); return 0;
            case "GameCameraScrollToLocation": case "GameCameraSetTarget": Focus = (WorldX(F(0)),(int)(F(1)*1000),_world.Tick); return 0;
            case "CameraFollowUnit": FollowUnit = Unit(0)?.Id ?? -1; return 0;
            case "DialogueSetRightPortraitActor": RightPortraitActor = I(0); RightPortraitUnit = _cpu.Arguments > 1 ? Unit(1)?.Id ?? -1 : -1; return 0;
            case "DialogueFadeRightPortraitUnitToAlpha": RightPortraitShown = F(1) > 0; return 0;
            case "TextMessage": Messages.Add((_world.Tick,Text(U(0)))); return 0;
            case "TimerStartScriptTimer": _scriptTimer = I(0) > 0 ? _world.Tick+Ticks(I(0)*60.0) : -1; return 0;
            case "TimerStopScriptTimer": _scriptTimer = -1; return 0;
            case "EffectPlayWayPoint": { int serial = ++_effectSerial; if (Position(U(1)) is { } fx) Effects.Add((_world.Tick,I(0),fx.X,fx.Z,serial)); Out(_cpu.Arguments > 3 ? 3 : 2,(uint)serial); return 0; }
            case "EffectPlayPosition": { int serial = ++_effectSerial; uint v = U(1); Effects.Add((_world.Tick,I(0),WorldX(_cpu.ReadFloat(v)),(int)(_cpu.ReadFloat(v+4)*1000),serial)); Out(2,(uint)serial); return 0; }
            case "EffectKillEffect": StoppedEffects.Add(I(0)); return 0;
            case "GrowingMagicRadiusCreateDamageUnits": case "GrowingMagicRadiusCreateKillUnits": case "GrowingMagicRadiusCreateKnockbackUnits":
                if (Position(U(1)) is { } burst && name != "GrowingMagicRadiusCreateKnockbackUnits") _world.MissionBlast(-2-I(0),burst.X,burst.Z,(int)(F(2)*1000),name.EndsWith("KillUnits") ? 100000 : (int)Math.Max(1,F(4)),0); return 0;
            case "SoundStopSound": case "SoundGetMusicSystemVolume": case "SoundSetMusicSystemVolume": return 0;

            case "SetActiveCameraBoundary": Boundary = U(0) < _data.Boundaries.Count ? I(0) : -1; return 0;
            // Hints about something new: the text the unit, the ability or the technique carries for it.
            case "AddNewUnitHint": case "AddNewBattleGearHint": case "AddNewUpgradeHint": if (_data.HintOf?.Invoke(name,I(0)) is { } hint and >= 0) Hints.Add((_world.Tick,hint)); return 0;
            // A voice of one kind of unit in a scene: its battle cry, its death.
            case "SoundPlaySpeechFXEvent": if (_data.UnitType(I(1)) is { } voice) Voices.Add((_world.Tick,I(0),voice)); return 0;
            case "BuildingApplyHitPointsOverride": if (Site(0) is { Health: > 0 } hardened) { double share = Share(hardened); hardened.HealthScale *= Math.Clamp(F(1),.01f,100); hardened.Health = Math.Max(1,(int)Math.Round(_world.SiteMaxHealth(hardened)*share)); } return 0;
            // The Tower of Sorcery burns whoever comes within twenty metres: eight a second, less with each graveyard taken (spells 107, 114-116).
            case "ObjectBattleGearActivate": if (Position(U(0)) is { } burning && I(1) switch { 0x33 => 8,0x39 => 6,0x38 => 4,0x37 => 2,_ => 0 } is > 0 and var burns) Burning[(U(0),I(1))] = (burning.X,burning.Z,burns); return 0;
            case "ObjectBattleGearDeactivate": Burning.Remove((U(0),I(1))); return 0;
            // The orb's blades of the Black Riders strike all within five metres (weapon 0x50); -1 gives them back their own.
            case "UnitBattleGearSetOverrideMeleeWeapon": if (Unit(0) is { } rider) rider.OrbBlades = I(1) == 0x50; return 0;
            case "UnitBattleGearApplyDamageMultiplier": if (Unit(0) is { } stronger) stronger.ScriptPower *= Math.Clamp(F(1),.01f,100); return 0;
            case "UnitBattleGearUnapplyDamageMultiplier": if (Unit(0) is { } weaker) weaker.ScriptPower /= Math.Clamp(F(1),.01f,100); return 0;
            case "UnitBattleGearSetOverrideIsDetector": if (Unit(0) is { } keen) keen.Detects = B(1); return 0;
            case "UnitEnableLOS": if (Unit(0) is { } watched) _world.MissionWatched.Add(watched.Id); return 0;
            case "UnitSetUnitVisible": if (Unit(0) is { } plain) plain.InPlainSight = B(1); return 0;
            case "UnitBattleGearGetPowerPurchaseCost": return _data.GearCost?.Invoke(I(0)) is { } price and >= 0 ? (uint)price : None;
            case "EnableAIFreeTraining": if (B(1)) _world.MissionFreeTraining.Add(I(0)); else _world.MissionFreeTraining.Remove(I(0)); return 0;
            case "CameraUnfollow": FollowUnit = -1; return 0;
            case "CameraJitterFull": case "CameraJitter": Shakes.Add((_world.Tick,F(0),_cpu.Arguments > 1 ? F(1) : .25f)); return 0;
            case "ObjectFlash": Flashes.Add((_world.Tick,U(0),Math.Max(.05f,F(1)),Math.Clamp(I(3),1,20))); return 0;
            case "UnitEnableBattleGearType": if (B(1)) DisabledGear.Remove(I(0)); else DisabledGear.Add(I(0)); return 0;
            // Settings this build has no use for, or that already are as the script wants them
            case "MarkObjectiveAsPersistantUntilComplete": case "BuildingSetCatapultInCinematicMode":
            case "BuildingSetCorruptionEpicenter": case "CameraSetFarClipPlane": 
            case "ObjectBattleGearGiveBattleGear": case "ObjectEnableWalkableMesh": case "UnitBattleGearOverrideIsPassive": case "BuildingSetBuildingCorruption": 
            
            case "DialogueFadeRightPortraitBackgroundToAlpha": case "EnableAIBattleGearUsage": case "EnableAIArmageddon": 
            case "EnableAIWorkerFighting": case "AISetMaxNumUnitsOfTypePerParty": case "AIUseCustomProfile": case "AddWarPartyAttackFocusType": case "ClearWarPartyAttackFocusList": case "SetCampaignTypeTutorial":
            case "SetCampaignScore": case "ShowCampaignScore": case "GameCameraSetRotation": case "TimeOfDayChangeSunLightOverTime": case "WeatherSetDesiredHumidity":
            case "WeatherSetHumidity": case "WeatherSetMaxHumidity": case "PlayerSetTeamColor":
                return 0;
        }
        if (!name.StartsWith("AIProfileSet",StringComparison.Ordinal)) return null;
        Profile(I(0),name[12..],name.EndsWith("Alpha",StringComparison.Ordinal) ? Percent(F(1)) : name.EndsWith("Difficulty",StringComparison.Ordinal) ? I(1) : B(1) ? 1 : 0); return 0;
    }

    private readonly HashSet<(int,int)> _given = []; private readonly List<int> _group = [];
    /// <summary>A thing the script means to be broken, even when the map's own record does not say it can be.</summary>
    private MissionThing? Weak(uint handle)
    {
        if (Thing(handle) is { } known) return known; if (Position(handle) is not { } at || handle < Objects || handle >= Points) return null;
        bool told = _data.Traits.TryGetValue((int)(handle-Objects),out var own); var made = new MissionThing((int)(handle-Objects),"",at.X,at.Z,told ? own.Health : 600) { Sound = own.Sound > 0 ? own.Sound : 91,Effect = own.Effect > 0 ? own.Effect : -1,Stays = own.Stays }; _data.Things.Add(made); return made;
    }
    private readonly HashSet<uint> _broken = [];
    private readonly SortedDictionary<int,uint> _breakers = [];
    public Dictionary<(int Team,string Building),int> Limits { get; } = [];
    public IReadOnlyCollection<uint> BrokenObjects => _broken;
    public IReadOnlyList<MissionThing> Things => _data.Things;
    private MissionThing? Thing(uint handle) => _data.Things.FirstOrDefault(t => ObjectHandle(t.Id) == handle);
    /// <summary>Sends a unit to break a thing of the map.</summary>
    public void Batter(SimUnit unit,uint thing)
    {
        if (Position(thing) is not { } at || _broken.Contains(thing)) return;
        _guards.Remove(unit.Id); _breakers[unit.Id] = thing;
        // A bridge's pier stands off the bank: a unit works on it from the nearest ground, and so do those who crowd behind.
        int cell = _world.MissionCell(unit,at.X,at.Z),reach = ThingReach; if (cell >= 0) { var ground = _world.Navigation.Center(cell); reach = Math.Clamp((int)Math.Sqrt(SimWorld.DistanceSquared((int)ground.X,(int)ground.Z,at.X,at.Z))+3000,ThingReach,15000); }
        // A bow or a throwing arm needs not come so near: it shoots at the thing from its own range.
        if (Shoots(unit)) reach = Math.Max(reach,unit.ReachMm*9/10);
        _breakReach[unit.Id] = reach; if (!Near(unit,at.X,at.Z,reach)) _world.MissionOrder(unit.Team,[unit.Id],OrderKind.Move,_world.MissionCell(unit,at.X,at.Z));
    }
    private readonly Dictionary<int,int> _breakReach = [];
    private static bool Shoots(SimUnit unit) => unit.Definition.IsRanged && unit.Definition.Attacks.Length > 0 && unit.Definition.FiresProjectile(0);
    private const int ThingReach = 7000;
    private void BreakThings(int tick)
    {
        foreach (var (id,thing) in _breakers.ToArray())
        {
            var unit = _world.Units[id]; void Leave() { _breakers.Remove(id); if (Poses.TryGetValue(id,out var pose) && pose.Loop && pose.State == 2) Poses.Remove(id); if (Shoots(unit)) unit.Bombards = null; }
            if (!unit.Present || _broken.Contains(thing) || Position(thing) is not { } at || unit.Order is not (OrderKind.Move or OrderKind.Idle or OrderKind.Stop)) { Leave(); continue; }
            if (!Near(unit,at.X,at.Z,_breakReach.GetValueOrDefault(id,ThingReach))) { if (Resting(unit)) { if (Near(unit,at.X,at.Z,14000)) { } else { Leave(); continue; } } else continue; }
            if (unit.Order == OrderKind.Move) _world.MissionOrder(unit.Team,[unit.Id],OrderKind.Stop);
            if (Thing(thing) is { Safe: true } || Thing(thing)?.OnlyType is { } only && only != unit.Definition.Name) { Leave(); continue; }
            if (Shoots(unit)) unit.Bombards = (at.X,at.Z,0); else { unit.Facing = UnitFacing.FromDirection(at.X-unit.X,at.Z-unit.Z); if (!Poses.ContainsKey(id)) Poses[id] = (2,tick,true); }
            Harm(thing,unit.Definition.DpsMilli/2);
        }
    }
    public void Harm(uint handle,long milli) { if (Thing(handle) is not { Broken: false } thing) { if (_broken.Contains(handle) || Thing(handle) != null) return; return; } thing.HealthMilli = Math.Max(0,thing.HealthMilli-milli); if (thing.Broken) { Break(handle); Sounds.Add((_world.Tick,thing.Sound)); if (thing.Effect >= 0) Effects.Add((_world.Tick,thing.Effect,thing.X,thing.Z,++_effectSerial)); } }
    /// <summary>Taken away by the script, with no ruin left.</summary>
    /// <summary>Things the script set down (by Objects id): the spiders' victims in the wood.</summary>
    public List<(int Type,int X,int Z)> RaisedThings { get; } = [];
    /// <summary>Things whose own fire the script has lit: the beacons of Gondor.</summary>
    public SortedSet<uint> Kindled { get; } = [];
    public SortedDictionary<uint,(int X,int Z,int Radius)> Eyes { get; } = [];
    public HashSet<uint> DeletedObjects { get; } = [];
    private void Break(uint thing) { if (!_broken.Add(thing)) return; if (!DeletedObjects.Contains(thing) && !_data.Boulders.Any(b => ObjectHandle(b.Id) == thing)) ObjectPoses[thing] = (5,_world.Tick,false); if (Thing(thing) is { } whole) whole.HealthMilli = 0; int id = (int)(thing-Objects); if (_world.Navigation.ObstacleIds.Contains(id)) _world.Navigation.SetObstacle(id,false); if (_data.Boulders.FirstOrDefault(b => ObjectHandle(b.Id) == thing) is { } boulder) boulder.Broken = true; }
    private void Aim(uint party,MissionParty.Step goal) { if (!_armies.TryGetValue(party,out var army)) return; army.Goal = goal; army.Waits = false; army.OrderedAt = -1; if (goal.Type == 2) { army.Orders.Add(goal); } }
    private int? Stock(uint thing) => thing >= Objects && thing < Points && _world.Resources.ContainsKey((int)(thing-Objects)) ? (int)(thing-Objects) : SiteOf(thing) is { Resource: >= 0 } site ? site.Resource : null;
    /// <summary>The script's own coordinates are the map's, as its waypoints are.</summary>
    private static double SourceX(int x) => x/1000.0;
    private static int WorldX(float x) => (int)(x*1000);

    /// <summary>Each stone, great or small, does 10,000 (0x7079c0) to what it lands on: nothing of the foe's stands that.</summary>
    private const int CatapultHarm = 10_000,CatapultGreat = 4000,CatapultFall = SimWorld.TicksPerSecond;
    /// <summary>The original's throw (Rings.exe 0x52ae94, 0x52af6b, 0x52b13e, 0x52b381): the arm swings for five seconds and its stone is gone from sight, six more pass, then one great
    /// stone comes down on the mark and, from a second and a half later until five seconds are over, ten middling and twenty small ones anywhere within ten metres of it.</summary>
    public void FireCatapult(uint site,int x,int z)
    {
        var from = Position(site) ?? (x,z); int team = SiteOf(site)?.Team ?? 0,tick = _world.Tick,strike = tick+(_catapultWaits ? 11 : 0)*SimWorld.TicksPerSecond+CatapultFall;
        CatapultShots.Add(new(tick+SimWorld.TicksPerSecond*3/2,tick+SimWorld.TicksPerSecond*5,x,z,from.X,from.Z,1,true));
        void Fall(int at,int px,int pz,int reach,float size) { _shots.Add((at,team,px,pz,reach)); CatapultShots.Add(new(at-CatapultFall,at,px,pz,from.X,from.Z,size,false)); }
        Fall(strike,x,z,CatapultGreat,2); uint roll = (uint)(tick*7919+x*31+z);
        uint Next() { roll = roll*1664525+1013904223; return roll>>8; }
        for (int i = 0; i < 30; i++)
        {
            double angle = Next()%6283/1000.0; int far = (int)(Next()%10000),at = strike+30+(int)(Next()%70); bool small = i >= 10;
            Fall(at,x+(int)(Math.Cos(angle)*far),z+(int)(Math.Sin(angle)*far),small ? 1200 : 1800,small ? .25f : .5f);
        }
    }

    private string DigestMore() => $":more:{_strikes.Count}:{string.Join(';',_armies.Values.Select(p => p.Id+"/"+string.Join(',',p.Members)+"/"+p.Orders.Count))}:{string.Join(';',_generators.Select(g => g.Running+"/"+g.NextTick+"/"+g.Alive.Count))}:{_tests.Count}:{_shots.Count}:{string.Join(',',_routes.Select(r => r.Key+"/"+r.Value.At))}";
}
