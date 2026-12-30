namespace Reforged.Simulation;

public sealed record MissionPoint(string Name,int X,int Z);
public sealed class MissionBoulder(int id,string name,double x,double y,double z,int owner = -1)
{
    /// <summary>The player the map gives it to; its harm spares him and his allies.</summary>
    public int Owner { get; } = owner;
    public int Id { get; } = id;
    public string Name { get; } = name;
    public double X { get; set; } = x;
    /// <summary>Height above the sea in metres.</summary>
    public double Y { get; set; } = y;
    public double Z { get; set; } = z;
    public double StartY { get; set; } public int RollTicks { get; set; } public int LevelTicks { get; set; }
    public double SpeedX { get; set; }
    public double SpeedY { get; set; }
    public double SpeedZ { get; set; }
    public double Travelled { get; set; }
    /// <summary>The height a fall began at, and whose hand sent the stone down.</summary>
    public double FellFrom { get; set; } = double.NaN;
    public int Team { get; set; }
    public bool Rolling { get; set; }
    public bool Broken { get; set; }
}

/// <summary>A thing of the map that can be broken: a spider's cave, a gate, a barricade.</summary>
public sealed class MissionThing(int id,string name,int x,int z,int health)
{
    public int Id { get; } = id;
    public string Name { get; } = name;
    public int X { get; } = x;
    public int Z { get; } = z;
    public int MaxHealth { get; } = health;
    public long HealthMilli { get; set; } = health*1000L;
    /// <summary>What is heard and seen as it falls (Objects.DestructionSoundType, DestructionEffectType).</summary>
    public int Sound { get; init; } = 91;
    public int Effect { get; init; } = -1;
    /// <summary>Objects.PersistsAfterDeath: its ruin stays.</summary>
    public bool Stays { get; init; }
    public bool Safe { get; set; }
    public string? OnlyType { get; set; }
    public bool Broken => HealthMilli <= 0;
}

/// <summary>What a mission script needs from the player's install, gathered by the game before the match starts.</summary>
public sealed class MissionData
{
    public required string Stem { get; init; }
    public required byte[] Script { get; init; }
    public Dictionary<int,ObjectTraits> Traits { get; init; } = [];
    /// <summary>Map object names to script handles (see MissionRuntime.UnitHandle and its companions).</summary>
    public required Dictionary<string,uint> Objects { get; init; }
    public required List<MissionPoint> Waypoints { get; init; }
    public required Func<int,string?> UnitType { get; init; }
    public required Func<int,string?> BuildingType { get; init; }
    public Func<int,string?>? ObjectType { get; init; }
    public required Func<int,string?> Technique { get; init; }
    /// <summary>A spoken line's length in milliseconds by actor and line, 0 when the install has none.</summary>
    public required Func<int,int,int> SpeechMs { get; init; }
    public List<MissionBoulder> Boulders { get; init; } = [];
    /// <summary>The hint a unit, an ability or a technique brings with it, by the command that asks for it; what an ability costs in Fate.</summary>
    public Func<string,int,int>? HintOf { get; init; }
    public Func<int,int>? GearCost { get; init; }
    /// <summary>How far the view may go, by name: the map file gives how much of the west, north, east and south edges is left out.</summary>
    public List<(string Name,(float Left,float Right,float Bottom,float Top) Limits)> Boundaries { get; init; } = [];
    public Func<string,int> TechLevelOf { get; init; } = _ => 0;
    public Dictionary<int,(int X,int Z)> Places { get; init; } = [];
    public List<MissionThing> Things { get; init; } = [];
}

public sealed class MissionObjective(int text,int parent)
{
    public int Text { get; } = text;
    public int Parent { get; } = parent;
    public int Description { get; set; } = -1;
    public uint Waypoint { get; set; }
    public bool Complete { get; set; }
    public int ChangedTick { get; set; }
}
public sealed record MissionSpeech(int Actor,int Line,int StartTick,int EndTick,bool Subtitle,int Serial);

/// <summary>A campaign mission: the original script (MissionCpu) driving this simulation. It answers the script's calls, watches
/// for what the script asked to hear of, and keeps what the screen should show (objectives, speech, camera, fades) as state,
/// so a restored match shows the same. Times are simulation ticks throughout: a mission replays exactly from the orders.</summary>
public sealed partial class MissionRuntime
{
    private const uint Units = 0x01000000,Buildings = 0x02000000,Objects = 0x03000000,Points = 0x04000000,Parties = 0x05000000,None = 0xffffffff;
    public static uint UnitHandle(int id) => Units+(uint)id;
    public static uint BuildingHandle(int id) => Buildings+(uint)id;
    public static uint ObjectHandle(int id) => Objects+(uint)id;
    public static uint WaypointHandle(int at) => Points+(uint)at;

    private enum Watch { Unit,Building,EveryoneDead,NearPoint,Built,Seen,Population,Fate,Moving,Place }
    private sealed record Registration(Watch Kind,uint A,uint B,uint C,int Start);

    private readonly SimWorld _world; private readonly MissionData _data; private readonly MissionCpu _cpu;
    private readonly List<(int Tick,int Order,uint Id)> _timers = []; private int _timerOrder;
    private readonly List<Registration> _watches = [];
    /// <summary>Kinds of building the script waits to see standing.</summary>
    public int[] AwaitedBuildings => [.. _watches.Where(w => w.Kind == Watch.Built).Select(w => (int)w.C)];
    private readonly Queue<(uint Kind,uint A,uint B)> _events = new();
    private readonly HashSet<int> _selectable = [];
    private int _resumeAt = -1; private bool _setup;
    private int _speechSerial;

    // What the screen shows.
    public List<MissionObjective> Objectives { get; } = [];
    public HashSet<uint> Markers { get; } = [];
    public MissionSpeech? Speech { get; private set; }
    public int PortraitActor { get; private set; } = -1;
    public bool PortraitShown { get; private set; }
    public bool Cinematic { get; private set; }
    public bool Skipping { get; private set; }
    public bool CameraEnabled { get; private set; }
    public string CameraPoint { get; private set; } = "";
    public int CameraTick { get; private set; }
    public float CameraSeconds { get; private set; }
    public string CameraPath { get; private set; } = "";
    public (int X,int Z,int Tick) Focus { get; private set; } = (0,0,-1);
    /// <summary>The black over the picture: from one strength to another between two ticks.</summary>
    public (float From,float To,int Start,int End) Fade { get; private set; }
    public List<int> Playlist { get; } = [];
    public int MusicSerial { get; private set; }
    public List<(int Tick,int Text)> Hints { get; } = [];
    public List<(int Tick,int Sound)> Sounds { get; } = [];
    public int ObjectivesOpened { get; private set; } = -1;
    public int HighlightedObjective { get; private set; } = -1;
    public bool SaveAllowed { get; private set; } = true;
    public int CelebratingTeam { get; private set; } = -1;
    public bool Ended { get; private set; }
    /// <summary>The script ended the mission from a scene (CinematicEndGame): no box says who won, as EndGame's does.</summary>
    public bool EndsWithScene { get; private set; }
    /// <summary>The report's names of the players: a text, or -1 for the person's own.</summary>
    public Dictionary<int,int> ReportNames { get; } = [];
    public HashSet<int> ReportOmits { get; } = [];
    public Dictionary<int,int> ReportInto { get; } = [];
    public bool Won { get; private set; }
    public HashSet<int> HeroPortraits { get; } = [];
    public HashSet<int> Removed { get; } = [];
    /// <summary>For the smoke tests: hears every call the script makes, and every event it is told of.</summary>
    public Action<string,uint[]>? Listen { get; set; }
    public string? Error { get; private set; }
    public IReadOnlyList<MissionBoulder> Boulders => _data.Boulders;
    public string Stem => _data.Stem;
    /// <summary>Calls the script made that this build does not carry out yet.</summary>
    /// <summary>A scene shows the whole field unless its script turns the fog on again once it has begun.</summary>
    public bool SceneFogged { get; private set; }
    /// <summary>The air's moisture as the script last set it (-1: the map's own); it rains when it is high.</summary>
    public int Humidity { get; private set; } = -1;
    public SortedDictionary<string,int> Unanswered { get; } = new(StringComparer.Ordinal);

    // What the script switched off.
    public HashSet<string> DisabledUnits { get; } = [];
    public HashSet<string> DisabledBuildings { get; } = [];
    public HashSet<string> DisabledTechniques { get; } = [];
    /// <summary>Hero abilities the script withholds (UnitEnableBattleGearType), by their BattleGear number.</summary>
    public HashSet<int> DisabledGear { get; } = [];
    /// <summary>SetPlayerTechLevel: what a side may own reaches up to this column TechLevel (Rings.exe 0x4966eb, 0x496722, 0x4a3a7e); without a word, everything.</summary>
    private readonly SortedDictionary<int,int> _techLevels = [];
    public int TechLevel(int team) => _techLevels.GetValueOrDefault(team,int.MaxValue);
    /// <summary>Whether the mission keeps this building, unit or technique from the side: withheld by name or beyond its level. The original then shows no button at all.</summary>
    public bool Closes(int team,string name) => DisabledBuildings.Contains(name) || DisabledUnits.Contains(name) || DisabledTechniques.Contains(name) || _data.TechLevelOf(name) > TechLevel(team);
    public HashSet<string> EnabledUnits { get; } = [];

    public MissionRuntime(SimWorld world,MissionData data)
    {
        _world = world; _data = data; _mapUnits = world.Units.Count; _cpu = new(data.Script) { Host = Answer }; Fade = (1,1,0,0);
    }

    private static int Ticks(double seconds) => Math.Max(0,(int)Math.Round(seconds*SimWorld.TicksPerSecond));

    public void Step()
    {
        if (Error != null || Ended) return;
        _world.Shelter(false); // the script itself may still kill
        try
        {
            if (!_setup) { _setup = true; _cpu.Start(); Call("Setup"); }
            RollBoulders();
            Observe();
            if (_cpu.Waiting)
            {
                if (_world.Tick < _resumeAt && !(Skipping && Cinematic)) return;
                Finish(_cpu.Resume());
            }
            while (!_cpu.Waiting && !Ended && _events.TryDequeue(out var next)) if (!_muted.Contains(next.Kind)) { Listen?.Invoke("EVENT",[next.Kind,next.A,next.B]); Call("Event",next.Kind,next.A,next.B); }
        }
        catch (Exception error) when (error is NotSupportedException or AccessViolationException or InvalidOperationException or DivideByZeroException or KeyNotFoundException or ArgumentException or IndexOutOfRangeException)
        {
            // A script that fails must not take the match with it: the battle goes on without it.
            Error = error.Message; Cinematic = CameraEnabled = false; Fade = (0,0,0,0); SaveAllowed = true; UnitsHurt = BuildingsHurt = true;
        }
        finally { _world.Shelter(!UnitsHurt); }
    }
    public bool UnitsHurt { get; private set; } = true;
    public bool BuildingsHurt { get; private set; } = true;

    private void Call(string function,params uint[] arguments) => Finish(_cpu.Invoke(function,[MissionCpu.InterfaceObject,.. arguments]));
    private void Finish(bool done) { if (done) _resumeAt = -1; }
    private void Wait(int ticks) { if (Skipping && Cinematic || ticks <= 0) return; _resumeAt = _world.Tick+ticks; _cpu.Suspend(); }

    /// <summary>The player asked to leave the scene that is playing.</summary>
    public void Skip() { if (!Cinematic) return; Skipping = true; Speech = null; }
    /// <summary>The player selected a unit of a type the script asked about.</summary>
    /// <summary>What a lesson waits for the player to do on the screen. It is told as an order, so that a replay hears it too.</summary>
    public enum Deed { Pick,Plan,Drop,PickBuilding,Scroll,ScrollMap,AimPower,OpenPowers }
    public void Selected(int target,int what = -1)
    {
        if (what < 0) { if (_selectable.Remove(target)) _events.Enqueue((19,(uint)target,0)); return; }
        if (!Awaited.Remove(((Deed)what,target),out var asked)) return;
        _events.Enqueue(((Deed)what) switch { Deed.Pick => (3u,asked.Of,0u),Deed.Plan => (91u,asked.Of,0u),Deed.Drop => (4u,asked.Of,0u),Deed.PickBuilding => (11u,asked.Of,0u),
            Deed.Scroll => (86u,0u,0u),Deed.ScrollMap => (87u,0u,0u),Deed.AimPower => (96u,asked.Of,0u),_ => (102u,0u,0u) });
    }
    /// <summary>The deeds asked for: of whom in the script's words, and which asking it is (one may be asked twice).</summary>
    public SortedDictionary<(Deed What,int Id),(uint Of,int Serial)> Awaited { get; } = [];
    private int _asked;
    private readonly HashSet<int> _scripted = []; private readonly int _mapUnits;
    private uint Scripted(SimUnit unit) { _scripted.Add(unit.Id); return UnitHandle(unit.Id); }
    /// <summary>How many of a side's units came out of its own buildings.</summary>
    private int Trained(int team,bool workers) => _world.Units.Count(u => u.Team == team && u.Id >= _mapUnits && !_scripted.Contains(u.Id) && u.Definition.Name.Contains("WORKER") == workers);
    private void Await(Deed what,int id,uint of) => Awaited[(what,id)] = (of,++_asked);
    public string? PlannedBuilding(int type) => _data.BuildingType(type);
    /// <summary>Raised when the script lets go of whatever the player holds; the lesson may also hold the camera still.</summary>
    public int Dropped { get; private set; }
    public bool CameraHeld { get; private set; }
    /// <summary>When the script last forgot the player's scrolling.</summary>
    public int ScrollForgotten { get; private set; } = -1;
    public int MapForgotten { get; private set; } = -1;
    /// <summary>Places of power the script raised, for the screen to show.</summary>
    public List<(int Id,double Angle)> RaisedPlaces { get; } = [];
    public bool WantsSelection(int type) => _selectable.Contains(type);

    // ---- Watching --------------------------------------------------------------------------------------------------

    private void Observe()
    {
        int tick = _world.Tick;
        foreach (var timer in _timers.Where(t => t.Tick <= tick).OrderBy(t => t.Tick).ThenBy(t => t.Order).ToArray()) { _timers.Remove(timer); _events.Enqueue((0,timer.Id,0)); }
        if (Speech is { } speech && tick >= speech.EndTick) Speech = null;
        ObserveMore(tick);
        if (_watches.Count == 0) return;
        foreach (var watch in _watches.ToArray())
        {
            if (watch.Kind is Watch.NearPoint or Watch.Seen or Watch.EveryoneDead && tick%5 != 0) continue;
            (uint,uint,uint)? raised = watch.Kind switch
            {
                Watch.Unit => UnitOf(watch.A) is { Health: > 0 } ? null : (5,watch.A,0),
                Watch.Building => SiteOf(watch.A) is { Health: > 0 } ? null : (13,watch.A,0),
                Watch.EveryoneDead => _world.ActiveUnits.Any(u => u.Team == (int)watch.A && u.Health > 0) || _world.OwnsBuilding((int)watch.A) ? null : (24,watch.A,0),
                Watch.NearPoint => Position(watch.B) is { } at && _world.ActiveUnits.Any(u => u.Team == (int)watch.A && u.Present && Near(u,at.X,at.Z,watch.C*1000L)) ? (28,watch.A,watch.B) : null,
                Watch.Built => Built((int)watch.A,(int)watch.C)-watch.Start >= (int)watch.B ? (27,watch.A,watch.C) : null,
                Watch.Seen => Position(watch.A) is { } seen && _world.InSight((int)watch.B,seen.X,seen.Z) ? (73,watch.A,watch.B) : null,
                Watch.Population => _world.PopulationUsed((int)watch.A) >= (int)watch.B ? (78,watch.A,watch.B) : null,
                Watch.Fate => _world.Economies.GetValueOrDefault((int)watch.A)?.Fate >= (int)watch.B ? (80,watch.A,watch.B) : null,
                Watch.Moving => _data.Boulders.Any(b => ObjectHandle(b.Id) == watch.A && b.Rolling) ? (83,watch.A,0) : null,
                Watch.Place => _world.PlacesOfPower.Any(p => ObjectHandle(p.Id) == watch.B && p.Owner == (int)watch.A) ? (67,watch.A,watch.B) : null,
                _ => null,
            };
            if (raised is not { } e) continue;
            _watches.Remove(watch); _events.Enqueue(e);
        }
    }

    private static bool Near(SimUnit unit,int x,int z,long radius) => SimWorld.DistanceSquared(unit.X,unit.Z,x,z) <= radius*radius;
    private int Built(int team,int type) => _data.BuildingType(type) is { } name ? _world.ConstructionSites.Values.Count(s => s.Team == team && s.Complete && s.Health > 0 && _world.SiteRules(s).Name == name) : 0;
    public SimUnit? UnitOf(uint handle) => handle >= Units && handle < Buildings && handle-Units < _world.Units.Count ? _world.Units[(int)(handle-Units)] : null;
    private ConstructionSite? SiteOf(uint handle) => handle >= Buildings && handle < Objects ? _world.ConstructionSites.GetValueOrDefault((int)(handle-Buildings)) : null;
    public (int X,int Z)? Position(uint handle)
    {
        if (handle >= Points && handle < Parties && handle-Points < _data.Waypoints.Count) { var p = _data.Waypoints[(int)(handle-Points)]; return (p.X,p.Z); }
        if (UnitOf(handle) is { } unit) return (unit.X,unit.Z);
        if (SiteOf(handle) is { } site) return _world.SitePosition(site);
        if (_data.Boulders.FirstOrDefault(b => ObjectHandle(b.Id) == handle) is { } boulder) return ((int)(boulder.X*1000),(int)(boulder.Z*1000));
        if (_world.PlacesOfPower.FirstOrDefault(p => ObjectHandle(p.Id) == handle) is { } place) return (place.X,place.Z);
        if (handle >= Objects && handle < Points && _data.Places.TryGetValue((int)(handle-Objects),out var spot)) return spot;
        return null;
    }

    // ---- Answering the script --------------------------------------------------------------------------------------

    private string Text(uint at) { uint p = _cpu.Read32(at+4); var text = new System.Text.StringBuilder(); if (p == 0) return ""; while (text.Length < 260 && _cpu.Read16(p) is var c and not 0) { text.Append((char)c); p += 2; } return text.ToString(); }

    private uint Answer(string name,uint a)
    {
        uint U(int n) => _cpu.Read32(a+4u*(uint)n); int I(int n) => (int)U(n); float F(int n) => _cpu.ReadFloat(a+4u*(uint)n); bool B(int n) => (U(n)&0xff) != 0;
        void Out(int n,uint value) => _cpu.Write32(U(n),value);
        SimUnit? Unit(int n) => UnitOf(U(n));
        Listen?.Invoke(name,[.. Enumerable.Range(0,Math.Min(8,_cpu.Arguments)).Select(U)]);
        switch (name)
        {
            // Names and places
            case "GetObjectID": Out(1,_data.Objects.GetValueOrDefault(Text(U(0)),None)); return 0;
            case "GetMapWaypointID": { int at = _data.Waypoints.FindIndex(p => p.Name == Text(U(0))); uint point = at < 0 ? None : Points+(uint)at; if (_cpu.Arguments > 1) Out(1,point); return point; }
            case "GetGameTime": return (uint)(_world.Tick*(1000/SimWorld.TicksPerSecond));
            case "GetScriptStatus": return 0;
            case "PlayerIsObjectInLOS": return Position(U(1)) is { } seen && _world.InSight(I(0),seen.X,seen.Z) ? 1u : 0;
            case "PlayerHasPlayerPurchasedBattleGear": return 1; // only ever asked before a tutorial hint about it
            case "ObjectGetHealth": _cpu.WriteFloat(U(1),_data.Boulders.FirstOrDefault(b => ObjectHandle(b.Id) == U(0)) is { Broken: false } ? 100 : Thing(U(0)) is { } whole ? whole.HealthMilli/1000f : _broken.Contains(U(0)) ? 0 : 100); return 0;
            case "UnitGetNumUnitsOfType": Out(2,(uint)_world.ActiveUnits.Count(u => u.Team == I(1) && u.Health > 0 && u.Definition.Name == _data.UnitType(I(0)))); return 0;

            // What to be told of
            case "RegisterCountdownGameTimer": _timers.Add((_world.Tick+Ticks(F(1)),_timerOrder++,U(0))); return 0;
            case "RegisterUnitKilled": _watches.Add(new(Watch.Unit,U(0),0,0,0)); return 0;
            case "RegisterBuildingKilled": _watches.Add(new(Watch.Building,U(0),0,0,0)); return 0;
            case "RegisterEverythingDead": _watches.Add(new(Watch.EveryoneDead,U(0),0,0,0)); return 0;
            case "RegisterPlayerNearWaypoint": _watches.Add(new(Watch.NearPoint,U(0),U(1),U(2),0)); return 0;
            case "RegisterNumBuildingsBuilt": _watches.Add(new(Watch.Built,U(0),U(1),U(2),_data.Stem.Contains("Tutorial") ? 0 : Built(I(0),I(2)))); // a quick pupil may have built it already
                return 0;
            case "RegisterObjectInLOS": _watches.Add(new(Watch.Seen,U(0),U(1),0,0)); return 0;
            case "RegisterPopulationReached": _watches.Add(new(Watch.Population,U(0),U(1),0,0)); return 0;
            case "RegisterTotalFatePoints": _watches.Add(new(Watch.Fate,U(0),U(1),0,0)); return 0;
            case "RegisterObjectMoving": _watches.Add(new(Watch.Moving,U(0),0,0,0)); return 0;
            case "RegisterPlayerGainedPlaceOfPowerAtObject": _watches.Add(new(Watch.Place,U(0),U(1),0,0)); return 0;
            case "RegisterUnitTypeSelected": _selectable.Add(I(0)); return 0;

            // Units
            case "UnitCreate": case "UnitCreateWithScale":
                Out(2,_data.UnitType(I(0)) is { } type && Position(U(3)) is { } place && _world.MissionSpawn(I(1),type,place.X,place.Z) is { } made ? Scripted(made) : None); if (name == "UnitCreateWithScale" && UnitOf(_cpu.Read32(U(2))) is { } sized) sized.SpawnScale = Math.Clamp(F(4),.1f,4); return 0;
            case "UnitDelete": if (Unit(0) is { } gone) Remove(gone); return 0;
            case "DeleteAllUnits": foreach (var unit in _world.ActiveUnits.Where(u => u.Health > 0).ToArray()) Remove(unit); return 0;
            case "UnitSetHealth": if (Unit(0) is { Health: > 0 } healed) healed.HealthMilli = healed.MaxHealth*10L*Math.Clamp(I(1),0,100); return 0;
            case "UnitMorphUnit": if (Unit(0) is { Health: > 0 } morphed) _world.MissionMorph(morphed,_data.UnitType(I(1)),I(2)); return 0;
            case "UnitSetWaypoint": if (Unit(0) is { Health: > 0 } placed && Position(U(1)) is { } to) _world.MissionPlace(placed,to.X,to.Z); return 0;
            case "UnitMoveWaypoint": Send(Unit(0),OrderKind.Move,U(1),B(4),run: B(2)); return 0;
            case "UnitGuardWaypoint": Send(Unit(0),OrderKind.Guard,U(1),B(3),run: B(2)); return 0;
            // The first call starts a round, those with the third flag add to it; one point alone is walked to and back from.
            case "UnitPatrolToWaypoint": case "UnitPatrolToWaypointOnBuilding": if (Unit(0) is { Health: > 0 } patrol) { if (!B(3) || !_routes.TryGetValue(patrol.Id,out var round)) _routes[patrol.Id] = round = new() { Run = B(2) }; round.Points.Add(U(1)); } return 0;
            // Holds its ground: at once, or (the last flag) when what it was told before is done (0x4ca46c, the order 1).
            case "UnitStandGround": if (Unit(0) is { Health: > 0 } guard) { _routes.Remove(guard.Id); _world.MissionOrder(guard.Team,[guard.Id],OrderKind.HoldGround,queued: B(2)); } return 0;
            case "UnitAttackBuilding": if (Unit(0) is { } sieger && SiteOf(U(1)) is { } besieged) _world.MissionOrder(sieger.Team,[sieger.Id],OrderKind.AttackStructure,-1,besieged.Id); return 0;
            case "UnitFaceUnit": case "UnitFaceWaypoint": if (Unit(0) is { Health: > 0 } facing && Position(U(1)) is { } look) _world.MissionFace(facing,look.X,look.Z); return 0;
            case "UnitAddToGlobalHeroPortrait": if (Unit(0) is { } hero) HeroPortraits.Add(hero.Id); return 0;
            case "UnitCelebrateVictoryAll": CelebratingTeam = I(0); return 0;
            case "UnitBombardWaypoint": if (Unit(0) is { Health: > 0 } gunner && Position(U(1)) is { } struck) gunner.Bombards = (struck.X,struck.Z,(int)Math.Clamp(F(2)*1000,0,40000)); return 0;
            case "UnitSetSummoning": if (Unit(0) is { } riser) riser.Arrives = true; return 0;
            case "UnitGetDistanceToWaypoint": if (Unit(0) is { } walker && Position(U(1)) is { } mark) _cpu.WriteFloat(U(2),(float)Math.Sqrt(SimWorld.DistanceSquared(walker.X,walker.Z,mark.X,mark.Z))/1000f); return 0;
            case "BuildingIsBuildingKilled": return SiteOf(U(0)) is { Health: > 0 } ? 0u : 1;
            // The order the scripts ask about is the march: told once the unit no longer walks to where it was sent.
            case "RegisterUnitDoesNotHaveOrderType": { uint u = U(0); int asked = _world.Tick; When(107,u,U(1),t => t > asked+2 && UnitOf(u) is { Health: > 0 } on && (on.Order != OrderKind.Move || on.Goal < 0 && on.OrderQueue.Count == 0)); return 0; }
            case "HideFOWBuildings": case "HideCursor": case "ShowCursor": case "FadeGameConsoleIn": case "FadeGameConsoleOut": return 0; // the scene itself covers the console and its cursor

            // War parties
            // (MissionRuntime.More.cs)

            // Buildings, sides and what may be made
            case "BuildingSetHealthPct": if (SiteOf(U(0)) is { } damaged) _world.MissionBuildingHealth(damaged,I(1)); return 0;
            case "ResourceSetFood": if (_world.Economies.GetValueOrDefault(I(0)) is { } larder) larder.FoodMilli = Math.Min(larder.FoodCapacityMilli,U(1)*1000L); return 0;
            case "ResourceSetOre": if (_world.Economies.GetValueOrDefault(I(0)) is { } stock) stock.OreMilli = Math.Min(stock.OreCapacityMilli,U(1)*1000L); return 0;
            case "SetAllianceOn": case "SetPlayerNeutralOn": _world.SetFriendly(I(0),I(1),name == "SetAllianceOn" ? 1 : 2,true); return 0;
            case "SetAllianceOff": case "SetPlayerNeutralOff": _world.SetFriendly(I(0),I(1),name == "SetAllianceOff" ? 1 : 2,false); return 0;
            case "UnitSetTypeEnabled": Switch(DisabledUnits,_data.UnitType(I(0)),B(1)); if (B(1) && _data.UnitType(I(0)) is { } allowed) EnabledUnits.Add(allowed); return 0;
            case "EnableBuildingTypeGood": case "EnableBuildingTypeEvil": Switch(DisabledBuildings,_data.BuildingType(I(0)),B(1)); return 0;
            case "EnableTechnique": Switch(DisabledTechniques,_data.Technique(I(0)),B(1)); return 0;
            case "BuildingRemoveUnit": _world.MissionProduction(_data.BuildingType(I(0)),_data.UnitType(I(1)),-1); return 0;
            case "BuildingAddUnitToIndex": _world.MissionProduction(_data.BuildingType(I(0)),_data.UnitType(I(1)),I(2)); return 0;

            // Objectives and messages
            case "AddNewMainObjective": Objective(I(0),-1); return 0;
            case "AddNewChildObjective": Objective(I(1),I(0)); return 0;
            case "SetObjectiveDescriptionID": if (Find(I(0)) is { } described) described.Description = I(1); return 0;
            case "SetObjectiveWaypoint": if (Find(I(0)) is { } marked) marked.Waypoint = U(1); return 0;
            case "MarkObjectiveAsComplete": Complete(I(0)); return 0;
            case "SetCurrentHighlightedObjective": HighlightedObjective = I(0); return 0;
            case "PopObjectivesScreen": ObjectivesOpened = _world.Tick; return 0;
            case "AddHintText": Hints.Add((_world.Tick,I(0))); return 0;
            case "AddMinimapMarker": Markers.Add(U(0)); return 0;
            case "RemoveMinimapMarker": Markers.Remove(U(0)); return 0;

            // Scenes
            case "CinematicFadeOutBeforeCinematic": UnitsHurt = BuildingsHurt = false; FadeTo(1,F(0)); return 0;
            case "CinematicFadeInAfterCinematic": UnitsHurt = BuildingsHurt = true; FadeTo(0,F(0)); return 0;
            case "FadeScreen": FadeTo(F(3),F(4)); return 0;
            case "CinematicBegin": UnitsHurt = BuildingsHurt = false; Cinematic = true; SceneFogged = false; Skipping = false; SaveAllowed = false; FadeTo(0,F(0)); return 0;
            case "CinematicBeginWithoutFade": UnitsHurt = BuildingsHurt = false; Cinematic = true; SceneFogged = false; Skipping = false; return 0;
            case "CinematicEnd": case "CinematicEndWithoutFade": UnitsHurt = BuildingsHurt = true; Cinematic = CameraEnabled = Skipping = false; Speech = null; PortraitShown = RightPortraitShown = false; FollowUnit = -1; CameraPoint = CameraPath = ""; SaveAllowed = true; return 0;
            case "CameraEnable": CameraEnabled = true; return 0;
            case "CameraMoveToCamWaypoint": FollowUnit = -1; CameraPoint = Text(U(0)); CameraPath = ""; CameraSeconds = F(1); CameraTick = _world.Tick; return 0;
            case "CameraFollowPath": CameraPath = Text(U(0)); CameraSeconds = _cpu.Arguments > 2 ? F(1) : 0; CameraTick = _world.Tick; FollowUnit = -1; return 0;
            case "GameCameraMoveToUnit": case "GameCameraScrollToUnit": if (Position(U(0)) is { } watched) Focus = (watched.X,watched.Z,_world.Tick); return 0;
            case "WaitGameTime": case "WaitSystemTime": Wait(Ticks(F(0))); return 0;
            case "DialogueSetLeftPortraitActor": PortraitActor = I(0); PortraitUnit = _cpu.Arguments > 1 ? Unit(1)?.Id ?? -1 : -1; return 0;
            case "DialogueFadeLeftPortraitUnitToAlpha": PortraitShown = F(1) > 0; return 0;
            case "DialoguePlayLine": return Say(I(0),I(1),B(2),I(3),B(7));
            case "EndGame": case "CinematicEndGame": Ended = true; EndsWithScene = name[0] == 'C'; Won = B(0); Cinematic = CameraEnabled = false; return 0;
            // The report after the battle: whose names stand in it, who is left out and whose deeds count as another's.
            case "PlayerSetNameAsProfileName": ReportNames[I(0)] = -1; return 0;
            case "PlayerSetName": ReportNames[I(0)] = I(1); return 0;
            case "PlayerOmitPlayerFromScoreReport": ReportOmits.Add(I(0)); return 0;
            case "PlayerContributeScoreToAnotherPlayer": ReportInto[I(0)] = I(1); return 0;
            case "EnableSaveLoad": SaveAllowed = B(0); return 0;

            case "EnableShroud": _world.Shroud = B(0); return 0;

            // Sound
            case "MusicClearPlaylist": Playlist.Clear(); return 0;
            case "MusicAddToPlaylist": Playlist.Add(I(0)); return 0;
            case "MusicStartMusic": case "MusicSetPlaylistNext": MusicSerial++; return 0;
            case "SoundPlaySound": Sounds.Add((_world.Tick,I(0))); return 0;

            // Settings this build has no use for, or that already are as the script wants them
            case "EnableCheckForEndGame": case "EnableAIFreeUnitDefense":
            case "SetMaxUnits": case "SetGameConsoleGood": case "SetGameConsoleEvil": case "SetMissionType": case "SetCampaignTypeGood": case "SetCampaignTypeEvil": case "SetScriptStatus":
            case "EnableFogOfWar": SceneFogged = Cinematic; return 0;
            case "WeatherSetHumidity": Humidity = I(0); return 0;
            case "WeatherSetDesiredHumidity": Humidity = I(0); return 0;
            case "SetPlayerTechLevel": _techLevels[I(0)] = I(1); return 0;
            case "EnableSky": case "SetSkyTexture":
            case "DialogueEnableSpeech": case "DialogueEnableSubtitles": case "DialogueLoadActor": case "DialogueFadeLeftPortraitBackgroundToAlpha":
            case "SetObjectiveType": case "CinematicPrepareSound": case "CinematicRestoreSound": case "MusicStopMusic": return 0;
            case "UnitEnableGlobalUnitDamage": UnitsHurt = B(0); return 0;
            case "BuildingEnableGlobalBuildingDamage": BuildingsHurt = B(0); return 0;
        }
        if (AnswerMore(name,a) is { } more) return more;
        Unanswered[name] = Unanswered.GetValueOrDefault(name)+1;
        return 0;
    }

    private static void Switch(HashSet<string> off,string? name,bool on) { if (name == null) return; if (on) off.Remove(name); else off.Add(name); }
    private void Order(SimUnit? unit,OrderKind kind,uint where) { if (unit is { Health: > 0 } && Position(where) is { } to) _world.MissionOrder(unit.Team,[unit.Id],kind,_world.MissionCell(unit,to.X,to.Z)); }
    private void Remove(SimUnit unit) { if (unit.Health > 0 && Removed.Add(unit.Id)) _world.UnrecordTrained(unit); unit.Invincible = false; unit.HealthMilli = 0; }
    private MissionObjective? Find(int text) => Objectives.FirstOrDefault(o => o.Text == text);
    private void Objective(int text,int parent) { if (Find(text) == null) Objectives.Add(new(text,parent) { ChangedTick = _world.Tick }); }
    private void Complete(int text)
    {
        if (Find(text) is not { Complete: false } done) return;
        done.Complete = true; done.ChangedTick = _world.Tick;
        // A heading is done once everything under it is.
        if (done.Parent >= 0 && Find(done.Parent) is { } heading && Objectives.Where(o => o.Parent == heading.Text).All(o => o.Complete)) Complete(heading.Text);
    }
    private void FadeTo(float target,float seconds)
    {
        int tick = _world.Tick; float now = Fade.End <= tick ? Fade.To : Fade.From+(Fade.To-Fade.From)*(tick-Fade.Start)/Math.Max(1,Fade.End-Fade.Start);
        Fade = (now,target,tick,tick+Ticks(seconds));
        if (target >= 1 && seconds > 0) Wait(Ticks(seconds)); // the scene starts once the picture is black
    }
    private uint Say(int actor,int line,bool wait,int holdMs,bool subtitle)
    {
        int length = _data.SpeechMs(actor,line);
        if (Skipping && Cinematic) return (uint)length;
        int shown = Math.Max(length,wait ? 0 : Math.Min(holdMs,8000)); if (shown == 0) shown = 2500;
        int ticks = Ticks(shown/1000.0)+2;
        Speech = new(actor,line,_world.Tick,_world.Tick+ticks,subtitle,++_speechSerial);
        if (wait) Wait(ticks);
        return (uint)length;
    }

    // ---- Boulders --------------------------------------------------------------------------------------------------

    /// <summary>A unit leans on a boulder: it goes the way it is pushed.</summary>
    public void Push(MissionBoulder boulder,SimUnit unit)
    {
        if (boulder.Rolling || boulder.Broken) return;
        double dx = boulder.X-unit.X/1000.0,dz = boulder.Z-unit.Z/1000.0,length = Math.Max(.1,Math.Sqrt(dx*dx+dz*dz));
        // Of the ways a push can send it, the one that falls away steepest: units push from whatever side they reached.
        (double X,double Z) best = (dx/length,dz/length); double drop = double.MinValue;
        for (int i = 0; i < 24; i++)
        {
            double angle = i*Math.PI/12,x = Math.Cos(angle),z = Math.Sin(angle),fall = Ground(boulder.X,boulder.Z)-Ground(boulder.X+x*9,boulder.Z+z*9)+(x*dx+z*dz)/length*2;
            if (fall > drop) { drop = fall; best = (x,z); }
        }
        boulder.StartY = boulder.Y; boulder.Rolling = true; boulder.SpeedX = best.X*6; boulder.SpeedZ = best.Z*6; boulder.Team = unit.Team; Markers.RemoveWhere(m => Position(m) is { } mark && Math.Abs(mark.X/1000.0-boulder.X) < 25 && Math.Abs(mark.Z/1000.0-boulder.Z) < 25); Sounds.Add((_world.Tick,92));
    }

    private double Ground(double x,double z) => _world.Navigation.GroundHeight((int)(Math.Clamp(x,.5,_world.Navigation.Width*_world.Navigation.CellSize/1000.0-.5)*1000),(int)(Math.Clamp(z,.5,_world.Navigation.Height*_world.Navigation.CellSize/1000.0-.5)*1000))/1000.0;

// The original's own stone (Objects FALLING_BOULDER, Weapons BOULDER): 800 within 4 m of where it breaks, half as much again to
    // buildings, sparing the player the map gives the stone to and his allies, as all harm over an area does (Rings.exe 0x4d0038, 0x403518);
    // rolling by, it harms nobody; the huge impact's dust and the breaking sound; it breaks at the first hard landing (The Grey Ledge at 25:49 of a recording).
    private const int BoulderDamage = 800,BoulderBlastMm = 4000,BoulderSiege = 1200,BoulderDust = 377; private const double BoulderReach = 2.2,HardFall = 2.5;
    private void RollBoulders()
    {
        const double step = 1.0/SimWorld.TicksPerSecond;
        foreach (var boulder in _data.Boulders.Where(b => b.Rolling))
        {
            double ground = Ground(boulder.X,boulder.Z); bool air = boulder.Y > ground+.3;
            if (air) { boulder.SpeedY -= 9.8*step; if (double.IsNaN(boulder.FellFrom)) boulder.FellFrom = boulder.Y; }
            else
            {
                boulder.SpeedY = 0; boulder.FellFrom = double.NaN;
                boulder.SpeedX += 9.8*step*(Ground(boulder.X-1,boulder.Z)-Ground(boulder.X+1,boulder.Z))/2;
                boulder.SpeedZ += 9.8*step*(Ground(boulder.X,boulder.Z-1)-Ground(boulder.X,boulder.Z+1))/2;
                double slow = 1-.6*step; boulder.SpeedX *= slow; boulder.SpeedZ *= slow;
            }
            double speed = Math.Sqrt(boulder.SpeedX*boulder.SpeedX+boulder.SpeedZ*boulder.SpeedZ);
            if (speed > 18) { boulder.SpeedX *= 18/speed; boulder.SpeedZ *= 18/speed; speed = 18; }
            boulder.X += boulder.SpeedX*step; boulder.Z += boulder.SpeedZ*step; boulder.Travelled += speed*step;
            double floor = Ground(boulder.X,boulder.Z); boulder.Y = Math.Max(boulder.Y+boulder.SpeedY*step,floor);
            bool landed = air && boulder.Y <= floor+.01 && boulder.FellFrom-floor >= HardFall;
            int x = (int)(boulder.X*1000),z = (int)(boulder.Z*1000),y = (int)(boulder.Y*1000);
            bool struck = !landed && _world.MissionCrush(x,y,z,(int)(BoulderReach*1000),boulder.Owner);
            // Off the slope it has nothing left to roll down: it breaks where it comes to level ground, and never lies turning on one spot.
            boulder.RollTicks++; double fallen = boulder.StartY-floor; bool level = !air && fallen > 3 && Math.Max(Math.Abs(Ground(boulder.X+1.5,boulder.Z)-Ground(boulder.X-1.5,boulder.Z)),Math.Abs(Ground(boulder.X,boulder.Z+1.5)-Ground(boulder.X,boulder.Z-1.5))) < .7;
            boulder.LevelTicks = level ? boulder.LevelTicks+1 : 0; bool spent = boulder.LevelTicks >= 6 || !air && (speed < 1.5 && boulder.RollTicks > 10 || boulder.RollTicks > 12*SimWorld.TicksPerSecond);
            if (!landed && !struck && !spent && boulder.Travelled < 140 && _world.Navigation.Cell(x,z) >= 0) continue;
            boulder.Rolling = false; boulder.Broken = true; Sounds.Add((_world.Tick,91));
            _world.MissionBlast(boulder.Owner,x,z,BoulderBlastMm,BoulderDamage,BoulderSiege); Effects.Add((_world.Tick,BoulderDust,x,z,++_effectSerial));
        }
    }


    /// <summary>--end-at (tests): the mission is over here and now.</summary>
    public void EndForProof(bool won) { Ended = true; Won = won; Cinematic = CameraEnabled = false; }
    public string Digest() => DigestMore()+$":mission:{Stem}:{_cpu.Instructions}:{Ended}:{Won}:{Error}:{string.Join(',',Objectives.Select(o => o.Text+"="+o.Complete))}:{string.Join(',',_data.Boulders.Select(b => (int)(b.X*1000)+"/"+(int)(b.Z*1000)))}";
}
