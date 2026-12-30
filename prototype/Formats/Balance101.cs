namespace Reforged.Formats;

/// <summary>Mac fork: the balance of the original's own patch 1.01 over an install of version 1.00. Only the values that change
/// how a match plays, each written only where the table still holds the 1.00 one, so a patched install stays as it is. The
/// patch also takes the hero mark off a few campaign figures and moves some invisibility types; those are left alone, as this
/// engine hangs more on them than the original did.</summary>
public static class Balance101
{
    private static readonly (string Table,string Record,string Column,double Old,double New)[] Changes =
    [
        ("weapons","WEAPON_BUILDING_E_TOWER_MISSILE","MaximumRange",15,19),
        ("weapons","WEAPON_BUILDING_G_TOWER_MISSILE","MaximumRange",15,19),
        ("weapons","WEAPON_E_TOWER_POISON_ARROWS","MaximumRange",15,19),
        ("weapons","WEAPON_BUILDING_G_SUPERTOWER_BOLT","MaximumRange",20,22),
        ("techniques","TECHNIQUE_TARGET_PRACTICE","CostFood",150,100),
        ("techniques","TECHNIQUE_TARGET_PRACTICE","CostOre",150,100),
        ("techniques","TECHNIQUE_UNSTOPPABLE_FORCE","CostFood",160,125),
        ("techniques","TECHNIQUE_UNSTOPPABLE_FORCE","CostOre",160,125),
        ("techniques","TECHNIQUE_TRUESIGHT","AffectedUnitType4",-1,30),
        ("placesofpower","PLACE_OF_POWER_DRAGON_SKULL","ModifierFloatParam1",.25,.65),
        ("projectiles","PROJECTILE_EVIL_TOWER_ARROW","MaxSeekAngle",180,10),
        ("projectiles","PROJECTILE_EVIL_TOWER_POISON_ARROW","MaxSeekAngle",180,10),
        ("projectiles","PROJECTILE_TOWER_UPGRADE_BALLISTA_ARROW","MaxSeekAngle",180,10),
        ("projectiles","PROJECTILE_BOULDER_TROLL_ROCK_UNSTOPPABLE_FORCE","MaxSeekAngle",30,180),
        ("projectiles","PROJECTILE_BOULDER_TROLL_ROCK_UNSTOPPABLE_FORCE","MaxSeekDistance",4,10),
    ];

    /// <summary>How many values the last tables read had changed, for the smokes.</summary>
    public static int Applied { get; private set; }

    public static LqrTable Apply(string name,LqrTable table)
    {
        foreach (var change in Changes.Where(c => c.Table == name))
        {
            if (table.Records.FirstOrDefault(r => r.Name == change.Record) is not { } record || table.Columns.All(c => c.Name != change.Column)) continue;
            int column = table.ColumnIndex(change.Column);
            if (record.Values[column] is float f && Math.Abs(f-change.Old) < 1e-4) { record.Values[column] = (float)change.New; Applied++; }
            else if (record.Values[column] is int i && i == (int)change.Old) { record.Values[column] = (int)change.New; Applied++; }
        }
        return table;
    }
}
