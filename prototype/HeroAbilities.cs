using Reforged.Input;
using Godot;
using Reforged.Simulation;
using Reforged.Rendering;

public partial class Main
{
    private int _pendingAbilityCaster = -1, _pendingAbilitySlot = -1;
    private readonly List<(int EventId,AudioStreamWav Stream,float VolumeDb)> _abilitySounds = [];
    private HealingEffect.Layer[] _healingLayers = [];
    private double _healingDuration, _healingTime;
    private readonly List<HealingEffect> _healingEffects = [];
    private Vector2 _pointerPosition = new(-1,-1);

    private bool ReachableAbilityTarget(SimUnit caster,AbilityDefinition ability,SimUnit? target)
        => target != null && _world!.ValidAbilityTarget(caster,ability,target)
            && _world.Navigation.ForBody(caster.Definition.BodyRadiusMm,caster.Definition.BodyHeightMm).IsConnected(caster.Node,target.Node);

    /// <summary>The caster's own finished War Post under the pointer, the structure half of Blood Mark's targets.</summary>
    private ConstructionSite? BloodPostAt(Vector2 point,SimUnit caster)
        => CaptureSiteAt(point) is { } id && _world!.ConstructionSites.TryGetValue(id,out var post) && _world.ValidBloodPost(caster.Team,post) ? post : null;

    /// <summary>The unit whose card (in the console or among the heroes at the side) is pointed at while a spell seeks its target, or -1:
    /// a card stands for its unit, and for the ground he stands on.</summary>
    private int _carded = -1;
    private SimUnit? Carded => _carded >= 0 && _world != null && _carded < _world.Units.Count && _world.Units[_carded] is { Present: true,Health: > 0 } unit ? unit : null;
    private SimUnit? AimedUnit(Vector2 point) => _carded >= 0 ? Carded : UnitAt(point);
    private NavigationHit? CardedGround => Carded is { } unit ? new(unit.Node,new(unit.X/1000f,unit.Y/1000f,unit.Z/1000f),0,true) : null;
    private int CardUnderPointer() { var hovered = GetViewport().GuiGetHoveredControl(); return _commands.CardUnder(hovered) is >= 0 and var card ? card : _heroBar.CardUnder(hovered); }
    /// <summary>A click on a card: the target of the spell in hand. False when none is.</summary>
    /// <summary>A click on the card of someone in the squad keeps the squad and turns the ability grid to that kind; a double-click takes that one unit, Ctrl with a click the whole kind.</summary>
    private bool FocusCard(int id)
    {
        if (_world == null || _selected.Count < 2 || !_selected.Contains(id) || !LivingFriendly(id)) return false;
        ClearConstructionTargeting(); _orders.Cancel(); _commands.FocusKind = _world.Units[id].Definition.Name; return true;
    }

    private bool TargetCard(int id,bool right = false)
    {
        if (_orders.Pending is not (OrderKind.UseAbility or OrderKind.UseGlobalPower) || id < 0) return false;
        if (!_settings.LeftClickStyle && !right) { CancelTargeting(); return true; }
        _carded = id; if (_orders.Pending == OrderKind.UseAbility) TargetAbility(default); else TargetGlobalPower(default); _carded = -1; return true;
    }

    private void UpdateAbilityCursor()
    {
        if (_pendingGlobalPower >= 0 && _orders.Pending != OrderKind.UseGlobalPower) _pendingGlobalPower = -1;
        if (_herbsTargetingCaster >= 0 && (_orders.Pending != OrderKind.UseAbility || _pendingAbilityCaster != _herbsTargetingCaster
            || !_selected.Contains(_herbsTargetingCaster))) ReserveHerbsTargeting(-1);
        if (_abilityAreaPreview != null) _abilityAreaPreview.Visible = false;
        if (_world == null) return;
        bool overInterface = _gameMenu.Visible || GetViewport().GuiGetHoveredControl() != null
            || _commands.IsVisibleInTree() && _commands.GetGlobalRect().HasPoint(_pointerPosition)
            || _toolsPanel.IsVisibleInTree() && _toolsPanel.GetGlobalRect().HasPoint(_pointerPosition);
        _carded = _orders.Pending is OrderKind.UseAbility or OrderKind.UseGlobalPower && !_gameMenu.Visible ? CardUnderPointer() : -1; if (_carded >= 0) overInterface = false;
        try { AimCursor(overInterface); } finally { _carded = -1; }
        ShowHoveredAbility();
    }

    private void AimCursor(bool overInterface)
    {
        if (_orders.Pending is not (OrderKind.UseAbility or OrderKind.UseGlobalPower or OrderKind.UsePlacePower))
        { _commands.UpdateCursor(_orders.Pending,overInterface:overInterface,hover:_orders.Pending == null && !overInterface ? HoverCursor() : null); return; }
        if (_orders.Pending == OrderKind.UseGlobalPower) { UpdateGlobalPowerCursor(overInterface); return; }
        if (_orders.Pending == OrderKind.UsePlacePower && _pendingCatapult >= 0) { UpdateCatapultCursor(overInterface); return; }
        if (_orders.Pending == OrderKind.UsePlacePower) { UpdatePlacePowerCursor(overInterface); return; }
        bool? valid = null;
        if (!LivingFriendly(_pendingAbilityCaster)) { CancelTargeting(); _commands.UpdateCursor(null); return; }
        var caster = _world.Units[_pendingAbilityCaster]; var ability = caster.Ability(_pendingAbilitySlot);
        if (!overInterface && ability != null)
        {
            if (ability.BuildingTarget)
                valid = CaptureSiteAt(_pointerPosition) is { } site && _world.ValidCaptureTarget(caster,ability,site);
            else if (ability.GroundTarget && AbilityGroundAt(_pointerPosition) is { } ground)
            {
                valid = _world.ValidGroundAbilityTarget(caster,ability,ground.Node) && !caster.Casting && caster.AbilityReadyAt[ability.Slot] <= _world.Tick;
                ShowAbilityArea(ground.Position,ability.AreaRadiusMm,valid == true,SpellDecal(ability.Id));
            }
            else if (ability.Kind == AbilityKind.BloodMark && AimedUnit(_pointerPosition) == null)
                valid = BloodPostAt(_pointerPosition,caster) != null && !caster.Casting && caster.AbilityReadyAt[ability.Slot] <= _world.Tick;
            else
            {
                var target = AimedUnit(_pointerPosition);
                if (target != null) valid = ReachableAbilityTarget(caster,ability,target) && (!caster.Casting || ability.Kind == AbilityKind.HealingHerbs && caster.RedirectableHerbs)
                    && caster.AbilityReadyAt[ability.Slot] <= _world.Tick;
            }
        }
        _commands.UpdateCursor(OrderKind.UseAbility,valid,overInterface,ability?.Cursor);
    }

    private void ChooseAbility(int slot)
    {
        if (_world == null) return;
        var selected = _world.Units.Where(u => _selected.Contains(u.Id) && u.Present).ToArray();
        var caster = _commands.AbilitySource(selected,PlayerTeam);
        if (caster?.Ability(slot) is not {} ability) return;
        if (_orders.Pending == OrderKind.UseAbility && _pendingAbilityCaster == caster.Id && _pendingAbilitySlot == slot) { CancelTargeting(); return; } // the same button again gives it up
        var candidates = selected.Where(u => u.Team == PlayerTeam && u.Ability(slot) != null).ToArray();
        if (!caster.AbilityPurchased(ability))
        {
            if (!_world.CanPurchaseAbility(PlayerTeam,caster.Id,slot,out string reason)) { Notify(reason); return; }
            _world.EnqueueAbilityPurchase(PlayerTeam,caster.Id,slot);
            _status = ability.Name+" unlocked"+(_paused ? " (queued while paused)" : ""); return;
        }
        if (caster.Negated != null) { Notify(ability.Name+": abilities are disabled by Negate Ability"); return; }
        if (!caster.AbilityEnabled(ability))
        {
            var (building,english) = ability.Kind is AbilityKind.Camouflage or AbilityKind.EagleEye or AbilityKind.ElvenCloak or AbilityKind.EagleFletching ? ("BUILDING_G_ARMORY","Wilderness Outpost")
                : ability.Kind is AbilityKind.Dispel or AbilityKind.SearingLight or AbilityKind.Morph or AbilityKind.SavageBlow or AbilityKind.Treeform ? ("BUILDING_G_HOSPITAL","House of Lore") : ("BUILDING_G_SKILLS_STRUCTURE","Forge");
            Notify(Reforged.Presentation.GameText.T("ability.research_first",ability.Name,Reforged.Presentation.GameText.Name(building,english))); return;
        }
        if (ability.Kind == AbilityKind.Unsimulated) { Notify(ability.Name+" is not simulated yet"); return; }
        if (ability.Instant || ability.Kind is AbilityKind.Camouflage or AbilityKind.Sneak)
        {
            CancelTargeting();
            // Source GroupActivate: Camouflage serves all selected Rangers, as dummy buttons serve all selected dummies.
            _world.EnqueueAbility(PlayerTeam,candidates.Where(u => u.Ability(slot)?.Kind == ability.Kind).Select(u => u.Id),slot,-1);
            _status = ability.Name+(_paused ? " queued (paused)" : ""); return;
        }
        if (ability.Passive) { _status = ability.Name+" is passive"; return; }
        if (ability.Kind == AbilityKind.Ring)
        {
            CancelTargeting();
            _world.EnqueueAbility(PlayerTeam,[caster.Id],slot,-1);
            _status = ability.Name+(caster.RingActive ? " removed" : " worn")+(_paused ? " (paused)" : ""); return;
        }
        bool detonation = ability.Kind == AbilityKind.SatchelCharge && _world.Satchels.Any(b => b.Owner == caster.Id);
        if (!detonation && (caster.Casting && !(ability.Kind == AbilityKind.HealingHerbs && caster.RedirectableHerbs)
            || caster.NatureLocked(_world.Tick) || caster.AbilityReadyAt[slot] > _world.Tick))
        { _status = ability.Name+" is recharging"; return; }
        if (ability.ActivateFateCost > 0 && !(_world.Economies.TryGetValue(PlayerTeam,out var bank) && bank.Fate >= ability.ActivateFateCost))
        { Notify(ability.Name+" needs "+ability.ActivateFateCost+" Fate"); return; }
        if (!_world.CanAffordAbility(caster,ability))
        { Notify($"{ability.Name} needs {ability.ActivateFoodCost} food and {ability.ActivateOreCost} ore"); return; }
        if (ability.SelfCast)
        {
            CancelTargeting();
            // Guardian Wind is cast on the spot: no target to choose.
            _world.EnqueueAbility(PlayerTeam,ability.Kind is AbilityKind.Morph or AbilityKind.Treeform
                ? candidates.Where(u => u.Ability(slot)?.Id == ability.Id).Select(u => u.Id) : [caster.Id],slot,caster.Id);
            _status = ability.Name+(detonation ? " detonated" : "")+(_paused ? " queued (paused)" : ""); return;
        }
        _pendingAbilityCaster = caster.Id; _pendingAbilitySlot = slot;
        ReserveHerbsTargeting(ability.Kind == AbilityKind.HealingHerbs ? caster.Id : -1);
        ClearConstructionTargeting();
        _orders.Begin(OrderKind.UseAbility); _dragging = false; _hud.SelectionBox = null;
        _status = ability.Name+AbilityTargetPrompt(ability);
    }

    /// <summary>A target the power cannot take. In the original's own way the click ends the aiming (Rings.exe 0x4b32bf); with the left-click style the power waits for another.</summary>
    private void Unfit(string why) { if (_settings.LeftClickStyle) _status = why; else { CancelTargeting(); Notify(why); } }

    private void TargetAbility(Vector2 point)
    {
        if (_world == null || !LivingFriendly(_pendingAbilityCaster)) { CancelTargeting(); return; }
        var caster = _world.Units[_pendingAbilityCaster]; var ability = caster.Ability(_pendingAbilitySlot);
        if (ability?.BuildingTarget == true)
        {
            if (CaptureSiteAt(point) is not { } site || !_world.ValidCaptureTarget(caster,ability,site))
            { Unfit(ability.Name+AbilityTargetPrompt(ability)); return; }
            _world.EnqueueAbility(PlayerTeam,[caster.Id],ability.Slot,site); _orders.Cancel();
            _status = ability.Name+(_paused ? " queued (paused)" : ""); return;
        }
        if (ability?.GroundTarget == true)
        {
            if (AbilityGroundAt(point) is not { } ground || !_world.ValidGroundAbilityTarget(caster,ability,ground.Node))
            { Unfit(ability.Name+": choose a reachable point on the battlefield"); return; }
            if (caster.AbilityReadyAt[ability.Slot] > _world.Tick || caster.Casting) { CancelTargeting(); return; }
            _world.EnqueueGroundAbility(PlayerTeam,caster.Id,ability.Slot,ground.Node,(int)(ground.Position.X*1000),(int)(ground.Position.Z*1000));
            _orders.Cancel(); if (_abilityAreaPreview != null) _abilityAreaPreview.Visible = false;
            _status = ability.Name+(_paused ? " queued (paused)" : ""); return;
        }
        if (ability?.Kind == AbilityKind.BloodMark && AimedUnit(point) == null)
        {
            // The post half of Blood Mark: one of the caster's own War Posts, cast as a ground order at the post.
            if (BloodPostAt(point,caster) is not { } post) { Unfit(ability.Name+AbilityTargetPrompt(ability)); return; }
            if (caster.AbilityReadyAt[ability.Slot] > _world.Tick || caster.Casting) { CancelTargeting(); return; }
            var nav = _world.Navigation.ForBody(caster.Definition.BodyRadiusMm,caster.Definition.BodyHeightMm);
            int stand = nav.Nearest(_world.Navigation.Cell(post.X,post.Z),connectedTo: caster.Node);
            if (stand < 0) { _status = ability.Name+": the War Post cannot be reached"; return; }
            _world.EnqueueGroundAbility(PlayerTeam,caster.Id,ability.Slot,stand,post.X,post.Z); _orders.Cancel();
            _status = ability.Name+(_paused ? " queued (paused)" : ""); return;
        }
        var target = AimedUnit(point);
        if (ability == null || target == null || !_world.ValidAbilityTarget(caster,ability,target))
        { Unfit(ability?.Name+(ability == null ? "" : AbilityTargetPrompt(ability))); return; }
        if (caster.AbilityReadyAt[ability.Slot] > _world.Tick || caster.Casting && !(ability.Kind == AbilityKind.HealingHerbs && caster.RedirectableHerbs)) { CancelTargeting(); return; }
        if (!_world.Navigation.ForBody(caster.Definition.BodyRadiusMm,caster.Definition.BodyHeightMm).IsConnected(caster.Node,target.Node))
        { _status = ability.Name+": target cannot be reached"; return; }
        _world.EnqueueAbility(PlayerTeam,[caster.Id],ability.Slot,target.Id); _orders.Cancel();
        ReserveHerbsTargeting(-1);
        _status = ability.Name+(_paused ? " queued (paused)" : "");
    }

    private void PlayAbilitySound(int[]? events,int index,Vector3 position)
    {
        if (events == null || events.Length == 0) return;
        var sounds = _abilitySounds.Where(s => events.Contains(s.EventId)).ToArray();
        if (sounds.Length == 0 || _impactPlayers.Count == 0) return;
        var player = _impactPlayers[_impactCursor++%_impactPlayers.Count]; var sound = sounds[index%sounds.Length];
        player.Stream = sound.Stream; player.VolumeDb = sound.VolumeDb;
        player.Position = position; player.StreamPaused = _paused; player.Play();
    }

    private void PresentAbilityEvents()
    {
        PresentGlobalPowerEvents();
        PresentHeroSkillEvents();
        PresentElvenEvents();
        PresentNatureEvents(); PresentSpellEvents();
        foreach (var toggle in _world!.AbilityEvents.Where(e => e.Kind is AbilityEventKind.RingOn or AbilityEventKind.RingOff))
            if (_world.Units[toggle.Unit].Ability(toggle.Slot)?.SoundEvents is [int on,int off])
                PlayAbilitySound([toggle.Kind == AbilityEventKind.RingOn ? on : off],0,UnitPosition(_world.Units[toggle.Unit]));
        foreach (var camouflage in _world.AbilityEvents.Where(e => e.Kind == AbilityEventKind.CamouflageOn))
            PlayAbilitySound(_world.Units[camouflage.Unit].Ability(camouflage.Slot)?.SoundEvents,0,UnitPosition(_world.Units[camouflage.Unit]));
        foreach (var effect in _world.AbilityEvents.Where(e => e.Kind == AbilityEventKind.Heal))
        {
            var target = _world.Units[effect.Target];
            if (_world.Units[effect.Unit].Ability(effect.Slot)?.Kind == AbilityKind.Heal && PlaySpellEffect(171,effect.Target,UnitPosition(target))) { }
            else if (_healingLayers.Length > 0)
            {
                var visual = new HealingEffect(effect.Target,effect.Tick/(double)SimWorld.TicksPerSecond,_healingDuration,_healingLayers);
                AddChild(visual.Root); _healingEffects.Add(visual);
            }
            PlayAbilitySound(_world.Units[effect.Unit].Ability(effect.Slot)?.SoundEvents,effect.Unit,UnitPosition(target));
        }
        foreach (var ward in _world.AbilityEvents.Where(e => e.Kind == AbilityEventKind.Ward))
        {
            var caster = _world.Units[ward.Unit];
            PlayAbilitySound(caster.Ability(ward.Slot)?.SoundEvents,ward.Unit,UnitPosition(caster));
        }
    }

    private void PresentHealingEffects()
    {
        if (_world == null) return;
        double fraction = Held ? 1 : Engine.GetPhysicsInterpolationFraction();
        _healingTime = Math.Max(_healingTime,(_world.Tick-1+fraction)/SimWorld.TicksPerSecond);
        foreach (var effect in _healingEffects.ToArray())
        {
            var target = _world.Units[effect.Target];
            if (target.Health <= 0 || !effect.Draw(_healingTime,_views[target.Id].Root.Position,target.Definition.BodyHeightMm/1000f))
            { effect.Free(); _healingEffects.Remove(effect); }
        }
    }

    private void SeekAbility(SimUnit unit,UnitView view,double fraction)
    {
        if (!unit.Casting || view.Player == null || unit.Ability(unit.AbilitySlot) is not { } ability) return;
        double elapsed = Math.Clamp(_world!.Tick-1-unit.CastStartTick+fraction,0,ability.CastTicks);
        view.Player.Seek(elapsed/ability.CastTicks*view.Player.CurrentAnimationLength,true);
        view.Appearance?.Apply(ability.CastClip,elapsed/ability.CastTicks);
    }
}
