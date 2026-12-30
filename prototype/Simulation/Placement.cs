namespace Reforged.Simulation;

/// <summary>Open-ground placement, relative to the building origin, from the source oriented-collision box.</summary>
public sealed record BuildingPlacement(FootprintPoint[] Polygon,int MinHeightMm,int MaxHeightMm,int InteractionRadiusMm,bool MustBeNear,bool DropOff);
public sealed record StartStructure(int Team,string Building,int X,int Z);

/// <summary>Buildings placed on open ground: source building passability and proximity, clearance and runtime footprints.</summary>
public sealed partial class SimWorld
{
    public const int PlacedObstacleBase = 30000;
    /// <summary>Command index order for PlaceBuilding (SimCommand.Target).</summary>
    public List<string> PlaceableBuildings { get; } = [];
    public Dictionary<string,ConstructionDefinition> BuildingRules { get; } = [];
    public Dictionary<string,BuildingPlacement> Placements { get; } = [];
    /// <summary>Source MaxRadiusAllowingNewBuildings: the area each completed building opens for new ones.</summary>
    public Dictionary<string,int> PlacementRadiusMm { get; } = [];
    public Dictionary<string,string[]> ProducedUnits { get; } = [];
    public List<StartStructure> StartStructures { get; } = [];
    /// <summary>Source building passability per ground cell; null allows any walkable cell.</summary>
    public bool[]? BuildingGround { get; set; }
    /// <summary>Source Objects.MinBuildingPlacementRadius per resource kind (ore pile 6 m, food well 7 m): no open-ground
    /// footprint may come this close to the resource's centre. A Mill or Foundry is raised on its resource instead.</summary>
    public Dictionary<ResourceKind,int> ResourceClearanceMm { get; } = [];
    public const string TooCloseToResource = "Too close to a resource";

    public NavigationFootprint? PlacementFootprint(string building,int cell)
    {
        if (!Placements.TryGetValue(building,out var placement) || cell < 0 || cell >= Navigation.GroundCount) return null;
        var (x,z) = Navigation.Center(cell);
        var polygon = placement.Polygon.Select(p => new FootprintPoint(p.X+x,p.Z+z)).ToArray();
        if (polygon.Any(p => p.X < 0 || p.Z < 0 || p.X >= Navigation.Width*Navigation.CellSize || p.Z >= Navigation.Height*Navigation.CellSize)) return null;
        // Span the terrain under the footprint so no uphill cell escapes the source box's short vertical extent.
        var heights = polygon.Select(p => Navigation.GroundHeight(p.X,p.Z)).Append(Navigation.GroundHeight(x,z)).ToArray();
        return new(polygon,heights.Min()+placement.MinHeightMm,heights.Max()+placement.MaxHeightMm);
    }

    /// <summary>Ground cells whose center lies within half a cell of the footprint.</summary>
    public IEnumerable<int> CoveredCells(NavigationFootprint footprint)
    {
        int size = Navigation.CellSize;
        for (int z = Math.Max(0,footprint.Polygon.Min(p => p.Z)/size-1); z <= Math.Min(Navigation.Height-1,footprint.Polygon.Max(p => p.Z)/size+1); z++)
        for (int x = Math.Max(0,footprint.Polygon.Min(p => p.X)/size-1); x <= Math.Min(Navigation.Width-1,footprint.Polygon.Max(p => p.X)/size+1); x++)
        {
            int cx = x*size+size/2,cz = z*size+size/2;
            if (GridNavigation.FootprintBlocks(footprint,cx,cz,cx,cz,size/2)) yield return z*Navigation.Width+x;
        }
    }

    private IEnumerable<(int X,int Z,int Radius)> PlacementAnchors(int team)
        => StartStructures.Where(s => s.Team == team).Select(s => (s.X,s.Z,PlacementRadiusMm.GetValueOrDefault(s.Building)))
            .Concat(ConstructionSites.Values.Where(s => s.Team == team && s.Complete)
                .Select(s => { var (x,z) = SitePosition(s); return (x,z,PlacementRadiusMm.GetValueOrDefault(SiteRules(s).Name)); }));

    /// <summary>Mac fork: where the side's buildings let new ones stand.</summary>
    public IEnumerable<(int X,int Z,int Radius)> BuildingZones(int team) => PlacementAnchors(team).Where(a => a.Radius > 0);

    /// <summary>Mac fork: whether this point of a plot being chosen lets the building stand (for the picture only).</summary>
    public bool PlotOpen(int team,BuildingPlacement placement,int x,int z,int px,int pz,bool dark = false)
    {
        if (px < 0 || pz < 0 || px >= Navigation.Width*Navigation.CellSize || pz >= Navigation.Height*Navigation.CellSize) return false;
        if (placement.MustBeNear && !PlacementAnchors(team).Any(a => DistanceSquared(a.X,a.Z,x,z) <= (long)a.Radius*a.Radius) && !PlacementAnchors(team).Any(a => DistanceSquared(a.X,a.Z,px,pz) <= (long)a.Radius*a.Radius)) return false;
        if (dark && !IsCorrupted(team,px,pz)) return false;
        foreach (var source in Resources.Values) if (ResourceClearanceMm.TryGetValue(source.Kind,out int clearance) && DistanceSquared(source.X,source.Z,px,pz) < (long)clearance*clearance) return false;
        int cell = pz/Navigation.CellSize*Navigation.Width+px/Navigation.CellSize; if (BuildingGround is { } ground && !ground[cell] || !Navigation.CanStand(cell)) return false;
        foreach (var site in ConstructionSites.Values) if (site.Building == null && Navigation.ObstacleCovers(site.Obstacle,cell)) return false;
        return true;
    }

    /// <summary>Rules, prerequisites and cost, independent of where the building goes.</summary>
    public bool CanStartBuilding(int team,string building,out string reason)
    {
        reason = "Unknown building";
        if (!BuildingRules.TryGetValue(building,out var rules) || !Placements.ContainsKey(building) || !Economies.TryGetValue(team,out var bank)) return false;
        if (Mission?.Closes(team,building) == true) { reason = "Not available in this mission"; return false; }
        if (MissingPrerequisite(team,rules.Prerequisites) is { } missing) { reason = RequirementReason(missing); return false; }
        if (bank.FoodMilli < rules.FoodCost*1000L || bank.OreMilli < rules.OreCost*1000L) { reason = "Insufficient resources"; return false; }
        reason = "Ready to build"; return true;
    }

    /// <summary>Whether a foundation can go down at the cell now. Units standing there block only the laying itself, so an
    /// order may name ground they occupy (<paramref name="ignoreUnits"/>): they have until the worker arrives to step aside.</summary>
    public bool CanPlaceBuilding(int team,string building,int cell,out string reason,bool ignoreUnits = false)
    {
        if (!CanStartBuilding(team,building,out reason)) return false;
        return BuildingPlacementClear(team,building,cell,out reason,ignoreUnits);
    }

    // Planning can inspect the ground before the bank covers a building, so saving never depends on affordability.
    private bool BuildingPlacementClear(int team,string building,int cell,out string reason,bool ignoreUnits = false,bool ignoreCorruption = false)
    {
        var placement = Placements[building];
        if (PlacementFootprint(building,cell) is not { } footprint) { reason = "Choose open ground inside the map"; return false; }
        var (x,z) = Navigation.Center(cell);
        // ponytail: center distance to a completed building of the team; the original's measurement is unverified.
        if (placement.MustBeNear && !PlacementAnchors(team).Any(a => DistanceSquared(a.X,a.Z,x,z) <= (long)a.Radius*a.Radius))
        { reason = "Too far from your buildings"; return false; }
        // Build-133: the Evil side builds on corrupted ground only (a War Post, a Slaughterhouse or a Smelter excepted).
        if (!ignoreCorruption && Corruption != null && Corruption.Only.Contains(building) && !IsCorrupted(team,x,z)) { reason = NeedsCorruption; return false; }
        return FootprintClear(footprint,out reason,ignoreUnits,team);
    }

    /// <summary>The ground under a footprint: source building passability, resource clearance, other structures and units. As in the original
    /// (Rings.exe 0x523c94) a side's own people and its allies are never in the way of its foundation: they leave once it is laid.</summary>
    private bool FootprintClear(NavigationFootprint footprint,out string reason,bool ignoreUnits,int team = -1)
    {
        if (Resources.Values.Any(r => ResourceClearanceMm.TryGetValue(r.Kind,out int clearance) && GridNavigation.FootprintBlocks(footprint,r.X,r.Z,r.X,r.Z,clearance)))
        { reason = TooCloseToResource; return false; }
        foreach (int covered in CoveredCells(footprint))
        {
            if (BuildingGround is { } ground && !ground[covered]) { reason = "Ground unsuitable for building"; return false; }
            if (!Navigation.CanStand(covered) || ConstructionSites.Values.Any(s => s.Building == null && Navigation.ObstacleCovers(s.Obstacle,covered)))
            { reason = "Too close to another structure or resource"; return false; }
        }
        if (!ignoreUnits) foreach (var unit in ActiveUnits.Where(u => u.Present && (team < 0 || Enemies(team,u.Team))))
        {
            var (tx,tz) = unit.TransitNode >= 0 ? Navigation.Center(unit.TransitNode) : (unit.X,unit.Z);
            if (GridNavigation.FootprintBlocks(footprint,unit.X,unit.Z,tx,tz,unit.Definition.BodyRadiusMm)) { reason = UnitBlocksFoundation; return false; }
        }
        reason = "Ready to build"; return true;
    }

    public const string UnitBlocksFoundation = "Placement blocked by a unit";
    public const string NoWayToSite = "the builder has no way to that place";
    /// <summary>How long a worker at the spot waits for units to clear it before giving up the foundation.</summary>
    public const int FoundationPatienceTicks = 10*TicksPerSecond;
    /// <summary>Workers that gave up a foundation on this tick, and why, for the player's notice.</summary>
    public List<(int Team,int Unit,string Reason)> FoundationFailures { get; } = [];

    /// <summary>The foundation is laid, and paid for, as soon as the builder takes the order up, wherever he is, provided his side sees the four
    /// corners of its ground at that moment (Rings.exe 0x455727: 0x53329a for each corner, then 0x51fa20); else he walks there until it does.</summary>
    private void PlaceBuilding(SimCommand command,bool activating)
    {
        if (command.Target < 0 || command.Target >= PlaceableBuildings.Count) return;
        string building = PlaceableBuildings[command.Target];
        var ready = new List<SimUnit>();
        foreach (var unit in command.Units.Where(id => id >= 0 && id < Units.Count).Select(id => Units[id])
            .Where(u => u.Team == command.Team && u.Present && MayPlace(u,building)))
        {
            if (!activating && command.Queued && unit.Order is not (OrderKind.Idle or OrderKind.Stop or OrderKind.HoldGround))
                unit.OrderQueue.Add(new(OrderKind.PlaceBuilding,command.Cell,command.Target,command.Sequence));
            else ready.Add(unit);
        }
        if (ready.Count == 0) return;
        // Workers activating the same queued placement join the foundation the first one laid.
        var site = Foundation(command.Team,building,command.Cell);
        if (site == null)
        {
            if (!CanPlaceBuilding(command.Team,building,command.Cell,out _,ignoreUnits: true)) return;
            var footprint = PlacementFootprint(building,command.Cell)!;
            // A worker must be able to reach a spot outside the new footprint.
            if (!ready.Any(u => EconomyRouteCandidates(u,PlacementArea(building,command.Cell),n => PlacementSpot(u,footprint,n)).Any())) { FoundationFailures.Add((command.Team,ready[0].Id,NoWayToSite)); return; }
        }
        foreach (var unit in ready)
        {
            Apply(command with { Units = [unit.Id],Kind = OrderKind.Stop,Queued = false },activating);
            if (site != null) { unit.Order = OrderKind.Build; unit.OrderTarget = site.Id; }
            else { unit.Order = OrderKind.PlaceBuilding; unit.OrderTarget = command.Target; unit.PlacementCell = command.Cell; }
            unit.GatherPlanTick = -1;
        }
        // Where the side sees the spot the foundation is there at once and they set off for it; else the first of them has to come into view of it.
        if (site == null) foreach (var unit in ready) ApproachPlacement(unit);
    }

    private ConstructionSite? Foundation(int team,string building,int cell) => ConstructionSites.Values.FirstOrDefault(s => s.Building == building
        && s.Team == team && !s.Complete && Navigation.Cell(s.X,s.Z) == cell);

    private WorkArea PlacementArea(string building,int cell)
    {
        var (x,z) = Navigation.Center(cell); return new(x,z,Placements[building].InteractionRadiusMm,-1);
    }

    /// <summary>A cell a worker can build from: clear of the footprint, within working reach of it.</summary>
    private bool PlacementSpot(SimUnit unit,NavigationFootprint footprint,int node)
    {
        var (x,z) = Nav(unit).Center(node); return BesideFootprint(unit,footprint,x,z);
    }

    private bool BesideFootprint(SimUnit unit,NavigationFootprint footprint,int x,int z)
        => !GridNavigation.FootprintBlocks(footprint,x,z,x,z,unit.Definition.BodyRadiusMm) && GridNavigation.FootprintBlocks(footprint,x,z,x,z,WorkReachMm);

    /// <summary>A worker walking to lay a foundation: once it stands beside the spot, the foundation goes down and is paid
    /// for, and the worker starts building it. Workers bound for the same spot join whichever arrives first.</summary>
    private void ApproachPlacement(SimUnit unit)
    {
        if (unit.Order != OrderKind.PlaceBuilding) return;
        unit.Target = -1; unit.AutoEngage = false;
        string building = PlaceableBuildings[unit.OrderTarget]; int cell = unit.PlacementCell;
        if (Foundation(unit.Team,building,cell) is { } laid) { JoinFoundation(unit,laid); return; }
        if (SpotInSight(unit.Team,Navigation.Center(cell),Placements[building].Polygon.Max(p => Math.Max(Math.Abs(p.X),Math.Abs(p.Z)))+1000) && PlacementFootprint(building,cell) is { } seen && CanPlaceBuilding(unit.Team,building,cell,out _))
        {
            JoinFoundation(unit,LayFoundation(unit.Team,building,cell,seen)); LeaveFoundation(unit,(other,px,pz) => GridNavigation.FootprintBlocks(seen,px,pz,px,pz,other.Definition.BodyRadiusMm));
            RebaseGround(unit); unit.Goal = -1; unit.Path.Clear(); unit.Waypoint = 0; return;
        }
        if (unit.Goal >= 0 || unit.TransitNode >= 0 || unit.YieldFor >= 0) return;
        if (PlacementFootprint(building,cell) is not { } footprint) { AbandonFoundation(unit,"Choose open ground inside the map"); return; }
        if (!BesideFootprint(unit,footprint,unit.X,unit.Z))
        {
            if (unit.GatherPlanTick >= 0 && Tick-unit.GatherPlanTick < TicksPerSecond) return;
            unit.GatherPlanTick = Tick;
            // Every spot can be taken for a moment by other workers; only a lasting failure gives up.
            if (PlanEconomyRoute(unit,PlacementArea(building,cell),allowed: n => PlacementSpot(unit,footprint,n))) unit.PlacementWaitTick = -1;
            else Persevere(unit,NoWayToSite);
            return;
        }
        if (CanPlaceBuilding(unit.Team,building,cell,out string reason)) { JoinFoundation(unit,LayFoundation(unit.Team,building,cell,footprint)); LeaveFoundation(unit,(other,px,pz) => GridNavigation.FootprintBlocks(footprint,px,pz,px,pz,other.Definition.BodyRadiusMm)); return; }
        AwaitClearGround(unit,reason);
    }

    /// <summary>Whether the side sees the four corners of a building's ground now; a corner counts as seen when any cell that meets there is.</summary>
    private bool SpotInSight(int team,(int X,int Z) at,int half)
    {
        if (!FogOfWar || team < 0) return true;
        bool Corner(int x,int z)
        {
            int wide = Navigation.Width*Navigation.CellSize-1,deep = Navigation.Height*Navigation.CellSize-1; if (x < 0 || z < 0 || x > wide || z > deep) return false;
            for (int k = 0; k < 4; k++) if (InSight(team,Math.Clamp(x+(k%2*2-1)*1000,0,wide),Math.Clamp(z+(k/2*2-1)*1000,0,deep))) return true;
            return false;
        }
        return Corner(at.X-half,at.Z-half) && Corner(at.X+half,at.Z-half) && Corner(at.X-half,at.Z+half) && Corner(at.X+half,at.Z+half);
    }

    private ConstructionSite LayFoundation(int team,string building,int cell,NavigationFootprint footprint,bool free = false)
    {
        var placement = Placements[building]; var (x,z) = Navigation.Center(cell);
        int id = Math.Max(PlacedObstacleBase,Navigation.ObstacleIds.DefaultIfEmpty(0).Max()+1);
        Navigation.AddObstacle(id,[footprint]);
        var rules = BuildingRules[building]; var bank = Economies[team];
        if (!free) { bank.FoodMilli -= rules.FoodCost*1000L; bank.OreMilli -= rules.OreCost*1000L; }
        var site = new ConstructionSite(id,id,placement.InteractionRadiusMm,building,x,z) { Team = team,
            Health = Math.Max(1,(int)((long)rules.MaxHealth*BuildingHealthPpm(team)/1_000_000*rules.InitialHealthPpm/1_000_000)) };
        ConstructionSites.Add(id,site);
        Navigation.SetObstacle(id,true);
        return site;
    }

    private static void JoinFoundation(SimUnit unit,ConstructionSite site)
    {
        unit.Order = OrderKind.Build; unit.OrderTarget = site.Id;
        unit.PlacementCell = unit.PlacementWaitTick = unit.GatherPlanTick = -1;
    }

    /// <summary>Give up a foundation the worker cannot lay; anything queued behind it carries on.</summary>
    private void AbandonFoundation(SimUnit unit,string reason)
    {
        FoundationFailures.Add((unit.Team,unit.Id,reason));
        Apply(new(Tick,unit.OrderSequence,unit.Team,[unit.Id],-1,Kind: OrderKind.Stop),activating: true);
    }

    /// <summary>True while the worker may keep trying; past FoundationPatienceTicks it gives the foundation up.</summary>
    private bool Persevere(SimUnit unit,string reason)
    {
        if (unit.PlacementWaitTick < 0) unit.PlacementWaitTick = Tick;
        if (Tick-unit.PlacementWaitTick < FoundationPatienceTicks) return true;
        AbandonFoundation(unit,reason); return false;
    }

    /// <summary>A worker at the spot waits while a foe stands on it. Other refusals end the order at once.</summary>
    private void AwaitClearGround(SimUnit unit,string reason) { if (reason != UnitBlocksFoundation) AbandonFoundation(unit,reason); else Persevere(unit,reason); }

    /// <summary>The foundation is laid at once, and whoever of its side stands on it walks out to the nearest free ground (Rings.exe 0x455bd4:
    /// the building is raised, then everyone found within its box is sent to where he can stand).</summary>
    private void LeaveFoundation(SimUnit builder,Func<SimUnit,int,int,bool> covers)
    {
        var inside = ActiveUnits.Where(u => u.Present && u.InsideSite < 0 && u.Node < Navigation.GroundCount && !Enemies(builder.Team,u.Team) && covers(u,u.X,u.Z)).ToArray(); if (inside.Length == 0) return;
        var still = ActiveUnits.Where(u => u.Present && !inside.Contains(u)).ToArray(); var given = new HashSet<int>();
        foreach (var unit in inside)
        {
            var taken = OccupiedNodes(unit.Id,still); taken.UnionWith(given); var nav = Nav(unit);
            int spot = nav.Nearest(unit.Node,taken,radius: 40,connectedTo: builder.Node); if (spot < 0) spot = nav.Nearest(unit.Node,given,radius: 40); if (spot < 0) continue;
            CancelStrike(unit); if (unit.YieldFor >= 0) unit.YieldFor = unit.YieldGoal = -1; unit.FreeTo = spot; unit.Pinned = 0; unit.IdleGuardOrigin = unit.MarchAnchor = -1;
            if (unit.ReturningToRest) { unit.ReturningToRest = false; unit.Goal = -1; unit.Path.Clear(); unit.Waypoint = 0; } else if (unit.Goal >= 0 && !nav.CanStand(unit.Goal)) unit.Goal = spot;
            var (x,z) = Navigation.Center(spot); Navigation.AddBodyNodes(given,x,Navigation.GroundHeight(x,z),z,unit.Definition.BodyHeightMm,unit.Definition.BodyRadiusMm*2,unit.Definition.BodyHeightMm); given.Add(spot);
        }
    }

    /// <summary>A completed Citadel accepts deliveries; producers train from their source unit lists.</summary>
    private void CompleteBuilding(ConstructionSite site,int exitAnchor)
    {
        var placement = Placements[site.Building!];
        if (placement.DropOff) DropOffs.Add(new(site.Team,site.X,site.Z,placement.InteractionRadiusMm,site.Obstacle));
        // The builder stands on ground connected to the work envelope; trained units exit into the same region.
        if (ProducedUnits.TryGetValue(site.Building!,out var units) && units.Length > 0)
            Producers.Add(site.Id,new(site.Id,site.Team,site.X,site.Z,exitAnchor,units));
    }

    private string PlacementDigest() => ":placeable:"+string.Join(';',PlaceableBuildings)
        + ":building-rules:"+string.Join(';',BuildingRules.OrderBy(p => p.Key,StringComparer.Ordinal).Select(p => p.Value+":"+string.Join(',',p.Value.Prerequisites)))
        + ":placements:"+string.Join(';',Placements.OrderBy(p => p.Key,StringComparer.Ordinal).Select(p => $"{p.Key},{string.Join('/',p.Value.Polygon)},{p.Value.MinHeightMm},{p.Value.MaxHeightMm},{p.Value.InteractionRadiusMm},{p.Value.MustBeNear},{p.Value.DropOff}"))
        + ":placement-radius:"+string.Join(';',PlacementRadiusMm.OrderBy(p => p.Key,StringComparer.Ordinal).Select(p => p.Key+"="+p.Value))
        + ":produced:"+string.Join(';',ProducedUnits.OrderBy(p => p.Key,StringComparer.Ordinal).Select(p => p.Key+"="+string.Join('/',p.Value)))
        + ":start-structures:"+string.Join(';',StartStructures)
        + ":building-ground:"+(BuildingGround == null ? "none" : BuildingGround.Select((b,i) => b ? (long)i : 0).Sum()+"/"+BuildingGround.Count(b => b))
        + ":drop-offs:"+string.Join(';',DropOffs)
        + ":placing:"+string.Join(';',Units.Select(u => $"{u.PlacementCell},{u.PlacementWaitTick}"));
}
