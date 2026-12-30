using Godot;
using Reforged.Simulation;

/// <summary>--mouse-proof (with --mission-smoke, --right-click): real clicks take up and give up powers in the original's way; pictures of a recharge follow, and of the ground a fallen post gives back.</summary>
public partial class Main
{
    private int _mouseStep = -1,_mouseAt; private int _mouseHero = -1,_mousePost = -1; private double _mouseFell = -1; private float _mouseSaid = 9;
    private void MouseStep()
    {
        if (!OS.GetCmdlineUserArgs().Contains("--mouse-proof") || _mission is not { Cinematic: false } || _world!.Tick < 1000) return; var world = _world; _speed = 1; int at = _mouseAt++;
        void Click(MouseButton button,Vector2 where) { foreach (bool down in new[] { true,false }) GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = button,Pressed = down,Position = where,GlobalPosition = where },true); }
        void Escape() => GetViewport().PushInput(new InputEventKey { Keycode = Key.Escape,PhysicalKeycode = Key.Escape,Pressed = true },true);
        void Say(string what,bool good) => GD.Print($"MOUSE {(good ? "ok" : "FAILED")} {what} (pending {_orders.Pending}, chosen {_selected.Count}, page {_commands.GlobalAbilitiesOpen})");
        var hero = _mouseHero >= 0 ? world.Units[_mouseHero] : null; var field = GetViewport().GetVisibleRect().Size*new Vector2(.5f,.3f); if (world.Economies.TryGetValue(0,out var bank)) bank.Fate = 11;
        if (at == 0) { var made = world.MissionSpawnForProof(0,"UNIT_G_HERO_GANDALF",world.ActiveUnits.First(u => u.Team == 0 && u.Present).X,world.ActiveUnits.First(u => u.Team == 0 && u.Present).Z)!; _mouseHero = made.Id; return; }
        if (at == 5) for (int s = 0; s < 4; s++) if (hero!.Ability(s) is { Purchasable: true }) world.EnqueueAbilityPurchase(0,hero.Id,s);
        if (at < 30) { _selected.Clear(); _selectedStructure = null; _selected.Add(_mouseHero); _focus = UnitPosition(hero!); UpdateCamera(); return; }
        int slot = Enumerable.Range(0,4).FirstOrDefault(s => hero!.Ability(s) is { Passive: false,GroundTarget: true } a && hero.AbilityPurchased(a),-1);
        if (at == 30) { GD.Print($"MOUSE hero {hero!.Definition.Name} {string.Join(", ",hero.Definition.Abilities!.Select(a => a.Slot+":"+a.Name+(a.GroundTarget ? "*" : "")+a.RechargeTicks/20+"s"))} slot {slot}"); }
        if (at == 32) { ChooseAbility(slot); Say("the button takes the power up",_orders.Pending == OrderKind.UseAbility); ChooseAbility(slot); Say("the same button gives it up",_orders.Pending == null); }
        if (at == 34) { ChooseAbility(slot); Click(MouseButton.Left,field); Say("the left button gives it up and keeps the hero",_orders.Pending == null && _selected.Contains(_mouseHero)); ChooseAbility(slot); Escape(); Say("Esc gives it up",_orders.Pending == null && _selected.Contains(_mouseHero)); }
        if (at == 36) { ChooseAbility(slot); Click(MouseButton.Right,field); Say("the right button casts",_orders.Pending == null && world.Commands.Any(c => c.Kind == OrderKind.UseAbility && c.Tick >= world.Tick-1)); }
        if (at is 60 or 120 or 200) GD.Print($"MOUSE recharge left {hero!.AbilityReadyAt[slot]-world.Tick} of {hero.Ability(slot)!.RechargeTicks}");
        if (at is 61 or 121 or 201) Picture($"{ProofFolder.Path}/mp/sweep-{at}.png");
        if (at == 204) { _commands.OpenGlobalAbilities(); ChooseGlobalPower(0); Say("a power of fate is taken up",_pendingGlobalPower == 0); ChooseGlobalPower(0); Say("the same button gives it up and stays on the page",_orders.Pending == null && _commands.GlobalAbilitiesOpen); }
        if (at == 206) { ChooseGlobalPower(0); Click(MouseButton.Left,field); Say("the left button gives it up and closes the page",_orders.Pending == null && !_commands.GlobalAbilitiesOpen); }
        if (at == 208) { _commands.OpenGlobalAbilities(); int power = Enumerable.Range(0,5).First(i => world.CanUseGlobalPower(0,i,out _) && world.GlobalPower(i,0)!.Kind != GlobalPowerKind.HeroicLegacy); ChooseGlobalPower(power); Click(MouseButton.Right,field); Say("the right button casts a power of fate",_orders.Pending == null && world.Commands.Any(c => c.Kind == OrderKind.UseGlobalPower)); }
        if (at == 330) _commands.OpenGlobalAbilities(); if (at == 333) Picture(ProofFolder.Path+"/mp/fate.png");
        if (at == 336) { _commands.CloseGlobalAbilities(); var set = _settings.Copy(); set.LeftClickStyle = true; UseSettings(set); _orders.Begin(OrderKind.Move); Click(MouseButton.Right,field); Say("left-click style: the right button gives it up",_orders.Pending == null); _orders.Begin(OrderKind.Move); Click(MouseButton.Left,field); Say("left-click style: the left button orders",_orders.Pending == null); }
        if (at == 338) { _gameMenu.Open(_commands.Art,_settings,_commands.ScalePercent,true); _gameMenu.ShowSettings(); _gameMenu.ShowTab(1); } if (at == 341) Picture(ProofFolder.Path+"/mp/settings.png"); if (at == 343) { _gameMenu.Close(); SetPaused(false); }
        if (at < 346) return; _hideHud = true; _hud.Visible = false;
        if (_mousePost < 0) { var post = world.ConstructionSites.Values.Where(s => s.Building == "BUILDING_E_TERRITORY_MARKER" && s.Health > 0).OrderBy(s => s.Id).First(); _mousePost = post.Id; var (px,pz) = world.SitePosition(post); _focus = PositionOf(px,pz); UpdateCamera(); return; }
        if (at == 356) { world.MissionBuildingHealth(world.ConstructionSites.Values.First(s => s.Id == _mousePost),0); _mouseFell = world.Tick; }
        if (_mouseFell >= 0) { int since = world.Tick-(int)_mouseFell; float strength = _blights.Values.Where(b => !double.IsNaN(b.Died)).Select(b => b.Strength).DefaultIfEmpty(0).First(); if (since%10 == 0 && since != (int)_mouseSaid) { _mouseSaid = since; GD.Print($"MOUSE ground {since/20.0:0.0}s strength {strength:0.00}"); if (since%20 == 0) Picture($"{ProofFolder.Path}/mp/ground-{since/20}.png"); } if (since > 170) GetTree().Quit(); }
        else if (at == 353) Picture(ProofFolder.Path+"/mp/ground-before.png");
    }
}
