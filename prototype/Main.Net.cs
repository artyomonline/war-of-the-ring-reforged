using Godot;
using Reforged.Net;
using Reforged.Presentation;
using Reforged.Simulation;

/// <summary>Two people in one skirmish over the local network: the way from the main menu to the battle, the battle's shared clock, and what
/// each sees when the other pauses, talks, falls behind or leaves.</summary>
public partial class Main
{
    private int[] _people = [],_alliances = [],_colorChoice = []; private string[] _names = [];
    private Func<int,AiPlayer>? _botOf;
    private Lockstep? _lockstep; private static int _netDelay = 2; private bool _netHeld;
    private CanvasLayer? _netLayer; private NetBox? _netBox; private string _netBoxFor = ""; private LineEdit? _chatLine; private VBoxContainer? _chatLog; private int _chatShown;
    /// <summary>What the list of games says when it opens: why the last session ended.</summary>
    private static string? _netNotice;
    private NetGamesScreen? _netGames; private NetLobbyScreen? _netLobby;
    private bool NetMatch => _people.Length == 2;
    private static NetSession? Net => NetSession.Current;
    private bool PersonPlays(int team) => _people.Contains(team) || team == PlayerTeam;
    private int PeerTeam => _people.First(t => t != PlayerTeam);
    private string SideName(int team) => _names.ElementAtOrDefault(team) is { Length: > 0 } name ? name : team == PlayerTeam ? ReportPlayer() : _world?.AiPlayers.GetValueOrDefault(team) is { } bot ? SetupScreen.BotName(bot.Personality.Id) : $"{GameText.T("setup.player",team+1)}";

    /// <summary>Keeps the connection read whatever the scene does; it hangs on the root, so a reload leaves it.</summary>
    private partial class NetPump : Node { public override void _Process(double delta) => NetSession.Current?.Pump(); }
    private void KeepPumping() { if (GetTree().Root.GetNodeOrNull("NetPump") == null) GetTree().Root.CallDeferred(Node.MethodName.AddChild,new NetPump { Name = "NetPump",ProcessMode = ProcessModeEnum.Always }); }

    // ---- From the menu to the battle ----

    private const string NetFile = "user://network.cfg";
    private static (string Name,string Address) NetRemembered()
    {
        var file = new ConfigFile(); return file.Load(NetFile) == Error.Ok ? (file.GetValue("net","name","").AsString() is { Length: > 0 } name ? name : ReportPlayer(),file.GetValue("net","address","").AsString()) : (ReportPlayer(),"");
    }
    private static void NetRemember(string name,string? address)
    {
        if (AutomatedRun) return; var file = new ConfigFile(); file.Load(NetFile); file.SetValue("net","name",name); if (address != null) file.SetValue("net","address",address); file.Save(NetFile);
    }

    private void OpenNetGames()
    {
        KeepPumping(); _mainMenu?.Hide(); if (_menuScene != null) _menuScene.Visible = false; CloseNetScreens();
        var (name,address) = NetRemembered(); _netGames = new NetGamesScreen { PlayerName = name,LastAddress = address }; _frontEndLayer!.AddChild(_netGames); _audio.HookControls(_netGames);
        _netGames.BackChosen += () => { CloseNetScreens(); _ = OpenMainMenu(); };
        _netGames.HostChosen += name => { NetRemember(name,null); NetSession.Host(name); OpenNetLobby(); };
        _netGames.JoinChosen += (address,port,name) => _ = JoinNetGame(address,port,name);
        if (_netNotice is { } notice) { _netNotice = null; FrontBox(MissionReport.Word(2,"Multiplayer"),notice,true); }
    }

    private NetBox? _frontBox;
    private void FrontBox(string heading,string line,bool ok) { _frontBox?.QueueFree(); _frontBox = null; NetBox box = null!; box = new NetBox { Heading = heading,Line = line,Choices = ok ? [(MissionReport.Word(9015,"OK"),() => { box.QueueFree(); if (_frontBox == box) _frontBox = null; })] : [] }; _frontBox = box; _frontEndLayer!.AddChild(box); _audio.HookControls(box); }
    private void CloseFrontBox() { _frontBox?.QueueFree(); _frontBox = null; }
    private void CloseNetScreens() { _netGames?.QueueFree(); _netGames = null; _netLobby?.QueueFree(); _netLobby = null; CloseFrontBox(); }

    private async Task JoinNetGame(string address,int port,string name)
    {
        string heading = MissionReport.Word(2601,"Join Game"); FrontBox(heading,MissionReport.Word(4565,"Connecting to host"),false);
        var session = await NetSession.Join(address,port,name); if (!IsInstanceValid(this) || _netGames == null) { session?.Leave(); return; }
        if (session == null) { FrontBox(heading,MissionReport.Word(4541,"Could not connect to host")+".\n\n"+MissionReport.Word(4545,"No game found at this address")+$": {address}",true); return; }
        ulong until = Time.GetTicksMsec()+8000; while (session.Lobby == null && session.EndedBy == 0 && Time.GetTicksMsec() < until) { await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); if (_closing) return; }
        if (session.Lobby == null) { string why = session.EndedBy switch { 4547 => MissionReport.Word(4547,"Version error")+". Both computers need the same version of the game.",4548 => MissionReport.Word(4548,"Game is full"),_ => MissionReport.Word(4544,"Timed out waiting") }; session.Leave(); FrontBox(heading,why,true); return; }
        NetRemember(name,port == NetSession.Port ? address : $"{address}:{port}"); OpenNetLobby();
    }

    private void OpenNetLobby()
    {
        KeepPumping(); var session = Net!; _mainMenu?.Hide(); if (_menuScene != null) _menuScene.Visible = false; CloseNetScreens(); session.Playing = false;
        _netLobby = new NetLobbyScreen { Session = session }; _frontEndLayer!.AddChild(_netLobby); _audio.HookControls(_netLobby);
        _netLobby.LeaveChosen += () => { session.Leave(); OpenNetGames(); };
        session.Launched -= LaunchNetMatch; session.Launched += LaunchNetMatch;
        TreeExiting += () => session.Launched -= LaunchNetMatch;
    }

    /// <summary>The host's word that the battle begins: both computers make the same match of the lobby's table.</summary>
    private void LaunchNetMatch(NetMessage go)
    {
        var lobby = go.Lobby!; var map = _netLobby!.Maps.First(m => m.Available && m.Stem == lobby.Map); int[] Seats(Func<NetSeat,bool> which) => [.. Enumerable.Range(0,lobby.Table.Length).Where(i => which(lobby.Table[i]))];
        int host = Seats(s => s.Who == 0)[0],guest = Seats(s => s.Who == 1)[0]; _netDelay = go.B;
        var setup = new SkirmishSetup(map.Cache!,map.Title,Net!.Hosting ? host : guest,[.. lobby.Table.Select(s => s.Kind == SeatKind.Bot ? s.Bot : "")],Seats(s => s.Kind is SeatKind.Open or SeatKind.Closed),1,go.A,
            [.. lobby.Table.Select(s => s.Side switch { 1 => SimWorld.Evil,2 => SimWorld.RandomSide,_ => SimWorld.Good })],FogOfWar: lobby.Fog,People: [host,guest],Teams: [.. lobby.Table.Select(s => s.Team)],Colors: [.. lobby.Table.Select(s => s.Color)],
            Names: [.. lobby.Table.Select(s => s.Kind == SeatKind.Person ? lobby.Names[s.Who] : "")]);
        _ = Start();
        async Task Start()
        {
            _chosenSetup = setup; ShowLoadingScreen(setup.Map); await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); await ReloadWithAudio();
        }
    }

    private void ChooseTeamColors()
    {
        if (_colorChoice.Length == 0) return; var all = _teamColors; _teamColors = [.. all.Select((c,team) => team < _colorChoice.Length && _colorChoice[team] < all.Length ? all[_colorChoice[team]] : c)];
    }

    /// <summary>Sides of one team are allies from the first tick.</summary>
    private void SealAlliances()
    {
        if (_alliances.Length == 0) return; var sides = _world!.Contenders.ToArray();
        foreach (int a in sides) foreach (int b in sides) if (a < b && _alliances[a] == _alliances[b]) _world.SetFriendly(a,b,1,true);
    }

    /// <summary>Behind the loading screen: waits until the other computer has loaded too, and checks that both start from the same battle.</summary>
    private async Task MeetPeer()
    {
        KeepPumping(); if (Net is not { } session || session.EndedBy != 0) { LeaveForGames(PeerGoneText()); throw new OperationCanceledException("The other player is gone"); }
        string mine = _world!.StateDigest().GetHashCodeStable(); session.Send(new("loaded") { Text = mine }); if (_loadingScreen != null) _loadingScreen.Step = MissionReport.Word(4550,"Waiting for peers");
        while (session.PeerLoaded == null && session.EndedBy == 0) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
        if (session.EndedBy != 0) { LeaveForGames(PeerGoneText()); throw new OperationCanceledException("The other player is gone"); }
        if (session.PeerLoaded != mine) { string text = string.Format(MissionReport.Word(4592,"The host's version of the {0} map is different from yours."),_mapName); session.Leave(); LeaveForGames(text); throw new OperationCanceledException(text); }
        _lockstep = new Lockstep(session,_world,_netDelay); _speed = 1; _lockstep.SpeedChanged += speed => { SetSpeed(speed); ChatNote($"Game speed: {speed}x"); }; _lockstep.PauseChanged += ShowNetPause; _chatShown = session.Chat.Count;
        if (NetSmoke) WatchNetSmoke();
        GD.Print($"NET together, delay {_netDelay} ticks, I am {(session.Hosting ? "host" : "guest")} team {PlayerTeam}");
    }

    private string PeerGoneText()
    {
        string name = Net?.LostName is { Length: > 0 } lost ? lost : Net?.PeerName ?? ""; return Net?.EndedBy switch { 4523 when _world == null || name.Length == 0 => MissionReport.Word(4523,"Host has cancelled the session")+".",4523 or 5470 => string.Format(MissionReport.Word(5470,"{0} has left the session."),name),_ => $"{name}: "+MissionReport.Word(4527,"Dropped, No response")+"." };
    }
    private void LeaveForGames(string? why) { _netNotice = why; _lockstep?.Stop(); _lockstep = null; Net?.Leave(); _nextScreen = FrontEndScreen.NetGames; _chosenSetup = null; _ = ReloadWithAudio(); }
    /// <summary>After the battle: both come back to the same lobby, ready for another.</summary>
    private void ReturnToNetLobby() { if (Net is not { EndedBy: 0 } session) { LeaveForGames(Net != null ? PeerGoneText() : null); return; } session.Playing = false; _nextScreen = FrontEndScreen.NetLobby; _chosenSetup = null; _ = ReloadWithAudio(); }

    // ---- The battle's clock ----

    /// <summary>Every physics frame, paused or not: hears the other side, and notices when it is gone.</summary>
    private void NetListen()
    {
        if (_lockstep is not { } clock) return; Net?.Pump(); clock.Hear();
        if (Net is not { EndedBy: 0 }) { PeerGone(); return; }
        if (clock.Diverged >= 0) { Diverge(clock.Diverged); return; }
        double stalled = clock.Paused ? 0 : clock.StalledSeconds; if (stalled < .001) _netHeld = false;
        if (stalled > 1.2) { ShowNetBox("wait",$"Waiting for {Net!.PeerName}","",(GameText.T("menu.exit_to_main"),LeaveNetMatch)); if (_netBox != null) _netBox.Words.Text = $"No word from the other computer for {(int)stalled} s. The battle goes on as soon as it answers; after 25 s it goes on without it."; }
        else if (_netBoxFor == "wait") CloseNetBox();
    }
    private int NetBurst() => _lockstep!.Burst;
    private bool NetReady() { bool ready = _lockstep!.Ready(PeerTeam,PlayerTeam); _netHeld = !ready; return ready; }
    private void NetPlayed() { _lockstep?.Played(); NetSmokeStep(); }

    /// <summary>In a game of two a pause is asked for, and falls on both at the same tick; the keys of a lone game do nothing by themselves.</summary>
    private bool NetPause() { if (_lockstep is not { } clock) return NetMatch && _outcomeShown; clock.WishPause(!clock.Paused); return true; }
    private bool NetSpeed(int speed) { if (_lockstep is not { } clock) return false; if (speed <= 4) clock.WishSpeed(speed); return true; }
    private void ShowNetPause()
    {
        bool paused = _lockstep!.Paused; SetPaused(paused); if (!paused) { if (_netBoxFor == "pause") CloseNetBox(); return; }
        ShowNetBox("pause",MissionReport.Word(5100,"Multiplayer Game Is Paused!"),_lockstep.PausedByPeer ? $"{Net!.PeerName} paused the game." : "",(GameText.T("menu.resume"),() => _lockstep?.WishPause(false)));
    }

    private CanvasLayer NetLayer { get { if (_netLayer == null) { _netLayer = new CanvasLayer { Layer = 13 }; AddChild(_netLayer); } return _netLayer; } }
    private void ShowNetBox(string what,string heading,string line,params (string,Action)[] choices)
    {
        if (_netBoxFor == what) return; CloseNetBox(); _netBoxFor = what; _netBox = new NetBox { Heading = heading,Line = line,Choices = choices,Aside = what is "pause" or "wait" }; NetLayer.AddChild(_netBox); _audio.HookControls(_netBox);
    }
    private void CloseNetBox() { _netBox?.QueueFree(); _netBox = null; _netBoxFor = ""; }
    private void LeaveNetMatch() { _lockstep?.Stop(); _lockstep = null; Net?.Leave(); ReturnToMainMenu(); }

    /// <summary>The other player left or fell silent. With no enemy left the battle is won; otherwise a bot takes the side over and the battle goes on here alone.</summary>
    private void PeerGone()
    {
        string why = PeerGoneText(); int theirs = PeerTeam; _lockstep!.Stop(); _lockstep = null; _netHeld = false; Net?.Leave(); if (_paused) SetPaused(false); CloseNetBox(); var world = _world!; GD.Print($"NET gone: {why}");
        if (world.MatchOver) return; string ok = MissionReport.Word(9015,"OK");
        bool others = world.Contenders.Any(t => t != theirs && !world.DefeatedTeams.Contains(t) && world.Enemies(PlayerTeam,t));
        if (!others) { _outcomeShown = true; SetPaused(true); ShowNetBox("gone",MissionReport.Word(2400,"Multiplayer Game"),why,(ok,() => { CloseNetBox(); ShowSkirmishEnd(true); })); return; }
        if (_botOf != null && !world.AiPlayers.ContainsKey(theirs) && !world.DefeatedTeams.Contains(theirs)) { world.AiPlayers.Add(theirs,_botOf(theirs)); world.AggressiveIdleTeams.Add(theirs); }
        SetPaused(true); ShowNetBox("gone",MissionReport.Word(2400,"Multiplayer Game"),why+" The computer takes over that side.",(ok,() => { CloseNetBox(); SetPaused(false); }));
    }

    private void Diverge(int tick)
    {
        _lockstep!.Stop(); _lockstep = null; SetPaused(true); string file = ProjectSettings.GlobalizePath($"user://net-difference-{tick}.txt"); try { File.WriteAllText(file,$"tick {tick}, seen at {_world!.Tick}, {(Net!.Hosting ? "host" : "guest")}\n"+_world.StateDigest()); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        GD.PushError($"NET the two battles differ since tick {tick}"); _outcomeShown = true;
        ShowNetBox("sync",MissionReport.Word(4524,"Dropped, Bad Sync Data"),"The two computers no longer show the same battle, so it cannot go on.",(MissionReport.Word(9015,"OK"),ReturnToNetLobby));
    }

    // ---- Talking ----

    private bool OpenChat()
    {
        if (!NetMatch || Net is not { EndedBy: 0 } || _outcomeShown) return false; if (_chatLine != null) return true;
        var view = GetViewport().GetVisibleRect().Size; float high = Math.Min(view.Y,view.X*.75f),wide = high*4/3; // InGameChat.lsr: .114, .639, .773 x .067
        _chatLine = new LineEdit { MaxLength = 200,Position = new((view.X-wide)/2+.114f*wide,(view.Y-high)/2+.639f*high),Size = new(.773f*wide,.05f*high),PlaceholderText = MissionReport.Word(2209,"Chat"),ContextMenuEnabled = false }; NetPage.Dress(_chatLine); _chatLine.AddThemeFontSizeOverride("font_size",(int)(.026f*high));
        NetLayer.AddChild(_chatLine); _chatLine.GrabFocus();
        _chatLine.TextSubmitted += text => { Net?.Say(text); CloseChat(); }; _chatLine.GuiInput += input => { if (input is InputEventKey { Pressed: true,Keycode: Key.Escape }) { _chatLine.AcceptEvent(); CloseChat(); } };
        return true;
    }
    private void CloseChat() { _chatLine?.QueueFree(); _chatLine = null; }

    /// <summary>A line at the left above the console, for ten seconds.</summary>
    private void ChatNote(string text,Color? color = null)
    {
        var view = GetViewport().GetVisibleRect().Size; if (_chatLog == null) { _chatLog = new VBoxContainer { Position = new(view.X*.015f,view.Y*.12f),MouseFilter = Control.MouseFilterEnum.Ignore }; NetLayer.AddChild(_chatLog); }
        var line = new Label { Text = text,MouseFilter = Control.MouseFilterEnum.Ignore,CustomMinimumSize = new(view.X*.5f,0),AutowrapMode = TextServer.AutowrapMode.WordSmart }; InstallArt.Letter(line,Math.Max(12,(int)(view.Y*.022f)),color ?? new Color("efe4c8")); _chatLog.AddChild(line); while (_chatLog.GetChildCount() > 8) { var first = _chatLog.GetChild(0); _chatLog.RemoveChild(first); first.QueueFree(); }
        var fade = line.CreateTween(); fade.TweenInterval(10); fade.TweenProperty(line,"modulate:a",0f,1.5); fade.TweenCallback(Callable.From(line.QueueFree));
    }

    private void PresentNet()
    {
        if (!NetMatch || Net is not { } session) return;
        for (; _chatShown < session.Chat.Count; _chatShown++) { var (name,text) = session.Chat[_chatShown]; if (name.Length > 0) ChatNote($"{name}: {text}",TeamColor(name == session.MyName ? PlayerTeam : PeerTeam).Lightened(.45f)); }
        // Down but not out: an ally still fights.
        if (!_told && !_outcomeShown && _world is { MatchOver: false } world && world.DefeatedTeams.Contains(PlayerTeam)) { _told = true; ChatNote(MissionReport.Word(4702,"You have been defeated!")+" Your ally fights on.",new Color("e08a6a")); }
    }
    private bool _told;

    // ---- The end of a skirmish, alone or with company ----

    /// <summary>The original's box and its score table, as after a mission.</summary>
    private void ShowSkirmishEnd(bool won)
    {
        GD.Print($"SKIRMISH over at {_world!.Tick}: {(won ? "won" : "lost")}"); var layer = new CanvasLayer { Layer = 14 }; AddChild(layer); _missionEnd = new Control { MouseFilter = Control.MouseFilterEnum.Stop }; layer.AddChild(_missionEnd); _missionEnd.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect); CloseChat();
        TellOutcome(won ? MissionReport.Word(4602,"You won!") : MissionReport.Word(4702,"You lost!"),() =>
        {
            _hud.Visible = false; var world = _world!; int seconds = world.Tick/SimWorld.TicksPerSecond; string time = seconds >= 3600 ? $"{seconds/3600}:{seconds/60%60:00}:{seconds%60:00}" : $"{seconds/60}:{seconds%60:00}";
            var rows = MissionReport.Judge(world.Contenders.Take(8).Select(t => new ReportRow(SideName(t),world.FactionOf(t) == SimWorld.Evil,TeamDeeds(t))),_installModels!.Value.Db);
            (string,Action)[] choices = NetMatch ? [(MissionReport.Word(9023,"Continue"),ReturnToNetLobby),(MissionReport.Word(4,"Main Menu"),LeaveNetMatch)]
                : [(MissionReport.Word(9023,"Continue"),FromSetup ? ReturnToSetup : ReturnToMainMenu),(MissionReport.Word(4,"Main Menu"),ReturnToMainMenu),("Restart",() => { _missionEnd.QueueFree(); _ = ReloadWithAudio(); })];
            _missionReport = new MissionReport { Name = "Report",Rows = rows,Choices = choices,Notes = [$"{MissionReport.Word(1417,"Map:")} {_mapName}",$"{MissionReport.Word(1412,"Game Type:")} {MissionReport.Word(4401,"Razing")}",$"{MissionReport.Word(302,"Total Game Time:")} {time}"] };
            _missionEnd.AddChild(_missionReport); _audio.HookControls(_missionReport);
        });
    }
}

internal static class StableText
{
    /// <summary>The same words give the same mark on every computer (string.GetHashCode does not).</summary>
    public static string GetHashCodeStable(this string text) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..24];
}
