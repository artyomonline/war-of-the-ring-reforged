using Godot;
using Reforged.Presentation;
using Reforged.Install;

/// <summary>The campaign from the main menu: the missions with their briefings, and the side's film before the first of them.</summary>
public partial class Main
{
    private CampaignScreen? _campaignScreen;
    /// <summary>A side's film, converted from Movies.H2O (Bink, which Godot cannot play) to Theora, or null.</summary>
    private static string? CampaignFilm(bool evil) => _installModels is { } install && System.IO.Path.Combine(install.Install,"Movies",(evil ? "Evil" : "Good")+"_Side_Intro.ogv") is var file && System.IO.File.Exists(file) ? file : null;

    private void OpenCampaign(bool evil)
    {
        if (_installModels is not { } install) return;
        _mainMenu?.Hide();
        var missions = evil ? install.Maps.EvilMissions() : install.Maps.GoodMissions();
        _campaignScreen = new CampaignScreen { Missions = missions,Evil = evil,Lessons = [.. (evil ? [PackMap.DarkTutorial] : PackMap.LightTutorials).Select(install.Maps.Mission).OfType<CampaignMission>().Where(l => System.IO.File.Exists(MissionScript(install.Install,l.Script)))],
            Blocked = m => PackMap.IsCampaign(m.Stem) ? System.IO.File.Exists(MissionScript(install.Install,m.Script)) ? null : "The mission scripts are missing: copy the game's Scripts folder next to Archives." : "This mission is not built yet." };
        _campaignScreen.Closed += () => { CloseCampaign(); _mainMenu?.Show(); };
        _campaignScreen.SpokenSeconds = mission => install.Db["Dialogue"].Get(mission.Prologue) is { } line && MissionSpeechBytes(line.Int("Actor"),line.Int("Line")) is { } voice ? SoundMilliseconds(voice)/1000.0 : 0;
        _campaignScreen.Listened += mission => { if (install.Db["Dialogue"].Get(mission.Prologue) is { } line && MissionSpeechBytes(line.Int("Actor"),line.Int("Line")) is { } voice) _audio.PlayLine(voice); };
        _campaignScreen.Chosen += mission => { if (mission.Stem == missions[0].Stem && CampaignFilm(evil) != null) PlayFilm(evil,() => StartCampaign(mission)); else StartCampaign(mission); };
        _frontEndLayer!.AddChild(_campaignScreen); _audio.HookControls(_campaignScreen);
    }

    private void CloseCampaign() { _audio.StopLine(); _campaignScreen?.QueueFree(); _campaignScreen = null; }

    private void StartCampaign(CampaignMission mission)
    {
        _audio.StopLine();
        _chosenSetup = new SkirmishSetup(MapFolder(mission.Stem),GameText.TryRef(mission.TitleSymbol) ?? mission.Stem,0,[],[],1,Difficulty: CampaignScreen.Difficulty,CampAlarm: CampaignScreen.CampAlarm);
        ShowLoadingScreen(_chosenSetup.Map); _ = Reload();
        async Task Reload() { await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); await ReloadWithAudio(); }
    }

    /// <summary>The film over everything; Esc, Space, Enter or a click ends it.</summary>
    private void PlayFilm(bool evil,Action? then)
    {
        if (CampaignFilm(evil) is not { } file) { then?.Invoke(); return; }
        _audio.StopLine(); _audio.HoldMusic(true);
        var film = new FilmPlayer { File = file }; var layer = new CanvasLayer { Layer = 35 }; AddChild(layer); layer.AddChild(film);
        film.Finished += () => { layer.QueueFree(); _audio.HoldMusic(false); then?.Invoke(); };
    }
}

public partial class FilmPlayer : Control
{
    public event Action? Finished;
    public string File = "";
    private VideoStreamPlayer _player = null!; private bool _over;
    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect); MouseFilter = MouseFilterEnum.Stop;
        var black = new ColorRect { Color = Colors.Black,MouseFilter = MouseFilterEnum.Ignore }; AddChild(black); black.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var frame = new AspectRatioContainer { Ratio = 4f/3,MouseFilter = MouseFilterEnum.Ignore }; AddChild(frame); frame.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _player = new VideoStreamPlayer { Stream = new VideoStreamTheora { File = File },Expand = true,Bus = GameAudio.VoiceBus,MouseFilter = MouseFilterEnum.Ignore }; frame.AddChild(_player);
        _player.Finished += End; _player.Play();
    }
    private void End() { if (_over) return; _over = true; _player.Stop(); Finished?.Invoke(); }
    public override void _Input(InputEvent input)
    {
        if (input is InputEventKey { Pressed: true,Echo: false,Keycode: Key.Escape or Key.Space or Key.Enter } or InputEventMouseButton { Pressed: true,ButtonIndex: MouseButton.Left }) { GetViewport().SetInputAsHandled(); End(); }
        else if (input is InputEventKey) GetViewport().SetInputAsHandled();
    }
    public double Position() => _player.StreamPosition;
}

/// <summary>Mac fork: the original's map of Middle-earth (Screens/Menu_Mission.lsr): a sign for each mission, the torn parchment
/// with its name and briefing, spoken as the original does; the difficulty at the top, Start and Back at the bottom. A mission
/// opens when the one before it is won, or all at once with the box ticked.</summary>
public partial class CampaignScreen : Control
{
    public event Action<CampaignMission>? Chosen,Listened; public event Action? Closed;
    public CampaignMission[] Missions = []; public bool Evil; private string Side => Evil ? "e" : "g"; public Func<CampaignMission,string?> Blocked = _ => null;
    /// <summary>The side's lessons, open from the start and outside the order of the missions.</summary>
    public CampaignMission[] Lessons { get; init; } = [];
    private const string ChoiceFile = "user://campaign.cfg";
    /// <summary>The last chosen difficulty (0 easy, 1 medium, 2 hard, 3 insane) and whether whole camps answer an attack, kept between launches.</summary>
    public static int Difficulty { get; private set; } = 1;
    public static bool CampAlarm { get; private set; } = true;
    public static bool AllOpen { get; private set; }
    private static readonly HashSet<string> Won = [];
    private static bool _choiceRead;
    private static void ReadChoice()
    {
        if (_choiceRead) return; _choiceRead = true; var file = new ConfigFile(); if (file.Load(ChoiceFile) != Error.Ok) return;
        Difficulty = Math.Clamp(file.GetValue("campaign","difficulty",1).AsInt32(),0,3); CampAlarm = file.GetValue("campaign","camp_alarm",true).AsBool(); AllOpen = file.GetValue("campaign","all_open",false).AsBool();
        foreach (string stem in file.GetValue("campaign","won","").AsString().Split(',',StringSplitOptions.RemoveEmptyEntries)) Won.Add(stem);
    }
    private static void KeepChoice() { var file = new ConfigFile(); file.SetValue("campaign","difficulty",Difficulty); file.SetValue("campaign","camp_alarm",CampAlarm); file.SetValue("campaign","all_open",AllOpen); file.SetValue("campaign","won",string.Join(',',Won.Order())); file.Save(ChoiceFile); }
    /// <summary>Remembers a won mission: the next one opens.</summary>
    public static void Win(string stem) { ReadChoice(); if (Won.Add(stem)) KeepChoice(); }
    /// <summary>The missions a loaded or finished game shows were reached.</summary>
    public static bool IsWon(string stem) { ReadChoice(); return Won.Contains(stem); }

    private static readonly string[] LevelNames = ["Easy","Medium","Hard","Insane"],LevelNotes = ["Enemies have 25% less health and deal 25% less damage; their commanders think slower.",
        "The original strength of the enemy.","Enemies have 25% more health and deal 25% more damage; their commanders think faster.","Not in the original: enemies have 50% more health and deal 50% more damage, and every one of their commanders thinks as fast as it can."];
    /// <summary>Where the original puts each mission's sign, as shares of the screen, by script.</summary>
    private static readonly Dictionary<string,(float X,float Y)> Signs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["LS01"] = (.7643f,.04905f),["LS02"] = (.826f,.06931f),["LS03"] = (.652f,.2916f),["LS04"] = (.609f,.3406f),["LS05"] = (.5856f,.4142f),["LS07"] = (.6483f,.7125f),
        ["LS08"] = (.492f,.3706f),["LS09"] = (.5014f,.6281f),["Helm"] = (.4125f,.6213f),["LS06"] = (.7025f,.7875f),["LS10"] = (.7081f,.624f),
        ["DS01"] = (.6258f,.639f),["DS02"] = (.5884f,.6744f),["DS03"] = (.6127f,.3869f),["DS04"] = (.5688f,.361f),["DS05"] = (.4125f,.2153f),["DS06"] = (.6202f,.7425f),
        ["DS07"] = (.7297f,.7098f),["DS08"] = (.6922f,.748f),["DS09"] = (.5051f,.6349f),["DS10"] = (.6969f,.8392f)
    };
    private readonly Dictionary<CampaignMission,TextureButton> _signs = []; private readonly List<(string From,TextureRect Road)> _roads = [];
    private CampaignMission? _mission; private Label _title = null!,_text = null!,_note = null!,_level = null!; private TextureButton _play = null!; private Control _sheet = null!; private double _clock; private Tween? _unroll;

    private bool Open(CampaignMission mission)
    {
        if (AllOpen || Won.Contains(mission.Stem)) return true;
        return mission.Required.All(id => Missions.FirstOrDefault(m => m.Id == id) is not { } before || Won.Contains(before.Stem));
    }
    private string? Barred(CampaignMission mission) => Blocked(mission) ?? (Open(mission) ? null : "Win the missions before it first.");

    public override void _Ready()
    {
        ReadChoice(); MouseFilter = MouseFilterEnum.Stop; SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect); float s = Math.Clamp(GetViewportRect().Size.Y/900f,.8f,2.5f); int S(float v) => Mathf.RoundToInt(v*s);
        var black = new ColorRect { Color = Colors.Black,MouseFilter = MouseFilterEnum.Ignore }; AddChild(black); black.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        InstallArt.Picture(this,$"Menu/{Side}_mission_selection_map",0,0,1,1);
        foreach (var (from,name,x,y,w,h) in Evil ? new[] { ("DS03","1",.6045f,.3517f,.0374f,.0476f),("DS01","2",.5996f,.6391f,.0405f,.0489f),("DS07","3",.7006f,.7105f,.0394f,.0514f),("DS08","4",.6745f,.7782f,.0402f,.0965f) } : new[] { ("LS01","1",.7949f,.03989f,.06757f,.04532f),("LS03","2",.628f,.3076f,.03555f,.04532f),("LS04","3",.5875f,.3622f,.03555f,.0802f) }) _roads.Add((from,InstallArt.Picture(this,"Menu/Mission Connections/Mission_Connection_"+(Evil ? "Evil_" : "Good_")+name,x,y,w,h)));
        foreach (var mission in Missions)
        {
            if (!Signs.TryGetValue(mission.Stem[..4],out var at)) continue;
            var sign = InstallArt.Place(this,new TextureButton { IgnoreTextureSize = true,StretchMode = TextureButton.StretchModeEnum.KeepAspectCentered,FocusMode = FocusModeEnum.None,TooltipText = GameText.TryRef(mission.TitleSymbol) ?? mission.Stem },at.X,at.Y,Evil ? .046f : .05519f,Evil ? .064f : .07766f);
            sign.Pressed += () => Show(mission); sign.GuiInput += input => { if (input is InputEventMouseButton { DoubleClick: true,ButtonIndex: MouseButton.Left }) { Show(mission); Start(); } }; _signs[mission] = sign;
        }
        // The parchment.
        _sheet = InstallArt.Place(this,new Control { MouseFilter = MouseFilterEnum.Ignore,ClipContents = true },.03738f,.1349f,.3076f,.5447f); InstallArt.Picture(_sheet,$"Menu/{Side}_mission_description_frame",0,0,1,1);
        _title = InstallArt.Words(_sheet,S(24),Colors.White,.12f,.075f,.76f,.16f,HorizontalAlignment.Center);
        var scroll = InstallArt.Place(_sheet,new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled },.13f,.25f,.76f,.56f);
        _text = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart,SizeFlagsHorizontal = SizeFlags.ExpandFill,MouseFilter = MouseFilterEnum.Ignore }; InstallArt.Letter(_text,S(18),Colors.White); var column = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill,MouseFilter = MouseFilterEnum.Ignore }; column.AddThemeConstantOverride("margin_top",S(170)); scroll.AddChild(column); column.AddChild(_text); _crawl = scroll; scroll.VerticalScrollMode = ScrollContainer.ScrollMode.ShowNever; scroll.GuiInput += input => { if (input is InputEventMouseButton) _crawling = false; };
        _note = InstallArt.Words(_sheet,S(15),new Color("ffb08a"),.13f,.82f,.76f,.10f,HorizontalAlignment.Center);
        // The difficulty: each press takes the next.
        TextureButton level = null!; level = InstallArt.Key(this,"Menu/control_yellowbox_long","Menu/control_yellowbox_long_highlighted",.01964f,.02861f,.1853f,.045f,() => { Difficulty = (Difficulty+1)%4; KeepChoice(); Tell(); });
        _level = InstallArt.Words(level,S(17),new Color("f2d27a"),0,.1f,1,.8f,HorizontalAlignment.Center); _level.VerticalAlignment = VerticalAlignment.Center; level.TooltipText = LevelNotes[Difficulty];
        void Tell() { _level.Text = "Difficulty: "+LevelNames[Difficulty]; level.TooltipText = LevelNotes[Difficulty]; } Tell();
        CheckBox Tick(string text,string about,bool on,float y,Action<bool> changed)
        {
            var tick = InstallArt.Place(this,new CheckBox { Text = text,TooltipText = about,ButtonPressed = on,FocusMode = FocusModeEnum.None },.01964f,y,.24f,.04f); InstallArt.Letter(tick,S(15),new Color("f3e6c4")); tick.AddThemeColorOverride("font_hover_color",Colors.White); tick.AddThemeColorOverride("font_pressed_color",new Color("f3e6c4")); tick.Toggled += v => { changed(v); KeepChoice(); }; return tick;
        }
        Tick("The whole camp answers an attack","Off: the original's shorter call for help.",CampAlarm,.735f,on => CampAlarm = on);
        Tick("Open all missions","Off: a mission opens when those before it are won, as in the original.",AllOpen,.775f,on => { AllOpen = on; Dress(); if (_mission != null && Shown(_mission)) Judge(_mission); else if (Missions.FirstOrDefault(m => Shown(m) && !Won.Contains(m.Stem)) is { } next) Show(next,false); });
        TextureButton Plate(string text,float y,Action pressed,float x = .01964f)
        {
            var plate = InstallArt.Key(this,"Menu/control_yellowbox_regular","Menu/control_yellowbox_highlighted",x,y,.1553f,.05095f,pressed); var words = InstallArt.Words(plate,S(19),new Color("f6ecd2"),0,.08f,1,.84f,HorizontalAlignment.Center); words.Text = text; words.VerticalAlignment = VerticalAlignment.Center; return plate;
        }
        _play = Plate("Start",.8622f,Start); for (int l = 0; l < Lessons.Length; l++) { var lesson = Lessons[l]; Plate(Lessons.Length == 1 ? "Tutorial" : "Tutorial "+(l+1),.0859f,() => Chosen?.Invoke(lesson),.01964f+l*.163f); } Plate("Back",.9237f,() => Closed?.Invoke());
        Dress(); if (Missions.Length > 0) Show(Missions.FirstOrDefault(m => Barred(m) == null && !Won.Contains(m.Stem) && Open(m)) ?? Missions.LastOrDefault(Shown) ?? Missions[0],false);
    }

    private void Dress() { foreach (var (from,road) in _roads) road.Visible = AllOpen || Won.Any(w => w.StartsWith(from)); foreach (var (mission,sign) in _signs) { sign.Visible = Shown(mission); sign.TextureNormal = InstallArt.Region("Menu/mission_icon_"+Side+"_"+(Won.Contains(mission.Stem) ? "completed" : Open(mission) ? "playable" : "unplayable")); } }
    /// <summary>The map shows what is won and what may be played next; what lies further is not there at all.</summary>
    private bool Shown(CampaignMission mission) => AllOpen || Won.Contains(mission.Stem) || Open(mission);
    private void Judge(CampaignMission mission) { string? note = Barred(mission); _note.Text = note ?? ""; _play.Disabled = note != null; _play.Modulate = note != null ? new Color(.6f,.6f,.6f) : Colors.White; }

    /// <summary>The briefing rises over the parchment while it is read aloud; the wheel takes it over.</summary>
    private ScrollContainer _crawl = null!; private double _crawled,_crawlFor; private bool _crawling;
    public Func<CampaignMission,double> SpokenSeconds = _ => 0;
    private void Crawl(double delta)
    {
        if (!_crawling) return; _crawled += delta; int end = Math.Max(0,(int)(_crawl.GetVScrollBar().MaxValue-_crawl.Size.Y)); double share = Math.Clamp(_crawled/Math.Max(8,_crawlFor),0,1); _crawl.ScrollVertical = (int)(end*share); if (share >= 1) _crawling = false;
    }
    private void Show(CampaignMission mission) => Show(mission,true);
    private void Show(CampaignMission mission,bool speak)
    {
        bool again = _mission == mission; _mission = mission; _title.Text = GameText.TryRef(mission.TitleSymbol) ?? mission.Stem; _text.Text = GameText.TryRef(mission.DescriptionSymbol) ?? ""; Judge(mission); if (again && speak) return;
        _unroll?.Kill(); _unroll = CreateTween(); _sheet.AnchorBottom = .1349f+.06f; _unroll.TweenProperty(_sheet,"anchor_bottom",.1349f+.5447f,.45); Listened?.Invoke(mission);
        _crawled = 0; _crawlFor = SpokenSeconds(mission) is > 0 and var said ? said : 6+_text.Text.Length/15.0; _crawling = true; _crawl.ScrollVertical = 0;
    }

    public override void _Process(double delta)
    {
        // The chosen mission's sign breathes.
        Crawl(delta); _clock += delta; foreach (var (mission,sign) in _signs) { float glow = mission == _mission ? 1.25f+.35f*Mathf.Sin((float)_clock*4) : Open(mission) ? 1 : .55f; sign.SelfModulate = new Color(glow,glow,glow); }
    }
    public override void _Input(InputEvent input)
    {
        if (input is InputEventKey { Pressed: true,Echo: false,Keycode: Key.Escape }) { GetViewport().SetInputAsHandled(); Closed?.Invoke(); }
        else if (input is InputEventKey { Pressed: true,Echo: false,Keycode: Key.Enter }) { GetViewport().SetInputAsHandled(); Start(); }
    }
    public void Start() { if (_mission is { } mission && Barred(mission) == null) Chosen?.Invoke(mission); }
}
