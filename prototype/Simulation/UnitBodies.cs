namespace Reforged.Simulation;

public sealed partial class SimWorld
{
    private GridNavigation Nav(SimUnit unit) => Navigation.ForBody(unit.Definition.BodyRadiusMm,unit.Definition.BodyHeightMm);
    public int BodySeparation(SimUnit a,SimUnit b)
    {
        int full = a.Definition.BodyRadiusMm+b.Definition.BodyRadiusMm;
        // Model envelopes are also used for picking and static clearance. Allies
        // can compress personal space, but retain a solid core and cannot phase.
        // A mission's friends too, or two sides walking one way knot for good.
        return !Enemies(a.Team,b.Team) ? (int)((long)full*Math.Max(a.Definition.FriendlyCompressionPpm,b.Definition.FriendlyCompressionPpm)/1_000_000) : full;
    }
    /// <summary>Mac fork: every body is solid, friend and foe. One whom friends hold up squeezes: past those at rest a quarter closer, shoulder to
    /// shoulder with those who come towards him; never through the middle of anyone. Only on a bridge's deck, where nobody can step aside, may two friends who meet pass each other.</summary>
    private int Room(SimUnit unit,SimUnit other)
    {
        int full = BodySeparation(unit,other); if (Tick >= unit.SlipUntil || Enemies(unit.Team,other.Team) || unit.Goal < 0 && unit.Path.Count == 0) return full;
        if (unit.Node >= Navigation.GroundCount || other.Node >= Navigation.GroundCount) return 0;
        // Those who go the same way are waited for; the longer he is held, the closer he squeezes; after three seconds of a dead jam he worms his way between them.
        if (unit.HeldTicks >= 3*TicksPerSecond) return unit.Id < other.Id ? 0 : full*35/100; bool pressed = unit.HeldTicks >= TicksPerSecond; if (other.Goal >= 0 && other.Path.Count > other.Waypoint) { var (ux,uz) = Heading(unit); var (ox,oz) = Heading(other); return (int)((long)full*((long)ux*ox+(long)uz*oz > 0 ? pressed ? 85 : 100 : pressed ? 60 : 75)/100); }
        return (int)((long)full*(pressed ? 75 : 85)/100);
    }
    /// <summary>Whoever is already within a friend's body goes out of it freely; where the two would hold each other for good, the first of them goes.</summary>
    private bool Leaves(SimUnit unit,SimUnit other,int x,int z)
    {
        if (Enemies(unit.Team,other.Team)) return false; long now = DistanceSquared(unit.X,unit.Z,other.X,other.Z),room = Room(unit,other); return now < room*room && (DistanceSquared(x,z,other.X,other.Z) >= now || Tick < unit.SlipUntil && (unit.Id < other.Id || unit.HeldTicks >= 3*TicksPerSecond));
    }
    private const int StallTicks = 4,SlipTicks = 15;
    private void CountStall(SimUnit unit)
    {
        if (unit.Goal < 0) { unit.Stall = unit.HeldTicks = 0; return; } unit.HeldTicks = unit.Moving ? Math.Max(0,unit.HeldTicks-1) : Math.Min(unit.HeldTicks+1,5*TicksPerSecond); unit.Stall = unit.Moving ? Math.Max(0,unit.Stall-1) : unit.Stall+1;
        // As near as others let him come is near enough.
        if (unit.Moving && unit.Stall == 0 || unit.Target >= 0 || unit.YieldFor >= 0 || unit.Order is not (OrderKind.Move or OrderKind.AttackMove or OrderKind.Idle)) unit.LateTicks = 0;
        else if (Navigation.Center(unit.Goal) is var (lx,lz) && DistanceSquared(unit.X,unit.Z,lx,lz) < 2500L*2500 && (unit.TransitNode < 0 || unit.GroundSegment) && ++unit.LateTicks >= 2*TicksPerSecond)
        { unit.LateTicks = unit.Stall = 0; RebaseGround(unit); unit.Path.Clear(); unit.Waypoint = 0; unit.Goal = -1; unit.ReturningToRest = false; TravelArrived(unit); return; }
        if (unit.Stall >= StallTicks) { unit.Stall = 0; unit.SlipUntil = Tick+SlipTicks; }
        if (Tick < unit.SlipUntil && !unit.Moving) PressThrough(unit);
    }

    /// <summary>One pressed into a corner where its body does not fit has no step of its own to take and would answer no order: it is let out to the
    /// middle of the nearest cell that holds it, and goes on from there. True when that took the tick.</summary>
    private bool StepOut(SimUnit unit)
    {
        if (unit.FreeTo < 0)
        {
            if (unit.Node >= Navigation.GroundCount || unit.TransitNode >= 0 && !unit.GroundSegment || unit.InsideSite >= 0) { unit.Pinned = 0; return false; }
            bool pressed = unit.Pinned >= 5 && unit.Goal >= 0 || unit.Order == OrderKind.Idle && unit.Goal < 0 && unit.Target < 0 && (Tick+unit.Id)%20 == 0 && !Nav(unit).CanStand(unit.Node);
            if (!pressed) return false; unit.Pinned = 0; unit.FreeTo = Nav(unit).CanStand(unit.Node) ? unit.Node : Nav(unit).Nearest(unit.Node,radius: 8); if (unit.FreeTo < 0) return false;
        }
        var (x,z) = Navigation.Center(unit.FreeTo); long far = IntegerMotion.Length(x-unit.X,0,z-unit.Z),step = Math.Min(far,unit.MovementBudget);
        if (far > 0)
        {
            int nx = IntegerMotion.Interpolate(unit.X,x,step,far),nz = IntegerMotion.Interpolate(unit.Z,z,step,far); unit.X = nx; unit.Z = nz; unit.Y = Navigation.GroundHeight(nx,nz); unit.Moving = true;
            unit.Movement.Add(new(MovementElapsed(unit,unit.MovementBudget-step),nx,unit.Y,nz,true));
        }
        unit.Node = Navigation.Cell(unit.X,unit.Z); unit.TransitNode = -1; unit.TravelProgress = 0; unit.GroundSegment = false; if (step < far) return true;
        unit.Node = unit.FreeTo; unit.FreeTo = -1; if (unit.Goal >= 0) { unit.FreeMovement = false; unit.Path = Nav(unit).FindPath(unit.Node,unit.Goal); unit.Waypoint = 0; unit.BlockedTicks = 0; } return true;
    }

    /// <summary>One order is enough: whoever gave up his place on the way to one behind him (a narrow pass, a ledge), or was refused a way for the
    /// crowd, and now stands idle short of the squad's spot, is sent on to a free place there.</summary>
    private bool MarchesOn(int team) => Mission != null ? team == 0 : !AiPlayers.ContainsKey(team) && AiPlayers.Count > 0;
    private bool Marching(SimUnit unit) => unit.MarchAnchor >= 0 && MarchesOn(unit.Team) && unit.Target < 0 && unit.SiteTarget < 0;
    private void MarchOn(SimUnit unit)
    {
        if (unit.MarchAnchor < 0 || (Tick+unit.Id*3)%10 != 0 || unit.Order != OrderKind.Idle || unit.Goal >= 0 && !unit.ReturningToRest || unit.Target >= 0 || unit.SiteTarget >= 0 || unit.TransitNode >= 0 && !unit.GroundSegment || unit.YieldFor >= 0 || unit.InsideSite >= 0
            || unit.StrikeActive || unit.Dazed != null || unit.OrderQueue.Count > 0) return;
        var (ax,az) = Navigation.Center(unit.MarchAnchor);
        if (DistanceSquared(unit.X,unit.Z,ax,az) <= unit.MarchSpread*unit.MarchSpread || unit.MarchTries >= 24) { unit.MarchAnchor = -1; return; }
        unit.MarchTries++; var taken = OccupiedNodes(unit.Id); foreach (var other in ActiveUnits) if (other.Id != unit.Id && other.Present && other.Goal >= 0) taken.Add(other.Goal);
        int spot = Nav(unit).Nearest(unit.MarchAnchor,taken,radius: 24,connectedTo: PlanningNode(unit)); if (spot < 0) return;
        RebaseGround(unit); var way = PathFromCurrentPosition(unit,spot); if (way.Count == 0) { unit.Pinned = 5; return; }
        unit.Order = unit.MarchKind; unit.Goal = unit.OrderDestination = spot; unit.Path = way; unit.Waypoint = 0; unit.BlockedTicks = unit.AvoidanceTicks = 0; unit.FreeMovement = way.All(FreeGround); unit.ReturningToRest = false; unit.IdleGuardOrigin = -1;
        if (unit.MarchKind == OrderKind.AttackMove) { unit.AutoEngage = false; if (unit.FreeMovement) unit.AttackMoveRouteStart = unit.Node; }
    }

    /// <summary>Two friends at rest in one spot: the later one steps to the nearest free ground.</summary>
    private void SettleApart(SimUnit unit)
    {
        if ((Tick+unit.Id*3)%10 != 0 || unit.Goal >= 0 || unit.Target >= 0 || unit.SiteTarget >= 0 || unit.TransitNode >= 0 || unit.YieldFor >= 0 || unit.Order != OrderKind.Idle || unit.InsideSite >= 0 || unit.StrikeActive) return;
        bool shares = false;
        foreach (var other in Grid.Near(unit.X,unit.Z,SeparationBound(unit),_settleScan))
            if (other.Id < unit.Id && other.Present && other.Goal < 0 && other.InsideSite < 0 && !Enemies(unit.Team,other.Team) && BodyOverlapAt(unit,unit.X,unit.Y,unit.Z,other)) { shares = true; break; }
        if (!shares) return; var taken = OccupiedNodes(unit.Id); foreach (var other in ActiveUnits) if (other.Id != unit.Id && other.Present && other.Goal >= 0) taken.Add(other.Goal);
        int spot = Nav(unit).Nearest(unit.Node,taken,radius: 12,connectedTo: PlanningNode(unit)); if (spot < 0 || spot == unit.Node) return;
        RebaseGround(unit); unit.Goal = spot; unit.ReturningToRest = true; unit.FreeMovement = false; unit.Path = PathFromCurrentPosition(unit,spot); unit.Waypoint = 0; unit.BlockedTicks = 0; if (unit.Path.Count is 0 or > 30) { unit.Path.Clear(); unit.Goal = -1; unit.ReturningToRest = false; }
    }
    private readonly List<SimUnit> _settleScan = [];

    public static bool VerticalOverlap(int ay,int ah,int by,int bh) => ay+ah > by && by+bh > ay;
    public bool BodiesOverlap(SimUnit a,SimUnit b) => BodyOverlapAt(a,a.X,a.Y,a.Z,b);
    private bool BodyOverlapAt(SimUnit unit,int x,int y,int z,SimUnit other)
        => VerticalOverlap(y,unit.Definition.BodyHeightMm,other.Y,other.Definition.BodyHeightMm)
            && DistanceSquared(x,z,other.X,other.Z) < (long)BodySeparation(unit,other)*BodySeparation(unit,other);
    private int FightSpacing(SimUnit a,SimUnit b) => BodySeparation(a,b)+400;
    private int ApproachSpacing(SimUnit a,SimUnit b) => BodySeparation(a,b)+300;
    private static int AttackRange(SimUnit a,SimUnit b)
        => a.Definition.IsRanged ? a.ReachMm+a.Definition.BodyRadiusMm+b.Definition.BodyRadiusMm // both bodies count (Rings.exe 0x43e1a8)
            : Math.Max(a.Definition.ReachMm,a.Definition.BodyRadiusMm+b.Definition.BodyRadiusMm+a.Definition.AttackGapMm);
    private static int MeleeRange(SimUnit a,SimUnit b)
        => a.Definition.HasMelee ? Math.Max(a.Definition.MeleeReachMm,
            a.Definition.BodyRadiusMm+b.Definition.BodyRadiusMm+a.Definition.MeleeGapMm) : AttackRange(a,b);
}
