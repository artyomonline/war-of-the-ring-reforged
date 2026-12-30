using Godot;
using Reforged.Net;
using Reforged.Presentation;
using Reforged.Simulation;
using static SetupScreen;

/// <summary>What the two-player screens share: the original's 4:3 stone page, its frames, and places given as shares of the page.</summary>
public abstract partial class NetPage : Control
{
    protected static readonly Vector2 Page = new(1024,768);
    protected static readonly Color Text = new("efe4c8"),Faint = new("b9ab86"),Bright = new("f7d16a"),Alarm = new("e08a6a");
    protected Control Sheet = null!;
    protected static string Word(int id,string fallback) => MissionReport.Word(id,fallback);
    protected static string Fill(int id,string fallback,params object[] values) { try { return string.Format(Word(id,fallback),values); } catch (FormatException) { return string.Format(fallback,values); } }

    protected void OpenPage(bool stone)
    {
        MouseFilter = MouseFilterEnum.Stop; SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        if (stone) { var shade = new ColorRect { Color = new Color("1a1918"),MouseFilter = MouseFilterEnum.Ignore }; AddChild(shade); shade.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect); }
        Sheet = new Control { Size = Page,MouseFilter = MouseFilterEnum.Ignore,Theme = new Theme { DefaultFont = FrontEndArt.Shared.Immortal(16),DefaultFontSize = 15 } }; AddChild(Sheet);
        if (stone && FrontEndArt.Shared.Art("game_creation_bg") is { } art) At(new TextureRect { Texture = art,ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,MouseFilter = MouseFilterEnum.Ignore },0,0,1,1);
        Fit(); GetViewport().SizeChanged += Fit;
    }
    public override void _ExitTree() => GetViewport().SizeChanged -= Fit;
    private void Fit()
    {
        var view = GetViewportRect().Size; float scale = Math.Clamp(Math.Min(view.X/Page.X,view.Y/Page.Y),.4f,4); Sheet.Scale = new(scale,scale); Sheet.Position = ((view-Page*scale)/2).Floor();
    }
    protected T At<T>(T control,float x,float y,float w,float h) where T : Control { Sheet.AddChild(control); control.Position = new(x*Page.X,y*Page.Y); control.Size = new(w*Page.X,h*Page.Y); return control; }
    protected Label Say(string text,int size,Color color,float x,float y,float w,float h,bool engraved = false,bool wrap = false)
    {
        var label = Caption(text,size,color,engraved); label.ClipText = !wrap; if (wrap) { label.AutowrapMode = TextServer.AutowrapMode.WordSmart; label.VerticalAlignment = VerticalAlignment.Top; } return At(label,x,y,w,h);
    }
    protected Button Push(string text,float x,float y,float w,float h,Action act) { var key = At(ActionButton(text),x,y,w,h); key.Pressed += act; return key; }
    protected void Edge(string art,float x,float y,float w,float h)
    {
        if (InstallArt.Region("Menu/"+art) is { } picture) At(new TextureRect { Texture = picture,ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,StretchMode = TextureRect.StretchModeEnum.Scale,MouseFilter = MouseFilterEnum.Ignore },x,y,w,h);
        else At(new ColorRect { Color = new Color("6f6040"),MouseFilter = MouseFilterEnum.Ignore },x,y,w,h);
    }
    /// <summary>The original's dark field between two gold rules and two black posts.</summary>
    protected void Field(float x,float y,float w,float h,float fill = .45f)
    {
        At(new ColorRect { Color = new Color(0,0,0,fill),MouseFilter = MouseFilterEnum.Ignore },x,y,w,h);
        Edge("control_evil_red_panel",x-.003f,y-.003f,w+.006f,.007f); Edge("control_evil_red_panel",x-.003f,y+h-.003f,w+.006f,.007f);
        Edge("control_evil_black_panel_vertical",x-.003f,y,.006f,h); Edge("control_evil_black_panel_vertical",x+w-.003f,y,.006f,h);
    }
    protected LineEdit Entry(string text,int longest,float x,float y,float w,float h)
    {
        var field = At(new LineEdit { Text = text,MaxLength = longest,ContextMenuEnabled = false },x,y,w,h); Dress(field); return field;
    }
    public static void Dress(LineEdit field)
    {
        field.AddThemeStyleboxOverride("normal",ArtBox("control_yellowbox_long",Box(new Color(0,0,0,.7f),new Color("6f6040")))); field.AddThemeStyleboxOverride("focus",ArtBox("control_yellowbox_long_highlighted",Box(new Color(0,0,0,.7f),Gold)));
        field.AddThemeStyleboxOverride("read_only",Box(new Color(0,0,0,.35f),new Color("6f6040")));
        field.AddThemeColorOverride("font_color",Text); field.AddThemeColorOverride("caret_color",Bright); field.AddThemeFontSizeOverride("font_size",16);
        if (FrontEndArt.Shared.Immortal(16) is { } font) field.AddThemeFontOverride("font",font);
    }
}

/// <summary>The original's small box over whatever goes on (Menu_MultiplayerConnecting.lsr): a heading, a line and up to two buttons.</summary>
public partial class NetBox : NetPage
{
    public required string Heading { get; init; }
    public required string Line { get; init; }
    public (string Text,Action Do)[] Choices { get; init; } = [];
    /// <summary>Whether the battle behind can still be played: then the box stands higher and only its buttons take clicks.</summary>
    public bool Aside { get; init; }
    public Label Words { get; private set; } = null!;
    public Button[] Keys { get; private set; } = [];

    public override void _Ready()
    {
        OpenPage(false); float up = Aside ? -.25f : 0; if (Aside) MouseFilter = MouseFilterEnum.Ignore;
        else { var shade = new ColorRect { Color = new Color(0,0,0,.45f),MouseFilter = MouseFilterEnum.Ignore }; AddChild(shade); shade.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect); MoveChild(shade,0); }
        At(new ColorRect { Color = new Color(.075f,.07f,.065f,.97f),MouseFilter = MouseFilterEnum.Stop },.241f,.361f+up,.493f,.281f);
        Edge("control_evil_black_panel_top",.239f,.355f+up,.499f,.015f); Edge("control_evil_black_panel_top",.239f,.639f+up,.5f,.015f);
        Edge("control_evil_black_panel_left",.238f,.353f+up,.01f,.306f); Edge("control_evil_black_panel_left",.729f,.355f+up,.008f,.307f); Edge("control_evil_black_panel_top",.242f,.412f+up,.491f,.008f);
        Say(Heading,22,Gold,.263f,.368f+up,.455f,.046f,true);
        Words = Say(Line,17,Text,.265f,.436f+up,.45f,.125f,wrap: true);
        Keys = [.. Choices.Select((c,i) => Push(c.Text,.53f-.2f*(Choices.Length-1-i),.577f+up,.19f,.055f,c.Do))];
    }
    public override void _UnhandledKeyInput(InputEvent input)
    {
        if (Aside || Choices.Length == 0 || input is not InputEventKey { Pressed: true,Echo: false,Keycode: Key.Escape or Key.Enter or Key.KpEnter }) return; GetViewport().SetInputAsHandled(); Choices[^1].Do();
    }
}

/// <summary>Multiplayer from the main menu: the games on this network, and the way to one's own.</summary>
public partial class NetGamesScreen : NetPage
{
    public event Action? BackChosen;
    public event Action<string>? HostChosen;
    public event Action<string,int,string>? JoinChosen;
    public string PlayerName { get; init; } = "Player";
    public string LastAddress { get; init; } = "";
    private readonly Button[] _rows = new Button[8]; private readonly Label[] _maps = new Label[8],_players = new Label[8]; private NetFinder? _finder; private FoundGame[] _games = []; private string _chosen = "";
    private LineEdit _name = null!,_address = null!; private Label _status = null!; private Button _join = null!; private double _since;
    public Button JoinButton => _join;
    public int GamesShown => _games.Length;
    public string? FirstGame => _games.FirstOrDefault()?.Name;
    public void ChooseFirst() { if (_games.Length > 0) { _chosen = _games[0].Id; Fresh(); } }

    public override void _Ready()
    {
        Name = "NetGames"; OpenPage(true); Say(Word(2,"Multiplayer"),34,Text,.035f,.184f,.6f,.068f,true);
        Say(Word(2300,"Game Name"),17,Gold,.054f,.254f,.25f,.037f,true); Say(Word(1407,"Map"),17,Gold,.38f,.254f,.25f,.037f,true); Say(Word(2703,"Players"),17,Gold,.82f,.254f,.13f,.037f,true);
        Field(.03f,.292f,.935f,.285f);
        for (int i = 0; i < 8; i++)
        {
            int row = i; float y = .2935f+.0355f*i; var button = _rows[i] = At(new Button { ToggleMode = true,FocusMode = FocusModeEnum.None,Alignment = HorizontalAlignment.Left,Visible = false },.034f,y,.927f,.034f); StyleListItem(button,true);
            button.Pressed += () => { _chosen = _games[row].Id; Fresh(); }; button.GuiInput += input => { if (input is InputEventMouseButton { DoubleClick: true,ButtonIndex: MouseButton.Left } && row < _games.Length) { _chosen = _games[row].Id; Join(); } };
            _maps[i] = Say("",15,Text,.38f,y,.42f,.034f); _players[i] = Say("",15,Text,.82f,y,.13f,.034f);
        }
        _status = Say("",15,Faint,.054f,.585f,.9f,.034f);
        Field(.03f,.635f,.44f,.3f);
        Say(Word(4501,"To host a game, click on \"Create Game.\" If you would like to join an existing game, select the game from the list above and click on \"Join Game.\"").Replace("on the left","above")+"\n\nBoth computers must be on the same Wi-Fi or cable network and run the same version of the game.",15,Text,.045f,.648f,.41f,.28f,wrap: true);
        Say(Word(2101,"Nickname"),16,Gold,.5f,.632f,.2f,.035f,true); _name = Entry(PlayerName,24,.5f,.668f,.46f,.044f);
        Say("Game not in the list? Address of its host",16,Gold,.5f,.722f,.46f,.035f,true); _address = Entry(LastAddress,60,.5f,.758f,.46f,.044f); _address.PlaceholderText = "192.168.1.5";
        _address.TextChanged += _ => { if (_address.Text.Trim().Length > 0) _chosen = ""; Fresh(); }; _address.TextSubmitted += _ => Join();
        Push(GameText.T("button.back"),.5f,.862f,.145f,.056f,() => BackChosen?.Invoke()); Push(Word(2206,"Create Game"),.6575f,.862f,.145f,.056f,() => HostChosen?.Invoke(Called)); _join = Push(Word(2207,"Join Game"),.815f,.862f,.145f,.056f,Join);
        _finder = NetFinder.Asking(); Fresh();
    }
    public override void _ExitTree() { base._ExitTree(); _finder?.Dispose(); }
    private string Called => _name.Text.Trim() is { Length: > 0 } name ? name : PlayerName;

    private void Join()
    {
        if (_games.FirstOrDefault(g => g.Id == _chosen) is { } game) { if (game.Version == NetSession.Version) JoinChosen?.Invoke(game.Address,game.Port,Called); return; }
        string address = _address.Text.Trim(); if (address.Length == 0) return; int port = NetSession.Port;
        if (address.Split(':') is [var host,var tail] && int.TryParse(tail,out int other) && other is > 0 and < 65536) (address,port) = (host,other);
        JoinChosen?.Invoke(address,port,Called);
    }

    public override void _Process(double delta) { _since += delta; if (_since < .3) return; _since = 0; _games = [.. _finder!.Games().Take(8)]; Fresh(); }

    private void Fresh()
    {
        if (_chosen.Length > 0 && _games.All(g => g.Id != _chosen)) _chosen = "";
        if (_chosen.Length == 0 && _games.Length > 0 && _address.Text.Trim().Length == 0) _chosen = _games[0].Id;
        for (int i = 0; i < 8; i++)
        {
            var game = i < _games.Length ? _games[i] : null; _rows[i].Visible = game != null; _maps[i].Text = game?.Map ?? ""; _players[i].Text = game == null ? "" : $"{game.Players} / {game.Seats}";
            if (game != null) { _rows[i].Text = Fill(5472,"{0}'s Game",game.Name)+(game.Version == NetSession.Version ? "" : "  – "+Word(4547,"Version error")); _rows[i].SetPressedNoSignal(game.Id == _chosen); }
        }
        _join.Disabled = _games.FirstOrDefault(g => g.Id == _chosen) is { } chosen ? chosen.Version != NetSession.Version : _address.Text.Trim().Length == 0;
        bool shut = _games.Length == 0 && _finder?.Trouble != null; _status.AddThemeColorOverride("font_color",shut ? Alarm : Faint);
        _status.Text = shut ? "The local network is closed to the game. macOS: System Settings – Privacy & Security – Local Network." : _games.Length == 0 ? "Looking for games on this network…" : "";
    }
    public override void _UnhandledKeyInput(InputEvent input) { if (input is InputEventKey { Pressed: true,Echo: false,Keycode: Key.Escape }) { GetViewport().SetInputAsHandled(); BackChosen?.Invoke(); } }
}

/// <summary>The lobby, laid out as the original's staging room (Menu_Multiplayer_Staging.lsr): the table of players, the map and the game's settings beside it, the chat under it.</summary>
public partial class NetLobbyScreen : NetPage
{
    public event Action? LeaveChosen;
    public required NetSession Session { get; init; }
    public static NetLobby? LastTable;
    private const int Rows = 8;
    private readonly OptionButton[] _seats = new OptionButton[Rows],_sides = new OptionButton[Rows],_colors = new OptionButton[Rows],_teams = new OptionButton[Rows]; private readonly Label[] _numbers = new Label[Rows],_states = new Label[Rows]; private readonly Button[] _taking = new Button[Rows];
    private readonly List<MapEntry> _all = []; private readonly Dictionary<string,ImageTexture?> _grounds = []; private MapEntry? _map; private OptionButton _mapChoice = null!; private MapPreview _preview = null!; private CheckBox _fog = null!;
    private RichTextLabel _chat = null!; private LineEdit _line = null!; private Label _players = null!,_status = null!,_help = null!; private Button _go = null!; private int _seen = -1,_chatSeen; private bool _filling;
    public Button GoButton => _go;
    public LineEdit ChatLine => _line;
    public IReadOnlyList<MapEntry> Maps => _all;
    private NetLobby? Table => Session.Lobby;
    private bool Hosting => Session.Hosting;

    public override void _Ready()
    {
        Name = "NetLobby"; OpenPage(true); Say(Fill(5472,"{0}'s Game",Hosting ? Session.MyName : Session.PeerName),32,Text,.035f,.184f,.65f,.068f,true);
        foreach (var (text,x,w) in new[] { (Word(2703,"Players"),.058f,.2f),(Word(1501,"Side"),.266f,.09f),("Color",.362f,.08f),(Word(2803,"Team"),.446f,.08f),(Word(2805,"Ready"),.532f,.18f) }) Say(text,17,Gold,x,.252f,w,.037f,true);
        Field(.028f,.291f,.693f,.29f); for (int i = 1; i < Rows; i++) Edge("control_evil_red_panel",.03f,.291f+.0363f*i-.002f,.69f,.004f);
        Edge("control_evil_black_panel_vertical",.052f,.291f,.005f,.29f);
        for (int i = 0; i < Rows; i++)
        {
            int row = i; float y = .2925f+.0363f*i; _numbers[i] = Say($"{i+1}",15,Faint,.031f,y,.021f,.0335f); _numbers[i].HorizontalAlignment = HorizontalAlignment.Center;
            _seats[i] = Drop(.0575f,y,.204f); _seats[i].ItemSelected += item => ChooseSeat(row,(int)item);
            _taking[i] = At(new Button { FocusMode = FocusModeEnum.None,Alignment = HorizontalAlignment.Left },.0575f,y,.204f,.0325f); StyleListItem(_taking[i],true); _taking[i].Pressed += () => Session.Ask("seat",row);
            _sides[i] = Drop(.264f,y,.093f); for (int s = 0; s < 3; s++) _sides[i].AddItem(SideName(s)); _sides[i].ItemSelected += item => Change(row,"side",(int)item);
            _colors[i] = Drop(.36f,y,.078f); _colors[i].ItemSelected += item => Change(row,"color",(int)item);
            _teams[i] = Drop(.441f,y,.072f); for (int t = 1; t <= Rows; t++) _teams[i].AddItem($"{t}"); _teams[i].ItemSelected += item => Change(row,"team",(int)item+1);
            _states[i] = Say("",15,Text,.532f,y,.18f,.0335f);
        }
        Field(.028f,.594f,.693f,.29f); _chat = At(new RichTextLabel { ScrollFollowing = true,FocusMode = FocusModeEnum.None },.036f,.6f,.678f,.276f);
        _chat.AddThemeFontSizeOverride("normal_font_size",15); _chat.AddThemeColorOverride("default_color",Text); if (FrontEndArt.Shared.Immortal(15) is { } font) _chat.AddThemeFontOverride("normal_font",font);
        _line = Entry("",200,.029f,.892f,.552f,.044f); _line.KeepEditingOnTextSubmit = true; _line.TextSubmitted += _ => SendLine(); Push(Word(2202,"Send"),.587f,.892f,.134f,.044f,SendLine);
        Say(Word(2213,"Game Info"),19,Gold,.738f,.184f,.24f,.045f,true); _preview = At(new MapPreview(),.771f,.236f,.164f,.219f);
        _mapChoice = Drop(.738f,.468f,.232f); _mapChoice.ItemSelected += item => ChooseMap(_all.Where(m => m.Available).ElementAt((int)item));
        _players = Say("",15,Text,.742f,.508f,.23f,.032f); Say(Word(1412,"Game Type:")+" "+Word(4401,"Razing"),15,Text,.742f,.54f,.23f,.032f);
        _fog = At(Check(GameText.T("setup.fog"),GameText.T("setup.fog.tip")),.735f,.578f,.235f,.036f); _fog.Toggled += on => { if (!_filling && Hosting && Table is { } t) Session.Share(t with { Fog = on }); };
        _help = Say("",14,Faint,.742f,.64f,.228f,.12f,wrap: true); _status = Say("",15,Bright,.742f,.755f,.228f,.09f,wrap: true);
        Push(GameText.T("button.back"),.734f,.88f,.115f,.056f,() => LeaveChosen?.Invoke()); _go = Push(Hosting ? Word(2808,"Launch") : Word(2805,"Ready"),.855f,.88f,.115f,.056f,Go);
        _all.AddRange(FindMaps().Where(m => !m.Sandbox)); foreach (var map in _all.Where(m => m.Available)) _mapChoice.AddItem($"{map.Title} ({map.Players})");
        Session.PeerCame += SeatGuest; Session.PeerLeft += FreeGuest; Session.Asked += Answer;
        if (Hosting)
        {
            if ((Table ?? LastTable) is { } last && _all.Any(m => m.Available && m.Stem == last.Map))
            {
                Session.Share(last with { Table = Session.HasPeer ? last.Table : [.. last.Table.Select(s => s.Who == 1 ? s with { Kind = SeatKind.Open,Who = -1 } : s)] }); if (Session.HasPeer) SeatGuest();
            }
            else if ((_all.FirstOrDefault(m => m.Available && m.Stem.Contains("Bilbo")) ?? _all.FirstOrDefault(m => m.Available)) is { } first) ChooseMap(first);
        }
        _chatSeen = 0; Refresh();
    }
    public override void _ExitTree() { base._ExitTree(); Session.PeerCame -= SeatGuest; Session.PeerLeft -= FreeGuest; Session.Asked -= Answer; if (Hosting) LastTable = Session.Lobby; }
    private OptionButton Drop(float x,float y,float w) { var drop = At(new OptionButton { FocusMode = FocusModeEnum.None,FitToLongestItem = false,ClipText = true },x,y,w,.0325f); StyleDropDown(drop,drop.GetPopup()); return drop; }
    private void SendLine() { Session.Say(_line.Text); _line.Clear(); }

    // The host keeps the table; what the guest asks for comes here as its own choices do.
    private void Put(int row,NetSeat seat) { if (Table is not { } t) return; var table = t.Table.ToArray(); table[row] = seat; Session.Share(t with { Table = table }); }
    private int FreeColor(NetSeat[] table,int wanted) { int all = _map?.Colors.Length is > 0 and int n ? n : 8; for (int i = 0; i < all; i++) { int c = (wanted+i)%all; if (table.All(s => s.Kind is SeatKind.Open or SeatKind.Closed || s.Color != c)) return c; } return wanted; }

    public void ChooseMap(MapEntry map)
    {
        if (!Hosting) return; var old = Table?.Table ?? []; var table = new NetSeat[map.Players]; _map = map;
        for (int i = 0; i < table.Length; i++) table[i] = i < old.Length ? old[i] : new(i < 2 ? SeatKind.Open : SeatKind.Closed,Color: i,Team: i+1);
        // Whoever sat beyond the new map's seats moves to one that is left.
        foreach (int who in new[] { 0,1 }) { if (who == 1 && !Session.HasPeer || table.Any(s => s.Who == who)) continue; int at = Array.FindIndex(table,s => s.Kind != SeatKind.Person); var was = old.FirstOrDefault(s => s.Who == who); table[at] = (was ?? table[at]) with { Kind = SeatKind.Person,Who = who,Bot = "" }; }
        for (int i = 0; i < table.Length; i++) if (table[i].Kind is SeatKind.Person or SeatKind.Bot && table.Take(i).Any(s => s.Kind is SeatKind.Person or SeatKind.Bot && s.Color == table[i].Color)) table[i] = table[i] with { Color = FreeColor(table,i) };
        Session.Share(new(map.Stem,map.Title,map.Players,table,Table?.Fog ?? true,[],false));
    }
    private void SeatGuest()
    {
        if (Table is not { } t || t.Table.Any(s => s.Who == 1)) { if (Table is { } same) Session.Share(same); return; }
        int at = Array.FindIndex(t.Table,s => s.Kind == SeatKind.Open); if (at < 0) at = Array.FindIndex(t.Table,s => s.Kind == SeatKind.Closed); if (at < 0) at = Array.FindLastIndex(t.Table,s => s.Kind == SeatKind.Bot);
        Put(at,t.Table[at] with { Kind = SeatKind.Person,Who = 1,Bot = "",Color = FreeColor(t.Table,t.Table[at].Color) });
    }
    private void FreeGuest() { if (Table is { } t) Session.Share(t with { Table = [.. t.Table.Select(s => s.Who == 1 ? s with { Kind = SeatKind.Open,Who = -1 } : s)] }); }

    private void Answer(string what,int value)
    {
        if (Table is not { } t) return; int row = Array.FindIndex(t.Table,s => s.Who == 1); if (row < 0) return;
        if (what == "ready") Session.Share(t with { GuestReady = value != 0 },keepReady: true); else if (what == "seat") Move(1,value); else Set(row,what,value);
    }
    private void Move(int who,int to)
    {
        if (Table is not { } t || to < 0 || to >= t.Table.Length || t.Table[to].Kind != SeatKind.Open) return; var table = t.Table.ToArray(); int from = Array.FindIndex(table,s => s.Who == who); (table[from],table[to]) = (table[to],table[from]); Session.Share(t with { Table = table });
    }
    private void Set(int row,string what,int value)
    {
        if (Table is not { } t || row < 0 || row >= t.Table.Length) return; var seat = t.Table[row];
        if (what == "side" && value is >= 0 and <= 2) Put(row,seat with { Side = value }); else if (what == "team" && value is >= 1 and <= Rows) Put(row,seat with { Team = value });
        else if (what == "color" && value >= 0 && value < (_map?.Colors.Length ?? 8) && t.Table.Where((s,i) => i != row && s.Kind is SeatKind.Person or SeatKind.Bot).All(s => s.Color != value)) Put(row,seat with { Color = value }); else Session.Share(t);
    }
    /// <summary>A side, colour or team picked in a row: the host's own and the bots' at once, the guest's by asking.</summary>
    private void Change(int row,string what,int value) { if (_filling) return; if (Hosting) Set(row,what,value); else Session.Ask(what,value); }
    /// <summary>The host's list in a row that is not a person's: Open, Closed, itself, then the bots.</summary>
    public void ChooseSeat(int row,int item)
    {
        if (_filling || !Hosting || Table is not { } t) return; var seat = t.Table[row];
        if (item == 0) Put(row,seat with { Kind = SeatKind.Open,Bot = "" }); else if (item == 1) Put(row,seat with { Kind = SeatKind.Closed,Bot = "" });
        else if (item == 2) { if (seat.Kind != SeatKind.Open) { var table = t.Table.ToArray(); table[row] = seat with { Kind = SeatKind.Open,Bot = "" }; Session.Share(t with { Table = table }); } Move(0,row); }
        else Put(row,seat with { Kind = SeatKind.Bot,Bot = _map!.Personalities[item-3].Id,Color = FreeColor([.. t.Table.Where((_,i) => i != row)],seat.Color) });
    }

    /// <summary>What still keeps the battle from starting; empty when nothing does.</summary>
    private string Missing(NetLobby t)
    {
        if (_map == null) return Fill(4590,"You don't have the {0} map.",t.Title);
        if (!Session.HasPeer) return Word(4550,"Waiting for peers");
        if (t.Table.Where(s => s.Kind is SeatKind.Person or SeatKind.Bot).Select(s => s.Team).Distinct().Count() < 2) return Word(1507,"You must have at least 2 teams in the game before it can be launched.");
        return "";
    }
    public void Go()
    {
        if (_go.Disabled || Table is not { } t) return;
        if (!Hosting) { Session.Ask("ready",t.GuestReady ? 0 : 1); return; }
        // An order waits for the way there and back, and two ticks more for good measure.
        Session.Launch(Random.Shared.Next(),2+(Session.Link?.TripMs ?? 0)/50);
    }

    public override void _Process(double delta) { if (_seen != Session.Changes) Refresh(); }

    private void Refresh()
    {
        _seen = Session.Changes;
        for (; _chatSeen < Session.Chat.Count; _chatSeen++)
        {
            var (name,text) = Session.Chat[_chatSeen]; _chat.PushColor(name.Length == 0 ? Faint : name == Session.MyName ? Bright : new Color("8fc7ea")); _chat.AddText(name.Length == 0 ? text.StartsWith('+') ? Fill(5471,"{0} has joined the session.",text[1..]) : Fill(5470,"{0} has left the session.",text[1..]) : name+": "); _chat.Pop(); if (name.Length > 0) _chat.AddText(text); _chat.Newline();
        }
        if (Table is not { } t) { _status.Text = Word(4100,"Connecting to Staging room..."); _go.Disabled = true; return; }
        _filling = true; _map = _all.FirstOrDefault(m => m.Available && m.Stem == t.Map); var colors = _map?.Colors ?? []; int mine = Session.Me;
        var available = _all.Where(m => m.Available).ToList(); if (_map != null) _mapChoice.Select(available.IndexOf(_map)); _mapChoice.Disabled = !Hosting; _players.Text = $"{Word(1419,"Max Players:")} {t.Seats}"; _fog.SetPressedNoSignal(t.Fog); _fog.Disabled = !Hosting;
        for (int i = 0; i < Rows; i++)
        {
            bool shown = i < t.Table.Length; var seat = shown ? t.Table[i] : null; bool taken = seat?.Kind is SeatKind.Person or SeatKind.Bot,ours = shown && (Hosting ? seat!.Who != 1 : seat!.Who == mine);
            _numbers[i].Visible = shown; _seats[i].Visible = shown && Hosting; _taking[i].Visible = shown && !Hosting; _sides[i].Visible = _colors[i].Visible = _teams[i].Visible = taken; if (!shown) { _states[i].Text = ""; continue; }
            string who = seat!.Kind switch { SeatKind.Open => "Open",SeatKind.Closed => Word(4521,"Closed"),SeatKind.Person => t.Names.ElementAtOrDefault(seat.Who) is { Length: > 0 } n ? n : "…",_ => _map?.Personalities.FirstOrDefault(p => p.Id == seat.Bot) is { } bot ? BotItem(bot) : seat.Bot };
            var list = _seats[i]; list.Clear(); list.Disabled = seat.Kind == SeatKind.Person;
            if (seat.Kind == SeatKind.Person) { list.AddItem(who); list.Select(0); list.AddThemeColorOverride("font_disabled_color",Bright); }
            else
            {
                list.AddItem("Open"); list.AddItem(Word(4521,"Closed")); list.AddItem(Session.MyName); foreach (var bot in _map?.Personalities ?? []) list.AddItem(BotItem(bot));
                list.Select(seat.Kind == SeatKind.Open ? 0 : seat.Kind == SeatKind.Closed ? 1 : 3+Math.Max(0,Array.FindIndex(_map?.Personalities ?? [],p => p.Id == seat.Bot)));
            }
            _taking[i].Text = who; _taking[i].Disabled = seat.Kind != SeatKind.Open; _taking[i].AddThemeColorOverride("font_disabled_color",seat.Kind == SeatKind.Person ? Bright : Text);
            _sides[i].Select(Math.Clamp(seat.Side,0,2)); _teams[i].Select(Math.Clamp(seat.Team,1,Rows)-1); _sides[i].Disabled = _teams[i].Disabled = _colors[i].Disabled = !ours;
            var paint = _colors[i]; paint.Clear(); for (int c = 0; c < colors.Length; c++) { paint.AddIconItem(Swatch(colors[c]),""); paint.SetItemDisabled(c,t.Table.Where((s,k) => k != i && s.Kind is SeatKind.Person or SeatKind.Bot).Any(s => s.Color == c)); } if (seat.Color < colors.Length) paint.Select(seat.Color);
            _states[i].Text = seat.Kind == SeatKind.Person ? seat.Who == 0 ? "Host" : t.GuestReady ? Word(2805,"Ready") : "Not ready" : ""; _states[i].AddThemeColorOverride("font_color",seat.Who == 1 && t.GuestReady ? new Color("9fd37a") : Faint);
        }
        if (_map?.Cache is { } cache && !_grounds.ContainsKey(cache)) _grounds[cache] = Terrain(_map);
        var painted = t.Table.Select(s => s.Color < colors.Length ? colors[s.Color] : Faint).ToArray();
        _preview.Display(_map == null ? null : _map with { Colors = painted },_map?.Cache is { } at ? _grounds.GetValueOrDefault(at) : null,[.. t.Table.Select(s => s.Who == mine ? 0 : s.Kind is SeatKind.Closed or SeatKind.Open ? 1 : 2)]);
        string missing = Missing(t); _help.Text = "Players of one team are allies: they share their sight and win together."+(Hosting && !Session.HasPeer && NetFinder.OwnAddress() is { Length: > 0 } own ? $"\n\nYour address: {own}{(Session.BoundPort == NetSession.Port ? "" : ":"+Session.BoundPort)}" : "");
        if (Hosting) { _go.Disabled = missing.Length > 0 || !t.GuestReady; _status.Text = missing.Length > 0 ? missing : t.GuestReady ? "" : $"{Session.PeerName} is not ready yet."; }
        else { _go.Text = t.GuestReady ? Word(4502,"Unready") : Word(2805,"Ready"); _go.Disabled = missing.Length > 0; _status.Text = missing.Length > 0 ? missing : t.GuestReady ? Word(3900,"Waiting for host to launch game...") : ""; }
        _filling = false;
    }
    private static readonly Dictionary<Color,ImageTexture> Swatches = [];
    private static ImageTexture Swatch(Color color) { if (Swatches.TryGetValue(color,out var known)) return known; using var image = Image.CreateEmpty(34,13,false,Image.Format.Rgba8); image.Fill(new Color(0,0,0)); image.FillRect(new(1,1,32,11),color); return Swatches[color] = ImageTexture.CreateFromImage(image); }

    public override void _UnhandledKeyInput(InputEvent input) { if (input is InputEventKey { Pressed: true,Echo: false,Keycode: Key.Escape }) { GetViewport().SetInputAsHandled(); LeaveChosen?.Invoke(); } }
}
