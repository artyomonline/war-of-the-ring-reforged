namespace Reforged.Simulation;

public sealed partial class SimWorld
{
    /// <summary>Choose the nearest reachable free point around the entire footprint, not a near-side point whose
    /// approach is sealed by the friendly front. Building and unit positioning share the same fair work budget.</summary>
    private SiegeStep PlanSiegeApproach(SimUnit unit,ConstructionSite site,bool keepDestination)
    {
        if (!TryCombatPlanning(unit)) return SiegeStep.Walking;
        unit.SiegePlanTick=Tick;
        var area=SiegeArea(unit,site);
        var blocked=OccupiedNodes(unit.Id,combatSpacing:!unit.Definition.IsRanged,into: _siegeOccupied);
        // An attack spot reserves room for a body, not just its cell. Routes themselves are not reserved.
        var reserved=new HashSet<int>();
        foreach(var other in ActiveUnits.Where(u=>u.Id!=unit.Id && u.Team==unit.Team && u.Present && SiegeTarget(u)==site.Id && u.Goal>=0))
        {
            var (x,z)=Navigation.Center(other.Goal);
            Navigation.AddBodyNodes(reserved,x,Navigation.NodeHeight(other.Goal),z,other.Definition.BodyHeightMm,
                StrikeSpacing(unit,other),unit.Definition.BodyHeightMm);
            reserved.Add(other.Goal);
        }
        int start=PlanningNode(unit); blocked.Remove(start);
        var candidates=EconomyRouteCandidates(unit,area,n=>SiegeNodeAllowed(unit,n) && !reserved.Contains(n) && FitsAmongStanding(unit,n)).ToArray();
        if(candidates.Length==0) return UnavailableSiegePosition(unit,area);
        // The local perimeter flood is deliberately small; at long range it would exhaust its budget before
        // reaching any attack spot and retry the same empty search forever. Use directed routing for the march.
        int nearest=candidates.MinBy(n=>{var p=Navigation.Center(n); return DistanceSquared(unit.X,unit.Z,p.X,p.Z);});
        var at=Navigation.Center(nearest);
        bool distant=DistanceSquared(unit.X,unit.Z,at.X,at.Z)>(long)PursuitRangeMm*PursuitRangeMm;
        bool terrainDetour=unit.Node>=Navigation.GroundCount || !Nav(unit).CanTraverseGroundPoints(unit.X,unit.Z,at.X,at.Z);
        Func<int,bool>? allowed=IdleGuardEnabled(unit) ? n=>SiegeNodeAllowed(unit,n) : null;
        var path=distant || terrainDetour ? Nav(unit).FindPathToAnyDirected(start,candidates,blocked,BlockedReplanBudget,allowed)
            : Nav(unit).FindPathToAny(start,candidates,blocked,PositionSearchBudget,allowed);
        // Friends alone seal the way: it is planned through them, and the unit slips between.
        if(path.Count==0)
        {
            var foes=OccupiedNodes(unit.Id,ActiveUnits.Where(u=>Enemies(u.Team,unit.Team)).ToArray(),into: _siegeOccupied); foes.Remove(start);
            path=distant || terrainDetour ? Nav(unit).FindPathToAnyDirected(start,candidates,foes,BlockedReplanBudget,allowed) : Nav(unit).FindPathToAny(start,candidates,foes,PositionSearchBudget,allowed);
            if(path.Count>0) unit.SlipUntil=Tick+2*TicksPerSecond;
            else if(distant) path=PathFromCurrentPosition(unit,nearest);
        }
        if(path.Count==0)
        {
            // Bodies may temporarily seal every approach. Keep the order and retry; don't walk in place.
            return WaitForSiegeSpace(unit);
        }
        RebaseCombatGround(unit);
        unit.Goal=path[^1]; if(!keepDestination) unit.OrderDestination=unit.Goal;
        unit.Path=path; unit.Waypoint=0; unit.BlockedTicks=unit.AvoidanceTicks=0;
        unit.FreeMovement=path.All(FreeGround) && unit.TransitNode<0; unit.CombatWaiting=false;
        return SiegeStep.Walking;
    }

    private SiegeStep UnavailableSiegePosition(SimUnit unit,WorkArea area)
        =>EconomyRouteCandidates(unit,area,n=>SiegeNodeAllowed(unit,n),ignoreUnits:true).Any() ? WaitForSiegeSpace(unit) : SiegeStep.Unreachable;

    private SiegeStep WaitForSiegeSpace(SimUnit unit)
    {
        // Mac fork: those there is no room for yet come up and wait beside the others, not where the order found them.
        if (unit.Definition.BodyRadiusMm>350 && SiegeTarget(unit) is var aim and >=0 && ConstructionSites.TryGetValue(aim,out var besieged) && !IdleGuardEnabled(unit))
        {
            var (sx,sz)=SitePosition(besieged); long far=besieged.RadiusMm+7000L;
            if (DistanceSquared(unit.X,unit.Z,sx,sz)>far*far)
            {
                var taken=OccupiedNodes(unit.Id); foreach(var other in ActiveUnits) if(other.Id!=unit.Id && other.Present && other.Goal>=0) taken.Add(other.Goal);
                int start=PlanningNode(unit),spot=Nav(unit).Nearest(Math.Max(0,Navigation.Cell(sx,sz)),taken,connectedTo:start);
                var way=spot>=0 ? Nav(unit).FindPath(start,spot) : [];
                if(way.Count>0)
                {
                    RebaseCombatGround(unit); unit.Goal=spot; unit.Path=way; unit.Waypoint=0; unit.BlockedTicks=unit.AvoidanceTicks=0;
                    unit.FreeMovement=way.All(FreeGround) && unit.TransitNode<0; unit.CombatWaiting=false; return SiegeStep.Walking;
                }
            }
        }
        // A full attack perimeter is temporary congestion, not a failed order.
        RebaseCombatGround(unit); unit.Goal=-1; unit.Path.Clear(); unit.Waypoint=0;
        unit.FreeMovement=false; unit.BlockedTicks=unit.AvoidanceTicks=0; unit.CombatWaiting=true;
        return SiegeStep.Walking;
    }
}
