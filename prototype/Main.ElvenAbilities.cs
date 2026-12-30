using Godot;
using Reforged.Input;
using Reforged.Rendering;
using Reforged.Simulation;

public partial class Main
{
    private MeshInstance3D? _abilityAreaPreview;
    private readonly Dictionary<int,(double Duration,HealingEffect.Layer[] Layers)> _elvenVisuals = [];
    private readonly List<(ElvenSpellEffect Effect,int Target,Vector3 Position,double Start,double Duration)> _elvenBursts = [];
    private readonly Dictionary<(int Unit,int Effect),(ElvenSpellEffect Visual,int Start)> _elvenAttachments = [];

    private NavigationHit? AbilityGroundAt(Vector2 point)
    {
        if (_carded >= 0) return CardedGround is { } under ? under with { Node = _world!.Navigation.Nearest(under.Node) } : null;
        var origin = _camera.ProjectRayOrigin(point); var direction = _camera.ProjectRayNormal(point);
        var hit = _picker.Pick(new(-origin.X,origin.Y,origin.Z),new(-direction.X,direction.Y,direction.Z));
        return hit == null ? null : hit with { Node = _world!.Navigation.Nearest(hit.Node) };
    }

    /// <summary>The ring the original lays on the ground for a spell: each spell names its own (Spells.UsageDecal, GlobalSpells.AreaOfEffectDecalType).</summary>
    private void ShowAbilityArea(System.Numerics.Vector3 position,int radiusMm,bool valid,int decal = -1)
    {
        if (_abilityAreaPreview == null)
        {
            _abilityAreaPreview = new MeshInstance3D { Name = "AbilityArea",CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,Mesh = new QuadMesh { SubdivideWidth = 31,SubdivideDepth = 31 },
                MaterialOverride = new ShaderMaterial { Shader = new Shader { Code = AreaCode },RenderPriority = 20 } };
            AddChild(_abilityAreaPreview);
        }
        float size = radiusMm/500f; if (decal < 0) decal = _world?.TeamFactions.GetValueOrDefault(PlayerTeam) == SimWorld.Evil ? 39 : 38;
        var mesh = (QuadMesh)_abilityAreaPreview.Mesh; if (mesh.Size.X != size) { mesh.Size = Vector2.One*size; _abilityAreaPreview.CustomAabb = new(new(-size/2,-20,-size/2),new(size,40,size)); }
        var material = (ShaderMaterial)_abilityAreaPreview.MaterialOverride!;
        if (_areaDecal != decal) { _areaDecal = decal; if (Effects()?.DecalPicture(decal) is { } picture) material.SetShaderParameter("picture",picture); }
        if (Effects()?.Floor is { } floor) { material.SetShaderParameter("floor_heights",floor.Heights); material.SetShaderParameter("floor_size",floor.Size); }
        material.SetShaderParameter("tint",valid ? Colors.White : new Color(1,.3f,.25f)); _abilityAreaPreview.Position = new(-position.X,position.Y,position.Z); _abilityAreaPreview.Visible = true;
    }
    private int _areaDecal = -1;

    /// <summary>A picture lying on the ground, whatever its lie: made here, sized and tinted by the caller.</summary>
    private MeshInstance3D? LayPicture(int decal)
    {
        if (Effects() is not { } effects || effects.DecalPicture(decal) is not { } picture) return null;
        var material = new ShaderMaterial { Shader = _layShader ??= new Shader { Code = AreaCode },RenderPriority = 5 }; material.SetShaderParameter("picture",picture);
        if (effects.Floor is { } floor) { material.SetShaderParameter("floor_heights",floor.Heights); material.SetShaderParameter("floor_size",floor.Size); }
        var laid = new MeshInstance3D { CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,Mesh = new QuadMesh { SubdivideWidth = 15,SubdivideDepth = 15 },MaterialOverride = material }; AddChild(laid); return laid;
    }
    private Shader? _layShader;
    private static void SizePicture(MeshInstance3D laid,float size,float shade)
    {
        ((QuadMesh)laid.Mesh).Size = Vector2.One*size; laid.CustomAabb = new(new(-size/2,-20,-size/2),new(size,40,size)); ((ShaderMaterial)laid.MaterialOverride!).SetShaderParameter("tint",new Color(1,1,1,shade));
    }
    private int SpellDecal(int gear) => _installModels is { } install && install.Db["BattleGear"].Get(gear) is { } held && install.Db["Spells"].Get(held.Int("SpellType")) is { } spell ? spell.Int("UsageDecal") : -1;
    private const string AreaCode = """
        shader_type spatial;
        render_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled, fog_disabled, blend_mix;
        uniform sampler2D picture : filter_linear_mipmap, repeat_disable; uniform sampler2D floor_heights : filter_nearest, repeat_disable; uniform vec2 floor_size; uniform vec4 tint = vec4(1.0);
        float floor_at(vec2 xz) {
            ivec2 cells = textureSize(floor_heights, 0) - 1; vec2 g = clamp(vec2(-xz.x, xz.y) / floor_size, vec2(0.0), vec2(0.9999)) * vec2(cells); ivec2 c = ivec2(floor(g)); vec2 f = g - vec2(c);
            return mix(mix(texelFetch(floor_heights, c, 0).r, texelFetch(floor_heights, c + ivec2(1, 0), 0).r, f.x), mix(texelFetch(floor_heights, c + ivec2(0, 1), 0).r, texelFetch(floor_heights, c + ivec2(1, 1), 0).r, f.x), f.y);
        }
        void vertex() {
            vec3 at = MODEL_MATRIX[3].xyz + vec3(VERTEX.x, 0.0, -VERTEX.y); at.y = floor_at(at.xz) + 0.12; VERTEX = at; MODELVIEW_MATRIX = VIEW_MATRIX;
        }
        void fragment() { vec4 t = texture(picture, UV); ALBEDO = t.rgb * tint.rgb; ALPHA = t.a * tint.a; }
        """;

    /// <summary>The pointer on an ability's button: its reach is ringed about the one who has it.</summary>
    private void ShowHoveredAbility()
    {
        if (_world == null || _commands.HoveredAbility is not { } slot || _commands.AbilitySource([.. _world.Units.Where(u => _selected.Contains(u.Id) && u.Present)],PlayerTeam) is not { } caster || caster.Ability(slot) is not { AreaRadiusMm: > 0 } ability
            || SpellDecal(ability.Id) is var decal && decal < 0) return;
        int reach = _installModels is { } install && install.Db["Spells"].Get(install.Db["BattleGear"].Get(ability.Id)?.Int("SpellType") ?? -1) is { } spell ? (int)(spell.Float("MaxAreaOfEffectRange")*1000) : ability.AreaRadiusMm;
        var at = UnitPosition(caster); ShowAbilityArea(new(-at.X,at.Y,at.Z),reach > 0 ? reach : ability.AreaRadiusMm,true,decal);
    }

    private void ElvenBurst(int effect,int target,Vector3 position,int tick,float? summonRadius = null)
    {
        if (PlaySpellEffect(effect,target,position,Math.Max(0,tick-_world!.Tick)/(double)SimWorld.TicksPerSecond)) return;
        if (!_elvenVisuals.TryGetValue(effect,out var data)) return;
        var visual = new ElvenSpellEffect(data.Layers,area:effect is 75 or 402 or 145 or 142 or 186 or 182 or 388 or 197 or 202 or 364 or 365 or 183 or 184 or 163 or 403 or 130,
            areaRadius:summonRadius ?? (effect is 182 or 388 or 197 or 202 or 364 or 365 or 163 ? 10 : effect is 183 or 184 ? 12 : effect is 403 or 130 ? 4 : 5));
        visual.Root.Name = $"SpellEffect_{effect}";
        AddChild(visual.Root);
        _elvenBursts.Add((visual,target,position,tick/(double)SimWorld.TicksPerSecond,data.Duration));
    }

    private void PresentElvenEvents()
    {
        foreach (var e in _world!.AbilityEvents)
        {
            if (e.Unit<0) continue;
            var source = _world.Units[e.Unit]; var ability = source.Ability(e.Slot);
            if (e.Kind == AbilityEventKind.Protection)
            { ElvenBurst(349,e.Unit,UnitPosition(source),e.Tick); PlayAbilitySound(ability?.SoundEvents,e.Unit,UnitPosition(source)); }
            if (e.Kind == AbilityEventKind.Dispel)
            { ElvenBurst(308,e.Target,UnitPosition(_world.Units[e.Target]),e.Tick); }
            if (e.Kind == AbilityEventKind.SearingLight)
            {
                var position = new Vector3(-e.X/1000f,e.Y/1000f,e.Z/1000f);
                ElvenBurst(75,-1,position,e.Tick); ElvenBurst(402,-1,position,e.Tick);
                ElvenBurst(104,e.Unit,UnitPosition(source),e.Tick); PlayAbilitySound(ability?.SoundEvents,e.Unit,UnitPosition(source));
            }
            if (e.Kind == AbilityEventKind.SearEnd) PlayAbilitySound(ability?.EndSoundEvents,e.Target,UnitPosition(_world.Units[e.Target]));
            if (e.Kind == AbilityEventKind.Start && ability?.Kind == AbilityKind.Dispel)
                PlayAbilitySound(ability.SoundEvents,e.Unit,UnitPosition(source));
        }
    }

    private void PresentElvenEffects()
    {
        if (_world == null) return;
        PresentNatureRoots();
        PresentGlobalAreas();
        double time = _healingTime;
        foreach (var burst in _elvenBursts.ToArray())
        {
            if (time-burst.Start >= burst.Duration || burst.Target >= 0 && !_world.Units[burst.Target].Present)
            { burst.Effect.Free(); _elvenBursts.Remove(burst); continue; }
            bool visible = burst.Target < 0 || _world.CanSeeUnit(ViewTeam,_world.Units[burst.Target]);
            burst.Effect.Root.Visible = visible;
            burst.Effect.Draw(time-burst.Start,burst.Target < 0 ? burst.Position : _views[burst.Target].Root.Position,2);
        }
        var active = new HashSet<(int,int)>();
        foreach (var unit in _world.Units.Where(u => u.Present))
        {
            CarryStatuses(unit);
            foreach (int effect in new[] {unit.ProtectionMilli > 0 && unit.ProtectionUntil > _world.Tick ? 350 : -1,
                         unit.SearingEffects.Any(s => s.Until > _world.Tick) ? 106 : -1,
                         unit.Dazed?.Until > _world.Tick ? unit.Dazed.Ability.Kind == AbilityKind.Sunder ? 253 : unit.Dazed.Ability.Kind == AbilityKind.BlindingLight ? 143 : unit.Dazed.Ability.Kind == AbilityKind.PrisonOfIce ? 356 : 363 : -1,
                         unit.Poisons.Any(p => p.Until > _world.Tick) ? unit.Poisons.Any(p => p.Until > _world.Tick && p.Ability.Kind == AbilityKind.PoisonTrap) ? 164 : 200 : -1,
                         unit.HealEffects.Any(h => h.Until > _world.Tick) ? 169 : -1,
                         unit.ElvenSpeed?.Until > _world.Tick ? unit.ElvenSpeed.Ability.Id == 13 ? 348 : SpeedAuraBearer(unit) ? -1 : 328 : -1,
                         unit.Negated?.Until > _world.Tick ? 185 : -1,
                         unit.FlameShield?.Until > _world.Tick ? 178 : -1,
                         unit.HeroBurns.Any(b => b.Until > _world.Tick) ? 176 : -1,
                         unit.BlindUntil > _world.Tick ? 226 : -1,
                         unit.WillowUntil > _world.Tick ? 254 : -1,
                         unit.BlessedWindUntil > _world.Tick ? 286 : -1,
                         unit.HeroicLegacy != null ? 291 : -1}.Where(e => e >= 0))
            {
                if (CarryEffect(unit,effect)) continue; var key = (unit.Id,effect); active.Add(key);
                if (!_elvenVisuals.TryGetValue(effect,out var data)) continue;
                if (!_elvenAttachments.TryGetValue(key,out var attachment))
                {
                    var visual = new ElvenSpellEffect(data.Layers,protection:effect==350); AddChild(visual.Root);
                    attachment = (visual,_world.Tick); _elvenAttachments.Add(key,attachment);
                }
                attachment.Visual.Root.Visible = _world.CanSeeUnit(ViewTeam,unit);
                attachment.Visual.Draw(Math.Max(0,time-attachment.Start/(double)SimWorld.TicksPerSecond),_views[unit.Id].Root.Position,unit.Definition.BodyHeightMm/1000f,loop:true);
            }
        }
        foreach (var key in _elvenAttachments.Keys.Where(k => !active.Contains(k)).ToArray())
        { _elvenAttachments[key].Visual.Free(); _elvenAttachments.Remove(key); }
    }
}
