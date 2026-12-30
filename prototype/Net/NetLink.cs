using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Reforged.Simulation;

namespace Reforged.Net;

/// <summary>One message between the two computers. What the fields mean depends on the kind (Is).</summary>
public sealed record NetMessage(string Is)
{
    public string? Text { get; init; }
    public string? Name { get; init; }
    public int A { get; init; }
    public int B { get; init; }
    public int C { get; init; }
    public NetLobby? Lobby { get; init; }
    public SimCommand[]? Orders { get; init; }
    public NetControl[]? Controls { get; init; }
}

/// <summary>A request that takes effect on an agreed tick: a pause, or the game's speed.</summary>
public sealed record NetControl(string Kind,int Value);

/// <summary>A TCP connection to the other computer: whole messages in order, read and written off the game's thread. It keeps
/// itself alive while the game loads, and measures the way there and back.</summary>
public sealed class NetLink : IDisposable
{
    private readonly TcpClient _client; private readonly NetworkStream _stream;
    private readonly BlockingCollection<NetMessage> _out = [];
    private readonly ConcurrentQueue<NetMessage> _in = [];
    private readonly long[] _trips = new long[16]; private int _tripCount;
    private long _heard = Environment.TickCount64; private int _closed;
    private const int Limit = 8*1024*1024;

    public string Address { get; }
    public bool Closed => Volatile.Read(ref _closed) != 0;
    public double SilentSeconds => (Environment.TickCount64-Volatile.Read(ref _heard))/1000.0;
    /// <summary>What three of four recent trips there and back stay under, in milliseconds.</summary>
    public int TripMs { get { lock (_trips) { int n = Math.Min(_tripCount,_trips.Length); return n == 0 ? 0 : (int)_trips.Take(n).Order().ElementAt(n*3/4 < n ? n*3/4 : n-1); } } }
    /// <summary>For tests: holds every message back this long, as a poor network would.</summary>
    public static int TestDelayMs,TestJitterMs;

    public NetLink(TcpClient client)
    {
        _client = client; client.NoDelay = true; _stream = client.GetStream(); Address = ((IPEndPoint)client.Client.RemoteEndPoint!).Address.ToString();
        new Thread(Read) { IsBackground = true,Name = "net read" }.Start(); new Thread(Write) { IsBackground = true,Name = "net write" }.Start();
    }

    public void Send(NetMessage message) { if (!Closed) try { _out.Add(message); } catch (InvalidOperationException) { } }
    public bool Receive(out NetMessage message) => _in.TryDequeue(out message!);

    private void Write()
    {
        long pinged = 0; var late = TestDelayMs > 0 ? new Queue<(long Due,NetMessage Message)>() : null; var random = new Random(1);
        try
        {
            while (true)
            {
                bool any = _out.TryTake(out var message,late != null ? 5 : 250); long now = Environment.TickCount64;
                if (!any && _out.IsCompleted) break;
                if (now-pinged > 1000) { pinged = now; Put(new("ping") { Text = now.ToString() }); }
                if (late == null) { if (any) Put(message!); continue; }
                if (any) late.Enqueue((now+TestDelayMs+random.Next(TestJitterMs+1),message!));
                while (late.Count > 0 && late.Peek().Due <= now) Put(late.Dequeue().Message);
            }
            if (late != null) while (late.Count > 0) Put(late.Dequeue().Message);
            _client.Client.Shutdown(SocketShutdown.Send);
        }
        catch (Exception) { Drop(); } // whatever went wrong with the line, the line is gone
    }

    private void Put(NetMessage message)
    {
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(message),whole = new byte[body.Length+4];
        BinaryPrimitives.WriteInt32LittleEndian(whole,body.Length); body.CopyTo(whole,4); lock (_stream) _stream.Write(whole);
    }

    private void Read()
    {
        var head = new byte[4];
        try
        {
            while (true)
            {
                _stream.ReadExactly(head); int length = BinaryPrimitives.ReadInt32LittleEndian(head); if (length is <= 0 or > Limit) break;
                var body = new byte[length]; _stream.ReadExactly(body); Volatile.Write(ref _heard,Environment.TickCount64);
                var message = JsonSerializer.Deserialize<NetMessage>(body); if (message == null) break;
                if (message.Is == "ping") Send(message with { Is = "pong" });
                else if (message.Is == "pong") { if (long.TryParse(message.Text,out long sent)) lock (_trips) _trips[_tripCount++%_trips.Length] = Environment.TickCount64-sent; }
                else _in.Enqueue(message);
            }
        }
        catch (Exception) { }
        Drop();
    }

    private void Drop() { if (Interlocked.Exchange(ref _closed,1) == 0) { _out.CompleteAdding(); _ = Task.Run(_client.Close); } }

    /// <summary>Says the last words, then hangs up.</summary>
    public void Close(NetMessage? last = null)
    {
        if (Closed) return; if (last != null) Send(last);
        try { _out.CompleteAdding(); } catch (ObjectDisposedException) { }
        _ = Task.Delay(1500).ContinueWith(_ => Drop());
    }
    public void Dispose() => Drop();
}
