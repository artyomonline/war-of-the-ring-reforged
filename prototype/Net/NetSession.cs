using System.Net;
using System.Net.Sockets;

namespace Reforged.Net;

public enum SeatKind { Open,Closed,Person,Bot }

/// <summary>One row of the lobby. Who: the person in it (0 the host, 1 the guest). Side: 0 good, 1 evil, 2 random. Team: players of one number are allies.</summary>
public sealed record NetSeat(SeatKind Kind,int Who = -1,string Bot = "",int Side = 0,int Color = 0,int Team = 1);

/// <summary>What the lobby shows; the host keeps it and sends it whole whenever it changes.</summary>
public sealed record NetLobby(string Map,string Title,int Seats,NetSeat[] Table,bool Fog,string[] Names,bool GuestReady);

/// <summary>Two people's game from the lobby to the end of the battle, and on to the next. It outlives the scene, which reloads for every battle.</summary>
public sealed class NetSession
{
    public const int Port = 28470;
    /// <summary>Both must run the same build: a different one may play the same orders differently.</summary>
    public const string Version = "v21";
    public static NetSession? Current { get; private set; }

    public bool Hosting { get; }
    public int Me => Hosting ? 0 : 1;
    public string Id { get; } = Guid.NewGuid().ToString("N");
    public string MyName { get; }
    public string PeerName { get; private set; } = "";
    public bool HasPeer => _link is { Closed: false } && PeerName.Length > 0;
    public NetLink? Link => _link;
    public NetLobby? Lobby { get; private set; }
    public List<(string Name,string Text)> Chat { get; } = [];
    /// <summary>Goes up with every change a screen should show.</summary>
    public int Changes { get; private set; }
    /// <summary>Why the session ended: a number of the original's Menu texts, or 0 while it runs.</summary>
    public int EndedBy { get; private set; }
    public int BoundPort { get; private set; }
    public bool Playing { get; set; }
    /// <summary>Messages of the battle, for whoever plays it.</summary>
    public Queue<NetMessage> Battle { get; } = [];
    public event Action<NetMessage>? Launched;
    private NetLink? _link; private TcpListener? _listener; private NetFinder? _finder; private readonly System.Collections.Concurrent.ConcurrentQueue<NetLink> _arrivals = []; private readonly List<NetLink> _doors = [];
    private volatile FoundGame? _shown; private volatile bool _left;

    private NetSession(bool hosting,string name) { Hosting = hosting; MyName = name; }

    public static NetSession Host(string name)
    {
        Current?.Leave(); var session = new NetSession(true,name);
        for (int port = Port; ; port++)
            try { session._listener = new TcpListener(IPAddress.Any,port); session._listener.Start(); session.BoundPort = port; break; }
            catch (SocketException) when (port < Port+20) { }
        session._finder = NetFinder.Answering(() => session._shown);
        var listener = session._listener;
        new Thread(() => { 
            // In short turns, as NetFinder listens: macOS does not wake a door-keeper whose door is taken away.
            try { while (!session._left) if (listener.Pending()) session._arrivals.Enqueue(new NetLink(listener.AcceptTcpClient())); else Thread.Sleep(40); } catch (Exception error) when (error is SocketException or ObjectDisposedException or InvalidOperationException) { } finally { listener.Stop(); } }) { IsBackground = true,Name = "net door" }.Start();
        return Current = session;
    }

    /// <summary>Knocks at a host's door; its answer comes with Pump: a lobby, or a refusal in EndedBy.</summary>
    public static async Task<NetSession?> Join(string address,int port,string name)
    {
        var client = new TcpClient(AddressFamily.InterNetwork);
        try { using var patience = new CancellationTokenSource(6000); await client.ConnectAsync(address,port,patience.Token); }
        catch (Exception error) when (error is SocketException or OperationCanceledException or ArgumentException) { client.Dispose(); return null; }
        Current?.Leave(); var session = new NetSession(false,name) { _link = new NetLink(client) };
        session._link.Send(new("hello") { Name = name,Text = Version }); return Current = session;
    }

    public void Say(string text)
    {
        text = text.Trim(); if (text.Length == 0) return; if (text.Length > 200) text = text[..200];
        Chat.Add((MyName,text)); Changes++; _link?.Send(new("chat") { Text = text });
    }

    /// <summary>The host's new table; whoever joined sees it at once, and has to agree to it again.</summary>
    public void Share(NetLobby lobby,bool keepReady = false)
    {
        Lobby = lobby with { Names = [MyName,PeerName],GuestReady = keepReady && lobby.GuestReady }; Changes++; if (HasPeer) _link!.Send(new("lobby") { Lobby = Lobby }); Announce();
    }

    /// <summary>The guest's wish: the host decides and answers with a new table.</summary>
    public void Ask(string what,int value = 0) { if (!Hosting) _link?.Send(new("ask") { Text = what,A = value }); }
    public event Action<string,int>? Asked;
    /// <summary>The host's screen seats whoever came.</summary>
    public event Action? PeerCame,PeerLeft;

    public void Launch(int seed,int delay) { var go = new NetMessage("launch") { A = seed,B = delay,Lobby = Lobby }; _link?.Send(go); Playing = true; Battle.Clear(); PeerLoaded = null; Announce(); Launched?.Invoke(go); }
    public void Send(NetMessage message) => _link?.Send(message);

    public void Announce() => _shown = Lobby is { } l && !Playing && !HasPeer ? new(Id,Version,MyName,l.Title,l.Table.Count(s => s.Kind is SeatKind.Person or SeatKind.Bot),l.Seats,BoundPort) : null;

    /// <summary>Once a frame, on the game's thread.</summary>
    public void Pump()
    {
        while (_arrivals.TryDequeue(out var door)) _doors.Add(door);
        foreach (var door in _doors.ToArray())
        {
            if (door.Closed || door.SilentSeconds > 8) { door.Dispose(); _doors.Remove(door); continue; }
            if (!door.Receive(out var first)) continue; _doors.Remove(door);
            if (first.Is != "hello") { door.Dispose(); continue; }
            if (first.Text != Version) { door.Close(new("refused") { A = 4547 }); continue; }
            if (HasPeer || Playing) { door.Close(new("refused") { A = 4548 }); continue; }
            _link?.Dispose(); _link = door; PeerName = Clean(first.Name); door.Send(new("welcome") { Name = MyName }); Battle.Clear(); Chat.Add(("",$"+{PeerName}")); PeerCame?.Invoke(); Announce(); Changes++;
        }
        if (_link is not { } link) return;
        while (link.Receive(out var message))
            switch (message.Is)
            {
                case "welcome": PeerName = Clean(message.Name); Changes++; break;
                case "refused": EndedBy = message.A; Changes++; break;
                case "lobby": if (!Hosting && message.Lobby is { } lobby) { Lobby = lobby; Changes++; } break;
                case "chat": Chat.Add((PeerName,Clean(message.Text,200))); Changes++; break;
                case "ask": if (Hosting) Asked?.Invoke(message.Text ?? "",message.A); break;
                case "launch": if (!Hosting && message.Lobby != null) { Lobby = message.Lobby; Playing = true; Battle.Clear(); PeerLoaded = null; Launched?.Invoke(message); } break;
                case "bye": Gone(Hosting ? 5470 : 4523); return;
                case "loaded": PeerLoaded = message.Text ?? ""; break;
                default: Battle.Enqueue(message); break;
            }
        if (EndedBy == 0 && (link.Closed || link.SilentSeconds > 25)) Gone(4527);
    }

    private static string Clean(string? text,int longest = 24) { text = new string([.. (text ?? "").Where(c => !char.IsControl(c))]).Trim(); return text.Length == 0 ? "Player" : text.Length > longest ? text[..longest] : text; }

    /// <summary>The other computer's battle as it stood once loaded; null until it is.</summary>
    public string? PeerLoaded { get; private set; }

    private void Gone(int why)
    {
        _link?.Dispose(); _link = null; string who = PeerName; PeerName = ""; LostName = who; Changes++;
        // A host whose guest left keeps the lobby open for another.
        if (Hosting && !Playing) { Chat.Add(("",$"-{who}")); PeerLeft?.Invoke(); Announce(); return; }
        EndedBy = why;
    }
    public string LostName { get; private set; } = "";

    public void Leave()
    {
        _link?.Close(new("bye")); _finder?.Dispose(); _left = true; foreach (var door in _doors) door.Dispose(); if (Current == this) Current = null;
    }
}
