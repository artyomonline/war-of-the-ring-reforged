namespace Reforged.Simulation;

/// <summary>Mac fork: a struck unit calls for help, as in the original. The rule's numbers are the install's own (Units
/// CallForHelpRadius, 6 m for every unit; WorldVariables UnitMaxCallForHelpLevel 2, UnitCallForHelpPerLevelFactor 0.5,
/// UnitMinCallForHelpTimeMS 2000): friends within 6 m take up the fight and pass the call on, each level half as far, two
/// levels deep, and a unit calls at most every two seconds. How the engine carries a call out is not decoded: who answers
/// (anyone free to fight) and how far a helper goes after the attacker (HelpLeashMm from its post, for HelpTicks) are this
/// build's own. Bots keep their own guard rule. CampAlarm, not in the original and off by a
/// box in the mission window: in a campaign the player's enemies call twice as far and the call fades slower, so a camp answers together.</summary>
public sealed partial class SimWorld
{
    public const int HelpRadiusMm = 6000,HelpLevels = 2,HelpFactorPercent = 50,HelpEveryTicks = 2*TicksPerSecond,HelpTicks = 12*TicksPerSecond,HelpLeashMm = 24000,AlarmRadiusMm = 12000,AlarmFactorPercent = 75;
    public bool CampAlarm { get; set; }

    private bool Helps(SimUnit unit,SimUnit attacker) => unit.Present && unit.Health > 0 && unit.Target < 0 && !unit.Definition.Passive && !unit.Concealed && !IsAiWorker(unit)
        && unit.Order is OrderKind.Idle or OrderKind.Guard or OrderKind.Patrol or OrderKind.HoldGround && !unit.AttackMoveReturning && CanSeeUnit(unit.Team,attacker)
        && (!HoldsPosition(unit) || AttackReach(unit,unit.Node,unit.X,unit.Y,unit.Z,attacker));

    /// <summary>A blow at a camp raises all of it: whoever stands by it or by its buildings, link by link. The original's call goes no further than
    /// 6 m and a struck building calls nobody; on easy a camp still answers by halves.</summary>
    private const int CampLinkMm = 14000,CampReachMm = 45000,CampLeashMm = 50000,CampTicks = 25*TicksPerSecond;
    private readonly Dictionary<int,int> _campCalled = [];
    private bool SoftCall(int team) => Mission != null ? MissionDifficulty == 0 : AiPlayers.TryGetValue(team,out var ai) && ai.Personality.Difficulty <= 0;
    private bool RaisesCamp(int team) => Mission != null ? CampAlarm && team != 0 && Enemies(0,team) && !SoftCall(team) : AiPlayers.ContainsKey(team) && !SoftCall(team);

    private void RaiseCamp(int team,int x,int z,SimUnit attacker)
    {
        if (!Enemies(team,attacker.Team) || attacker.Order == OrderKind.ForceAttack || !CanSeeUnit(team,attacker) || _campCalled.GetValueOrDefault(team,-1000) > Tick-TicksPerSecond) return;
        _campCalled[team] = Tick; var reached = new List<(int X,int Z)> { (x,z) }; var buildings = ConstructionSites.Values.Where(s => s.Team == team && s.Health > 0).Select(SitePosition).ToList();
        var men = NearUnits(x,z,CampReachMm).Where(u => u.Team == team && u.Present && DistanceSquared(u.X,u.Z,x,z) <= (long)CampReachMm*CampReachMm).OrderBy(u => u.Id).ToList(); var raised = new List<SimUnit>();
        for (int i = 0; i < reached.Count; i++)
        {
            var (px,pz) = reached[i];
            for (int k = buildings.Count-1; k >= 0; k--) if (DistanceSquared(buildings[k].X,buildings[k].Z,px,pz) <= (long)CampLinkMm*CampLinkMm && DistanceSquared(buildings[k].X,buildings[k].Z,x,z) <= (long)CampReachMm*CampReachMm) { reached.Add((buildings[k].X,buildings[k].Z)); buildings.RemoveAt(k); }
            for (int k = men.Count-1; k >= 0; k--) if (DistanceSquared(men[k].X,men[k].Z,px,pz) <= (long)CampLinkMm*CampLinkMm) { reached.Add((men[k].X,men[k].Z)); raised.Add(men[k]); men.RemoveAt(k); }
        }
        var foes = NearUnits(attacker.X,attacker.Z,12000).Where(u => u.Present && Enemies(team,u.Team) && CanSeeUnit(team,u)).OrderBy(u => u.Id).ToArray();
        foreach (var friend in raised.OrderBy(u => u.Id))
        {
            if (friend.Target >= 0) { friend.HelpUntil = Tick+CampTicks; friend.HelpFar = CampLeashMm; continue; }
            var foe = foes.Where(f => !Rules.Pair(friend.Definition.Id,f.Definition.Id).Invincible).OrderBy(f => DistanceSquared(f.X,f.Z,friend.X,friend.Z)).ThenBy(f => f.Id).FirstOrDefault() ?? attacker;
            if (!Helps(friend,foe)) continue;
            friend.HelpUntil = Tick+CampTicks; friend.HelpFar = CampLeashMm; friend.NextHelpCall = Tick+HelpEveryTicks; friend.IdleGuardReturning = false; friend.SiteTarget = -1;
            friend.AutoEngage = !HoldsPosition(friend); friend.Target = foe.Id;
        }
    }

    private void CallForHelp(SimUnit victim,SimUnit attacker)
    {
        if (RaisesCamp(victim.Team)) { RaiseCamp(victim.Team,victim.X,victim.Z,attacker); return; }
        if (!Enemies(victim.Team,attacker.Team) || AiPlayers.ContainsKey(victim.Team) || attacker.Order == OrderKind.ForceAttack || Tick < victim.NextHelpCall) return;
        if (!CanSeeUnit(victim.Team,attacker)) return;
        victim.NextHelpCall = Tick+HelpEveryTicks; if (victim.Health > 0) victim.HelpUntil = Tick+HelpTicks;
        bool alarm = CampAlarm && Mission != null && victim.Team != 0; var callers = new List<SimUnit> { victim }; int radius = alarm ? AlarmRadiusMm : HelpRadiusMm;
        for (int level = 0; level <= HelpLevels && callers.Count > 0; level++,radius = radius*(alarm ? AlarmFactorPercent : HelpFactorPercent)/100)
        {
            var answered = new List<SimUnit>();
            foreach (var caller in callers)
                foreach (var friend in NearUnits(caller.X,caller.Z,radius).Where(u => u != victim && u.Team == victim.Team && DistanceSquared(caller.X,caller.Z,u.X,u.Z) <= (long)radius*radius).OrderBy(u => u.Id).ToArray())
                {
                    if (alarm && friend.Target >= 0) friend.HelpUntil = Tick+HelpTicks;
                    if (!Helps(friend,attacker)) continue;
                    friend.HelpUntil = Tick+HelpTicks; friend.HelpFar = HelpLeashMm; friend.NextHelpCall = Tick+HelpEveryTicks; friend.IdleGuardReturning = false;
                    friend.AutoEngage = !HoldsPosition(friend); friend.Target = attacker.Id; answered.Add(friend);
                }
            callers = answered;
        }
    }
}
