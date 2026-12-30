namespace Reforged.Simulation;

public static class UnitFacing
{
    public const int FullTurn = 360000;
    // Existing prototype rate: 8 rad/s, quantized at 20 Hz. The original
    // MaxTurnAngle is a per-turn cap, not a verified angular speed.
    public const int StepAngle = 22918;
    public const int AttackTolerance = 500;
    public static int Delta(int from,int to) => ((to-from+540000)%FullTurn)-180000;
    public static int FromDirection(int dx,int dz)
        => (int)Math.Round(Math.Atan2(-dx,dz)*180000/Math.PI);
    public static int Turn(int from,int to,int step = StepAngle)
        => (from+Math.Clamp(Delta(from,to),-step,step)+FullTurn)%FullTurn;
    public static double Sample(int from,int to,double fraction)
        => (from+Delta(from,to)*Math.Clamp(fraction,0,1))*Math.PI/180000;
}

public sealed partial class SimWorld
{
    /// <summary>Mac fork: a mission turns a unit by its own MaxTurnAngle, the cap Rings.exe (0x435491) puts on each of a unit's updates,
    /// taken as ten a second: most turn 60 degrees, trolls and rams 30, the Balrog 20.</summary>
    public int TurnStep(SimUnit unit) => Mission == null || unit.Definition.TurnDegrees <= 0 ? UnitFacing.StepAngle : unit.Definition.TurnDegrees*500;

    private bool FaceForAttack(SimUnit unit,SimUnit target)
    {
        if (!unit.Definition.IsRanged) return true;
        int desired = UnitFacing.FromDirection(target.X-unit.X,target.Z-unit.Z);
        bool tracking = unit.AttackAimTarget == target.Id && unit.AttackAimTick == Tick-1
            && Math.Abs(UnitFacing.Delta(unit.PreviousFacing,unit.AttackAimDirection)) <= UnitFacing.AttackTolerance;
        unit.Facing = UnitFacing.Turn(unit.Facing,desired,TurnStep(unit));
        // A moving target has a new bearing every tick. Once tracking, the previous heading
        // must match the previous aim, rather than that new bearing; otherwise a circling
        // runner can keep every windup waiting forever. The current heading must still aim
        // at the target, and a fresh acquisition keeps the original settled-turn check.
        bool ready = FacingAligned(unit,target) || tracking
            && Math.Abs(UnitFacing.Delta(unit.Facing,desired)) <= UnitFacing.AttackTolerance;
        unit.AttackAimTarget = target.Id; unit.AttackAimDirection = desired; unit.AttackAimTick = Tick;
        return ready;
    }

    /// <summary>Turn toward a building, which has a position but no body to aim at.</summary>
    private bool FaceForPoint(SimUnit unit,int x,int z)
    {
        if (!unit.Definition.IsRanged) return true;
        unit.Facing = UnitFacing.Turn(unit.Facing,UnitFacing.FromDirection(x-unit.X,z-unit.Z),TurnStep(unit));
        return FacingAlignedWith(unit,x,z);
    }

    private static bool FacingAlignedWith(SimUnit unit,int x,int z)
    {
        if (!unit.Definition.IsRanged) return true;
        int desired = UnitFacing.FromDirection(x-unit.X,z-unit.Z);
        return Math.Abs(UnitFacing.Delta(unit.PreviousFacing,desired)) <= UnitFacing.AttackTolerance
            && Math.Abs(UnitFacing.Delta(unit.Facing,desired)) <= UnitFacing.AttackTolerance;
    }

    private static bool FacingAligned(SimUnit unit,SimUnit target)
    {
        if (!unit.Definition.IsRanged) return true;
        int desired = UnitFacing.FromDirection(target.X-unit.X,target.Z-unit.Z);
        return Math.Abs(UnitFacing.Delta(unit.PreviousFacing,desired)) <= UnitFacing.AttackTolerance
            && Math.Abs(UnitFacing.Delta(unit.Facing,desired)) <= UnitFacing.AttackTolerance;
    }

    /// <summary>A script turns a unit: at once if it stands, else when it has come to rest where it was going.</summary>
    internal void MissionFace(SimUnit unit,int x,int z)
    {
        if (x == unit.X && z == unit.Z) return; unit.Facing = (UnitFacing.FromDirection(x-unit.X,z-unit.Z)+UnitFacing.FullTurn)%UnitFacing.FullTurn;
        unit.FaceAfter = unit.Moving ? (x,z,unit.OrderSequence) : null;
    }

    private void FaceMovement()
    {
        if (Mission != null)
            foreach (var unit in ActiveUnits.Where(u => u.Present))
            {
                if (unit.FaceAfter is { } mark && !unit.Moving) { unit.FaceAfter = null; if (mark.Order == unit.OrderSequence) MissionFace(unit,mark.X,mark.Z); }
                if (unit.Definition.IsRanged || unit.Casting) continue;
                if (unit.Target >= 0 && unit.Attacking) unit.Facing = UnitFacing.FromDirection(Units[unit.Target].X-unit.X,Units[unit.Target].Z-unit.Z);
                else if (unit.Movement.Count >= 2 && unit.Movement[0] is var was && unit.Movement[^1] is var now && DistanceSquared(was.X,was.Z,now.X,now.Z) >= 400) unit.Facing = UnitFacing.FromDirection(now.X-was.X,now.Z-was.Z);
            }
        foreach (var bear in ActiveUnits.Where(u => u.Present && !u.Casting && u.EnabledAbilities.Any(a => a.Kind == AbilityKind.SavageBlow)))
            if (bear.Target >= 0) bear.Facing=UnitFacing.FromDirection(Units[bear.Target].X-bear.X,Units[bear.Target].Z-bear.Z);
            else if (bear.Movement.Count >= 2)
            {
                var from=bear.Movement[0]; var to=bear.Movement[^1];
                if (from.X != to.X || from.Z != to.Z) bear.Facing=UnitFacing.FromDirection(to.X-from.X,to.Z-from.Z);
            }
        foreach (var unit in ActiveUnits.Where(u => u.Present && u.Definition.IsRanged && !u.Attacking && u.Movement.Count >= 2))
        {
            var from = unit.Movement[0]; var to = unit.Movement[^1];
            long threshold = Math.Max(2,unit.MovementBudget/5000);
            if (DistanceSquared(from.X,from.Z,to.X,to.Z) < threshold*threshold) continue;
            unit.Facing = UnitFacing.Turn(unit.Facing,UnitFacing.FromDirection(to.X-from.X,to.Z-from.Z),TurnStep(unit));
        }
    }
}
