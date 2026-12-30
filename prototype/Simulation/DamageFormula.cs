namespace Reforged.Simulation;

/// <summary>Mac fork: the original's own order of a hit's damage, as Rings.exe works it out (0x4370d0 for units, 0x518704 for buildings,
/// 0x40e695 for contact blows). The attacker's rate takes its bonuses and the difficulty first; a contact blow gains or loses up to a
/// quarter with the height it is struck from (AdditionalHeightDmg: 25% over the first metre); then the armour comes off, never below
/// 1 damage a second; and only then the matchup multiplies what is left. Against a building the siege multiplier comes before the
/// armour. Missions use it; a skirmish keeps the prototype's order, which its saves and tests rest on.</summary>
public sealed partial class SimWorld
{
    private const int HeightCapMm = 1000,HeightPpm = 250_000; private const long LeastRateMilli = 1000;
    private bool OriginalDamage => Mission != null;

    /// <summary>The rate at which a unit hurts another, milli damage a second, after armour and matchup.</summary>
    private long RateAgainst(SimUnit unit,SimUnit target,long rate,bool contact)
    {
        long scale = Rules.DamageScale(unit.Definition,target.Definition),bonus = unit.AbilityDamageScale(target.Definition.Id);
        if (!OriginalDamage) return Math.Max(0,rate*scale/1_000_000*bonus/1_000_000-target.ArmorMilli);
        rate = rate*bonus/1_000_000*unit.DifficultyPpm/1_000_000;
        if (contact) rate += rate*(Math.Clamp(unit.Y-target.Y,-HeightCapMm,HeightCapMm)*(long)HeightPpm/HeightCapMm)/1_000_000;
        return Math.Max(LeastRateMilli,rate-target.ArmorMilli)*scale/1_000_000;
    }

    /// <summary>The same for an amount already worked out for one blow, whose armour counts for its share of a second.</summary>
    private long BlowAgainst(SimUnit unit,SimUnit target,long amount,int armorDurationPpm)
    {
        long scale = Rules.DamageScale(unit.Definition,target.Definition),armor = (long)target.ArmorMilli*armorDurationPpm/1_000_000;
        if (!OriginalDamage) return Math.Max(0,amount*scale/1_000_000-armor);
        return Math.Max(LeastRateMilli*armorDurationPpm/1_000_000,amount*unit.DifficultyPpm/1_000_000-armor)*scale/1_000_000;
    }
}
