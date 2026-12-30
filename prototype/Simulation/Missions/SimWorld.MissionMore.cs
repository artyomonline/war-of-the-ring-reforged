namespace Reforged.Simulation;

/// <summary>More of what a mission script does to the world directly: sight it grants, buildings it raises and hands over, techniques,
/// abilities it uses.</summary>
public sealed partial class SimWorld
{
    /// <summary>Ground a script keeps in a side's sight, and sides that see what each other sees.</summary>
    internal readonly List<(int Team,int X,int Z,int Radius)> MissionReveals = [];
    internal readonly SortedDictionary<(int,int),bool> MissionShared = [];
    internal bool MissionSeesAll;
    /// <summary>Units the player sees by, whoever they belong to, and sides that train for nothing.</summary>
    internal readonly SortedSet<int> MissionWatched = [];
    internal readonly SortedSet<int> MissionFreeTraining = [];

    private void MissionSight()
    {
        if (Mission == null && _friendly.Count == 0) return;
        if (MissionSeesAll) { var all = Vision(0); Array.Fill(all.Visible,(byte)1); Array.Fill(all.SeenTick,Tick); }
        foreach (var (team,x,z,radius) in MissionReveals) Reveal(team,x,z,radius);
        if (Mission != null) foreach (var (x,z,radius) in Mission.Eyes.Values) Reveal(0,x,z,radius);
        foreach (int id in MissionWatched) if (Units[id] is { Present: true } eyes) Reveal(0,eyes.X,eyes.Z,eyes.SightRangeMm);
        foreach (var pair in _vision.Keys.SelectMany(a => _vision.Keys.Where(b => b > a).Select(b => (a,b))).ToArray())
        {
            // Allies see for each other unless a script says otherwise.
            if (!(MissionShared.TryGetValue(pair,out bool shared) ? shared : (_friendly.GetValueOrDefault(pair)&1) != 0)) continue;
            var a = Vision(pair.a); var b = Vision(pair.b);
            for (int i = 0; i < a.Visible.Length; i++) if ((a.Visible[i]|b.Visible[i]) != 0) { a.Visible[i] = b.Visible[i] = 1; a.SeenTick[i] = b.SeenTick[i] = Tick; }
        }
    }

    /// <summary>Raises a complete building near a point at once, where its foundation fits.</summary>
    internal ConstructionSite? MissionRaise(string name,int team,int x,int z,bool complete,float angle)
    {
        if (!BuildingRules.ContainsKey(name) || !Placements.ContainsKey(name)) return null;
        if (!Economies.ContainsKey(team)) Economies.Add(team,new(0,0,Economies.Values.FirstOrDefault()?.FoodCapacityMilli is { } f ? (int)(f/1000) : 100000,100000));
        int centre = Navigation.Cell(x,z); if (centre < 0) return null; int size = Navigation.CellSize;
        for (int ring = 0; ring < 14; ring++)
            for (int dz = -ring; dz <= ring; dz++)
                for (int dx = -ring; dx <= ring; dx++)
                {
                    if (Math.Max(Math.Abs(dx),Math.Abs(dz)) != ring) continue; int cell = Navigation.Cell(x+dx*size,z+dz*size); if (cell < 0) continue;
                    if (PlacementFootprint(name,cell) is not { } footprint || !BuildingPlacementClear(team,name,cell,out _,true) && ring < 13) continue;
                    var site = LayFoundation(team,name,cell,footprint,free: true);
                    MissionAngles[site.Id] = angle; if (!complete) return site;
                    site.ProgressMicroTicks = BuildingRules[name].DurationTicks*1_000_000L; site.Health = SiteMaxHealth(site); site.Complete = true;
                    CompleteBuilding(site,Navigation.Nearest(cell,radius: 60)); return site;
                }
        return null;
    }

    internal void MissionHandOver(ConstructionSite site,int team)
    {
        if (site.Team == team || site.Health <= 0) return; EjectGarrison(site); int old = site.Team;
        site.Team = team; site.DefenseTarget = site.DefenseSiteTarget = -1; Array.Fill(site.ExtraDefenseTargets,-1); Array.Fill(site.ExtraDefenseSiteTargets,-1);
        for (int i = 0; i < DropOffs.Count; i++) if (DropOffs[i].Obstacle == site.Obstacle && DropOffs[i].Team == old) DropOffs[i] = DropOffs[i] with { Team = team };
        if (Producers.Remove(site.Id,out var producer)) Producers.Add(site.Id,new(site.Id,team,producer.X,producer.Z,producer.ExitAnchor,producer.Units));
        foreach (var unit in ActiveUnits.Where(u => u.Order == OrderKind.AttackStructure && u.OrderTarget == site.Id)) { CancelStrike(unit); unit.Order = OrderKind.Idle; unit.OrderTarget = -1; unit.AutoEngage = true; }
    }
    internal void MissionRemoveSite(ConstructionSite site) { if (site.Health > 0) DestroySite(site,null); }
    internal void MissionHide(SimUnit unit,bool hidden)
    {
        if (unit.Hidden == hidden) return;
        if (hidden) { MissionOrder(unit.Team,[unit.Id],OrderKind.Stop); foreach (var other in ActiveUnits.Where(u => u.Target == unit.Id)) ReleaseCombat(other); ReleaseCombat(unit); }
        unit.Hidden = hidden; if (!hidden) MissionPlace(unit,unit.X,unit.Z);
    }
    internal void MissionTechnique(int team,string name) { if (!Researched.TryGetValue(team,out var done)) Researched[team] = done = []; done.Add(name); }
    internal void MissionLevel(SimUnit unit,int level) { if (unit.Definition.Experience != null) unit.HeroLevel = Math.Clamp(level,1,unit.MaxHeroLevel); unit.HealthMilli = unit.MaxHealth*1000L; }
    internal AbilityDefinition? MissionAbility(SimUnit unit,int gear) => unit.Definition.Abilities?.FirstOrDefault(a => a.Id == gear);
    internal void MissionUse(SimUnit unit,int gear,SimUnit? target,(int X,int Z)? at)
    {
        if (!unit.Present || MissionAbility(unit,gear) is not { } ability) return; unit.PurchasedAbilities.Add(ability.Id);
        Dispatch(new(Tick,_sequence++,unit.Team,[unit.Id],at is { } p ? MissionCell(unit,p.X,p.Z) : -1,target?.Id ?? unit.Id,OrderKind.UseAbility,AbilitySlot: ability.Slot,TargetX: at?.X ?? target?.X,TargetZ: at?.Z ?? target?.Z));
    }
    internal void MissionStock(int resource,long milli,bool add) { if (Resources.TryGetValue(resource,out var node)) node.RemainingMilli = Math.Max(0,add ? node.RemainingMilli+milli : milli); }
    internal void MissionHurt(SimUnit unit,long milli) => unit.HealthMilli = Math.Max(0,unit.HealthMilli-milli);
    /// <summary>How a script turned the buildings it raised, for the picture; their ground stays as placed.</summary>
    public SortedDictionary<int,float> MissionAngles { get; } = [];
    public SortedDictionary<int,int> MissionPopulation { get; } = [];
    internal Func<int,IReadOnlyDictionary<string,int>?,AiPlayer?>? MissionOpponent { get; set; }
    internal const string WarpostName = "BUILDING_E_TERRITORY_MARKER";

    internal void MissionGarrison(SimUnit unit,ConstructionSite site)
    {
        // A departure from the scripts, asked for by the player: LS02 puts its goblins into the first tower at 1% health and they would come out of it dying.
        if (GarrisonCapacityOf(site) > 0) unit.HealthMilli = (long)unit.MaxHealth*1000;
        unit.Team = site.Team; if (CanGarrison(unit,site)) { TryGarrison(unit,site); return; }
        var (x,z) = SitePosition(site); MissionPlace(unit,x,z);
    }
    internal void MissionPlant(SimUnit unit,string name,int x,int z)
    {
        int index = PlaceableBuildings.ToList().IndexOf(name),cell = Navigation.Cell(x,z); if (index < 0 || cell < 0) return;
        for (int ring = 0; ring < 5; ring++) for (int dz = -ring; dz <= ring; dz++) for (int dx = -ring; dx <= ring; dx++)
        {
            if (Math.Max(Math.Abs(dx),Math.Abs(dz)) != ring) continue; int at = Navigation.Cell(x+dx*Navigation.CellSize,z+dz*Navigation.CellSize);
            if (at >= 0 && CanPlaceBuilding(unit.Team,name,at,out _,ignoreUnits: true)) { MissionOrder(unit.Team,[unit.Id],OrderKind.PlaceBuilding,at,index); return; }
        }
    }
    /// <summary>A heavy stone or a burst of magic: everything of the other sides near a point is hurt. A team below -1 names the one side it hurts.</summary>
    internal void MissionBlast(int team,int x,int z,int radius,int damage,int siteDamage)
    {
        foreach (var unit in NearUnits(x,z,radius).Where(u => u.Present && (team < -1 ? u.Team == -2-team : Enemies(team,u.Team)) && DistanceSquared(x,z,u.X,u.Z) <= (long)radius*radius).ToArray()) MissionHurt(unit,damage*1000L);
        if (siteDamage > 0) foreach (var site in ConstructionSites.Values.Where(s => s.Team >= 0 && s.Health > 0 && Enemies(team,s.Team)).OrderBy(s => s.Id).ToArray())
        { var p = SitePosition(site); long reach = radius/2+site.RadiusMm; if (DistanceSquared(x,z,p.X,p.Z) <= reach*reach) DamageSite(null,site,0,0,siteDamage*1000L,Tick); }
    }

    // ---- The Ancient Catapult of the Iron Hills: it throws at any ground its side chooses. As in
    // Rings.exe 0x52adaf-0x52b329: the arm's clip runs 5 s, the mark burns over the target for six, stones fall for five; then it rests 5 s and is loaded in 5 more. ----
    public const string CatapultName = "BUILDING_U_GIANT_CATAPULT";
    public const int CatapultClipTicks = 5*TicksPerSecond,CatapultRestTicks = 10*TicksPerSecond,CatapultReloadTicks = 16*TicksPerSecond+CatapultRestTicks;
    /// <summary>It throws no nearer than this to itself.</summary>
    public const int CatapultNearestMm = 45_000;
    public SortedDictionary<int,int> MissionReload { get; } = [];
    public bool MissionCatapultMayHit(int id,int team,int x,int z) => ConstructionSites.TryGetValue(id,out var site) && DistanceSquared(x,z,SitePosition(site).X,SitePosition(site).Z) >= (long)CatapultNearestMm*CatapultNearestMm && IsExplored(team,x,z);
    public bool MissionCatapultReady(int id,int team,out int seconds)
    {
        seconds = 0; if (Mission == null || !ConstructionSites.TryGetValue(id,out var site) || site.Team != team || !site.Complete || site.Health <= 0 || site.Building != CatapultName) return false;
        // Badly enough hurt, it has to be repaired first.
        if (site.Health*100L <= SiteMaxHealth(site)*66L) return false;
        int left = MissionReload.GetValueOrDefault(id)-Tick; seconds = Math.Max(0,(left+TicksPerSecond-1)/TicksPerSecond); return left <= 0;
    }
}
public sealed partial class SimWorld
{
    public bool RaiseForProof(int team,string name,int cell)
    {
        if (PlacementFootprint(name,cell) is not { } footprint || !FootprintClear(footprint,out _,ignoreUnits: true)) return false; var site = LayFoundation(team,name,cell,footprint,free: true);
        site.Complete = true; site.Health = SiteMaxHealth(site); CompleteBuilding(site,Navigation.Nearest(cell,radius: 40)); return true;
    }
    public SimUnit? MissionSpawnForProof(int team,string name,int x,int z) => MissionSpawn(team,name,x,z);
    public void MissionPlaceForProof(SimUnit unit,int x,int z) => MissionPlace(unit,x,z);
}
