using Godot;
using Reforged.Net;
using Reforged.Simulation;

/// <summary>Two copies of the game against each other without people: --net-smoke with --net-host=&lt;map stem&gt; or --net-join[=address], through the
/// real screens. Each side is played by a careless hand of its own (its choices are not shared), and every order goes over the network.</summary>
public partial class Main
{
    private static string NetArg(string name) => OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--"+name+"="))?[(name.Length+3)..] ?? "";
    private static bool NetFlag(string name) => OS.GetCmdlineUserArgs().Contains("--"+name);
    private static bool NetSmoke => NetFlag("net-smoke");
    private static int NetNumber(string name,int otherwise) => int.TryParse(NetArg(name),out int n) ? n : otherwise;
    private static int _netRounds; private int _netStepped; private System.Random? _hand; private long _netFrom,_netWorst,_netLast;

    private async Task NetShot(string name)
    {
        if (NetArg("net-shots") is not { Length: > 0 } folder || DisplayServer.GetName() == "headless") return; for (int i = 0; i < 6; i++) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
        GetViewport().GetTexture().GetImage().SavePng($"{folder}/{(NetArg("net-host").Length > 0 ? "host" : "guest")}-{_netRounds}-{name}.png");
    }
    private async Task NetFrames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); }

    /// <summary>--net-buttons: every way in and out of the two-player screens by their own buttons, and how long each holds the game.</summary>
    private async Task NetButtons()
    {
        while (_mainMenu is not { Visible: true }) await NetFrames(1); await NetFrames(20); await NetShot("menu");
        async Task Press(Node screen,string text,string name) { var key = screen.FindChildren("*","Button",true,false).OfType<Button>().First(b => b.Text == text && b.IsVisibleInTree()); var clock = System.Diagnostics.Stopwatch.StartNew(); key.EmitSignal(BaseButton.SignalName.Pressed); await NetFrames(3); GD.Print($"NETSMOKE {name}: {clock.ElapsedMilliseconds} ms, games {_netGames != null}, lobby {_netLobby != null}, menu {_mainMenu?.Visible}"); }
        string back = Reforged.Presentation.GameText.T("button.back"),create = MissionReport.Word(2206,"Create Game");
        for (int round = 0; round < 3; round++)
        {
            OpenNetGames(); await NetFrames(30); if (round == 0) await NetShot("games"); await Press(_netGames!,create,"create"); if (round == 0) { await NetFrames(20); await NetShot("lobby"); _netLobby!.ChooseSeat(1,3); await NetFrames(10); await NetShot("lobby-bot"); }
            await Press(_netLobby!,back,"leave the lobby"); await NetFrames(20); await Press(_netGames!,back,"back to the menu"); await NetFrames(20);
        }
        GD.Print("NETSMOKE buttons done"); GetTree().Quit();
    }

    /// <summary>Drives the menus.</summary>
    private async void RunNetSmoke()
    {
        NetLink.TestDelayMs = NetNumber("net-delay",0); NetLink.TestJitterMs = NetNumber("net-jitter",0); bool host = NetArg("net-host").Length > 0;
        if (NetFlag("net-buttons")) { await NetButtons(); return; }
        if (_netRounds > 0 && _netLobby == null) { GD.Print("NETSMOKE back at "+(_netGames != null ? "games: "+(_frontBox?.Words.Text ?? "") : "menu")); await NetShot("after"); GetTree().Quit(); return; }
        if (_netLobby == null)
        {
            while (_mainMenu is not { Visible: true }) await NetFrames(1); await NetFrames(30); await NetShot("menu"); OpenNetGames(); await NetFrames(5);
            if (host) { if (NetArg("net-shots").Length > 0) { await NetFrames(30); await NetShot("games-empty"); } NetSession.Host("Artem"); OpenNetLobby(); }
            else
            {
                if (NetArg("net-join") is { Length: > 0 } address) { await JoinNetGame(address,NetSession.Port,"Tanya"); }
                else { while (_netGames!.GamesShown == 0) await NetFrames(1); GD.Print("NETSMOKE found "+_netGames.FirstGame); await NetFrames(10); await NetShot("games"); _netGames.JoinButton.EmitSignal(BaseButton.SignalName.Pressed); }
                for (int i = 0; i < 900 && _netLobby == null; i++) await NetFrames(1); if (_netLobby == null) { GD.Print("NETSMOKE not joined: "+_frontBox?.Words.Text); await NetShot("refused"); GetTree().Quit(1); return; }
            }
        }
        var lobby = _netLobby!; var session = Net!; await NetFrames(5); if (_netRounds > 0) { GD.Print($"NETSMOKE same lobby again, round {_netRounds+1}"); if (_netRounds >= NetNumber("net-rounds",1)) { await NetShot("again"); await Task.Delay(4000); GetTree().Quit(); return; } }
        if (host && _netRounds == 0)
        {
            lobby.ChooseMap(lobby.Maps.First(m => m.Stem.Contains(NetArg("net-host")))); while (!session.HasPeer) await NetFrames(1); var table = session.Lobby!.Table.ToArray(); int bots = NetNumber("net-bots",0); bool together = NetFlag("net-together");
            for (int i = 0; i < table.Length; i++) { if (table[i].Kind == SeatKind.Person) table[i] = table[i] with { Team = together ? 1 : table[i].Who+1,Side = table[i].Who == 0 ? 0 : 1 }; else if (bots-- > 0) table[i] = table[i] with { Kind = SeatKind.Bot,Bot = lobby.Maps.First(m => m.Stem == session.Lobby.Map).Personalities[(i*5+3)%9].Id,Team = 3,Side = i%2 }; else table[i] = table[i] with { Kind = SeatKind.Closed }; }
            session.Share(session.Lobby with { Table = table });
        }
        if (!host) { while (session.Lobby is not { } l || l.Table.All(s => s.Who != 1)) await NetFrames(1); session.Say("Hi! Good or evil?"); await NetFrames(40); await NetShot("lobby"); lobby.Go(); await NetFrames(30); await NetShot("lobby-ready"); return; }
        while (session.Lobby is not { GuestReady: true }) await NetFrames(1); session.Say("I am the light side, you are the dark"); await NetFrames(60); await NetShot("lobby"); lobby.Go();
        if (!session.Playing) GD.Print("NETSMOKE could not launch");
    }

    private void NetSmokeStep()
    {
        // A lone skirmish cut short, to see its end: --solo-end-at=<tick>.
        if (NetNumber("solo-end-at",-1) is > 0 and var end && _world is { MatchOver: false } alone && alone.Tick >= end) { foreach (var site in alone.ConstructionSites.Values.Where(s => s.Team > 0)) site.Health = 0; if (alone.Tick == end) WatchNetSmoke(); }
        if (!NetSmoke || _world is not { } world) return; _netStepped++; long now = System.Diagnostics.Stopwatch.GetTimestamp(); if (_netFrom == 0) { _netFrom = now; _netRounds++; if (NetNumber("net-speed",1) is > 1 and var fast && Net?.Hosting == true) _lockstep?.WishSpeed(fast); }
        else _netWorst = Math.Max(_netWorst,now-_netLast); _netLast = now;
        _hand ??= new System.Random(Net!.Me*977+_netRounds+3); int tick = world.Tick;
        if (_lockstep != null && tick%7 == 0) CarelessHand(world,_hand);
        if (tick == NetNumber("net-pause-at",-1) && Net?.Hosting == true) { NetPause(); _ = Unpause(); }
        if (tick == NetNumber("net-drop-at",-1)) { GD.Print("NETSMOKE vanishing"); OS.Kill(OS.GetProcessId()); }
        if (tick == NetNumber("net-leave-at",-1)) { GD.Print("NETSMOKE leaving"); LeaveNetMatch(); return; }
        if (tick == NetNumber("net-break-at",-1)) world.GrantResources(PlayerTeam,1,0);
        if (tick == NetNumber("net-raze-at",-1)) foreach (var site in world.ConstructionSites.Values.Where(s => s.Team == _people[1])) site.Health = 0;
        if (tick%1200 == 0) GD.Print($"NETSMOKE tick {tick} units {world.ActiveUnits.Count()} orders {world.Commands.Count} checked {_lockstep?.Checked} delay {_lockstep?.Delay} stalls {_lockstep?.StallCount} worst gap {System.Diagnostics.Stopwatch.GetElapsedTime(0,_netWorst).TotalMilliseconds:0} ms");
        if (NetNumber("net-shot-at",-1) == tick) { Net?.Say("Watch the bridge!"); _ = NetShot("battle"); }
        if (tick == NetNumber("net-ticks",3000)) { GD.Print($"NETSMOKE done tick {tick} orders {world.Commands.Count} checked {_lockstep?.Checked} stalls {_lockstep?.StallCount} state {world.StateDigest().GetHashCodeStable()}"); _ = Finish(); }
        async Task Finish() { await Task.Delay(1500); GetTree().Quit(); }
        async Task Unpause() { await NetFrames(60); await NetShot("paused"); GD.Print($"NETSMOKE paused {_paused} at {world.Tick}"); NetPause(); await NetFrames(30); GD.Print($"NETSMOKE running {!_paused} at {world.Tick}"); }
    }

    /// <summary>Presses what the end of a battle puts up, as a person would.</summary>
    private async void WatchNetSmoke()
    {
        while (!_closing)
        {
            await NetFrames(1); if (_netBoxFor is "gone" or "sync" && _netBox is { } box) { string what = _netBoxFor; GD.Print($"NETSMOKE box: {box.Heading} / {box.Words.Text}"); await NetFrames(20); await NetShot(what); box.Choices[^1].Do(); await NetFrames(5); continue; }
            if (_missionEnd?.GetNodeOrNull("OutcomeBox") is not { } told) continue; await NetFrames(20); await NetShot("outcome"); ((BaseButton)told.FindChild("OK",true,false) ?? told.GetChildren().OfType<TextureButton>().First()).EmitSignal(BaseButton.SignalName.Pressed); await NetFrames(200); await NetShot("report");
            GD.Print($"NETSMOKE report at tick {_world!.Tick}: "+string.Join(" | ",_missionReport!.Rows.Select(r => $"{r.Name} {r.Score} {r.Award}"))); if (!NetSmoke) { GetTree().Quit(); return; } _missionReport.Choices[0].Do(); return;
        }
    }

    /// <summary>Orders of every kind a person gives, thrown about.</summary>
    private void CarelessHand(SimWorld world,System.Random hand)
    {
        int me = PlayerTeam; var mine = world.ActiveUnits.Where(u => u.Present && u.Team == me).ToArray(); if (mine.Length == 0) return; T Pick<T>(IReadOnlyList<T> from) => from[hand.Next(from.Count)];
        var workers = mine.Where(u => world.Workers.ContainsKey(u.Definition.Name)).ToArray(); var soldiers = mine.Except(workers).ToArray(); var sites = world.ConstructionSites.Values.Where(s => s.Team == me && s.Health > 0).ToArray();
        switch (hand.Next(9))
        {
            case 0 or 1: if (workers.Length > 0) { var worker = Pick(workers); if (worker.Order == OrderKind.Idle) { var near = world.Resources.Values.Where(r => world.CanGather(me,r.Id)).OrderBy(r => (long)(r.X-worker.X)*(r.X-worker.X)+(long)(r.Z-worker.Z)*(r.Z-worker.Z)).Take(3).ToArray(); if (near.Length > 0) world.Enqueue(me,[worker.Id],OrderKind.Gather,target: Pick(near).Id); } } break;
            case 2 or 3: foreach (var producer in world.Producers.Values.Where(p => p.Team == me)) { int slot = hand.Next(Math.Max(1,producer.Units.Length)); if (world.CanTrain(me,producer.Id,slot,out _)) world.Enqueue(me,[],OrderKind.Train,slot,producer.Id); } break;
            case 4:
                if (workers.Length == 0 || sites.Length == 0) break; var home = Pick(sites); for (int i = 0; i < 12; i++) { string building = Pick(world.PlaceableBuildings); if (!world.CanStartBuilding(me,building,out _)) continue; var (x,z) = world.SitePosition(home); int cell = world.Navigation.Cell(x+hand.Next(-40000,40000),z+hand.Next(-40000,40000)); if (cell < 0 || !world.CanPlaceBuilding(me,building,cell,out _)) continue; world.Enqueue(me,workers.Take(3).Select(w => w.Id),OrderKind.PlaceBuilding,cell,world.PlaceableBuildings.IndexOf(building)); break; } break;
            case 5: foreach (var site in sites) if (world.CanUpgrade(me,site.Id,out _)) { world.Enqueue(me,[],OrderKind.Upgrade,target: site.Id); break; } else for (int t = 0; t < world.Techniques.Count; t++) if (world.CanResearch(me,site.Id,t,out _)) { world.Enqueue(me,[],OrderKind.Research,t,site.Id); break; } break;
            case 6 or 7:
                if (soldiers.Length < 4) break; var foes = world.ConstructionSites.Values.Where(s => s.Health > 0 && s.Team >= 0 && world.Enemies(me,s.Team)).ToArray(); if (foes.Length == 0) break; var (fx,fz) = world.SitePosition(Pick(foes)); int to = world.Navigation.Nearest(Math.Max(0,world.Navigation.Cell(fx,fz)),radius: 60);
                if (to >= 0) world.Enqueue(me,soldiers.Where(_ => hand.Next(3) > 0).Select(u => u.Id),OrderKind.AttackMove,to,queued: hand.Next(4) == 0); break;
            default:
                var hero = soldiers.FirstOrDefault(u => u.Definition.Abilities?.Length > 0); if (hero != null) { int slot = hand.Next(hero.Definition.Abilities!.Length); world.EnqueueAbilityPurchase(me,hero.Id,slot); world.EnqueueAbility(me,[hero.Id],slot,-1); }
                var one = Pick(mine); if (soldiers.Length > 0) world.Enqueue(me,[Pick(soldiers).Id],Pick([OrderKind.Stop,OrderKind.HoldGround,OrderKind.Guard]),one.Node); break;
        }
    }
}
