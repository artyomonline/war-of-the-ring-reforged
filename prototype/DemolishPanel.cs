using Godot;
using Reforged.Presentation;
using Reforged.Simulation;

/// <summary>Mac fork: the original's Demolish, in the last place of every building's grid, and its question with the yes and the no (Rings.exe 0x4a14fb, 0x49b6bc).</summary>
public partial class CommandPanel
{
    public event Action? DemolishChosen;
    private Button _demolishButton = null!; private Control _demolishAsk = null!; private Label _demolishWords = null!; private TextureButton _demolishYes = null!,_demolishNo = null!; private int _demolishOf = -1; private bool? _demolishEvil;
    public Button DemolishButton => _demolishButton;
    public bool DemolishAsked => _demolishOf >= 0;

    private readonly RechargeSweep _catapultSweep = new(); private Texture2D? _catapultDark;
    public event Action? CatapultChosen; private Button _catapultButton = null!; public Button CatapultButton => _catapultButton;
    /// <summary>Launch Catapult, dark until the stone is on the arm (Rings.exe 0x524e61, action 8).</summary>
    public void RefreshCatapult(SimWorld world,ConstructionSite? site)
    {
        bool own = site is { Building: SimWorld.CatapultName,Complete: true,Health: > 0 } && site.Team == PlayerTeam; _catapultButton.Visible = own; if (!own) return;
        _catapultButton.Icon ??= InstallArt.Region("Console/Place of Power Abilities/Place_of_Power_Catapult_Fire_Bordered"); _catapultButton.Disabled = !world.MissionCatapultReady(site!.Id,PlayerTeam,out _);
        // While it is loaded the picture is uncovered clockwise, as a hero's power is.
        int left = world.MissionReload.GetValueOrDefault(site.Id)-world.Tick; _catapultButton.RemoveThemeColorOverride("icon_disabled_color");
        bool loads = _catapultSweep.Show(left > 0 ? _catapultDark ??= InstallArt.Region("Console/Place of Power Abilities/Place_of_Power_Catapult_Fire_Dark") : null,1-left/(float)SimWorld.CatapultReloadTicks);
        _catapultButton.AddThemeColorOverride("icon_disabled_color",loads ? Colors.White : new Color(.35f,.35f,.35f));
        if (_catapultButton.TooltipText.Length == 0) _catapultButton.TooltipText = HudTip.Make(HudTip.Keyed(GameText.TryRef("ACTION_PANEL_BUILDINGS_CATAPULT_FIRE") ?? "Launch Catapult",GridKeys[0].ToString()),null,GameText.TryRef("ACTION_PANEL_BUILDINGS_CATAPULT_FIRE_DESCRIPTION") ?? "");
    }

    private void CreateDemolishControls()
    {
        _catapultButton = ActionButton(0); _catapultSweep.Position = new(2,2); _catapultSweep.Size = _catapultButton.Size-new Vector2(4,4); _catapultButton.AddChild(_catapultSweep); _catapultButton.AddThemeColorOverride("icon_disabled_color",new Color(.35f,.35f,.35f)); _catapultButton.Pressed += () => CatapultChosen?.Invoke();
        _demolishButton = ActionButton(BackSlot); _demolishButton.Pressed += () => DemolishChosen?.Invoke();
        _demolishAsk = new Control { Position = new(480,118),Size = new(290,90),Visible = false,MouseFilter = MouseFilterEnum.Ignore }; _content.AddChild(_demolishAsk);
        _demolishWords = new Label { Size = new(290,30),HorizontalAlignment = HorizontalAlignment.Center,VerticalAlignment = VerticalAlignment.Center,MouseFilter = MouseFilterEnum.Ignore }; _demolishAsk.AddChild(_demolishWords);
        TextureButton Key(float x,Action act) { var key = new TextureButton { Position = new(x,36),Size = new(42,42),IgnoreTextureSize = true,StretchMode = TextureButton.StretchModeEnum.Scale,FocusMode = FocusModeEnum.None }; key.Pressed += act; _demolishAsk.AddChild(key); return key; }
        _demolishNo = Key(94,() => _demolishOf = -1); _demolishYes = Key(154,() => DemolishChosen?.Invoke());
    }

    /// <summary>The first call asks, the second, over the question, is the answer yes. True when the building is to come down.</summary>
    public bool AskDemolish(int site) { if (_demolishOf == site) { _demolishOf = -1; return true; } _demolishOf = site; return false; }
    public bool ForgetDemolish() { bool asked = _demolishOf >= 0; _demolishOf = -1; return asked; }

    /// <summary>After every other part of the building's panel: while the question stands, nothing else can be pressed.</summary>
    public void RefreshDemolish(SimWorld world,ConstructionSite? site)
    {
        bool may = site is { Complete: true } && world.CanDemolish(PlayerTeam,site.Id); if (!may || _demolishOf >= 0 && _demolishOf != site!.Id) _demolishOf = -1;
        bool evil = world.FactionOf(PlayerTeam) == SimWorld.Evil; string side = evil ? "e" : "g";
        if (may && _demolishEvil != evil)
        {
            _demolishEvil = evil; _demolishButton.Icon = _art.GetValueOrDefault("console_g_action_demolish"); string art = $"Console/Main/{(evil ? "Evil" : "Good")}/console_{side}_";
            _demolishYes.TextureNormal = InstallArt.Region(art+"yesbutton"); _demolishYes.TextureHover = _demolishYes.TexturePressed = InstallArt.Region(art+"yesbutton_highlighted"); _demolishNo.TextureNormal = InstallArt.Region(art+"nobutton"); _demolishNo.TextureHover = _demolishNo.TexturePressed = InstallArt.Region(art+"nobutton_highlighted");
            string? Said(string id) => GameText.TryRef(id); _demolishWords.Text = Said("ACTION_PANEL_BUILDINGS_DEMOLISH_CONFIRMATION") ?? "Demolish?"; _demolishNo.TooltipText = Said("ACTION_PANEL_BUILDINGS_DEMOLISH_CANCEL") ?? "Cancel"; _demolishYes.TooltipText = Said("ACTION_PANEL_BUILDINGS_DEMOLISH") ?? "Demolish";
            _demolishButton.TooltipText = HudTip.Make(HudTip.Keyed(Said("ACTION_PANEL_BUILDINGS_DEMOLISH") ?? "Demolish",GridKeys[BackSlot].ToString()),null,Said("ACTION_PANEL_BUILDINGS_DEMOLISH_DESCRIPTION") ?? "");
            _demolishWords.AddThemeFontSizeOverride("font_size",20); if (FrontEndArt.Shared.Immortal(20) is { } font) _demolishWords.AddThemeFontOverride("font",font);
        }
        bool asked = _demolishOf >= 0; _demolishAsk.Visible = asked; _demolishButton.Visible = may && !asked;
        _demolishButton.Disabled = false; if (!asked) return;
        foreach (var button in _trainButtons.Append(_catapultButton).Concat(_researchButtons).Append(_upgradeButton).Append(_cancelConstructionButton)) button.Visible = false; _training.Visible = _structureStats.Visible = false;
    }
}
