using System.Security.Cryptography;
using System.Text;
using Reforged.Simulation;

namespace Reforged.Net;

/// <summary>Two people in one battle. Each computer plays the whole battle itself; only orders travel. An order given now is played a few
/// ticks later on both, and no tick is played before both sides' orders for it are known, so the two battles stay the same. Every five
/// seconds the two compare their state.</summary>
public sealed class Lockstep
{
    private readonly NetSession _session; private readonly SimWorld _world; private readonly bool _first; private const int Least = 2;
    private readonly List<SimCommand> _given = []; private readonly List<NetControl> _wishes = [];
    private readonly Dictionary<int,(SimCommand[] Orders,NetControl[] Controls)> _mine = [],_theirs = [];
    private readonly Dictionary<int,string> _states = [],_theirStates = [];
    private int _sent = -1,_heard = -1,_peerTick,_stalls,_calmSince,_resumedAt = -1,_pausedAt = -1; private readonly HashSet<int> _resumes = [];
    private long _stalledSince;

    public const int CheckTicks = 100;
    /// <summary>How many ticks an order of mine waits.</summary>
    public int Delay { get; private set; }
    public int Speed { get; private set; } = 1;
    public bool Paused => _pausedAt >= 0;
    /// <summary>Whether the other side called the pause that holds now.</summary>
    public bool PausedByPeer { get; private set; }
    public double StalledSeconds => _stalledSince == 0 ? 0 : (Environment.TickCount64-_stalledSince)/1000.0;
    /// <summary>The tick after which the two battles were found to differ, or -1.</summary>
    public int Diverged { get; private set; } = -1;
    public int Checked { get; private set; }
    public int StallCount { get; private set; }
    public event Action<int>? SpeedChanged;
    public event Action? PauseChanged;

    public Lockstep(NetSession session,SimWorld world,int delay)
    {
        _session = session; _world = world; _first = session.Hosting; Delay = Math.Clamp(delay,Least,8); world.Relay = _given.Add; Send();
    }

    public void WishPause(bool pause)
    {
        if (pause == Paused) return;
        if (pause) { if (!_wishes.Any(w => w.Kind == "pause")) _wishes.Add(new("pause",1)); return; }
        _session.Send(new("resume") { A = _pausedAt }); Resume(_pausedAt);
    }
    public void WishSpeed(int speed) { _wishes.RemoveAll(w => w.Kind == "speed"); _wishes.Add(new("speed",speed)); }

    private void Resume(int tick) { if (_pausedAt == tick) { _resumedAt = tick; _pausedAt = -1; _stalledSince = 0; PauseChanged?.Invoke(); } else _resumes.Add(tick); }

    /// <summary>Sends what was given since the last time, for the first tick not promised yet, and promises no more until the delay's end.</summary>
    private void Send()
    {
        int through = _world.Tick+Delay*Speed; if (through <= _sent) return;
        SimCommand[] orders = [.. _given]; NetControl[] controls = [.. _wishes]; _given.Clear(); _wishes.Clear(); int from = _sent+1;
        if (orders.Length > 0 || controls.Length > 0) _mine[from] = (orders,controls);
        _sent = through; _session.Send(new("orders") { A = from,B = through,C = _world.Tick,Orders = orders.Length > 0 ? orders : null,Controls = controls.Length > 0 ? controls : null });
    }

    /// <summary>Takes in what came; once a physics frame.</summary>
    public void Hear()
    {
        while (_session.Battle.TryDequeue(out var message))
            switch (message.Is)
            {
                case "orders":
                    if (message.A != _heard+1 || message.B < message.A) break;
                    if (message.Orders != null || message.Controls != null) _theirs[message.A] = (message.Orders ?? [],message.Controls ?? []);
                    _heard = message.B; _peerTick = Math.Max(_peerTick,message.C); break;
                case "resume": Resume(message.A); break;
                case "state": _theirStates[message.A] = message.Text ?? ""; Compare(message.A); break;
                case "slower": Delay = Math.Min(Delay+1,10); break;
                case "quicker": Delay = Math.Max(Delay-1,Least); break;
            }
    }

    /// <summary>How many ticks this physics frame should play: the speed's, and as many again while the other computer is ahead.</summary>
    public int Burst => Paused ? 0 : _peerTick > _world.Tick ? Speed*2 : Speed;

    /// <summary>Gives the world both sides' orders for its tick; false while the other side's are not here.</summary>
    public bool Ready(int theirTeam,int myTeam)
    {
        if (Paused || Diverged >= 0) return false; int tick = _world.Tick;
        if (tick > _heard)
        {
            if (_stalledSince == 0) { _stalledSince = Environment.TickCount64; StallCount++; if (tick > 40) _stalls++; }
            if (_stalls >= 3) { _stalls = 0; _calmSince = tick; _session.Send(new("slower")); }
            return false;
        }
        _stalledSince = 0; if (tick-_calmSince > 60*SimWorld.TicksPerSecond) { _calmSince = tick; if (_stalls == 0) _session.Send(new("quicker")); _stalls = 0; }
        void Give(Dictionary<int,(SimCommand[] Orders,NetControl[] Controls)> side,int team) { if (side.TryGetValue(tick,out var given)) foreach (var order in given.Orders) if (order.Team == team) _world.Deliver(order); }
        if (_first) { Give(_mine,myTeam); Give(_theirs,theirTeam); } else { Give(_theirs,theirTeam); Give(_mine,myTeam); }
        return true;
    }

    /// <summary>After a tick was played: its pauses and speeds, the comparison, and the next orders on their way.</summary>
    public void Played()
    {
        int played = _world.Tick-1; int speed = Speed; bool pause = false,byPeer = false;
        // Both computers go through the host's wishes first.
        foreach (var (side,peer) in _first ? new[] { (_mine,false),(_theirs,true) } : [(_theirs,true),(_mine,false)])
        {
            if (!side.Remove(played,out var given)) continue;
            foreach (var wish in given.Controls) if (wish.Kind == "speed" && wish.Value is 1 or 2 or 4) speed = wish.Value; else if (wish.Kind == "pause" && (_resumedAt < 0 || played > _resumedAt+20)) { if (!pause) byPeer = peer; pause = true; }
        }
        if (speed != Speed) { Speed = speed; SpeedChanged?.Invoke(speed); }
        if (_world.Tick%CheckTicks == 0)
        {
            string state = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(_world.StateDigest())))[..24]; _states[_world.Tick] = state; _session.Send(new("state") { A = _world.Tick,Text = state }); Compare(_world.Tick);
        }
        Send();
        if (!pause) return;
        PausedByPeer = byPeer; _pausedAt = played; if (_resumes.Remove(played)) { _resumedAt = played; _pausedAt = -1; return; }
        PauseChanged?.Invoke();
    }

    private void Compare(int tick)
    {
        if (!_states.TryGetValue(tick,out var mine) || !_theirStates.TryGetValue(tick,out var theirs)) return;
        _states.Remove(tick); _theirStates.Remove(tick); if (mine == theirs) Checked = tick; else if (Diverged < 0) Diverged = tick;
    }

    public void Stop() => _world.Relay = null;
}
