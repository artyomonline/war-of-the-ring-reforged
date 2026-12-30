using Godot;
using Reforged.Rendering;
using Reforged.Simulation;
using System.Text.Json;

/// <summary>Mac fork: the original's own effects on units and spells, played from the install. A unit model names effects of its
/// own for each of its clips (the Wraith's and the Nazgul's black smoke, Glamdring's glow, the horn of Gondor); each spell's
/// actions name what plays on its caster, its target and those it holds (SpellAndEventAndActions, action 7). An effect without
/// particles to play falls back to the remake's own drawing of it.</summary>
public partial class Main
{
    private readonly Dictionary<int,(UnitView View,ModelEffects Effects)> _unitModelEffects = [];
    private readonly Dictionary<string,Dictionary<string,(int[] On,(int Effect,(float At,bool On)[] Keys)[] Timed)>> _clipEffects = [];
    private readonly Dictionary<(int Unit,int Effect),Node3D> _carriedEffects = [];
    private readonly HashSet<(int Unit,int Effect)> _carriedNow = [];
    private readonly List<(Node3D Node,int Target,double Left)> _spellNodes = [];
    private readonly Dictionary<int,Node3D> _arrowEffects = [];
    private int _spellNodesMade;
    private const int MorgulBladeEffect = 22;

    /// <summary>Per clip: the effects it begins with, and those it lights and puts out on its way (a blade's ribbon as it swings).</summary>
    private Dictionary<string,(int[] On,(int Effect,(float At,bool On)[] Keys)[] Timed)> ClipEffects(string file)
    {
        if (_clipEffects.TryGetValue(file,out var known)) return known;
        var clips = new Dictionary<string,(int[] On,(int Effect,(float At,bool On)[] Keys)[] Timed)>(StringComparer.OrdinalIgnoreCase); var source = ReadWork(file); bool Plays(int i) => i >= 0 && i < source.Attached.Length && Effects()!.Seconds(source.Attached[i].Effect) > 0;
        foreach (var state in ReadAppearance(file).GetProperty("models")[0].GetProperty("states").EnumerateArray())
            foreach (var choice in state.GetProperty("choices").EnumerateArray())
                if (choice.GetProperty("clip") is { ValueKind: JsonValueKind.String } clip && choice.TryGetProperty("effects",out var on) && on.ValueKind == JsonValueKind.Array)
                {
                    var timed = !choice.TryGetProperty("effectTracks",out var tracks) || tracks.ValueKind != JsonValueKind.Array ? [] : tracks.EnumerateArray().Select((t,i) => (i,t.EnumerateArray().Select(k => (k[0].GetSingle(),k[1].GetBoolean())).ToArray())).Where(t => t.Item2.Length > 0 && Plays(t.i)).ToArray();
                    int[] begins = [.. on.EnumerateArray().Select(v => v.GetInt32()).Where(Plays)]; if (begins.Length+timed.Length > 0) clips.TryAdd(clip.GetString()!,(begins,timed));
                }
        return _clipEffects[file] = clips;
    }

    /// <summary>The effects a unit's model carries in the clip it is in. Their smoke stays behind a unit that moves.</summary>
    private void PresentUnitEffects(double delta)
    {
        if (_world is not { } world || Effects() == null) return;
        foreach (int id in _presented)
        {
            var unit = world.Units[id]; var view = _views[id]; string file = view.Model.GetProperty("file").GetString()!;
            if (view.Buried || ClipEffects(file) is not { Count: > 0 } clips) continue;
            if (!_unitModelEffects.TryGetValue(id,out var held) || held.View != view)
            {
                if (ReadWork(file) is not { Attached.Length: > 0 } source) continue;
                held = (view,new(view.Root,source,Effects()!,TeamColor(unit.Team),true));
            }
            int[] wanted = view.Drawn && !view.Translucent && view.Clip != "" && clips.TryGetValue(view.Clip,out var lit) ? Lit(lit,view.Player) : NoEffects;
            // The Black Rider's blade smokes green only once Morgul Blade is bought.
            if (wanted.Length > 0 && unit.Definition.Name == "UNIT_E_BONUS_BLACK_RIDER" && !world.HasResearched(unit.Team,"TECHNIQUE_MORGUL_BLADE") && ReadWork(file).Attached is { } worn) wanted = [.. wanted.Where(i => worn[i].Effect != MorgulBladeEffect)];
            held.Effects.Show(wanted);
            _unitModelEffects[id] = held;
        }
    }

    private static int[] Lit((int[] On,(int Effect,(float At,bool On)[] Keys)[] Timed) clip,AnimationPlayer? player)
    {
        if (clip.Timed.Length == 0 || player == null || player.CurrentAnimation == "" || player.CurrentAnimationLength <= 0) return clip.On; float at = (float)(player.CurrentAnimationPosition/player.CurrentAnimationLength); var now = new List<int>(clip.On);
        foreach (var (effect,keys) in clip.Timed) { bool on = now.Contains(effect); foreach (var key in keys) if (key.At <= at+1e-4f) on = key.On; if (on && !now.Contains(effect)) now.Add(effect); else if (!on) now.Remove(effect); }
        return [.. now];
    }

    /// <summary>One play of a spell's effect, on a unit or a place; false when the file holds nothing to play.</summary>
    private bool PlaySpellEffect(int effect,int target,Vector3 position,double delay = 0)
    {
        if (Effects() is not { } effects || effects.Create(effect,once: true,delay: delay) is not { } node) return false;
        AddChild(node); node.Name = $"SpellEffect_{effect}_{_spellNodesMade++}"; node.Position = position; _spellNodes.Add((node,target,effects.Seconds(effect)+delay+.1)); return true;
    }

    /// <summary>The spells the remake showed nothing for.</summary>
    private void PresentSpellEvents()
    {
        var world = _world!;
        foreach (var e in world.AbilityEvents)
        {
            if (e.Unit < 0) continue; var source = world.Units[e.Unit]; var kind = source.Ability(e.Slot)?.Kind; var at = UnitPosition(source); var there = new Vector3(-e.X/1000f,e.Y/1000f,e.Z/1000f);
            switch (e.Kind)
            {
                case AbilityEventKind.Ward: PlaySpellEffect(160,e.Unit,at); break;
                case AbilityEventKind.Pestilence: PlaySpellEffect(199,e.Unit,at); PlaySpellEffect(198,-1,there); break;
                case AbilityEventKind.RainOfFire: PlaySpellEffect(180,e.Unit,at); PlaySpellEffect(392,e.Unit,at); break;
                case AbilityEventKind.EvilUpgrade when kind == AbilityKind.Darkness: PlaySpellEffect(source.Ability(e.Slot)!.Blinds ? 174 : 173,e.Unit,at); break;
                case AbilityEventKind.EvilUpgrade when kind == AbilityKind.SweepingAxe:
                    int reach = source.Ability(e.Slot)!.AreaRadiusMm;
                    foreach (var foe in world.ActiveUnits.Where(u => u.Present && world.Enemies(u.Team,source.Team) && (long)(u.X-source.X)*(u.X-source.X)+(long)(u.Z-source.Z)*(u.Z-source.Z) <= (long)reach*reach)) PlaySpellEffect(132,foe.Id,UnitPosition(foe));
                    break;
            }
        }
        // Anduril's Fury burns whoever it strikes.
        foreach (var hit in world.CombatEvents)
            if (hit.Kind == CombatEventKind.Hit && hit.Unit >= 0 && hit.Target >= 0 && hit.DamageMilli > 0 && world.Units[hit.Unit] is { Definition.Hero: true } hero && hero.EnabledAbilities.Any(a => a.Kind == AbilityKind.Fury))
                PlaySpellEffect(84,hit.Target,UnitPosition(world.Units[hit.Target]));
    }

    private void PresentSpellNodes(double delta)
    {
        double step = _paused ? 0 : delta*_speed;
        for (int i = _spellNodes.Count-1; i >= 0; i--)
        {
            var (node,target,left) = _spellNodes[i]; left -= step;
            if (left <= 0 || target >= 0 && !_world!.Units[target].Present && _world.Units[target].Health > 0) { node.QueueFree(); _spellNodes.RemoveAt(i); continue; }
            _spellNodes[i] = (node,target,left);
            if (target >= 0) { node.Position = _views[target].Root.Position; node.Visible = _world!.CanSeeUnit(ViewTeam,_world.Units[target]); }
            else node.Visible = !Fogged || _world!.InSight(ViewTeam,(int)(-node.Position.X*1000),(int)(node.Position.Z*1000));
        }
        foreach (var key in _carriedEffects.Keys.Where(k => !_carriedNow.Contains(k)).ToArray()) { _carriedEffects[key].QueueFree(); _carriedEffects.Remove(key); }
        _carriedNow.Clear();
    }

    /// <summary>What a spell keeps running on a unit it holds, this frame; false when the file holds nothing to play.</summary>
    private bool CarryEffect(SimUnit unit,int effect)
    {
        if (Effects() is not { } effects || effects.Seconds(effect) <= 0) return false;
        var key = (unit.Id,effect); _carriedNow.Add(key);
        if (!_carriedEffects.TryGetValue(key,out var node))
        {
            if (effects.Create(effect,TeamColor(unit.Team),once: !effects.Loops(effect)) is not { } made) return false; AddChild(made); _carriedEffects[key] = node = made;
        }
        node.Position = _views[unit.Id].Root.Position; node.Visible = _world!.CanSeeUnit(ViewTeam,unit); return true;
    }

    private void CarryStatuses(SimUnit unit)
    {
        int now = _world!.Tick;
        if (unit.MissileWardUntil > now) CarryEffect(unit,329);
        if (unit.Darkness is { } dark && dark.Until > now) CarryEffect(unit,dark.Ability.Blinds ? 175 : 181);
        if (unit.SavageInfluence is { } savage && savage.Until > now) CarryEffect(unit,savage.Ability.Kind == AbilityKind.Might ? 389 : 161);
        if (unit.Dazed is { Ability.Kind: AbilityKind.Paralyze or AbilityKind.SprayVenom } web && web.Until > now) CarryEffect(unit,162);
        if (unit.Definition.Abilities is { Length: > 0 } && unit.EnabledAbilities.Any(a => a.Kind == AbilityKind.Immunity)) CarryEffect(unit,194);
    }

    /// <summary>The light Legolas' Trueshot flies in.</summary>
    private void PresentArrowEffect(SimProjectile arrow,Vector3 position)
    {
        if (arrow.HeroAbility?.Kind != AbilityKind.Trueshot) return;
        if (!_arrowEffects.TryGetValue(arrow.Id,out var node)) { if (Effects()?.Create(102) is not { } made) return; AddChild(made); _arrowEffects[arrow.Id] = node = made; }
        node.Position = position;
    }
    private void DropArrowEffects(HashSet<int> living) { foreach (int id in _arrowEffects.Keys.Where(k => !living.Contains(k)).ToArray()) { _arrowEffects[id].QueueFree(); _arrowEffects.Remove(id); } }
}
