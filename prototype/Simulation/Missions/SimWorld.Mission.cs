namespace Reforged.Simulation;

/// <summary>The simulation's side of a campaign mission (MissionRuntime): sides that do not fight each other, and what a script
/// does to units and buildings directly.</summary>
public sealed partial class SimWorld
{
    public MissionRuntime? Mission { get; set; }
    /// <summary>Pairs of sides at peace, by why: 1 an alliance, 2 neutrality.</summary>
    private readonly SortedDictionary<(int,int),int> _friendly = [];

    /// <summary>Whether two sides fight. Without a mission every other side is an enemy.</summary>
    public bool Enemies(int a,int b) => a != b && (_friendly.Count == 0 || !_friendly.ContainsKey((Math.Min(a,b),Math.Max(a,b))));

    internal void SetFriendly(int a,int b,int reason,bool on)
    {
        if (a == b) return; var pair = (Math.Min(a,b),Math.Max(a,b)); int now = _friendly.GetValueOrDefault(pair);
        now = on ? now|reason : now&~reason; if (now == 0) _friendly.Remove(pair); else _friendly[pair] = now;
        foreach (var unit in ActiveUnits.Where(u => u.Target >= 0 && !Enemies(u.Team,Units[u.Target].Team))) ReleaseCombat(unit);
    }

    internal void MissionOrder(int team,int[] units,OrderKind kind,int cell = -1,int target = -1,bool queued = false)
    {
        units = [.. units.Where(id => Units[id].Present)]; if (units.Length > 0) Dispatch(new(Tick,_sequence++,team,units,cell,target,kind,Queued: queued));
    }

    /// <summary>The heights of the map's named points by their place: many stand on a wall or a storey of a tower, over other ground.</summary>
    public Dictionary<(int X,int Z),int> MissionLevels { get; } = [];
    private int LevelCell(int x,int z)
    {
        if (MissionLevels.TryGetValue((x,z),out int height)) return Math.Max(0,Navigation.LevelNode(x,z,height));
        foreach (var unit in ActiveUnits) if (unit.X == x && unit.Z == z && unit.Node >= Navigation.GroundCount) return unit.Node;
        return Math.Max(0,Navigation.Cell(x,z));
    }

    /// <summary>Marches a script asked for at a walk, by the order's number: the first flag of its march commands is "run".</summary>
    private readonly SortedSet<int> _walkOrders = [];
    internal void MissionWalk() => _walkOrders.Add(_sequence-1);
    internal void MissionPaces()
    {
        if (_walkOrders.Count == 0) return;
        foreach (var unit in ActiveUnits)
            unit.Walking = IsWalking(unit.Team) || unit.Target < 0 && unit.Order is OrderKind.Move or OrderKind.Patrol or OrderKind.Guard or OrderKind.AttackMove && _walkOrders.Contains(unit.OrderSequence);
    }

    internal int MissionCell(SimUnit unit,int x,int z)
    {
        var nav = Nav(unit); int cell = LevelCell(x,z),near = nav.Nearest(cell);
        // One pressed onto a spot too tight for its body sets out from the nearest that is not.
        int from = nav.CanStand(unit.Node) ? unit.Node : nav.Nearest(unit.Node,radius: 6); if (from < 0) from = unit.Node;
        if (cell >= Navigation.GroundCount) { if (near >= 0 && nav.IsConnected(near,from)) return near; cell = Math.Max(0,Navigation.Cell(x,z)); near = nav.Nearest(cell); } if (near >= 0 && nav.IsConnected(near,from)) return near;
        int joined = nav.Nearest(cell,radius: 16,connectedTo: from); return joined >= 0 ? joined : near; // as near as it can be reached
    }

    /// <summary>A script sends a whole party to one point, one by one: each gets a place of its own there, so that none jostles for another's.</summary>
    internal int MissionPlaceOfOwn(SimUnit unit,int cell)
    {
        if (cell < 0) return cell; var nav = Nav(unit); var (x,z) = nav.Center(cell); var taken = new HashSet<int>();
        foreach (var other in ActiveUnits)
        {
            if (other.Id == unit.Id || !other.Present) continue; int at = other.Goal >= 0 ? other.Goal : other.Node; if (at >= Navigation.GroundCount && at != cell) continue;
            var (ox,oz) = Navigation.Center(at); if (DistanceSquared(x,z,ox,oz) < 9000L*9000) taken.Add(at);
        }
        if (!taken.Contains(cell) && taken.Count == 0) return cell; int own = nav.FormationSlot(cell,taken); if (own < 0) return cell;
        var (nx,nz) = nav.Center(own); return DistanceSquared(x,z,nx,nz) <= 7000L*7000 ? own : cell;
    }

    internal SimUnit? MissionSpawn(int team,string name,int x,int z)
    {
        if (!Rules.Units.TryGetValue(name,out var definition)) return null;
        var nav = Navigation.ForBody(definition.BodyRadiusMm,definition.BodyHeightMm); int cell = LevelCell(x,z);
        var taken = ActiveUnits.Where(u => u.Present).Select(u => u.Node).ToHashSet();
        for (int tries = 0; tries < 200; tries++)
        {
            int at = nav.Nearest(cell,taken); if (at < 0) return null;
            if (CanPlace(SpawnCandidate(team,at,definition)))
            {
                // A script's unit looks south, at the view (0x4c8f65 turns it by 180 degrees).
                var made = Spawn(team,at,definition); made.Facing = made.PreviousFacing = UnitFacing.FullTurn/2; return made;
            }
            taken.Add(at);
        }
        return null;
    }

    /// <summary>Sets a unit down somewhere else at once.</summary>
    internal void MissionPlace(SimUnit unit,int x,int z)
    {
        MissionOrder(unit.Team,[unit.Id],OrderKind.Stop);
        var taken = ActiveUnits.Where(u => u.Present && u != unit).Select(u => u.Node).ToHashSet(); int at = Nav(unit).Nearest(LevelCell(x,z),taken); if (at < 0) at = Nav(unit).Nearest(Math.Max(0,Navigation.Cell(x,z)),taken); if (at < 0) return;
        unit.TransitNode = -1; unit.TravelProgress = 0; unit.GroundSegment = unit.FreeMovement = false; unit.Path.Clear(); unit.Waypoint = 0; unit.Goal = -1; unit.IdleGuardOrigin = at;
        unit.Node = at; (unit.X,unit.Z) = Navigation.Center(at); unit.Y = Navigation.NodeHeight(at); unit.Movement.Clear();
    }

    /// <summary>Gives a unit to another side, or makes it another kind of unit.</summary>
    internal void MissionMorph(SimUnit unit,string? name,int team)
    {
        MissionOrder(unit.Team,[unit.Id],OrderKind.Stop); ReleaseCombat(unit);
        if (name != null && name != unit.Definition.Name && Rules.Units.TryGetValue(name,out var definition)) { unit.Definition = definition; unit.HealthMilli = Math.Min(unit.HealthMilli,definition.MaxHealth*1000L); }
        if (unit.Team == team) return;
        foreach (var other in ActiveUnits.Where(u => u.Target == unit.Id)) ReleaseCombat(other);
        unit.Team = team;
    }

    internal void MissionBuildingHealth(ConstructionSite site,int percent)
    {
        int health = (int)((long)SiteMaxHealth(site)*Math.Clamp(percent,0,100)/100);
        if (health <= 0) { site.Health = 0; DestroySite(site,null); } else site.Health = health;
    }

    internal void MissionProduction(string? building,string? unit,int slot)
    {
        if (building == null || unit == null || !ProducedUnits.TryGetValue(building,out var units)) return;
        var list = units.Where(u => u != unit).ToList();
        if (slot >= 0 && ProductionRules.ContainsKey(unit)) list.Insert(Math.Min(slot,list.Count),unit);
        ProducedUnits[building] = [.. list];
        foreach (var producer in Producers.Values) if (ConstructionSites.TryGetValue(producer.Id,out var site) && SiteRules(site).Name == building) producer.Units = ProducedUnits[building];
    }

    /// <summary>Sends a party against the nearest thing the player owns, fighting on the way.</summary>
    internal void MissionAssault(int team,List<int> party,int player)
    {
        var first = party.Select(id => Units[id]).FirstOrDefault(u => u.Present); if (first == null) return;
        var goal = ConstructionSites.Values.Where(s => s.Team == player && s.Health > 0).Select(s => SitePosition(s))
            .Concat(ActiveUnits.Where(u => u.Team == player && u.Present).Select(u => (u.X,u.Z))).OrderBy(p => DistanceSquared(first.X,first.Z,p.Item1,p.Item2)).Take(1).ToArray();
        if (goal.Length > 0) MissionOrder(team,[.. party],OrderKind.AttackMove,MissionCell(first,goal[0].Item1,goal[0].Item2));
    }

    /// <summary>Whether something heavy that rolls comes up against a foe's building, on which it breaks.</summary>
    internal bool MissionCrush(int x,int y,int z,int radius,int owner) => ConstructionSites.Values.Any(s =>
    {
        if (s.Team < 0 || s.Health <= 0 || !Enemies(owner,s.Team)) return false;
        var p = SitePosition(s); long reach = radius+s.RadiusMm*2L/3; return Math.Abs(Navigation.GroundHeight(p.X,p.Z)-y) < 4000 && DistanceSquared(x,z,p.X,p.Z) <= reach*reach;
    });

    internal void Shelter(bool on) => Grid.NoHarm = on;

    private readonly Dictionary<int,int> _pushers = [],_leaning = [];
    /// <summary>The nearest of the ordered units walks to a boulder and pushes it.</summary>
    private void BeginPush(SimCommand command)
    {
        if (Mission?.Things.FirstOrDefault(t => t.Id == command.Target) is { Broken: false } thing)
        {
            foreach (var breaker in command.Units.Where(id => id >= 0 && id < Units.Count).Select(id => Units[id]).Where(u => u.Team == command.Team && u.Present)) Mission.Batter(breaker,MissionRuntime.ObjectHandle(thing.Id));
            return;
        }
        if (Mission?.Boulders.FirstOrDefault(b => b.Id == command.Target) is not { Rolling: false,Broken: false } boulder) return;
        int x = (int)(boulder.X*1000),z = (int)(boulder.Z*1000);
        var unit = command.Units.Where(id => id >= 0 && id < Units.Count).Select(id => Units[id]).Where(u => u.Team == command.Team && u.Present).OrderBy(u => DistanceSquared(u.X,u.Z,x,z)).FirstOrDefault();
        if (unit == null) return;
        MissionOrder(unit.Team,[unit.Id],OrderKind.Move,MissionCell(unit,x,z)); _pushers[unit.Id] = boulder.Id;
    }

    /// <summary>0 easy, 1 normal, 2 hard: the install's DifficultyLevels give the player's enemies 0.75, 1 or 1.25 of their
    /// health and of their weapons' damage; the player's side, its allies and all buildings keep their own. 3 is this fork's own: half as much again.</summary>
    public int MissionDifficulty { get; set; } = 1;
    public static readonly int[] DifficultyScales = [750_000,1_000_000,1_250_000,1_500_000];
    private void ApplyDifficulty()
    {
        int scale = DifficultyScales[Math.Clamp(MissionDifficulty,0,3)];
        foreach (var unit in ActiveUnits)
        {
            int wanted = unit.Team > 0 && Enemies(0,unit.Team) ? scale : 1_000_000; if (unit.DifficultyPpm == wanted) continue;
            long before = Math.Max(1,unit.MaxHealth),health = unit.HealthMilli; unit.DifficultyPpm = wanted;
            if (health > 0) { bool safe = unit.Invincible; unit.Invincible = false; unit.HealthMilli = Math.Max(1,health*unit.MaxHealth/before); unit.Invincible = safe; }
        }
    }

    /// <summary>A scene that moves units about can leave one with somewhere to go but no way there: it would stand for good. Such a
    /// unit is given its way again.</summary>
    private void WakeStalled()
    {
        foreach (var unit in ActiveUnits)
        {
            if ((Tick+unit.Id*7)%40 != 0 || !unit.Present || unit.Target >= 0 || unit.Goal < 0 || unit.TransitNode >= 0 || unit.Waypoint < unit.Path.Count
                || unit.Order is not (OrderKind.Move or OrderKind.AttackMove or OrderKind.Patrol) || unit.CombatWaiting) continue;
            var to = Navigation.Center(unit.Goal); if (DistanceSquared(unit.X,unit.Z,to.X,to.Z) > 5000L*5000) PlanOrderRoute(unit,unit.Goal);
        }
    }

    private void UpdateMission()
    {
        if (Mission is not { } mission) return;
        ApplyDifficulty();
        WakeStalled(); UpdateSnares();
        foreach (var (id,target) in _pushers.OrderBy(p => p.Key).ToArray())
        {
            var unit = Units[id]; var boulder = mission.Boulders.FirstOrDefault(b => b.Id == target);
            if (boulder == null || boulder.Rolling || boulder.Broken || !unit.Present) { _pushers.Remove(id); continue; }
            // He walks right up to the stone (or as near as the ground lets him), turns to it, leans on it, and only then it goes.
            int bx = (int)(boulder.X*1000),bz = (int)(boulder.Z*1000); long at = DistanceSquared(unit.X,unit.Z,bx,bz),close = unit.Definition.BodyRadiusMm+1900,reach = unit.Definition.BodyRadiusMm+4000; bool still = unit.Goal < 0;
            if (at <= close*close || still && at <= reach*reach)
            {
                if (unit.Order == OrderKind.Move && !still) MissionOrder(unit.Team,[unit.Id],OrderKind.Stop);
                bool faced = FaceForPoint(unit,bx,bz); if (!faced) { _leaning.Remove(id); continue; }
                if (!_leaning.TryGetValue(id,out int since)) _leaning[id] = since = Tick; if (Tick-since < 8) continue;
                mission.Push(boulder,unit); _pushers.Remove(id); _leaning.Remove(id);
            }
            else if (unit.Order != OrderKind.Move) { _pushers.Remove(id); _leaning.Remove(id); }
        }
        mission.Step();
    }
}
public sealed partial class SimWorld
{
    /// <summary>A building the mission starts with, on an obstacle the map already holds.</summary>
    public ConstructionSite MissionBuilding(int id,string name,int team,int x,int z)
    {
        var site = new ConstructionSite(id,id,Placements[name].InteractionRadiusMm,name,x,z) { Team = team,Health = BuildingRules[name].MaxHealth,Complete = true };
        ConstructionSites.Add(id,site); Navigation.SetObstacle(id,true);
        int cell = Navigation.Cell(x,z); var widest = Rules.Units.Values.Where(u => u.BodyRadiusMm < 900).MaxBy(u => u.BodyRadiusMm)!;
        int exit = Navigation.ForBody(widest.BodyRadiusMm,widest.BodyHeightMm).Nearest(cell,radius: 40);
        CompleteBuilding(site,exit >= 0 ? exit : Navigation.Nearest(cell,radius: 40)); return site;
    }

    /// <summary>A Mill, Foundry or their Evil counterparts already standing over a resource.</summary>
    public void MissionResourceBuilding(int resource,int team)
    {
        var site = ConstructionSites[resource]; site.Team = team; site.Complete = true; Navigation.SetObstacle(site.Obstacle,true); site.Health = SiteRules(site).MaxHealth;
    }
}
