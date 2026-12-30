namespace Reforged.Simulation;

/// <summary>What a script does to its spiders and to those they catch (Rings.exe 0x4cb087-0x4cb1b2): the states 10 to 13 of a unit.</summary>
public enum Snare
{
    None,
    /// <summary>Up in a tree, out of everyone's sight, until the script lets it down.</summary>
    Tree,
    /// <summary>The same, but down by itself once a foe comes within the spook radius.</summary>
    TreeWaiting,
    /// <summary>Coming down its thread: seen and hit, but not yet fighting.</summary>
    Descending,
    /// <summary>In an egg that does not grow yet, one that grows, and one that is ripe: the first blow on a ripe one hatches it.</summary>
    Egg,EggGrowing,EggRipe,
    Hatching,
    /// <summary>Caught in a web until a friend cuts him out.</summary>
    Web,
}

public sealed partial class SimUnit
{
    public Snare Snare { get; internal set; }
    public int SnareTick { get; internal set; }
    public bool InEgg => Snare is Snare.Egg or Snare.EggGrowing or Snare.EggRipe;
    /// <summary>Where a script wants it to look once it has walked its way.</summary>
    internal (int X,int Z,int Order)? FaceAfter;
    /// <summary>What a script changes about its fighting: the orb's blades, all it deals times so much, seeing the unseen, being seen.</summary>
    public bool OrbBlades { get; internal set; }
    public double ScriptPower { get; internal set; } = 1;
    public bool Detects { get; internal set; }
    public bool InPlainSight { get; internal set; }
    /// <summary>The size a script made this one with (UnitCreateWithScale).</summary>
    public float SpawnScale { get; internal set; } = 1;
    /// <summary>How big it is drawn: an egg is two fifths of its size until it starts to grow (0x4515b4).</summary>
    public float ShownScale(double tick) => SpawnScale*Snare switch
    {
        Snare.Egg => .4f,
        Snare.EggGrowing => (float)(.4+.6*Math.Clamp((tick-SnareTick)/SimWorld.EggTicks,0,1)),
        _ => 1,
    };
}

public sealed partial class SimWorld
{
    /// <summary>The spider's own clips: down the thread and out of the egg; an egg grows for fifteen seconds.</summary>
    public const int DescendTicks = 37,HatchTicks = 41,EggTicks = 15*TicksPerSecond;
    /// <summary>SpiderInTreeSpookRadius of the original's WorldVariables.</summary>
    private const long SpookMm = 10_000;
    private const int CutTicks = 20;
    private readonly SortedDictionary<int,(int Target,int Struck)> _cutters = [];
    /// <summary>Those cut out of a web or an egg since the script last asked.</summary>
    internal List<(int Unit,bool Egg)> Freed { get; } = [];

    internal void MissionSnare(SimUnit unit,Snare snare)
    {
        if (unit.Health <= 0) return; bool up = snare is Snare.Tree or Snare.TreeWaiting;
        if (up) MissionHide(unit,true); else if (unit.Hidden) MissionHide(unit,false);
        if (snare is not (Snare.None or Snare.Descending or Snare.Hatching)) { ReleaseCombat(unit); if (unit.Present) MissionOrder(unit.Team,[unit.Id],OrderKind.Stop); }
        unit.Snare = snare; unit.SnareTick = Tick;
    }

    /// <summary>Out of the egg, whole (0x43b02f, 0x44f69c): whoever broke it, foe or friend.</summary>
    private void Hatch(SimUnit unit) { unit.HealthMilli = unit.MaxHealth*1000L; unit.Snare = Snare.Hatching; unit.SnareTick = Tick; Freed.Add((unit.Id,true)); }

    private void UpdateSnares()
    {
        // A side that trains for nothing always has what its next soldiers cost.
        if (Tick%20 == 0) foreach (int team in MissionFreeTraining) if (Economies.GetValueOrDefault(team) is { } purse) { purse.FoodMilli = Math.Max(purse.FoodMilli,Math.Min(purse.FoodCapacityMilli,500_000)); purse.OreMilli = Math.Max(purse.OreMilli,Math.Min(purse.OreCapacityMilli,500_000)); }
        foreach (var unit in ActiveUnits.Where(u => u.Snare != Snare.None && u.Health > 0).ToArray())
        {
            int age = Tick-unit.SnareTick;
            if (unit.Snare == Snare.TreeWaiting && (Tick+unit.Id)%4 == 0 && ActiveUnits.Any(u => u.Present && Enemies(unit.Team,u.Team) && DistanceSquared(u.X,u.Z,unit.X,unit.Z) <= SpookMm*SpookMm)) MissionSnare(unit,Snare.Descending);
            else if (unit.Snare == Snare.EggGrowing && age >= EggTicks) { unit.Snare = Snare.EggRipe; unit.SnareTick = Tick; }
            else if (unit.Snare == Snare.Descending && age >= DescendTicks || unit.Snare == Snare.Hatching && age >= HatchTicks) unit.Snare = Snare.None;
        }
        foreach (var (id,cut) in _cutters.ToArray())
        {
            var unit = Units[id]; var held = Units[cut.Target];
            if (!unit.Present || !held.Present || held.Snare is not (Snare.Web or Snare.EggRipe) || unit.Order is not (OrderKind.Move or OrderKind.Idle or OrderKind.Stop) || unit.Target >= 0) { _cutters.Remove(id); continue; }
            long reach = unit.Definition.BodyRadiusMm+held.Definition.BodyRadiusMm+1500L;
            if (cut.Struck < 0 && DistanceSquared(unit.X,unit.Z,held.X,held.Z) > reach*reach)
            {
                if (unit.Order == OrderKind.Move && unit.Goal >= 0) continue; if (DistanceSquared(unit.X,unit.Z,held.X,held.Z) > 16*reach*reach) { _cutters.Remove(id); continue; }
            }
            unit.Facing = UnitFacing.FromDirection(held.X-unit.X,held.Z-unit.Z);
            if (cut.Struck < 0) { if (unit.Order == OrderKind.Move) MissionOrder(unit.Team,[id],OrderKind.Stop); _cutters[id] = (cut.Target,Tick); Mission!.Poses[id] = (2,Tick,false); }
            else if (Tick-cut.Struck >= CutTicks) { _cutters.Remove(id); if (held.Snare == Snare.Web) CutOut(held); else Hatch(held); }
        }
    }

    /// <summary>Free of the web, whole, getting up (state 34).</summary>
    private void CutOut(SimUnit held)
    {
        held.Snare = Snare.None; held.HealthMilli = held.MaxHealth*1000L; MissionOrder(held.Team,[held.Id],OrderKind.Stop); Mission!.Poses[held.Id] = (34,Tick,false); Freed.Add((held.Id,false));
    }

    /// <summary>Whether a side's own can be cut out of a web or an egg by one of these (the orders 19 and 20 of the original).</summary>
    public bool CanFree(int team,int id) => id >= 0 && id < Units.Count && Units[id] is { Present: true,Snare: Snare.Web or Snare.EggRipe } held && !Enemies(team,held.Team);
    private void BeginFree(SimCommand command)
    {
        if (Mission == null || !CanFree(command.Team,command.Target)) return; var held = Units[command.Target];
        foreach (var unit in command.Units.Where(id => id >= 0 && id < Units.Count && id != held.Id).Select(id => Units[id]).Where(u => u.Team == command.Team && u.Present && u.Snare == Snare.None))
        {
            MissionOrder(unit.Team,[unit.Id],OrderKind.Move,MissionCell(unit,held.X,held.Z)); _cutters[unit.Id] = (held.Id,-1);
        }
    }
    private string SnareDigest() => ":snares:"+string.Join(';',Units.Where(u => u.Snare != Snare.None).Select(u => $"{u.Id}/{u.Snare}/{u.SnareTick}"))+"/"+string.Join(',',_cutters.Select(c => $"{c.Key}>{c.Value.Target}/{c.Value.Struck}"));
}
