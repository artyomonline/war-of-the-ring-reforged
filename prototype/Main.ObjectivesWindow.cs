using Godot;
using Reforged.Simulation;

/// <summary>Mac fork: the original's objectives screen (Screens/InGame_Objectives.lsr): Tab opens it over the paused battle, with
/// the objectives, what was said, and the hints under its three buttons. It opens by itself when the first scene is over.</summary>
public partial class Main
{
    private Control? _objectivesWindow; private VBoxContainer _objectivesPage = null!; private Label _objectivesTitle = null!; private readonly TextureButton[] _objectiveTabs = new TextureButton[3];
    private int _objectivesTab; private bool _objectivesPaused,_objectivesShownOnce; private readonly List<(string Who,string What)> _spokenLines = [];
    private Label? _notice; private double _noticeLeft; private readonly Queue<string> _notices = []; private readonly Dictionary<int,bool> _objectiveSeen = [];
    private static readonly string[] ObjectiveArt = ["Objective","Dialogue","Hints"],ObjectiveTitles = ["Mission Objectives","Dialogue","Hints"];
    private bool ObjectivesOpen => _objectivesWindow is { Visible: true };

    private void ToggleObjectives()
    {
        if (ObjectivesOpen) { CloseObjectives(); return; }
        if (_mission is not { Ended: false } mission || MissionScene) return;
        if (_objectivesWindow == null) BuildObjectives();
        _objectivesWindow!.Visible = true; _objectivesPaused = !_paused; if (_objectivesPaused) SetPaused(true); ShowObjectivesPage(0); _audio.Effect(255);
    }
    private void CloseObjectives() { if (!ObjectivesOpen) return; _objectivesWindow!.Visible = false; if (_objectivesPaused && _paused) SetPaused(false); _objectivesPaused = false; }

    private void BuildObjectives()
    {
        string side = _world!.TeamFactions.GetValueOrDefault(PlayerTeam) == SimWorld.Evil ? "E" : "G",folder = "Console/Objectives Screen/"; float s = MissionScale(GetViewport().GetVisibleRect().Size);
        _objectivesWindow = new Control { MouseFilter = Control.MouseFilterEnum.Stop,Visible = false }; _missionLayer!.AddChild(_objectivesWindow); _objectivesWindow.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var shade = new ColorRect { Color = new(0,0,0,.35f),MouseFilter = Control.MouseFilterEnum.Ignore }; _objectivesWindow.AddChild(shade); shade.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        // The original's shares of a 4:3 screen, kept at that shape in the middle of a wide one.
        var frame = new AspectRatioContainer { Ratio = 1.5f,StretchMode = AspectRatioContainer.StretchModeEnum.Fit,MouseFilter = Control.MouseFilterEnum.Ignore }; _objectivesWindow.AddChild(frame); frame.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var page = new Control { MouseFilter = Control.MouseFilterEnum.Ignore }; frame.AddChild(page);
        if (InstallArt.Region(folder+"Objectives_BG_"+side) == null) InstallArt.Place(page,new ColorRect { Color = new Color("4a3c28") },.14f,.08f,.72f,.55f); else InstallArt.Picture(page,folder+"Objectives_BG_"+side,.0795f,-.0025f,.8391f,.6817f);
        _objectivesTitle = InstallArt.Words(page,Mathf.RoundToInt(24*s),new Color("f2d27a"),.2562f,.0915f,.4875f,.055f,HorizontalAlignment.Center);
        float[] rows = [.2168f,.3396f,.4624f];
        for (int i = 0; i < 3; i++) { int tab = i; _objectiveTabs[i] = InstallArt.Key(page,$"{folder}Objectives_{ObjectiveArt[i]}_Button_{side}",$"{folder}Objectives_{ObjectiveArt[i]}_Button_Highlighted_{side}",.1693f,rows[i],.0605f,.079f,() => ShowObjectivesPage(tab)); _objectiveTabs[i].TooltipText = ObjectiveTitles[i]; }
        InstallArt.Key(page,folder+"Objectives_Close_Button_"+side,folder+"Objectives_Close_Button_Highlighted_"+side,.8017f,.1491f,.0333f,.0434f,CloseObjectives);
        var scroll = InstallArt.Place(page,new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled },.245f,.1942f,.585f,.4073f);
        _objectivesPage = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill }; _objectivesPage.AddThemeConstantOverride("separation",Mathf.RoundToInt(9*s)); scroll.AddChild(_objectivesPage);
        _audio.HookControls(_objectivesWindow);
    }

    private void ShowObjectivesPage(int tab)
    {
        _objectivesTab = tab; _objectivesTitle.Text = ObjectiveTitles[tab]; for (int i = 0; i < 3; i++) _objectiveTabs[i].Modulate = i == tab ? Colors.White : new Color(.72f,.72f,.72f);
        foreach (Node old in _objectivesPage.GetChildren()) { _objectivesPage.RemoveChild(old); old.QueueFree(); }
        var mission = _mission!; float s = MissionScale(GetViewport().GetVisibleRect().Size);
        void Line(string text,int size,Color color,int indent)
        {
            var margin = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore,SizeFlagsHorizontal = Control.SizeFlags.ExpandFill }; margin.AddThemeConstantOverride("margin_left",Mathf.RoundToInt(indent*s)); margin.AddThemeConstantOverride("margin_right",Mathf.RoundToInt(10*s));
            var label = new Label { Text = text,AutowrapMode = TextServer.AutowrapMode.WordSmart,MouseFilter = Control.MouseFilterEnum.Ignore }; InstallArt.Letter(label,Mathf.RoundToInt(size*s),color); margin.AddChild(label); _objectivesPage.AddChild(margin);
        }
        Color open = new("f6ecd2"),done = new("e8c84a");
        if (tab == 0)
        {
            string Told(MissionObjective o) => MissionText(o.Text)+(o.Complete ? "  (Completed)" : "");
            foreach (var main in mission.Objectives.Where(o => o.Parent < 0))
            {
                Line(Told(main),22,main.Complete ? done : open,0); if (main.Description >= 0 && MissionText(main.Description) is { Length: > 0 } about) Line(about,17,new Color("d8c8a4"),18);
                foreach (var part in mission.Objectives.Where(o => o.Parent == main.Text)) Line("–  "+Told(part),19,part.Complete ? done : open,28);
            }
            if (mission.Objectives.Count == 0) Line("No objectives yet.",19,open,0);
        }
        else if (tab == 1) foreach (var (who,what) in _spokenLines) { Line(who,17,new Color("f2d27a"),0); Line(what,18,open,14); }
        else foreach (string hint in mission.Hints.Select(h => MissionText(h.Text)).Where(t => t.Length > 0).Distinct()) Line(hint,18,open,0);
    }

    /// <summary>Yellow words over the battle when an objective is given or done, and the window by itself after the first scene.</summary>
    private void PresentObjectiveNews(MissionRuntime mission,bool scene,double delta)
    {
        foreach (var o in mission.Objectives)
        {
            if (_objectiveSeen.TryGetValue(o.Text,out bool was)) { if (o.Complete && !was) { _notices.Enqueue("Objective completed: "+MissionText(o.Text)); _objectiveSeen[o.Text] = true; } }
            else { _objectiveSeen[o.Text] = o.Complete; if (_objectivesShownOnce && !o.Complete) _notices.Enqueue("New objective: "+MissionText(o.Text)); }
        }
        if (!scene && !_objectivesShownOnce && _world!.Tick > 40 && mission.Objectives.Count > 0 && _hud.Visible)
        {
            _objectivesShownOnce = true; if (_world.Tick < SimWorld.TicksPerSecond*600 && (!_testNotes || OS.GetCmdlineUserArgs().Contains("--show-objectives"))) ToggleObjectives();
        }
        if (_notice == null) { _notice = InstallArt.Words(MakeSheet(),Mathf.RoundToInt(24*MissionScale(GetViewport().GetVisibleRect().Size)),new Color("ffe14a"),.2f,.12f,.6f,.1f,HorizontalAlignment.Center); }
        if (!ObjectivesOpen && !scene) _noticeLeft -= delta; if (_noticeLeft <= 0) { _notice.Visible = false; if (!scene && !ObjectivesOpen && _notices.TryDequeue(out var news)) { _notice.Text = news; _noticeLeft = 6; if (!Narrate(news.StartsWith("Objective completed") ? "ObjectiveCompleted" : "NewObjective",2)) _audio.Effect(news.StartsWith("Objective completed") ? 367 : 235); } }
        _notice.Visible = _noticeLeft > 0 && !scene && !ObjectivesOpen; _notice.Modulate = new Color(1,1,1,(float)Math.Clamp(_noticeLeft,0,1));
        Control MakeSheet() { var sheet = new Control { MouseFilter = Control.MouseFilterEnum.Ignore }; _missionLayer!.AddChild(sheet); sheet.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect); return sheet; }
    }
}
