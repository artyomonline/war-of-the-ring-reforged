using Godot;
using Reforged.Install;
using Reforged.Presentation;
using Reforged.Simulation;
using Reforged.Formats;

/// <summary>What a side did, as the original's report lists it. The order of <see cref="Deeds"/> is the order of the four pages' columns.</summary>
public sealed record ReportRow(string Name,bool Evil,int[] Deeds)
{
    public int Score { get; init; }
    public string Award { get; init; } = "";
}

/// <summary>The original's report after a mission (Screens/Menu_Stats.lsr with its four pages): a 4:3 page of rows, every number
/// counting up from nothing, as recordings show it. Rectangles, words, art and what a deed is worth are all the install's.</summary>
public partial class MissionReport : Control
{
    /// <summary>StatScreenMultipliers and the ids of StatTypes, in the order of the columns.</summary>
    public static readonly string[] Worth = ["ENEMIES_KILLED","UNITS_TRAINED","WORKERS_HIRED","UNITS_LOST","BUILDINGS_BUILT","BUILDINGS_LOST","BUILDINGS_RAZED","TOWERS_BUILT",
        "HEROES_SUMMONED","HEROES_LOST","ENEMY_HEROES_KILLED","FATE_POWERS_CAST","FOOD_GATHERED","ORE_COLLECTED","POWER_COLLECTED","UPGRADES_BUILT"];
    private static readonly int[][] Heads = [[500,1800,1801,1802,1803],[501,1810,1811,1812,1813],[502,1820,1821,1822,1823],[505,1850,1851,1852,1853]];
    private static readonly int[] Tabs = [1770,1771,1772,1775];
    private static readonly float[] Columns = [.5978f,.6913f,.7848f,.8784f],TabsAt = [.3817f,.5269f,.6721f,.8174f];
    public required IReadOnlyList<ReportRow> Rows { get; init; }
    public required string[] Notes { get; init; }
    public required (string Text,Action Do)[] Choices { get; init; }
    public int Page { get; private set; }
    private Control _page = null!; private readonly Control[] _pages = new Control[4]; private readonly Button[] _tabs = new Button[4]; private readonly List<(Label Label,int Value,bool Score)> _counts = [];
    private Label _title = null!; private double _time; private float _height;

    public static string Word(int id,string fallback) => GameText.TryRef("Menu:"+id) ?? fallback;

    /// <summary>Scores and awards: a deed's count times its worth; each award goes to the side with the most of its deed, a side keeping only the weightiest.</summary>
    public static List<ReportRow> Judge(IEnumerable<ReportRow> rows,LqrDatabase db)
    {
        double[] worth = [.. Worth.Select(w => (double)(db["StatScreenMultipliers"].Records.FirstOrDefault(r => r.Name == "STAT_SCREEN_MULTIPLIER_"+w)?.Float("Multiplier") ?? 0))];
        var list = rows.Select(r => r with { Score = (int)Math.Max(0,r.Deeds.Select((d,i) => d*worth[i]).Sum()) }).ToList();
        foreach (var award in db["StatsScreenAwards"].Records.OrderByDescending(r => r.Int("Priority")))
        {
            int[] deeds = [.. new[] { "Stat","Stat2","Stat3","Stat4" }.Select(award.Int).Where(s => s >= 0 && s < Worth.Length)]; if (deeds.Length == 0 || list.Count == 0) continue;
            int Sum(ReportRow r) => deeds.Sum(d => r.Deeds[d]); var best = list.MaxBy(Sum)!; if (Sum(best) <= 0 || best.Award.Length > 0) continue;
            list[list.IndexOf(best)] = best with { Award = Word(award.Int("AwardTextID"),"") };
        }
        return [.. list.Select(r => r.Award.Length > 0 ? r : r with { Award = Word(555,"None") })];
    }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Stop; SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var black = new ColorRect { Color = Colors.Black,MouseFilter = MouseFilterEnum.Ignore }; AddChild(black); black.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var view = GetViewport().GetVisibleRect().Size; _height = Math.Min(view.Y,view.X*.75f); var size = new Vector2(_height*4/3,_height);
        _page = new Control { Size = size,Position = (view-size)/2,MouseFilter = MouseFilterEnum.Pass,Modulate = new Color(1,1,1,0) }; AddChild(_page);
        Picture(_page,"Menu/control_stats_background",new(0,0,1,1));
        _title = Words(_page,"",new(.0454f,.1434f,.3244f,.0333f),.032f,left: true);
        Words(_page,Word(1108,"Players"),new(.0524f,.1795f,.2002f,.0518f),.028f,head: true); Words(_page,Word(506,"Score"),new(.2432f,.1795f,.0954f,.0518f),.028f,head: true); Words(_page,Word(507,"Award"),new(.3386f,.1795f,.1716f,.0518f),.028f,head: true);
        for (int i = 0; i < Math.Min(8,Rows.Count); i++)
        {
            var row = Rows[i]; float y = .2474f+.0754f*i; Rect2 At(float x,float w) => new(x,y,w,.04f);
            Picture(_page,row.Evil ? "Menu/control_stats_eye_of_sauron" : "Menu/control_stats_tree_of_goodness",new(.015f,y,.0282f,.04f));
            Words(_page,row.Name,At(.0524f,.2002f),.025f,left: true); _counts.Add((Words(_page,"0",At(.2504f,.0845f),.025f),row.Score,true)); Words(_page,row.Award,At(.3377f,.1716f),.025f);
        }
        for (int p = 0; p < 4; p++)
        {
            int page = p; var sheet = _pages[p] = new Control { Size = size,MouseFilter = MouseFilterEnum.Ignore }; _page.AddChild(sheet);
            for (int c = 0; c < 4; c++)
            {
                Words(sheet,Folded(Word(Heads[p][c+1],"")),new(Columns[c],.13f,.0917f,.0955f),HeadTall(),head: true,wrap: true);
                for (int i = 0; i < Math.Min(8,Rows.Count); i++) _counts.Add((Words(sheet,"0",new(Columns[c],.2474f+.0754f*i,.0917f,.04f),.025f),Rows[i].Deeds[p*4+c],false));
            }
            _tabs[p] = Press(Word(Tabs[p],""),new(TabsAt[p],.8233f,.1413f,.0407f),() => Turn(page));
        }
        for (int i = 0; i < Notes.Length; i++) Words(_page,Notes[i],new(.0446f,.8747f+.0303f*i,.3193f,.0333f),.026f,left: true);
        float[] slots = [.5752f,.7688f,.3817f]; for (int i = 0; i < Choices.Length; i++) { var act = Choices[i].Do; Press(Choices[i].Text,new(slots[i],.9299f,.189f,.0433f),act); }
        Turn(0); CreateTween().TweenProperty(_page,"modulate:a",1f,.4);
    }

    public void Turn(int page)
    {
        Page = page; _title.Text = Word(Heads[page][0],"");
        for (int i = 0; i < 4; i++) { _pages[i].Visible = i == page; _tabs[i].Disabled = i == page; _tabs[i].Modulate = i == page ? new Color(.5f,.5f,.5f) : Colors.White; }
    }

    public override void _Process(double delta)
    {
        // Thirty steps a second: a deed by a sixtieth of itself, at least one; a score by a hundredth.
        _time += delta; double steps = _time*30;
        foreach (var (label,value,score) in _counts) label.Text = ((int)Math.Min(value,Math.Floor(steps*Math.Max(1,value/(score ? 100.0 : 60.0))))).ToString();
    }

    /// <summary>The size of the columns' headings: the largest at which every word keeps to its column.</summary>
    private float HeadTall()
    {
        if (_headTall > 0) return _headTall; float wide = .0917f*4/3*_height;
        for (_headTall = .0235f; _headTall > .012f; _headTall -= .0005f)
        {
            int pixels = Math.Max(8,(int)(_headTall*_height)); if (FrontEndArt.Shared.Goblin(pixels) is not { } font) break;
            float Width(string words) => font.GetStringSize(words,HorizontalAlignment.Left,-1,pixels).X;
            if (Heads.SelectMany(h => h.Skip(1)).Select(id => Word(id,"")).All(t => t.Split(' ').All(w => Width(w) <= wide*.92f))) break;
        }
        return _headTall;
    }
    private float _headTall;
    /// <summary>The heading in lines no wider than its column (the engine's own wrap measures these scaled bitmap fonts wrongly), always over two of them so that neighbours match.</summary>
    private string Folded(string words)
    {
        int pixels = Math.Max(8,(int)(HeadTall()*_height)); if (FrontEndArt.Shared.Goblin(pixels) is not { } font) return words; float wide = .0917f*4/3*_height*.9f; var lines = new List<string>();
        foreach (var word in words.Split(' ','\n')) if (lines.Count > 1 && font.GetStringSize(lines[^1]+" "+word,HorizontalAlignment.Left,-1,pixels).X <= wide) lines[^1] += " "+word; else lines.Add(word);
        return string.Join('\n',lines);
    }
    private Rect2 Place(Rect2 r) => new(r.Position*new Vector2(_height*4/3,_height),r.Size*new Vector2(_height*4/3,_height));
    private void Picture(Control on,string name,Rect2 where)
    {
        var at = Place(where); on.AddChild(new TextureRect { Texture = InstallArt.Region(name),ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,StretchMode = TextureRect.StretchModeEnum.Scale,Position = at.Position,Size = at.Size,MouseFilter = MouseFilterEnum.Ignore });
    }
    private Label Words(Control on,string text,Rect2 where,float tall,bool left = false,bool head = false,bool wrap = false)
    {
        var at = Place(where); int pixels = Math.Max(8,(int)(tall*_height));
        var label = new Label { Text = text,Position = at.Position,Size = at.Size,HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Center,VerticalAlignment = wrap ? VerticalAlignment.Bottom : VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,ClipText = !wrap && !left };
        label.AddThemeFontSizeOverride("font_size",pixels); label.AddThemeConstantOverride("line_spacing",0); label.AddThemeColorOverride("font_color",Colors.White);
        if (((head ? FrontEndArt.Shared.Goblin(pixels) : null) ?? FrontEndArt.Shared.Immortal(pixels)) is { } font) label.AddThemeFontOverride("font",font);
        on.AddChild(label); return label;
    }
    private Button Press(string text,Rect2 where,Action act)
    {
        var at = Place(where); Picture(_page,"Menu/control_stats_button_light",where); int pixels = (int)(.027f*_height);
        var button = new Button { Text = text,Flat = true,FocusMode = FocusModeEnum.None,Position = at.Position,Size = at.Size };
        button.AddThemeFontSizeOverride("font_size",pixels); if (FrontEndArt.Shared.Immortal(pixels) is { } font) button.AddThemeFontOverride("font",font);
        button.AddThemeColorOverride("font_color",Colors.White); button.AddThemeColorOverride("font_hover_color",new Color("ffe27a")); button.AddThemeColorOverride("font_disabled_color",new Color(.6f,.6f,.6f));
        button.Pressed += act; _page.AddChild(button); return button;
    }
}

/// <summary>The original's credits after a side's last mission: Credits.ltx rising over the stone page between its two masks. A click or a key ends them.</summary>
public partial class CreditsRoll : Control
{
    public event Action? Finished;
    private Control _roll = null!; private float _height,_length; private bool _over; private readonly double _pace = OS.GetCmdlineUserArgs().Contains("--fast-credits") ? 40 : 1;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Stop; FocusMode = FocusModeEnum.All; SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var black = new ColorRect { Color = Colors.Black,MouseFilter = MouseFilterEnum.Ignore }; AddChild(black); black.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var view = GetViewport().GetVisibleRect().Size; _height = Math.Min(view.Y,view.X*.75f); float wide = _height*4/3;
        var page = new Control { Size = new(wide,_height),Position = (view-new Vector2(wide,_height))/2,ClipContents = true,MouseFilter = MouseFilterEnum.Ignore }; AddChild(page);
        void Picture(string name,float y,float h) => page.AddChild(new TextureRect { Texture = InstallArt.Region("Menu/"+name),ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,Position = new(0,y*_height),Size = new(wide,h*_height),MouseFilter = MouseFilterEnum.Ignore });
        Picture("Game_Creation_BG",0,1);
        // The names keep clear of the page's last lines: the mask over them thins out there, and the first to pass would flash along the bottom.
        var window = new Control { Size = new(wide,Mathf.Floor(_height*.96f)),ClipContents = true,MouseFilter = MouseFilterEnum.Ignore }; page.AddChild(window); _roll = new Control { Position = new(0,_height),MouseFilter = MouseFilterEnum.Ignore }; window.AddChild(_roll);
        int pixels = (int)(.026f*_height); var font = FrontEndArt.Shared.Immortal(pixels); float y = 0,line = .034f*_height;
        foreach (var words in GameText.Table("Credits"))
        {
            if (words.StartsWith('<') && words.EndsWith("Logo>"))
            {
                string logo = words[1..^6]; if (InstallArt.Region("Menu/"+(logo == "Vivendi" ? "VU" : logo)+"_Logo") is not { } art) continue;
                var size = art.GetSize(); float tall = Math.Min(size.Y/768*_height,.25f*_height),across = tall*size.X/size.Y; _roll.AddChild(new TextureRect { Texture = art,ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,Position = new((wide-across)/2,y),Size = new(across,tall),MouseFilter = MouseFilterEnum.Ignore });
                y += tall+line*.5f; continue;
            }
            bool title = words.StartsWith("<TITLE>"); string text = title ? words[7..] : words; if (text.Length == 0) { y += line; continue; }
            var label = new Label { Text = text,HorizontalAlignment = HorizontalAlignment.Center,AutowrapMode = TextServer.AutowrapMode.WordSmart,Position = new(.18f*wide,y),Size = new(.64f*wide,line),MouseFilter = MouseFilterEnum.Ignore };
            label.AddThemeFontSizeOverride("font_size",pixels); label.AddThemeConstantOverride("line_spacing",(int)(-pixels*.15f)); label.AddThemeColorOverride("font_color",title ? new Color(.68f,.68f,.68f) : Colors.White); if (font != null) label.AddThemeFontOverride("font",font);
            _roll.AddChild(label); y += Math.Max(line,label.GetCombinedMinimumSize().Y);
        }
        _length = y; Picture("Game_Creation_BG_Top_Mask",0,.3333f); Picture("Game_Creation_BG_Bottom_Mask",.8334f,.1667f); GrabFocus();
        GuiInput += input => { if (input is InputEventMouseButton { Pressed: true,ButtonIndex: MouseButton.Left or MouseButton.Right } or InputEventKey { Pressed: true,Echo: false }) { AcceptEvent(); End(); } };
    }

    /// <summary>.083 of the page a second, measured in a recording.</summary>
    public override void _Process(double delta) { _roll.Position -= new Vector2(0,(float)(delta*_pace*.083*_height)); if (_roll.Position.Y < .15f*_height-_length) End(); }
    private void End() { if (_over) return; _over = true; QueueFree(); Finished?.Invoke(); }
}

public partial class Main
{
    /// <summary>Which side's campaign map the main menu opens by itself: after a mission's report.</summary>
    private static bool? _campaignNext;
    private MissionReport? _missionReport;

    private void ContinueCampaign() { _campaignNext = !_campaignMission!.Good; ReturnToMainMenu(); }

    /// <summary>The original's box over the battlefield: who won, and OK. A mission whose script ends it from a scene has none.</summary>
    private void TellOutcome(string words,Action then)
    {
        bool evil = _campaignMission != null ? !_campaignMission.Good : _world!.FactionOf(PlayerTeam) == SimWorld.Evil; char side = evil ? 'e' : 'g'; string art = $"Console/Dialogs/Quit Acknowledgement/{(evil ? "Evil" : "Good")}/console_dialog_quit_acknowledgement_{side}_";
        var view = GetViewport().GetVisibleRect().Size; float high = Math.Min(view.Y,view.X*.75f); var page = new Control { MouseFilter = Control.MouseFilterEnum.Stop,Name = "OutcomeBox" }; _missionEnd!.AddChild(page); page.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var shade = new ColorRect { Color = new Color(0,0,0,.6f),MouseFilter = Control.MouseFilterEnum.Ignore }; page.AddChild(shade); shade.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        Rect2 At(float x,float y,float w,float h) => new((view.X-high*4/3)/2+x*high*4/3,(view.Y-high)/2+y*high,w*high*4/3,h*high);
        void Fit(Control c,Rect2 r) { c.Position = r.Position; c.Size = r.Size; page.AddChild(c); }
        Fit(new TextureRect { Texture = InstallArt.Region(art+"box"),ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,MouseFilter = Control.MouseFilterEnum.Ignore },At(.3203f,.2246f,.3594f,.2865f));
        int pixels = (int)(.026f*high); var font = FrontEndArt.Shared.Immortal(pixels);
        var label = new Label { Text = words,HorizontalAlignment = HorizontalAlignment.Center,VerticalAlignment = VerticalAlignment.Center,AutowrapMode = TextServer.AutowrapMode.WordSmart,MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size",pixels); if (font != null) label.AddThemeFontOverride("font",font); Fit(label,At(.363f,.2983f,.2675f,.0817f));
        var button = new TextureButton { TextureNormal = InstallArt.Region(art+"button"),TexturePressed = InstallArt.Region(art+"button_pressed"),IgnoreTextureSize = true,StretchMode = TextureButton.StretchModeEnum.Scale,Name = "OK" }; Fit(button,At(.4443f,.4087f,.1063f,.0419f));
        var ok = new Label { Text = MissionReport.Word(9015,"OK"),HorizontalAlignment = HorizontalAlignment.Center,VerticalAlignment = VerticalAlignment.Center,MouseFilter = Control.MouseFilterEnum.Ignore }; ok.AddThemeFontSizeOverride("font_size",pixels); if (font != null) ok.AddThemeFontOverride("font",font); Fit(ok,At(.4443f,.4087f,.1063f,.0419f));
        button.Pressed += () => { page.QueueFree(); then(); };
    }

    private void RollCredits(Action then) { var roll = new CreditsRoll { Name = "Credits" }; roll.Finished += then; _missionEnd!.AddChild(roll); }

    private int[] TeamDeeds(int team)
    {
        var r = _world!.Records.GetValueOrDefault(team) ?? MatchRecord.Empty; var bank = _world.Economies.GetValueOrDefault(team);
        return [r.EnemiesKilled,r.UnitsTrained,r.WorkersHired,r.UnitsLost,r.BuildingsBuilt,r.BuildingsLost,r.BuildingsRazed,r.TowersBuilt,r.HeroesSummoned,r.HeroesLost,r.HeroesKilled,r.FatePowersCast,
            (int)((bank?.GatheredFoodMilli ?? 0)/1000),(int)((bank?.GatheredOreMilli ?? 0)/1000),bank?.FateEarned ?? 0,r.UpgradesBuilt];
    }

    /// <summary>The sides of the report: those the script names, less those it leaves out, with the deeds it hands over added.</summary>
    private List<ReportRow> MissionDeeds(MissionRuntime mission)
    {
        var teams = mission.ReportNames.Keys.Append(PlayerTeam).Distinct().Where(t => !mission.ReportOmits.Contains(t) && !mission.ReportInto.ContainsKey(t)).Order().Take(8);
        return MissionReport.Judge(teams.Select(t =>
        {
            var deeds = TeamDeeds(t); foreach (var (from,to) in mission.ReportInto) if (to == t && from != t) { var more = TeamDeeds(from); for (int i = 0; i < deeds.Length; i++) deeds[i] += more[i]; }
            int name = mission.ReportNames.GetValueOrDefault(t,-1); string called = name >= 0 ? MissionText(name) : "";
            return new ReportRow(called.Length > 0 ? called : t == PlayerTeam ? ReportPlayer() : "",_campaign!.Sides.GetValueOrDefault(t) == "evil",deeds);
        }),_installModels!.Value.Db);
    }

    /// <summary>The original writes the profile's name; this build has no profiles, so the computer's user stands in.</summary>
    private static string ReportPlayer()
    {
        if (OS.GetName() == "macOS") { var full = new Godot.Collections.Array(); if (OS.Execute("/usr/bin/id",["-F"],full) == 0 && full.Count > 0 && full[0].AsString().Trim() is { Length: > 0 and < 40 } known) return known; }
        string name = System.Environment.UserName; return name.Length == 0 ? "Player" : char.ToUpper(name[0])+name[1..];
    }

    private void ShowMissionReport(MissionRuntime mission)
    {
        if (_missionEnd == null) return; int seconds = _world!.Tick/SimWorld.TicksPerSecond;
        string time = seconds >= 3600 ? $"{seconds/3600}:{seconds/60%60:00}:{seconds%60:00}" : $"{seconds/60}:{seconds%60:00}";
        var choices = new List<(string,Action)> { (MissionReport.Word(9023,"Continue"),ContinueCampaign),(MissionReport.Word(4,"Main Menu"),ReturnToMainMenu),(MissionReport.Word(4806,"Restart Mission"),() => { _missionEnd.QueueFree(); _ = ReloadWithAudio(); }) };
        _missionReport = new MissionReport { Name = "Report",Rows = MissionDeeds(mission),Choices = [.. choices],Notes = [
            $"{MissionReport.Word(1417,"Map:")} {GameText.TryRef(_campaignMission!.TitleSymbol) ?? _campaignMission.Stem}",$"{MissionReport.Word(1412,"Game Type:")} {(_campaignMission.Good ? MissionReport.Word(10,"Good Campaign") : MissionReport.Word(11,"Evil Campaign"))}",
            $"{MissionReport.Word(302,"Total Game Time:")} {time}"] };
        _missionEnd.AddChild(_missionReport); _audio.HookControls(_missionReport);
    }
}
