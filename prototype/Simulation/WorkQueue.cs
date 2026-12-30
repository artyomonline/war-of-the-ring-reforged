namespace Reforged.Simulation;

public enum WorkKind { Unit,Technique,Upgrade }
/// <summary>One thing a building was told to do, and what was paid for it.</summary>
public sealed record SiteWork(WorkKind Kind,string Name,int Sequence,int Food,int Ore,int Fate);

/// <summary>Mac fork: as in the original (Rings.exe 0x524bde, 0x5129c8, 0x524952) a building has one line of up to seven: units, techniques and its own
/// upgrade wait in it together, whatever came first is done first, everything is paid for when it is ordered and given back whole when it is called off
/// (0x51c976) or when the building falls (0x5184e0). A unit takes its population when its training starts, and waits at the head for room.</summary>
public sealed partial class SimWorld
{
    public const string QueueFull = "Building queue full";

    private static void Pay(TeamEconomy bank,int food,int ore,int fate) { bank.FoodMilli -= food*1000L; bank.OreMilli -= ore*1000L; bank.Fate -= fate; }
    private static bool QueueHasRoom(ConstructionSite? site,ProductionBuilding? producer) => (site?.Works.Count ?? producer?.Queue.Count ?? 0) < ProductionQueueLimit;

    private static void AddWork(ConstructionSite site,SiteWork work) { site.Works.Add(work); StartWork(site); }

    /// <summary>What heads the line is being done.</summary>
    private static void StartWork(ConstructionSite site)
    {
        if (site.Works.Count == 0) return;
        if (site.Works[0].Kind == WorkKind.Technique && site.Research == null) { site.Research = site.Works[0].Name; site.ResearchTicks = 0; }
        if (site.Works[0].Kind == WorkKind.Upgrade && !site.Upgrading) { site.Upgrading = true; site.UpgradeTicks = 0; }
    }

    private static void FinishWork(ConstructionSite site,WorkKind kind)
    {
        int at = site.Works.FindIndex(w => w.Kind == kind); if (at >= 0) site.Works.RemoveAt(at); StartWork(site);
    }

    /// <summary>Calls off the work at this place in the line, or the last.</summary>
    private void CancelWork(ConstructionSite site,int index)
    {
        if (index < 0) index = site.Works.Count-1; if (index < 0 || index >= site.Works.Count) return; var work = site.Works[index];
        if (Economies.TryGetValue(site.Team,out var bank))
        {
            bank.FoodMilli = Math.Max(bank.FoodMilli,Math.Min(bank.FoodCapacityMilli,bank.FoodMilli+work.Food*1000L));
            bank.OreMilli = Math.Max(bank.OreMilli,Math.Min(bank.OreCapacityMilli,bank.OreMilli+work.Ore*1000L)); AddFate(bank,work.Fate);
        }
        if (work.Kind == WorkKind.Unit && Producers.TryGetValue(site.Id,out var producer))
        {
            int nth = site.Works.Take(index).Count(w => w.Kind == WorkKind.Unit); if (nth < producer.Queue.Count) producer.Queue.RemoveAt(nth);
            if (nth == 0) { producer.ProgressTicks = 0; producer.Started = false; }
        }
        if (index == 0) { site.Research = null; site.ResearchTicks = 0; site.Upgrading = false; site.UpgradeTicks = 0; }
        site.Works.RemoveAt(index); StartWork(site);
    }

    private void CancelWork(SimCommand command,WorkKind kind)
    {
        if (ConstructionSites.TryGetValue(command.Target,out var site) && site.Team == command.Team && site.Works.FindIndex(w => w.Kind == kind) is >= 0 and var at) CancelWork(site,at);
    }

    /// <summary>Whether the side may pull this building down: the original's Demolish, on every building but the Ancient Catapult and the dwellings (0x524e61).</summary>
    public bool CanDemolish(int team,int id) => ConstructionSites.TryGetValue(id,out var site) && site.Team == team && site.Health > 0 && !site.Invincible
        && SiteRules(site).Name is var name && !name.StartsWith("BUILDING_U_",StringComparison.Ordinal);

    /// <summary>The building falls and gives back a little of its price; one still going up gives back what calling it off does.</summary>
    private void Demolish(SimCommand command)
    {
        if (!CanDemolish(command.Team,command.Target)) return; var site = ConstructionSites[command.Target];
        if (!site.Complete) { CancelConstruction(command with { Kind = OrderKind.CancelConstruction }); return; }
        var rules = SiteRules(site); var bank = Economies[command.Team];
        bank.FoodMilli = Math.Max(bank.FoodMilli,Math.Min(bank.FoodCapacityMilli,bank.FoodMilli+rules.FoodCost*1000L*rules.FoodRefundBuiltPpm/1_000_000));
        bank.OreMilli = Math.Max(bank.OreMilli,Math.Min(bank.OreCapacityMilli,bank.OreMilli+rules.OreCost*1000L*rules.OreRefundBuiltPpm/1_000_000));
        site.Health = 0; DestroySite(site,null);
    }
}
