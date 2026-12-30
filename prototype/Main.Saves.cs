using Godot;
using System.Text.Json;
using Reforged.Presentation;
using Reforged.Simulation;

/// <summary>One saved match: the setup it started from and every order given so far. The simulation is deterministic, so
/// playing the orders again on the same map gives the same match; the digest proves it. A save is a few kilobytes, and
/// belongs to the build that wrote it: a build that changes how units move or fight plays the orders differently.</summary>
public sealed record MatchSave(int Format,int Revision,SkirmishSetup Setup,int Tick,string Digest,SimCommand[] Commands,
    SimObstacleCommand[] Obstacles,float FocusX,float FocusZ,DateTime SavedAt,string? Title = null)
{
    /// <summary>Raise it whenever a change alters how a match plays out.</summary>
    public const int CurrentRevision = 15;
    public const string Autosave = "autosave";

    public static string Folder => ProjectSettings.GlobalizePath("user://saves");
    public bool Compatible => Format == 1 && Revision == CurrentRevision;
    public string Clock => $"{Tick/SimWorld.TicksPerSecond/60}:{Tick/SimWorld.TicksPerSecond%60:00}";

    public void Write(string name)
    {
        Directory.CreateDirectory(Folder);
        string path = Path.Combine(Folder,name+".json"),part = path+".part";
        File.WriteAllText(part,JsonSerializer.Serialize(this)); File.Move(part,path,true);
    }

    public static void Delete(string name) => File.Delete(Path.Combine(Folder,name+".json"));

    public static MatchSave Read(string path) => JsonSerializer.Deserialize<MatchSave>(File.ReadAllText(path)) ?? throw new InvalidDataException("Empty save");

    /// <summary>Every readable save, newest first.</summary>
    public static List<(string Name,MatchSave Save)> All()
    {
        var found = new List<(string,MatchSave)>();
        if (!Directory.Exists(Folder)) return found;
        foreach (string path in Directory.GetFiles(Folder,"*.json"))
            try { found.Add((Path.GetFileNameWithoutExtension(path),Read(path))); }
            catch (Exception error) when (error is IOException or JsonException or InvalidDataException or UnauthorizedAccessException) { GD.PushWarning($"Save not readable: {path}: {error.Message}"); }
        return [.. found.OrderByDescending(s => s.Item2.SavedAt)];
    }
}

/// <summary>Saving and loading a skirmish: Save and Load in the game menu, F5 for a quick save, an autosave every two
/// minutes and on leaving, and Load on the main menu.</summary>
public partial class Main
{
    private const int AutosaveTicks = 2*60*SimWorld.TicksPerSecond;
    /// <summary>The save the next reload resumes.</summary>
    private static MatchSave? _resume;
    private int _nextAutosave = AutosaveTicks;

    private bool CanSave => !NetMatch && _world is { MatchOver: false } && _skirmish && !_sandboxMap && !_observing && !_loadFailed && !_loading && (_mission is null || _mission is { SaveAllowed: true,Ended: false });

    private MatchSave MakeSave()
    {
        var world = _world!;
        var setup = _chosenSetup ?? new SkirmishSetup(_cache,"",_observing ? -1 : _humanTeam,_bots,[.. _closedTeams],_speed,_matchSeed,_factions,FogOfWar: _fogOfWar);
        return new(1,MatchSave.CurrentRevision,setup,world.Tick,world.StateDigest(),[.. world.Commands],[.. world.ObstacleCommands],_focus.X,_focus.Z,DateTime.Now);
    }

    private string DefaultSaveTitle => $"{(_chosenSetup?.Map is { Length: > 0 } map ? map : "Skirmish")} {_world!.Tick/SimWorld.TicksPerSecond/60}:{_world.Tick/SimWorld.TicksPerSecond%60:00}";

    private bool SaveMatch(string name,string? title = null)
    {
        if (!CanSave) return false;
        try { (MakeSave() with { Title = title }).Write(name); return true; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { GD.PushWarning("Save failed: "+error.Message); Notify("Could not save: "+error.Message); return false; }
    }

    private bool SaveAs(string title)
    {
        if (!SaveMatch($"save-{DateTime.Now:yyyyMMdd-HHmmss-fff}",title)) return false;
        Notify("Game saved: "+title); _status = "Game saved"; return true;
    }

    private void QuickSave() { if (CanSave) SaveAs(DefaultSaveTitle); }

    private SaveNamePanel? _saveNamePanel;
    /// <summary>Asks for the save's name, with a ready one selected so typing replaces it and Enter keeps it.</summary>
    private void ShowSaveName(Node parent)
    {
        if (!CanSave || _saveNamePanel != null) return;
        var panel = _saveNamePanel = new SaveNamePanel { Suggested = DefaultSaveTitle }; parent.AddChild(panel); _audio.HookControls(panel);
        void Close() { panel.QueueFree(); _saveNamePanel = null; }
        panel.Closed += Close;
        panel.Named += title => { Close(); if (SaveAs(title)) CloseGameMenu(); };
    }

    private void Autosave()
    {
        if (AutomatedRun || _world!.Tick < _nextAutosave) return;
        _nextAutosave = _world.Tick+AutosaveTicks; SaveMatch(MatchSave.Autosave);
    }

    private void SaveOnLeaving() { if (!AutomatedRun && _world is { Tick: > 600 }) SaveMatch(MatchSave.Autosave); }

    private void LoadMatch(MatchSave save)
    {
        _resume = save; _chosenSetup = _lastSetup = save.Setup; _chosenKind = SetupScreen.SetupKind.Skirmish; _nextScreen = null;
        ShowLoadingScreen(save.Setup.Map);
        _ = ReloadWithAudio();
    }

    /// <summary>Plays the save's orders again behind the loading screen, then puts the camera back.</summary>
    private async Task ResumeMatch(MatchSave save)
    {
        var world = _world!; int command = 0,obstacle = 0;
        if (_loadingScreen != null) _loadingScreen.Step = "Restoring the battle";
        while (world.Tick < save.Tick)
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            while (world.Tick < save.Tick && System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds < 120)
            {
                while (command < save.Commands.Length && save.Commands[command].Tick <= world.Tick) world.Commands.Add(save.Commands[command++]);
                while (obstacle < save.Obstacles.Length && save.Obstacles[obstacle].Tick <= world.Tick) world.ObstacleCommands.Add(save.Obstacles[obstacle++]);
                world.Step();
                RecordBuildingDestructions();
                while (_views.Count < world.Units.Count) AddUnitView(world.Units[_views.Count]);
                // The dead keep the moment they fell, so bodies long gone do not lie about again.
                if (world.Tick%20 == 0) foreach (var unit in world.Units) if (unit.Health <= 0 && _views[unit.Id].DeathTick < 0) _views[unit.Id].DeathTick = world.Tick;
            }
            if (_loadingScreen != null) _loadingScreen.Progress = (float)world.Tick/save.Tick;
            await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
        }
        // Orders given since the last step before saving.
        while (command < save.Commands.Length) world.Commands.Add(save.Commands[command++]);
        while (obstacle < save.Obstacles.Length) world.ObstacleCommands.Add(save.Obstacles[obstacle++]);
        bool same = world.StateDigest() == save.Digest;
        GD.Print($"RESUMED tick {world.Tick} orders {save.Commands.Length} same {same}");
        if (!same) { GD.PushWarning("The restored match differs from the saved one"); Notify("This save comes from another version: the battle may differ"); }
        _nextAutosave = world.Tick+AutosaveTicks;
        foreach (var unit in world.ActiveUnits)
            if (_views[unit.Id].DefinitionName != unit.Definition.Name || _views[unit.Id].Team != unit.Team) AddUnitView(unit);
        ResetWorldAudio();
        _focus.X = save.FocusX; _focus.Z = save.FocusZ; UpdateCamera();
        ApplySkirmishHud(_commands);
    }

    private SavesPanel? _savesPanel;
    private void ShowSaves(Node parent,Action? closed = null)
    {
        _savesPanel?.QueueFree();
        _savesPanel = new SavesPanel(); parent.AddChild(_savesPanel); _audio.HookControls(_savesPanel);
        _savesPanel.Chosen += save => { _savesPanel.QueueFree(); _savesPanel = null; LoadMatch(save); };
        _savesPanel.Closed += () => { _savesPanel.QueueFree(); _savesPanel = null; closed?.Invoke(); };
    }
}

/// <summary>The gold-edged box the save windows share: a title, then what the window adds, over a dimmed screen.</summary>
public abstract partial class SaveWindow : Control
{
    public event Action? Closed;
    private float _scale = 1;
    protected int S(float v) => Mathf.RoundToInt(v*_scale);
    protected void Close() => Closed?.Invoke();

    protected VBoxContainer Build(string heading)
    {
        MouseFilter = MouseFilterEnum.Stop; SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _scale = Math.Clamp(GetViewportRect().Size.Y/900f,.8f,2.5f);
        var shade = new ColorRect { Color = new Color(0,0,0,.6f),MouseFilter = MouseFilterEnum.Ignore }; AddChild(shade); shade.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var centre = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore }; AddChild(centre); centre.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel",new StyleBoxFlat { BgColor = new Color(.07f,.055f,.04f,.97f),BorderColor = new Color("d8b574"),
            BorderWidthLeft = 2,BorderWidthRight = 2,BorderWidthTop = 2,BorderWidthBottom = 2,
            ContentMarginLeft = S(28),ContentMarginRight = S(28),ContentMarginTop = S(20),ContentMarginBottom = S(20) });
        centre.AddChild(panel);
        var box = new VBoxContainer(); box.AddThemeConstantOverride("separation",S(12)); panel.AddChild(box);
        var title = new Label { Text = heading,HorizontalAlignment = HorizontalAlignment.Center };
        title.AddThemeFontSizeOverride("font_size",S(28)); title.AddThemeColorOverride("font_color",new Color("f2d27a"));
        if (FrontEndArt.Shared.Immortal(24) is { } font) title.AddThemeFontOverride("font",font);
        box.AddChild(title); return box;
    }

    protected Button Choice(string text,Action action,float width = 160)
    {
        var button = new Button { Text = text,FocusMode = FocusModeEnum.None,CustomMinimumSize = new(S(width),S(38)) };
        button.AddThemeFontSizeOverride("font_size",S(18)); button.Pressed += action; return button;
    }

    public override void _Input(InputEvent input)
    {
        if (input is not InputEventKey { Pressed: true,Echo: false,Keycode: Key.Escape }) return;
        GetViewport().SetInputAsHandled(); Close();
    }
}

/// <summary>The save's name before saving.</summary>
public partial class SaveNamePanel : SaveWindow
{
    public event Action<string>? Named;
    public string Suggested { get; init; } = "";
    public LineEdit Field { get; private set; } = null!;

    public override void _Ready()
    {
        Name = "SaveNamePanel"; var box = Build("Save Game");
        Field = new LineEdit { Text = Suggested,MaxLength = 60,CustomMinimumSize = new(S(480),S(44)),SelectAllOnFocus = true };
        Field.AddThemeFontSizeOverride("font_size",S(20)); box.AddChild(Field);
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center }; row.AddThemeConstantOverride("separation",S(16)); box.AddChild(row);
        row.AddChild(Choice("Save",Save)); row.AddChild(Choice(GameText.T("button.cancel"),Close));
        Field.TextSubmitted += _ => Save();
        Field.GrabFocus(); Field.SelectAll();
    }

    /// <summary>An emptied name falls back to the suggested one.</summary>
    private void Save() => Named?.Invoke(Field.Text.Trim() is { Length: > 0 } text ? text : Suggested);
}

/// <summary>The list of saved matches: a click loads one, Delete (pressed twice) removes it.</summary>
public partial class SavesPanel : SaveWindow
{
    public event Action<MatchSave>? Chosen;
    public readonly List<(string Name,Button Load,Button Delete)> Rows = [];
    private VBoxContainer _list = null!;
    private Button _deleteOld = null!;
    private bool _oldArmed;

    public override void _Ready()
    {
        Name = "SavesPanel"; var box = Build("Load Game");
        var scroll = new ScrollContainer { CustomMinimumSize = new(S(760),S(400)),HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled }; box.AddChild(scroll);
        _list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill }; scroll.AddChild(_list);
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center }; row.AddThemeConstantOverride("separation",S(16)); box.AddChild(row);
        row.AddChild(_deleteOld = Choice("",DeleteOld,300)); row.AddChild(Choice(GameText.T("button.cancel"),Close));
        Fill();
    }

    public Button DeleteOldButton => _deleteOld;

    private void Fill()
    {
        foreach (Node child in _list.GetChildren()) { _list.RemoveChild(child); child.QueueFree(); }
        Rows.Clear(); _oldArmed = false;
        var saves = MatchSave.All(); int old = saves.Count(s => !s.Save.Compatible);
        _deleteOld.Visible = old > 0; _deleteOld.Text = $"Delete old-version saves ({old})";
        if (saves.Count == 0) { var none = new Label { Text = "No saved games yet" }; none.AddThemeFontSizeOverride("font_size",S(18)); _list.AddChild(none); }
        foreach (var (name,save) in saves)
        {
            string map = save.Setup.Map.Length > 0 ? save.Setup.Map : "Skirmish";
            string title = name == MatchSave.Autosave ? $"Autosave: {map} {save.Clock}" : save.Title ?? $"{map} {save.Clock}";
            var line = new HBoxContainer(); line.AddThemeConstantOverride("separation",S(8)); _list.AddChild(line);
            var load = Choice($"{title}   ·   {save.SavedAt:d MMM HH:mm}"+(save.Compatible ? "" : "   (old version)"),() => Chosen?.Invoke(save));
            load.Alignment = HorizontalAlignment.Left; load.Disabled = !save.Compatible; load.SizeFlagsHorizontal = SizeFlags.ExpandFill; load.ClipText = true;
            Button delete = null!; bool armed = false;
            delete = Choice("Delete",() => { if (!armed) { armed = true; delete.Text = "Sure?"; delete.AddThemeColorOverride("font_color",new Color("e0705a")); return; } Remove(name); Fill(); },96);
            delete.MouseExited += () => { armed = false; delete.Text = "Delete"; delete.RemoveThemeColorOverride("font_color"); };
            line.AddChild(load); line.AddChild(delete); Rows.Add((name,load,delete));
        }
    }

    private void DeleteOld()
    {
        if (!_oldArmed) { _oldArmed = true; _deleteOld.Text = "Sure? Click again"; return; }
        foreach (var (name,save) in MatchSave.All()) if (!save.Compatible) Remove(name);
        Fill();
    }

    private static void Remove(string name)
    {
        try { MatchSave.Delete(name); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { GD.PushWarning("Save not deleted: "+error.Message); }
    }
}
