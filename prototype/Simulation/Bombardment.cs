namespace Reforged.Simulation;

public sealed partial class SimUnit
{
    /// <summary>Mac fork: the ground a script has this unit shoot at (UnitBombardWaypoint) while no enemy is in its reach.</summary>
    public (int X,int Z,int RadiusMm)? Bombards { get; internal set; }
    /// <summary>Mac fork: rises from the ground as a summoned unit does, though it stays.</summary>
    public bool Arrives { get; internal set; }
}

public sealed partial class SimWorld
{
    private const int GroundShotMm = 700;

    /// <summary>Where the next shot of a bombardment lands: spread over its circle by the unit and the shot, as far as the weapon carries.</summary>
    private (int X,int Z) BombardPoint(SimUnit unit)
    {
        var (x,z,radius) = unit.Bombards!.Value; uint mix = (uint)(unit.Id*7919+unit.AttackSerial*104729+17); mix ^= mix >> 13; mix *= 0x5bd1e995; mix ^= mix >> 15;
        long px = x+(int)(mix%(uint)(radius*2+1))-radius,pz = z+(int)((mix >> 12)%(uint)(radius*2+1))-radius,far = IntegerMotion.SqrtCeiling(DistanceSquared(unit.X,unit.Z,(int)px,(int)pz));
        long reach = unit.Definition.ReachMm; if (far > reach) { px = unit.X+(px-unit.X)*reach/far; pz = unit.Z+(pz-unit.Z)*reach/far; }
        return ((int)px,(int)pz);
    }

    private bool Bombard(SimUnit unit)
    {
        if (unit.Bombards == null || !unit.Definition.IsRanged || unit.Order is not (OrderKind.Idle or OrderKind.Stop or OrderKind.HoldGround) || unit.Goal >= 0 || unit.OrderQueue.Count > 0) return false;
        if (unit.AttackStartTick >= 0 && unit.AttackVictim >= 0) CancelStrike(unit);
        if (unit.AttackStartTick >= 0 && unit.StrikeElapsed(Tick) >= unit.Definition.Attacks[unit.AttackVariant].DurationTicks && unit.NextHit >= unit.Definition.Attacks[unit.AttackVariant].Hits.Length)
        { unit.AttackStartTick = unit.AttackVariant = -1; unit.NextHit = 0; unit.AttackSerial++; }
        var (x,z) = BombardPoint(unit); unit.Attacking = true;
        if (unit.AttackStartTick < 0)
        {
            if (!FaceForPoint(unit,x,z) || unit.Cooldown != 0) return true;
            unit.AttackVariant = AttackVariants.Choose(unit.Definition,unit.Id,unit.AttackSerial);
            if (!unit.Definition.FiresProjectile(unit.AttackVariant)) { unit.AttackSerial++; unit.AttackVariant = -1; return true; }
            unit.AttackStartTick = Tick; unit.AttackVictim = -1; unit.NextHit = 0; unit.Cooldown = unit.Definition.Attacks[unit.AttackVariant].DurationTicks; unit.AttackHasteMicroTicks = 0;
            CombatEvents.Add(new(Tick,CombatEventKind.Start,unit.Id,-1,unit.AttackVariant,-1,0,Tick,unit.X,unit.Y,unit.Z));
        }
        var attack = unit.Definition.Attacks[unit.AttackVariant]; int elapsed = unit.StrikeElapsed(Tick);
        while (unit.NextHit < attack.Hits.Length && attack.Hits[unit.NextHit].Tick <= elapsed)
        {
            int hit = unit.NextHit++,y = unit.Y+unit.Definition.BodyHeightMm*2/3,ground = Navigation.GroundHeight(x,z);
            long distance = IntegerMotion.SqrtCeiling(DistanceSquared(unit.X,unit.Z,x,z)+(long)(y-ground)*(y-ground)); int speed = Math.Max(1,unit.Definition.ProjectileSpeedMmPerSecond);
            Projectiles.Add(new(_projectileSequence++,unit.Id,-1,unit.AttackVariant,hit,0,unit.AttackStartTick,Tick,Tick+(int)Math.Max(1,(distance*TicksPerSecond+speed-1)/speed),unit.X,y,unit.Z,x,ground,z));
            CombatEvents.Add(new(Tick,CombatEventKind.Release,unit.Id,-1,unit.AttackVariant,hit,0,unit.AttackStartTick,unit.X,y,unit.Z));
        }
        return true;
    }

    /// <summary>A shot at the ground strikes the enemy it comes down on.</summary>
    private void LandOnGround(SimProjectile shot)
    {
        if (shot.Unit < 0) return; var unit = Units[shot.Unit]; if (shot.Attack >= unit.Definition.Attacks.Length) return;
        var victim = NearestUnit(unit,NearUnits(shot.TargetX,shot.TargetZ,GroundShotMm+1500),u => u.Present && Enemies(u.Team,unit.Team) && DistanceSquared(u.X,u.Z,shot.TargetX,shot.TargetZ) <= (long)(GroundShotMm+u.Definition.BodyRadiusMm)*(GroundShotMm+u.Definition.BodyRadiusMm));
        if (victim == null || Rules.Pair(unit.Definition.Id,victim.Definition.Id).Invincible) return;
        int hit = shot.Hit; var attack = unit.Definition.Attacks[shot.Attack]; if (hit >= attack.Hits.Length) return;
        long damage = PlaceDamage(unit,unit.Definition.HitDamage(attack,hit,RateAgainst(unit,victim,unit.MeleeDamageRate+PlaceDamageAgainst(unit,victim),false)),true,building: false);
        ApplyHit(unit,victim,shot.Attack,hit,damage,shot.StartTick); ApplySplash(unit,victim,shot.Attack,hit,shot.StartTick,missile: true);
    }
}
