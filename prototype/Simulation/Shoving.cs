namespace Reforged.Simulation;

/// <summary>Mac fork: bodies are solid, and friends make room for each other as people do. One whom friends hold up presses on them; whoever is in the
/// way steps aside, or back when there is no aside, and asks the one behind him in turn. Those told to hold, those at blows and every enemy stand firm.</summary>
public sealed partial class SimWorld
{
    private const int ShoveTicks = 8;
    private bool _makingRoom; private readonly List<SimUnit> _shoveScan = [],_shoveBlock = [];

    /// <summary>A shooter leaves his place at the foe to a friend who must stand there to fight.</summary>
    private bool MakesRoom(SimUnit unit,SimUnit other) => other.Team == unit.Team && other.Definition.IsRanged && !HoldsPosition(other) && other.InsideSite < 0 && other.Node < Navigation.GroundCount
        && !unit.Definition.IsRanged;

    /// <summary>Who gives way to whom: a fighter on his way to the foe before all, one who travels before one who rests, a newer order before an older.</summary>
    private bool GivesWay(SimUnit unit,SimUnit other)
    {
        if (Enemies(unit.Team,other.Team) || !other.Present || other.InsideSite >= 0 || HoldsPosition(other) || other.Casting || other.Dazed != null || other.MovementBudget <= 0) return false;
        if (other.Node >= Navigation.GroundCount || other.TransitNode >= Navigation.GroundCount) return false;
        bool fights = unit.Target >= 0 && !unit.Definition.IsRanged;
        if (other.StrikeActive || other.Attacking) return fights && other.Definition.IsRanged;
        if (other.Order == OrderKind.Gather || other.Order == OrderKind.Build) return other.ShovedBy != unit.Id || Tick > other.ShoveUntil+20;
        bool travels = other.Goal >= 0 && other.Path.Count > other.Waypoint; if (!travels) return true;
        // Whoever goes the same way is only waited for, and one just pushed aside gets time to go on.
        if (Tick < other.ShoveUntil+TicksPerSecond/2) return false; var (ux,uz) = Heading(unit); var (ox,oz) = Heading(other); if (!fights && (long)ux*ox+(long)uz*oz > 0) return false;
        if (fights != (other.Target >= 0 && !other.Definition.IsRanged)) return fights;
        return unit.OrderSequence != other.OrderSequence ? unit.OrderSequence > other.OrderSequence : unit.Id < other.Id;
    }

    private (int X,int Z) Heading(SimUnit unit)
    {
        if (unit.Path.Count <= unit.Waypoint) return (0,0); var (x,z) = Navigation.Center(unit.Path[Math.Min(unit.Path.Count-1,unit.Waypoint+3)]); return (x-unit.X,z-unit.Z);
    }

    /// <summary>One held up between cells goes straight on to the next, not back to the middle of his own first, where the one behind him stands.</summary>
    private bool OnwardLeg(SimUnit unit)
    {
        if (unit.Node >= Navigation.GroundCount || unit.TransitNode >= 0 && !unit.GroundSegment) return false; int next = unit.Path[unit.Waypoint];
        if (unit.GroundSegment && unit.TransitNode == next && next != unit.Node) return true;
        if (Tick >= unit.SlipUntil || (unit.X,unit.Z) == Navigation.Center(unit.Node)) return false;
        int at = unit.Waypoint; if (next == unit.Node) { if (at+1 >= unit.Path.Count) return false; next = unit.Path[++at]; } if (next >= Navigation.GroundCount) return false;
        var (x,z) = Navigation.Center(next); if (!Nav(unit).CanTraverseGroundPoints(unit.X,unit.Z,x,z)) return false; RebaseGround(unit); unit.Waypoint = at; return true;
    }

    /// <summary>A friend between two cells.</summary>
    private bool WalksOn(SimUnit unit,SimUnit other,int dx,int dz) => !Enemies(unit.Team,other.Team) && other.TransitNode >= 0 && !other.GroundSegment && other.Goal >= 0 && (dx != 0 || dz != 0)
        && other.Node < Navigation.GroundCount && other.TransitNode < Navigation.GroundCount && unit.Node < Navigation.GroundCount;

    /// <summary>A friend who is walking the same way, within about forty-five degrees: one follows at his heels.</summary>
    private bool Leads(SimUnit unit,SimUnit other,int dx,int dz)
    {
        if (!other.Moving) return false; var (ax,az) = Navigation.Center(other.Node); var (bx,bz) = Navigation.Center(other.TransitNode); long along = (long)(bx-ax)*dx+(long)(bz-az)*dz;
        long a = IntegerMotion.Length(bx-ax,0,bz-az)/1000,b = IntegerMotion.Length(dx,0,dz)/1000; if (along <= 0 || along*10 < a*b*7) return false;
        // Bound for one and the same cell, only the one straight ahead is followed.
        var (ux,uz) = Navigation.Center(unit.Node); return (ux+dx,uz+dz) != (bx,bz) || along*100 >= a*b*97;
    }

    private void Shove(SimUnit by,SimUnit other,int dx,int dz)
    {
        long far = IntegerMotion.Length(dx,0,dz); if (far == 0) { dx = 1000; dz = 0; far = IntegerMotion.Length(dx,0,dz); }
        other.ShoveX = (int)(dx*1_000_000L/far); other.ShoveZ = (int)(dz*1_000_000L/far); other.ShoveUntil = Tick+ShoveTicks; other.ShovedBy = by.Id;
    }

    private void PressThrough(SimUnit unit)
    {
        if (unit.Node >= Navigation.GroundCount || unit.Path.Count <= unit.Waypoint) return;
        int next = unit.Path[Math.Min(unit.Path.Count-1,unit.Waypoint+(unit.Path[unit.Waypoint] == unit.Node ? 1 : 0))]; var (tx,tz) = Navigation.Center(next); long hx = tx-unit.X,hz = tz-unit.Z,length = Math.Max(1,IntegerMotion.Length((int)hx,0,(int)hz)/1000);
        Grid.Near(unit.X,unit.Z,unit.Definition.BodyRadiusMm+Grid.MaxBodyRadiusMm+900,_shoveScan);
        foreach (var other in _shoveScan)
        {
            if (other.Id == unit.Id || Tick < other.ShoveUntil || !GivesWay(unit,other) || !VerticalOverlap(unit.Y,unit.Definition.BodyHeightMm,other.Y,other.Definition.BodyHeightMm)) continue;
            long ox = other.X-unit.X,oz = other.Z-unit.Z,ahead = (ox*hx+oz*hz)/length,side = (hx*oz-hz*ox)/length; int room = StrikeSpacing(unit,other)+100;
            if (ahead < 0 || ahead > room+500 || Math.Abs(side) >= room) continue;
            // Aside, to the hand he already leans to; a little onwards so that he does not brush past.
            long hand = side >= 0 ? 1 : -1; if (side == 0) hand = (other.Id & 1) == 0 ? 1 : -1; Shove(unit,other,(int)((-hz*hand*4+hx)*1000/(length*4)),(int)((hx*hand*4+hz)*1000/(length*4)));
        }
    }

    /// <summary>The one pressed on takes a step: the way he is pressed, slanting from it, or straight on before the other. False when nobody presses.</summary>
    private bool StepAside(SimUnit unit)
    {
        if (Tick >= unit.ShoveUntil || unit.ShoveUntil == 0) return false; if (HoldsPosition(unit) || unit.Node >= Navigation.GroundCount || unit.TransitNode >= Navigation.GroundCount || unit.InsideSite >= 0 || unit.ShovedBy < 0) { unit.ShoveUntil = 0; return false; }
        var by = Units[unit.ShovedBy]; long dx = unit.ShoveX,dz = unit.ShoveZ; long step = unit.MovementBudget; long awayX = unit.X-by.X,awayZ = unit.Z-by.Z,away = Math.Max(1,IntegerMotion.Length((int)awayX,0,(int)awayZ)/1000); awayX = awayX*1000/away; awayZ = awayZ*1000/away;
        Span<(long X,long Z)> ways = [(dx,dz),(dx*7/10+awayX*7/10,dz*7/10+awayZ*7/10),(awayX,awayZ),(awayX*7/10-dx*7/10,awayZ*7/10-dz*7/10),(-dx,-dz)];
        Grid.Near(unit.X,unit.Z,unit.Definition.BodyRadiusMm+Grid.MaxBodyRadiusMm+Grid.MaxMovementMm+300,_shoveBlock); SimUnit? stop = null; long now = DistanceSquared(unit.X,unit.Z,by.X,by.Z);
        foreach (var (wx,wz) in ways)
        {
            long length = IntegerMotion.Length((int)wx,0,(int)wz); if (length == 0) continue; int nx = IntegerMotion.Interpolate(unit.X,unit.X+(int)wx,step,length),nz = IntegerMotion.Interpolate(unit.Z,unit.Z+(int)wz,step,length);
            if (nx == unit.X && nz == unit.Z || DistanceSquared(nx,nz,by.X,by.Z) < Math.Min(now,(long)BodySeparation(unit,by)*BodySeparation(unit,by))) continue;
            if (Navigation.Cell(nx,nz) is var cell && (cell < 0 || !Nav(unit).CanStand(cell)) || !Nav(unit).CanTraverseGroundPoints(unit.X,unit.Z,nx,nz)) continue; int ny = Navigation.GroundHeight(nx,nz); SimUnit? hit = null;
            foreach (var other in _shoveBlock) if (other.Id != unit.Id && other.Present && BodyOverlapAt(unit,nx,ny,nz,other) && DistanceSquared(nx,nz,other.X,other.Z) is var then && then < DistanceSquared(unit.X,unit.Z,other.X,other.Z) && (Enemies(unit.Team,other.Team) || then < (long)BodySeparation(unit,other)*BodySeparation(unit,other)*36/100)) { hit = other; break; }
            if (hit != null) { if (stop == null && hit.Id != by.Id) { stop = hit; } continue; }
            CancelStrike(unit); unit.X = nx; unit.Y = ny; unit.Z = nz; unit.Node = cell; unit.TransitNode = -1; unit.TravelProgress = 0; unit.GroundSegment = false; unit.Moving = true; unit.Movement.Add(new(MovementTickSpan,nx,ny,nz,true));
            if (unit.Goal >= 0 && Tick+1 >= unit.ShoveUntil) { unit.FreeMovement = false; unit.Path = PathFromCurrentPosition(unit,unit.YieldGoal >= 0 ? unit.YieldGoal : unit.Goal); unit.Waypoint = 0; unit.BlockedTicks = 0; }
            if (unit.Order == OrderKind.Idle && unit.Goal < 0) unit.IdleGuardOrigin = -1; return true;
        }
        // Nowhere to go: the one behind is asked, by the same hand that asked him.
        if (stop != null && Tick >= stop.ShoveUntil && GivesWay(by,stop)) Shove(by,stop,(int)awayX,(int)awayZ); return false;
    }

    /// <summary>A fighter for whom shooters have left no place at the foe takes one of theirs: he goes there and they step back from it.</summary>
    private (int Node,List<int> Path,bool Waiting,int Target)? PressToFoe(SimUnit unit,SimUnit target)
    {
        if (unit.Definition.IsRanged || HoldsPosition(unit) || unit.Node >= Navigation.GroundCount) return null; List<(int Node,bool Waiting,long Cost)> places; _makingRoom = true; try { places = CombatCandidates(unit,target); } finally { _makingRoom = false; }
        var at = places.Where(p => !p.Waiting).Select(p => p.Node).ToHashSet(); if (at.Count == 0) return null; int start = PlanningNode(unit);
        var firm = OccupiedNodes(unit.Id,ActiveUnits.Where(u => u.Present && !MakesRoom(unit,u) && !GivesWay(unit,u)).ToArray(),into: _positionOccupied); firm.Remove(unit.Node); firm.Remove(start);
        var (path,still) = Nav(unit).FindPathToAny(start,at,[],firm,PositionSearchBudget,null); if (still) return null;
        int spot = path.Count > 0 ? path[^1] : at.Contains(unit.Node) ? unit.Node : -1; if (spot < 0) return null;
        unit.SlipUntil = Tick+2*TicksPerSecond; ClearPlace(unit,target,spot); return path.Count > 0 ? (spot,path,false,target.Id) : null;
    }
    private void ClearPlace(SimUnit unit,SimUnit target,int spot)
    {
        var (x,z) = Navigation.Center(spot); if (DistanceSquared(unit.X,unit.Z,x,z) > 3500L*3500) return;
        Grid.Near(x,z,unit.Definition.BodyRadiusMm+Grid.MaxBodyRadiusMm+400,_shoveScan);
        foreach (var other in _shoveScan) if (other.Id != unit.Id && MakesRoom(unit,other) && DistanceSquared(x,z,other.X,other.Z) < (long)(StrikeSpacing(unit,other)+150)*(StrikeSpacing(unit,other)+150)) Shove(unit,other,(other.X-x)*2+(other.X-target.X),(other.Z-z)*2+(other.Z-target.Z));
    }

    /// <summary>Goes on to where the enemy he was sent after was last seen. True while on the way.</summary>
    private bool SeeksLost(SimUnit unit)
    {
        if (unit.SeekCell < 0 || unit.Order != OrderKind.Attack) return false; var (x,z) = Navigation.Center(unit.SeekCell);
        if (Tick >= unit.SeekUntil || DistanceSquared(unit.X,unit.Z,x,z) < 2500L*2500) { unit.SeekFoe = unit.SeekCell = -1; unit.Goal = -1; unit.Path.Clear(); unit.Waypoint = 0; return false; }
        if (unit.Goal >= 0 && unit.Path.Count > 0) return true; int from = PlanningNode(unit),goal = Nav(unit).Nearest(unit.SeekCell,connectedTo: from); if (goal < 0) { unit.SeekFoe = unit.SeekCell = -1; return false; }
        RebaseGround(unit); PlanOrderRoute(unit,goal); if (unit.Path.Count == 0) { unit.SeekFoe = unit.SeekCell = -1; unit.Goal = -1; return false; } return true;
    }
}
