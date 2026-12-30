using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Reforged.Net;

/// <summary>A game someone hosts on this network.</summary>
public sealed record FoundGame(string Id,string Version,string Name,string Map,int Players,int Seats,int Port)
{
    public string Address { get; init; } = "";
    public long Seen { get; init; }
}

/// <summary>Finding games on the local network: whoever looks for one asks aloud once a second, and every host answers.</summary>
public sealed class NetFinder : IDisposable
{
    public const int Port = 28471;
    private const string Question = "WOTR-REFORGED?";
    private readonly UdpClient _socket; private readonly Func<FoundGame?>? _answer; private readonly Dictionary<string,FoundGame> _found = []; private volatile bool _over;
    /// <summary>What kept the question from going out, if anything did (macOS refuses it until the player allows the local network).</summary>
    public string? Trouble { get; private set; }

    private NetFinder(UdpClient socket,Func<FoundGame?>? answer) { _socket = socket; _answer = answer; new Thread(Listen) { IsBackground = true,Name = "net finder" }.Start(); }

    /// <summary>The host's side; null when the port is taken, and then the game can still be joined by its address.</summary>
    public static NetFinder? Answering(Func<FoundGame?> answer)
    {
        try
        {
            var socket = new UdpClient(AddressFamily.InterNetwork) { ExclusiveAddressUse = false,EnableBroadcast = true }; socket.Client.SetSocketOption(SocketOptionLevel.Socket,SocketOptionName.ReuseAddress,true);
            socket.Client.Bind(new IPEndPoint(IPAddress.Any,Port)); var finder = new NetFinder(socket,answer);
            // One question of its own, so that macOS asks the host about the local network now and not when the guest already waits.
            _ = Task.Run(() => { byte[] words = Encoding.ASCII.GetBytes(Question); try { socket.Send(words,words.Length,new IPEndPoint(IPAddress.Broadcast,Port)); } catch (Exception error) when (error is SocketException or ObjectDisposedException) { } }); return finder;
        }
        catch (SocketException) { return null; }
    }

    public static NetFinder Asking()
    {
        var socket = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true }; socket.Client.Bind(new IPEndPoint(IPAddress.Any,0)); var finder = new NetFinder(socket,null);
        new Thread(finder.Ask) { IsBackground = true,Name = "net asking" }.Start(); return finder;
    }

    public FoundGame[] Games() { long now = Environment.TickCount64; lock (_found) return [.. _found.Values.Where(g => now-g.Seen < 3500).OrderBy(g => g.Name).ThenBy(g => g.Id)]; }

    private void Ask()
    {
        byte[] words = Encoding.ASCII.GetBytes(Question);
        while (!_over)
        {
            int sent = 0; string? trouble = null;
            foreach (var to in Everywhere()) try { _socket.Send(words,words.Length,new IPEndPoint(to,Port)); if (!IPAddress.IsLoopback(to)) sent++; }
                catch (SocketException error) { trouble = error.SocketErrorCode.ToString(); } catch (ObjectDisposedException) { return; }
            Trouble = sent > 0 ? null : trouble ?? "no network"; Thread.Sleep(1000);
        }
    }

    private static IEnumerable<IPAddress> Everywhere()
    {
        yield return IPAddress.Loopback; yield return IPAddress.Broadcast;
        foreach (var (address,mask) in Own())
        {
            byte[] a = address.GetAddressBytes(),m = mask.GetAddressBytes(); yield return new IPAddress(a.Select((b,i) => (byte)(b|~m[i])).ToArray());
        }
    }

    private static List<(IPAddress Address,IPAddress Mask)> Own()
    {
        var own = new List<(IPAddress,IPAddress)>();
        try
        {
            foreach (var card in NetworkInterface.GetAllNetworkInterfaces().Where(c => c.OperationalStatus == OperationalStatus.Up && c.NetworkInterfaceType != NetworkInterfaceType.Loopback))
                foreach (var one in card.GetIPProperties().UnicastAddresses.Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(u.Address)))
                    if (!one.IPv4Mask.Equals(IPAddress.Broadcast) && !one.IPv4Mask.Equals(IPAddress.Any)) own.Add((one.Address,one.IPv4Mask));
        }
        catch (NetworkInformationException) { }
        return own;
    }

    /// <summary>This computer's address on the network, to tell the other player when the game is not found by itself.</summary>
    public static string OwnAddress()
    {
        var own = Own().Select(o => o.Address.ToString()).ToArray();
        return own.FirstOrDefault(a => a.StartsWith("192.168.")) ?? own.FirstOrDefault(a => a.StartsWith("10.") || a.StartsWith("172.")) ?? own.FirstOrDefault() ?? "";
    }

    /// <summary>Waits in short turns and puts the socket away itself. macOS cannot break off a receive that is under way, and closing a socket in the middle of one
    /// from another thread waits for it for ever: the game would stand still as it leaves the list of games.</summary>
    private void Listen() { try { Hear(); } finally { _socket.Dispose(); } }
    private void Hear()
    {
        while (!_over)
            try
            {
                if (!_socket.Client.Poll(150_000,SelectMode.SelectRead)) continue; var from = new IPEndPoint(IPAddress.Any,0); string text = Encoding.UTF8.GetString(_socket.Receive(ref from));
                if (_answer != null) { if (text == Question && _answer() is { } game) { byte[] reply = JsonSerializer.SerializeToUtf8Bytes(game); _socket.Send(reply,reply.Length,from); } }
                else if (JsonSerializer.Deserialize<FoundGame>(text) is { Id.Length: > 0 } heard)
                    lock (_found) { if (!_found.TryGetValue(heard.Id,out var known) || !IPAddress.IsLoopback(from.Address) || known.Address == "127.0.0.1") _found[heard.Id] = heard with { Address = from.Address.ToString(),Seen = Environment.TickCount64 }; else _found[heard.Id] = known with { Name = heard.Name,Map = heard.Map,Players = heard.Players,Seats = heard.Seats,Seen = Environment.TickCount64 }; }
            }
            catch (ObjectDisposedException) { return; }
            catch (Exception error) when (error is SocketException or JsonException) { if (_over) return; Thread.Sleep(20); }
    }

    public void Dispose() => _over = true;
}
