using Godot;
using Reforged.Presentation;
using Reforged.Simulation;

/// <summary>The worker's buildings. Mac fork: as in the original there is no menu to open – with a worker chosen, his portrait and every
/// building he may raise stand in the middle of the console, each in its own place (what a mission keeps from him leaves a gap), and his
/// orders stay on the right. A builder of one thing alone (the Slavemaster) has it among his orders.</summary>
public partial class CommandPanel
{
    public event Action<string?>? ConstructionChosen;
    private const int BuildSlots = 14,BuildColumns = 7;
    private readonly Button[] _constructionButtons = new Button[BuildSlots];
    private readonly Label[] _constructionKeys = new Label[BuildSlots];
    private Button _cancelConstructionButton = null!,_builderPortrait = null!;
    private ColorRect _builderHealthBack = null!,_builderHealth = null!; private Label _builderCount = null!;
    private string[] _constructionNames = [];
    private readonly Dictionary<ResourceKind,int> _resourceSlots = [];
    /// <summary>Set by the owner before each refresh: the chosen are builders alone, so their buildings take the middle of the console.</summary>
    public bool BuildPanel { get; set; }
    public Button ConstructionButton(string building) => _constructionButtons[Array.IndexOf(_constructionNames,building)];
    public bool ConstructionShown(string building) => Array.IndexOf(_constructionNames,building) is int slot && slot >= 0 && _constructionButtons[slot].Visible;
    public Button ConstructionButton(ResourceKind kind) => _constructionButtons[_resourceSlots[kind]];
    public Button CancelConstructionButton => _cancelConstructionButton;

    /// <summary>The original's keys for the buildings (its Hotkeys table).</summary>
    private static readonly Dictionary<string,char> BuildKeys = new() {
        ["BUILDING_G_TOWN_CENTER_LEVEL_1"] = 'R',["BUILDING_G_FOOD_STRUCTURE"] = 'M',["BUILDING_G_BLACKSMITH"] = 'F',["BUILDING_G_TOWER"] = 'T',["BUILDING_G_WORKER_STRUCTURE"] = 'C',
        ["BUILDING_G_GONDORIAN_BARRACKS"] = 'B',["BUILDING_G_DWARF_BARRACKS"] = 'D',["BUILDING_G_SKILLS_STRUCTURE"] = 'J',["BUILDING_G_RANGER_BARRACKS"] = 'P',["BUILDING_G_ARMORY"] = 'O',
        ["BUILDING_G_STABLES"] = 'N',["BUILDING_G_ELF_BARRACKS"] = 'E',["BUILDING_G_HOSPITAL"] = 'L',
        ["BUILDING_E_TOWN_CENTER_LEVEL_1"] = 'F',["BUILDING_E_WORKER_STRUCTURE"] = 'E',["BUILDING_E_FOOD_STRUCTURE"] = 'U',["BUILDING_E_ORC_BARRACKS"] = 'O',["BUILDING_E_BLACKSMITH"] = 'M',
        ["BUILDING_E_STABLES"] = 'B',["BUILDING_E_HARADRIM_BARRACKS"] = 'L',["BUILDING_E_TOWER"] = 'T',["BUILDING_E_ARMORY"] = 'A',["BUILDING_E_BEAST_UPGRADES_STRUCTURE"] = 'P',
        ["BUILDING_E_HOSPITAL"] = 'V',["BUILDING_E_TROLL_BARRACKS"] = 'D' };
    private static string BuildKey(string building,int slot,bool panel) => panel ? BuildKeys.TryGetValue(building,out char key) ? key.ToString() : "" : GridKeys[slot].ToString();
    /// <summary>The building a letter raises for the workers now chosen.</summary>
    public string? BuildingOfKey(char letter)
    {
        for (int slot = 0; slot < _constructionNames.Length && slot < BuildSlots; slot++) if (_constructionButtons[slot].Visible && _constructionKeys[slot].Text == letter.ToString()) return _constructionNames[slot];
        return null;
    }

    private Button ActionButton(int slot,string text = "")
    {
        var button = new Button { Position = new(788+slot%4*56,34+slot/4*56),Size = new(54,54),FocusMode = FocusModeEnum.None,
            ExpandIcon = true,Visible = false,Text = text };
        if (text != "") button.AddThemeFontSizeOverride("font_size",12);
        Skin(button); AddHotkey(button,GridKeys[slot].ToString()); _content.AddChild(button); return button;
    }

    private static Vector2 BuildSpot(int column,int row) => new(264+column*62.6f,60+row*70);

    private void CreateConstructionButtons()
    {
        for (int index = 0; index < BuildSlots; index++)
        {
            int slot = index; var button = new Button { Size = new(54,54),FocusMode = FocusModeEnum.None,ExpandIcon = true,Visible = false,ToggleMode = true };
            Skin(button); button.AddThemeColorOverride("icon_disabled_color",new Color(.9f,.9f,.9f,.5f)); AddHotkey(button,""); _constructionKeys[index] = button.GetChildren().OfType<Label>().Last(); _content.AddChild(button);
            button.Pressed += () => ConstructionChosen?.Invoke(_constructionNames[slot]); _constructionButtons[index] = button;
        }
        _builderPortrait = new Button { Position = BuildSpot(0,0),Size = new(54,54),ExpandIcon = true,FocusMode = FocusModeEnum.None,Visible = false }; Skin(_builderPortrait); WirePortrait(_builderPortrait,() => _detailUnit); _content.AddChild(_builderPortrait);
        _builderPortrait.AddChild(_builderHealthBack = new ColorRect { Position = new(0,55),Size = new(54,4),Color = new Color("282418"),MouseFilter = MouseFilterEnum.Ignore });
        _builderPortrait.AddChild(_builderHealth = new ColorRect { Position = new(0,55),Size = new(54,4),MouseFilter = MouseFilterEnum.Ignore });
        _builderPortrait.AddChild(_builderCount = Text("",new(20,34),new(31,18),14)); _builderCount.HorizontalAlignment = HorizontalAlignment.Right; _builderCount.AddThemeColorOverride("font_outline_color",Colors.Black); _builderCount.AddThemeConstantOverride("outline_size",4);
        _cancelConstructionButton = ActionButton(BackSlot,GameText.T("button.cancel"));
        _cancelConstructionButton.TooltipText = HudTip.Keyed(GameText.T("cmd.cancel_construction"),GridKeys[BackSlot].ToString());
        _cancelConstructionButton.Pressed += () => ConstructionChosen?.Invoke(null);
    }

    /// <summary>The single owner of the building buttons, the builder's portrait and the foundation's Cancel; each is assigned once per frame.</summary>
    public void RefreshConstruction(SimWorld world,IReadOnlyList<SimUnit> units,bool targeting,string? pending,(string Building,string Portrait)[] choices,StructureDetails? structure)
    {
        _constructionNames = choices.Select(c => c.Building).ToArray();
        bool workers = world.ConstructionRules.Count > 0 && units.Any(u => u.Team == PlayerTeam && world.IsBuilder(u)) && units.All(u => u.Team == PlayerTeam && world.IsBuilder(u));
        _builderPortrait.Visible = BuildPanel;
        if (BuildPanel && units.Count > 0)
        {
            var one = units[0]; _detailUnit = one.Id; _builderPortrait.Icon = _art.GetValueOrDefault(PortraitName(one.Definition.Name)); _builderPortrait.TooltipText = _portraits.TryGetValue(one.Id,out var card) ? card.Button.TooltipText : "";
            _builderCount.Text = units.Count > 1 ? "×"+units.Count : ""; long health = units.Sum(u => u.HealthMilli),most = units.Sum(u => u.MaxHealth*1000L);
            _builderHealth.Size = new(54*Math.Clamp(health/(float)Math.Max(1,most),0,1),4); _builderHealth.Color = new Color(HealthTints.Hex(HealthTints.Of(health,most)));
        }
        bool cancel = structure is { UnderConstruction: true } && structure.Team == PlayerTeam;
        _cancelConstructionButton.Visible = cancel; _cancelConstructionButton.Disabled = !cancel;
        for (int index = 0; index < _constructionButtons.Length; index++)
        {
            var button = _constructionButtons[index];
            button.Visible = workers && index < choices.Length && !world.NeverHere(PlayerTeam,choices[index].Building,world.BuildingRules.GetValueOrDefault(choices[index].Building)?.Prerequisites);
            if (!button.Visible) continue;
            string key = BuildKey(choices[index].Building,index,BuildPanel); if (_constructionKeys[index].Text != key) _constructionKeys[index].Text = key;
            button.Position = BuildPanel ? BuildSpot(1+index%BuildColumns,index/BuildColumns) : new(788+index%4*56,34+index/4*56);
            button.SetPressedNoSignal(targeting && pending == choices[index].Building);
            var (building,portrait) = choices[index];
            button.Icon = _art.GetValueOrDefault(portrait);
            var resource = world.FactionConstructionRules.Values.Concat(world.ConstructionRules.Values).FirstOrDefault(r => r.Name == building);
            if (resource?.Kind is { } kind)
            {
                _resourceSlots[kind] = index; var bank = world.Economies[PlayerTeam];
                button.Disabled = bank.FoodMilli < resource.FoodCost*1000L || bank.OreMilli < resource.OreCost*1000L;
                // Build-184: the building's own name, cost cells and description, as the original's tooltips (campaign-012).
                // Build-186: the time reads "Время:" as every other tooltip's.
                button.TooltipText = HudTip.Make(HudTip.Keyed(resource.DisplayName,key),HudTip.Costs(resource.FoodCost,resource.OreCost),
                    Seconds("tip.time",resource.DurationTicks),GameText.T(kind == ResourceKind.Food ? "tip.on_food_well" : "tip.on_ore_pile"),
                    GameText.Record(resource.Name,"description"));
                continue;
            }
            var rules = world.BuildingRules[building];
            button.Disabled = !world.CanStartBuilding(PlayerTeam,building,out string reason);
            button.TooltipText = HudTip.Make(HudTip.Keyed(rules.DisplayName,key),HudTip.Costs(rules.FoodCost,rules.OreCost),
                Seconds("tip.time",rules.DurationTicks),
                world.PopulationProvided.GetValueOrDefault(building) is > 0 and var population ? GameText.Labeled("resource.population","+"+population) : null,
                GameText.Record(building,"description"),button.Disabled ? reason : null);
        }
    }
}
