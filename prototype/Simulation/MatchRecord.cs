namespace Reforged.Simulation;

/// <summary>A side's tally for the observer's Stats tab (build-55), by display name: the enemy units its units and
/// towers slew, the enemy buildings they razed, and its own units and buildings lost. Counted as deaths happen and
/// read only by the HUD, so like the gathered totals it stays out of the state digest.</summary>
public sealed class MatchRecord
{
    public static MatchRecord Empty { get; } = new();
    public SortedDictionary<string,int> UnitKills { get; } = new(StringComparer.Ordinal);
    public SortedDictionary<string,int> UnitLosses { get; } = new(StringComparer.Ordinal);
    public SortedDictionary<string,int> BuildingKills { get; } = new(StringComparer.Ordinal);
    public SortedDictionary<string,int> BuildingLosses { get; } = new(StringComparer.Ordinal);

    /// <summary>What the original's report after a battle counts (StatTypes): soldiers and heroes apart, a worker lost among the units lost.</summary>
    public int EnemiesKilled { get; internal set; }
    public int UnitsLost { get; internal set; }
    public int UnitsTrained { get; internal set; }
    public int WorkersHired { get; internal set; }
    public int BuildingsBuilt { get; internal set; }
    public int BuildingsLost { get; internal set; }
    public int BuildingsRazed { get; internal set; }
    public int TowersBuilt { get; internal set; }
    public int HeroesSummoned { get; internal set; }
    public int HeroesLost { get; internal set; }
    public int HeroesKilled { get; internal set; }
    public int FatePowersCast { get; internal set; }
    public int UpgradesBuilt { get; internal set; }

    internal static void Add(SortedDictionary<string,int> tally,string name) => tally[name] = tally.GetValueOrDefault(name)+1;
}

public sealed partial class SimWorld
{
    /// <summary>Each side's kills and losses, created on its first one.</summary>
    public Dictionary<int,MatchRecord> Records { get; } = [];

    private MatchRecord Record(int team) => Records.TryGetValue(team,out var record) ? record : Records[team] = new();

    /// <summary>A unit fell to <paramref name="killer"/>'s side (-1 when nobody is credited); a friend's blow is a loss only.</summary>
    private void RecordDeath(int killer,SimUnit victim)
    {
        RememberHeroExperience(victim);
        MatchRecord.Add(Record(victim.Team).UnitLosses,victim.Definition.DisplayName);
        if (killer >= 0 && killer != victim.Team) MatchRecord.Add(Record(killer).UnitKills,victim.Definition.DisplayName);
        bool credited = killer >= 0 && Enemies(killer,victim.Team);
        if (credited) { if (victim.Definition.Hero) Record(killer).HeroesKilled++; else Record(killer).EnemiesKilled++; }
    }

    private void RecordRazed(int killer,ConstructionSite site)
    {
        string name = SiteRules(site).DisplayName+(site.Complete ? "" : " (foundation)");
        MatchRecord.Add(Record(site.Team).BuildingLosses,name);
        if (killer != site.Team) MatchRecord.Add(Record(killer).BuildingKills,name);
        if (site.Complete) { Record(site.Team).BuildingsLost++; if (Enemies(killer,site.Team)) Record(killer).BuildingsRazed++; }
    }

    /// <summary>Every death counts, whoever dealt it: in a recording of Clearing the Way the elves lose all 57 they ever had, three of them to nobody.</summary>
    private void RecordLost(SimUnit unit) { if (Mission?.Removed.Contains(unit.Id) == true) return; if (unit.Definition.Hero) Record(unit.Team).HeroesLost++; else Record(unit.Team).UnitsLost++; }

    /// <summary>Every unit a side is given counts as trained, those the map and the script bring too: the same recording's 43 soldiers and 3 workers
    /// are the 21 of the map and the 25 its script sent by then.</summary>
    private void RecordTrained(SimUnit unit) => CountTrained(unit,1);
    /// <summary>An actor a scene took off the field again was never the side's: neither raised nor lost.</summary>
    internal void UnrecordTrained(SimUnit unit) => CountTrained(unit,-1);
    private void CountTrained(SimUnit unit,int by)
    {
        var record = Record(unit.Team);
        if (unit.Definition.Hero) record.HeroesSummoned += by; else if (Workers.ContainsKey(unit.Definition.Name) || unit.Definition.Name.EndsWith("_WORKER") || unit.Definition.Name == "UNIT_E_GOBLIN_SLAVE") record.WorkersHired += by; else record.UnitsTrained += by;
    }

    private void RecordBuilt(ConstructionSite site) { if (site.Building != null && Defenses.ContainsKey(site.Building)) Record(site.Team).TowersBuilt++; else Record(site.Team).BuildingsBuilt++; }
}
