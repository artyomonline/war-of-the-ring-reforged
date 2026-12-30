namespace Reforged.Simulation;

/// <summary>Buildings promoted in place (source PromotesTo): Citadel 1 to 2, Camp to War Camp. The building keeps its
/// footprint, damage and training queue and takes on the promoted building's rules, population and unit list.</summary>
public sealed partial class SimWorld
{
    /// <summary>Building upgraded, to the building it becomes.</summary>
    public Dictionary<string,string> Upgrades { get; } = [];

    /// <summary>Whether a building of the current type counts as the required one: an upgraded building still is what
    /// it was built as, so a Citadel 2 satisfies everything that asks for a Citadel 1.</summary>
    public bool Satisfies(string current,string required)
    {
        for (string? name = current; name != null; name = Upgrades.FirstOrDefault(p => p.Value == name).Key)
            if (name == required) return true;
        return false;
    }

    /// <summary>The first source BuildingRequired the team does not have standing, or null.</summary>
    public string? MissingPrerequisite(int team,IEnumerable<string> prerequisites) => prerequisites.FirstOrDefault(name => !HasBuilding(team,name));

    public string RequirementReason(string building) => "Requires "+(BuildingRules.GetValueOrDefault(building)?.DisplayName ?? building);

    /// <summary>What this mission never lets the side have: closed itself, or needing a building that is closed and does not stand.</summary>
    public bool NeverHere(int team,string name,IEnumerable<string>? needs,int depth = 0)
        => Mission is { } mission && (mission.Closes(team,name) || depth < 6 && (needs ?? []).Any(n => !HasBuilding(team,n) && NeverHere(team,n,BuildingRules.GetValueOrDefault(n)?.Prerequisites,depth+1)));

    /// <summary>A technique this mission never lets the side learn: closed, its building or requirement closed, or following one that is.</summary>
    public bool NeverLearned(int team,string name,int depth = 0)
    {
        if (Mission == null || HasResearched(team,name)) return false;
        if (Techniques.FirstOrDefault(t => t.Name == name) is not { } technique) return Mission.Closes(team,name);
        return NeverHere(team,name,technique.Prerequisite is { } need ? [technique.Building,need] : [technique.Building]) || depth < 6 && technique.Previous is { } before && NeverLearned(team,before,depth+1);
    }

    /// <summary>The upgrade a site offers, or null.</summary>
    public ConstructionDefinition? UpgradeRules(ConstructionSite site)
        => site.Building is { } name && Upgrades.TryGetValue(name,out var promoted) ? BuildingRules[promoted] : null;

    public bool CanUpgrade(int team,int siteId,out string reason)
    {
        reason = "Nothing to upgrade";
        if (!ConstructionSites.TryGetValue(siteId,out var site) || site.Team != team || UpgradeRules(site) is not { } rules
            || !Economies.TryGetValue(team,out var bank)) return false;
        if (Mission?.Closes(team,rules.Name) == true) { reason = "Not available in this mission"; return false; }
        if (!site.Complete || site.Health <= 0) { reason = "Finish construction first"; return false; }
        if (site.Works.Any(w => w.Kind == WorkKind.Upgrade)) { reason = "Upgrade in progress"; return false; }
        if (MissingPrerequisite(team,rules.Prerequisites) is { } missing) { reason = RequirementReason(missing); return false; }
        if (bank.FoodMilli < rules.FoodCost*1000L || bank.OreMilli < rules.OreCost*1000L) { reason = "Insufficient resources"; return false; }
        if (!QueueHasRoom(site,null)) { reason = QueueFull; return false; }
        reason = "Ready to upgrade"; return true;
    }

    private void BeginUpgrade(SimCommand command)
    {
        if (!CanUpgrade(command.Team,command.Target,out _)) return;
        var site = ConstructionSites[command.Target]; var rules = UpgradeRules(site)!; var bank = Economies[command.Team];
        Pay(bank,rules.FoodCost,rules.OreCost,0); AddWork(site,new(WorkKind.Upgrade,rules.Name,command.Sequence,rules.FoodCost,rules.OreCost,0));
    }

    private void UpdateUpgrades()
    {
        foreach (var site in ConstructionSites.Values.Where(s => s.Upgrading && s.Health > 0))
        {
            var rules = UpgradeRules(site)!;
            site.UpgradeTicks = InstantBuildTeams.Contains(site.Team) ? rules.DurationTicks : site.UpgradeTicks+1;
            if (site.UpgradeTicks >= rules.DurationTicks) { Promote(site,rules); FinishWork(site,WorkKind.Upgrade); }
        }
    }

    private void Promote(ConstructionSite site,ConstructionDefinition rules)
    {
        int previous = SiteMaxHealth(site); Record(site.Team).UpgradesBuilt++;
        // A start building counts through StartBuildings for population and prerequisites.
        if (site.Prebuilt && StartBuildings.TryGetValue(site.Team,out var starts) && starts.Remove(SiteRules(site).Name)) starts.Add(rules.Name);
        site.Building = rules.Name; site.Upgrading = false; site.UpgradeTicks = 0;
        // ponytail: damage carries over; the new maximum adds to the health the building had.
        int max = SiteMaxHealth(site);
        site.Health = Math.Clamp(site.Health+max-previous,1,max);
        if (Producers.TryGetValue(site.Id,out var producer) && ProducedUnits.TryGetValue(rules.Name,out var units)) producer.Units = units;
    }

    private string UpgradeDigest() => ":upgrades:"+string.Join(';',Upgrades.OrderBy(p => p.Key,StringComparer.Ordinal).Select(p => p.Key+">"+p.Value));
}
