using Godot;
using N = System.Numerics;

namespace Reforged.Rendering;

/// <summary>Mac fork: one running effect. A port of the original's particles: emitters give birth by their keys (0x64a15e, 0x64a8a3, 0x64b186,
/// 0x64b851), every particle moves by its own keys (gravity, push, drag, homing, orbit, wobble, jitter, bounces: 0x647fdd), changes size, colour,
/// picture and frame by its keys (0x64eaf9, 0x64674f, 0x646b8e), turns to the camera, its way or the ground (0x64fc82), and at its end or on the
/// ground becomes another or starts an emitter of its own (0x64f1ec, 0x64f52e). All in the original's axes: x, y on the ground, z up.</summary>
public partial class EffectNode : Node3D
{
    private const float Tau = MathF.Tau;
    private static readonly List<EffectNode> Running = [];
    private static readonly N.Vector3 X = N.Vector3.UnitX,Y = N.Vector3.UnitY,Z = N.Vector3.UnitZ;
    private static int _made;

    private class Body
    {
        public required SourceEffects.Motion Motion; public Emitter? Of; public float Born,Life,Last; public int Seed,KeySeed;
        public N.Vector3 At,Speed,Orbit,Seat,World,Normal = Y,Way = Y; public N.Quaternion Axes = N.Quaternion.Identity,Turned = N.Quaternion.Identity;
        public float Roll,Angle,Phase,Slowed; public int Hits; public bool Stuck,Sliding,Settled; public N.Vector3 JitterFrom,JitterTo; public float JitterAt,JitterFor;
        public N.Vector3 RollAxis = Y; public int Facing;
    }
    private sealed class Particle : Body { public required SourceEffects.Look Look; public bool Dead; public int Key = -1; public float FrameFrom; public int FrameMs,FrameStart,Turn,Mirror; public N.Vector2 Scroll; }
    private sealed class Emitter
    {
        public required SourceEffects.Source Source; public float Start,Lasts,Next,Spin; public float Stopped = float.MaxValue; public bool On = true,Done; public int Round,Spaced; public float Was;
        public readonly List<Particle> Parts = []; public Body? Mover; public N.Vector3 At; public N.Quaternion Turn = N.Quaternion.Identity;
        public SourceEffects.Ribbon? Ribbon; public readonly List<(float Time,N.Vector3 At,N.Vector3 Side)> Path = []; public MeshInstance3D? Band;
    }

    private SourceEffects _book = null!; private SourceEffects.Effect _effect = null!; private Color? _team; private bool _once,_drape,_warm;
    private readonly List<Emitter> _emitters = []; private Random _dice = new(1); private float _now,_start,_hidden; private bool _begun; private Vector3 _seenAt;
    private N.Vector3 _root; private N.Quaternion _turn = N.Quaternion.Identity;
    /// <summary>The drawing order of its pictures.</summary>
    public int Priority { get; set; }

    public EffectNode() { }
    internal EffectNode(SourceEffects book,SourceEffects.Effect effect,Color? team,bool once,float delay,bool drape,bool warm)
    { _book = book; _effect = effect; _team = team; _once = once; _drape = drape; _warm = warm; _now = -delay; _dice = new(unchecked(++_made*7919)); }
    private readonly record struct Pattern(SourceEffects Book,SourceEffects.Effect Effect,Color? Team,bool Once,bool Drape,bool Warm,int Priority);
    private static readonly List<Pattern> Patterns = []; private static readonly Dictionary<Pattern,int> PatternOf = [];
    /// <summary>A model that carries effects may be copied (a missile is a copy of its pattern): the copy keeps the number under which they were told and begins its own.</summary>
    internal EffectNode Told() { var pattern = new Pattern(_book,_effect,_team,_once,_drape,_warm,Priority); if (!PatternOf.TryGetValue(pattern,out int key)) { PatternOf[pattern] = key = Patterns.Count; Patterns.Add(pattern); } SetMeta("pattern",key); return this; }
    private void Recall()
    {
        if (_effect != null || !HasMeta("pattern") || GetMeta("pattern").AsInt32() is var key && key >= Patterns.Count) return; (_book,_effect,_team,_once,_drape,_warm,Priority) = Patterns[key]; _dice = new(unchecked(++_made*7919));
        foreach (var child in GetChildren()) child.QueueFree();
    }

    public override void _EnterTree() { Recall(); if (_effect != null) Running.Add(this); }
    public override void _ExitTree() => Running.Remove(this);

    // ---- Axes ---------------------------------------------------------------------------------------------------

    private static N.Vector3 In(Vector3 v) => new(-v.X,v.Z,v.Y);
    private static Vector3 Out(N.Vector3 v) => new(-v.X,v.Z,v.Y);
    private static N.Vector3 Turn(N.Quaternion q,N.Vector3 v) => N.Vector3.Transform(v,q);
    private static N.Quaternion About(N.Vector3 axis,float angle) => angle == 0 ? N.Quaternion.Identity : N.Quaternion.CreateFromAxisAngle(axis,angle);
    private static N.Vector3 Unit(N.Vector3 v,N.Vector3 other) => v.LengthSquared() < 1e-10f ? other : N.Vector3.Normalize(v);
    private float Any(float most) => most == 0 ? 0 : _dice.NextSingle()*most;
    private float Give(float wide) => wide == 0 ? 0 : (_dice.NextSingle()-.5f)*wide;
    /// <summary>A steady draw between -1/2 and 1/2 for one value of one key of one particle.</summary>
    private static float Lot(int seed,int key,int slot) { uint h = unchecked((uint)(seed*73856093^key*19349663^slot*83492791)); h ^= h>>13; h = unchecked(h*0x5bd1e995); h ^= h>>15; return (h&0xffffff)/16777216f-.5f; }

    // ---- The clock ----------------------------------------------------------------------------------------------

    internal static void Advance(float seconds)
    {
        if (Running.Count == 0) return; var camera = Running[0].GetViewport()?.GetCamera3D(); if (camera == null) return; var eye = camera.GlobalTransform;
        for (int i = Running.Count-1; i >= 0; i--) { var node = Running[i]; if (IsInstanceValid(node) && !node.IsQueuedForDeletion()) node.Run(seconds,camera,eye); }
    }

    private void Run(float seconds,Camera3D camera,Transform3D eye)
    {
        bool shown = IsVisibleInTree(); var at = GlobalPosition; var side = eye.AffineInverse()*at; bool far = side.Z > 25 || !_once && side.Z < -260 || !camera.IsPositionInFrustum(at) && !NearFrame(camera,side);
        if (!_once && (!shown || far))
        {
            if (_ending) { QueueFree(); return; } _hidden += seconds; if (!shown) foreach (var batch in _batches.Values) batch.Mesh.VisibleInstanceCount = 0; return;
        }
        if (_hidden > .3f && at.DistanceSquaredTo(_seenAt) > 1) foreach (var e in _emitters) e.Parts.Clear();
        _hidden = 0; _seenAt = at; _root = In(at); var basis = GlobalBasis; if (basis.Determinant() is var d && Math.Abs(d) > 1e-9f)
        {
            var q = basis.Orthonormalized().GetRotationQuaternion(); _turn = N.Quaternion.Normalize(new(-q.X,q.Z,q.Y,q.W));
        }
        if (_warm) { _warm = false; float ahead = Math.Min(4,Math.Max(1.5f,_effect.Looks.Select(l => l.Life).DefaultIfEmpty(1).Max())); for (float t = 0; t < ahead; t += .1f) Step(.1f); }
        for (float left = seconds; left > 0; left -= .1f) Step(Math.Min(left,.1f));
        Draw(In(eye.Origin),eye.Basis,shown,at);
    }
    /// <summary>Whether something this side of the frame's edge could still show in it.</summary>
    private static bool NearFrame(Camera3D camera,Vector3 side)
    {
        float deep = Math.Max(1,-side.Z),high = MathF.Tan(Mathf.DegToRad(camera.Fov)*.5f)*deep,wide = high*Math.Max(1,camera.GetViewport().GetVisibleRect().Size.Aspect()); return Math.Abs(side.X) < wide+14 && Math.Abs(side.Y) < high+14;
    }

    // ---- Emitters -----------------------------------------------------------------------------------------------

    private void Begin(SourceEffects.Source source,float at)
    {
        if (_emitters.Count >= 64) return; var e = new Emitter { Source = source,Start = at,Lasts = Math.Max(.001f,source.Lasts+Any(source.LastsVary)),Was = at }; First(e); _emitters.Add(e);
    }
    private static void First(Emitter e) { float after = 1; foreach (var key in e.Source.Keys) if (key.First) { after = key.Time; break; } e.Next = e.Start+after*e.Lasts; }

    private void Step(float seconds)
    {
        _now += seconds; if (_now < 0) return;
        if (!_begun && !_ending) { _begun = true; _start = Math.Max(0,_now-seconds); foreach (var source in _effect.Sources) Begin(source,_start); }
        if (_effect.Loop && !_once && !_ending && _effect.Lasts > .01f && _start+_effect.Lasts < _now)
        {
            while (_start+_effect.Lasts < _now) _start += _effect.Lasts;
            foreach (var source in _effect.Sources) if (source.Mode != 0 || !_emitters.Any(e => e.Source == source && e.On)) Begin(source,_start);
        }
        if (_once && _now-_start >= _effect.Lasts) foreach (var e in _emitters) if (e.On && e.Mover == null) { e.On = false; e.Stopped = _start+_effect.Lasts; }
        for (int i = 0; i < _emitters.Count; i++) Emit(_emitters[i]); _emitters.RemoveAll(e => { if (e.Done) e.Band?.QueueFree(); return e.Done; }); if (_ending && _emitters.Count == 0) QueueFree();
    }

    private void Place(Emitter e,float at)
    {
        if (e.Mover is { } body) { Move(body,at,0); e.At = body.World; e.Turn = N.Quaternion.Identity; return; }
        var keys = e.Source.Path; if (keys.Length == 0) { e.At = _root; e.Turn = _turn; return; }
        float u = _effect.Lasts > 0 ? Math.Max(0,(at-e.Start)/_effect.Lasts) : 0; int k = Find(keys.Length,i => keys[i].Time,ref u,out float f); var a = keys[k]; var where = a.At; var turn = a.Turn;
        if (a.Blend && k+1 < keys.Length) { var b = keys[k+1]; where = N.Vector3.Lerp(a.At,b.At,f); turn = N.Quaternion.Slerp(a.Turn,b.Turn,f); }
        e.At = _root+Turn(_turn,where); e.Turn = turn;
    }
    /// <summary>Which key rules at a time, and how far it is to the next one.</summary>
    private static int Find(int count,Func<int,float> time,ref float u,out float done)
    {
        int k = 0; while (k+1 < count && time(k+1) <= u) k++; done = k+1 < count ? Math.Clamp((u-time(k))/Math.Max(1e-5f,time(k+1)-time(k)),0,1) : 0; return k;
    }
    private N.Quaternion Axes(Emitter e)
    {
        if (e.Mover != null) return e.Mover.Turned; var turn = e.Turn;
        if (e.Source.Spins != 0 && e.Source.Keys.Length > 0) { var spin = About(Unit(e.Source.Keys[0].SpinAxis,Z),e.Source.Spins == 1 ? -e.Spin : e.Spin); turn = e.Source.WorldSpin ? spin*turn : turn*spin; }
        return e.Source.Path.Length == 0 ? turn : _turn*turn;
    }

    private void Emit(Emitter e)
    {
        float was = e.Was; Place(e,_now); e.Was = _now; if (_now <= e.Start) return; if (e.Source.Kind == 4) { Trace(e); return; } int mode = e.Source.Mode; var source = e.Source;
        if (mode == 2 && e.On && _now > e.Next) { for (int i = 0; i < source.Most; i++) Bear(e,Math.Max(e.Start,was)); e.On = false; e.Stopped = _now; }
        for (int i = 0; i < e.Parts.Count; i++) if (!Live(e,e.Parts[i])) { e.Parts.RemoveAt(i--); }
        float until = _now; bool stop = false;
        if (!e.On) { if (e.Stopped <= was) { if (e.Parts.Count == 0) e.Done = true; return; } until = Math.Min(_now,e.Stopped); }
        else if (mode != 0 && _now-e.Start >= e.Lasts) { until = e.Start+e.Lasts; stop = true; }
        else if (mode == 0 && e.Next+e.Lasts < _now) e.Next = _now-e.Lasts;
        if (mode != 2 && source.Keys.Length > 0)
        {
            for (int guard = 0; e.Next < until && guard < 400; guard++)
            {
                Bear(e,e.Next);
                if (mode == 3) { if (e.Parts.Count >= source.Most) { e.Next = until; break; } continue; }
                var key = KeyAt(e,e.Next,out _,out _); e.Next += key.Interval; e.Spin = (e.Spin+key.Interval*key.Spin*Tau)%Tau;
            }
        }
        if (stop) { e.On = false; e.Stopped = until; }
    }
    /// <summary>The effect gives birth no more, and is gone with its last particle.</summary>
    public void Finish() { _ending = true; foreach (var e in _emitters) if (e.On) { e.On = false; e.Stopped = _now; } }
    private bool _ending;

    /// <summary>A ribbon remembers where its bearer was: each piece lives as long as the file gives it.</summary>
    private void Trace(Emitter e)
    {
        if (e.Ribbon == null) { int id = e.Source.Keys.Length > 0 && e.Source.Keys[0].Uses.Length > 0 ? e.Source.Keys[0].Uses[0] : -1; e.Ribbon = id >= 0 && id < _effect.Ribbons.Length ? _effect.Ribbons[id] : null; if (e.Ribbon == null) { e.Done = true; return; } }
        if (e.On && e.Source.Mode != 0 && _now-e.Start >= e.Lasts) { e.On = false; e.Stopped = _now; }
        if (e.On) e.Path.Add((_now,e.At,Turn(Axes(e),X))); e.Path.RemoveAll(p => _now-p.Time > e.Ribbon.Fades+.05f); if (!e.On && e.Path.Count < 2) e.Done = true;
    }
    private static Shader? _bandShader;
    /// <summary>The ribbon as a strip through a smooth curve of the places remembered.</summary>
    private void DrawBand(Emitter e,Vector3 origin,bool shown)
    {
        var ribbon = e.Ribbon!; if (e.Band == null)
        {
            if (_book.Wear(ribbon.Texture) is not { } skin) return; var paint = new ShaderMaterial { Shader = _bandShader ??= new() { Code = BandCode },RenderPriority = Priority }; paint.SetShaderParameter("atlas",skin);
            AddChild(e.Band = new MeshInstance3D { TopLevel = true,Mesh = new ImmediateMesh(),MaterialOverride = paint,CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }
        var mesh = (ImmediateMesh)e.Band.Mesh; mesh.ClearSurfaces(); e.Band.GlobalTransform = new(Basis.Identity,origin); var p = e.Path; if (!shown || p.Count < 2) return; mesh.SurfaceBegin(Mesh.PrimitiveType.TriangleStrip); bool drawn = false;
        for (int i = 0; i+1 < p.Count; i++)
        {
            var (a,b,c,d) = (p[Math.Max(0,i-1)],p[i],p[i+1],p[Math.Min(p.Count-1,i+2)]); int cuts = Math.Clamp((int)(N.Vector3.Distance(b.At,c.At)/.08f),1,8);
            for (int s = i == 0 ? 0 : 1; s <= cuts; s++)
            {
                float t = s/(float)cuts,age = Math.Clamp((_now-(b.Time+(c.Time-b.Time)*t))/ribbon.Fades,0,1); var at = .5f*(2*b.At+(c.At-a.At)*t+(2*a.At-5*b.At+4*c.At-d.At)*t*t+(3*b.At-a.At-3*c.At+d.At)*t*t*t); var side = Unit(N.Vector3.Lerp(b.Side,c.Side,t),X);
                int k = 0; while (k+1 < ribbon.Keys.Length && ribbon.Keys[k+1].Time <= age) k++; var one = ribbon.Keys[k]; var two = ribbon.Keys[Math.Min(k+1,ribbon.Keys.Length-1)]; float f = two.Time > one.Time ? Math.Clamp((age-one.Time)/(two.Time-one.Time),0,1) : 0; float wide = one.Wide+(two.Wide-one.Wide)*f; var tone = N.Vector4.Lerp(one.Tone,two.Tone,f);
                if (one.Team && _team is { } own) tone = new(own.R,own.G,own.B,tone.W); float v = ribbon.Rect.Y+ribbon.Rect.W*(1-age);
                for (int edge = 0; edge < 2; edge++) { mesh.SurfaceSetColor(new(tone.X,tone.Y,tone.Z,tone.W)); mesh.SurfaceSetUV(new(ribbon.Rect.X+ribbon.Rect.Z*(edge == 0 ? .01f : .99f),v)); mesh.SurfaceSetUV2(new(one.Add ? 1 : 0,0)); mesh.SurfaceAddVertex(Out(at+side*(edge == 0 ? wide : -wide))-origin); drawn = true; }
            }
        }
        if (drawn) mesh.SurfaceEnd();
    }
    private const string BandCode = """
        shader_type spatial;
        render_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled, fog_disabled, blend_premul_alpha;
        uniform sampler2D atlas : filter_linear_mipmap, repeat_enable;
        void fragment() { vec4 texel = texture(atlas, UV); float a = clamp(texel.a * COLOR.a, 0.0, 1.0); ALBEDO = clamp(texel.rgb * COLOR.rgb, 0.0, 1.0) * a; ALPHA = UV2.x > 0.5 ? 0.0 : a; }
        """;
    private static SourceEffects.BirthKey KeyAt(Emitter e,float at,out SourceEffects.BirthKey? next,out float done)
    {
        var keys = e.Source.Keys; float u = Math.Max(0,(at-e.Start)/e.Lasts); if (e.Source.Mode == 0 && u > 1) u %= 1; int k = Find(keys.Length,i => keys[i].Time,ref u,out done); next = keys[k].Blend && k+1 < keys.Length ? keys[k+1] : null; return keys[k];
    }

    private void Bear(Emitter e,float at)
    {
        var source = e.Source; if (e.Parts.Count >= source.Most) return; var key = KeyAt(e,at,out var next,out float done); if (key.Uses.Length == 0 || source.Kind != 2) return;
        int use = key.Uses.Length == 1 ? 0 : key.Pick ? _dice.Next(key.Uses.Length) : e.Round++%key.Uses.Length; int id = key.Uses[use]; if (id < 0 || id >= _effect.Looks.Length) return; var look = _effect.Looks[id]; if (look.Keys.Length == 0 || look.Motion.Keys.Length == 0 || look.Sync && !e.On) return;
        var p = new Particle { Look = look,Motion = look.Motion,Of = e,Seed = _dice.Next() }; Start(p,look,at); if (at+p.Life <= _now) return;
        Seat(p,e,key,at); Throw(p,e,key,next,done); e.Parts.Add(p); Live(e,p);
    }

    /// <summary>A particle (or what it turns into) begins its life.</summary>
    private void Start(Particle p,SourceEffects.Look look,float at)
    {
        p.Look = look; p.Motion = look.Motion; p.Born = p.Last = at; p.Life = Math.Max(.001f,look.Life+Any(look.LifeVary)); p.Key = -1; p.KeySeed = _dice.Next(); Ready(p,at); var m = look.Motion;
        switch (m.Keys[0].Facing)
        {
            case 0: p.Roll = m.Turn+Give(m.TurnVary); break;
            case 1: p.Roll = Any(Tau); break;
            case 4: p.Normal = Turn(About(Z,m.Turn+Give(m.TurnVary))*About(X,m.Tilt+Give(m.TiltVary)),Y); break;
            case 5: p.Normal = Turn(About(Z,Any(Tau))*About(X,Any(Tau)),Y); break;
            case 7 when Flat(p): p.Roll = Tau-MathF.Atan2(Turn(_turn,Y).X,Turn(_turn,Y).Y); break;
        }
    }
    private void Ready(Body b,float at)
    {
        var k = b.Motion.Keys[0]; b.JitterAt = at; b.JitterFor = k.JitterMs/1000; b.JitterFrom = default; b.JitterTo = k.Jitter > 0 ? Ball(Any(k.Jitter)) : default;
        if (b.Motion.AnyPhase) { b.Roll = Any(Tau); b.Angle = Any(Tau); b.Phase = Any(1); }
    }
    private N.Vector3 Ball(float far) => Turn(About(Y,Any(Tau))*About(Z,Any(Tau)),X)*far;
    private static bool Flat(Body b) => b.Motion.Ground == 6 || b.Settled;

    private void Seat(Body b,Emitter e,SourceEffects.BirthKey key,float at)
    {
        N.Vector3 from;
        N.Vector3 Ring(float radius) { float angle = key.Edge && key.Spaced ? e.Spaced++%Math.Max(1,e.Source.Most)/(float)Math.Max(1,e.Source.Most)*Tau : Any(Tau); return Turn(About(Y,angle),new(0,0,key.Edge ? radius : Any(radius))); }
        float Rim(float wide,float v) => v > 0 ? wide*.5f : -wide*.5f;
        if (key.Aim == 1) from = Ring(key.Mouth);
        else switch (key.Shape)
        {
            case 1: from = new(key.Spaced && e.Source.Most > 1 ? e.Spaced++%e.Source.Most/(float)(e.Source.Most-1)*key.Line-key.Line*.5f : Give(key.Line),0,0); break;
            case 2: from = Ring(key.Radius); break;
            case 3: { float x = Give(key.Box.X),z = Give(key.Box.Y); if (key.Edge) { if (_dice.Next(2) == 0) x = Rim(key.Box.X,x); else z = Rim(key.Box.Y,z); } from = new(x,0,z); break; }
            case 4: from = Unit(new(Give(2),Give(2),Give(2)),Y)*(key.Edge ? key.Radius : Any(key.Radius)); break;
            case 5: { float x = Give(key.Box.X),y = Give(key.Box.Y),z = Give(key.Box.Z); if (key.Edge) switch (_dice.Next(3)) { case 0: x = Rim(key.Box.X,x); break; case 1: y = Rim(key.Box.Y,y); break; default: z = Rim(key.Box.Z,z); break; } from = new(x,y,z); break; }
            case 6: from = Turn(About(Y,Any(Tau)),new(0,0,key.Edge ? key.Radius : Any(key.Radius))) with { Y = Give(key.Height) }; break;
            default: from = default; break;
        }
        b.Of = e; if (b.Motion.Space != 2) { b.Axes = Axes(e); from = Turn(b.Axes,from); } b.At = from; b.Seat = b.Motion.Space == 0 ? e.At : default; Stand(b);
    }

    private void Throw(Body b,Emitter e,SourceEffects.BirthKey key,SourceEffects.BirthKey? next,float done)
    {
        float Mix(Func<SourceEffects.BirthKey,float> of) => next == null ? of(key) : of(key)+(of(next)-of(key))*done; N.Vector3 way;
        switch (key.Aim)
        {
            case 1: { var ring = Unit(new(Give(2),0,Give(2)),X)*Any(Mix(k => k.Reach)); ring.Y = Mix(k => k.Rise); way = Unit(Turn(b.Axes,ring)-b.At,Y); break; }
            case 2: way = Unit(b.At,Y); break;
            case 3: way = -Unit(b.At,Y); break;
            case 4: way = Unit(_root-(b.Seat+b.At),Y); break;
            default: way = Turn(b.Axes,Turn(About(Z,Give(Mix(k => k.Spread.X)))*About(X,Give(Mix(k => k.Spread.Y))),Y)); break;
        }
        b.Speed = way*(Mix(k => k.Speed)+Give(Mix(k => k.SpeedVary))); if (key.Aim == 0 && e.Mover is { } mover && b.Motion.Inherit) b.Speed += mover.Speed;
    }

    // ---- Motion -------------------------------------------------------------------------------------------------

    private void Stand(Body b)
    {
        if (b.Motion.Space == 0 || b.Of is not { } e) { b.Turned = N.Quaternion.Normalize(b.Axes); b.World = b.At+b.Orbit+b.Seat; return; }
        var spot = b.At+Turn(_turn,b.Orbit); b.Turned = N.Quaternion.Normalize(b.Motion.Space == 2 ? Axes(e) : b.Axes); if (b.Motion.Space == 2) spot = Turn(b.Turned,b.At+b.Orbit); b.World = e.At+spot;
    }

    private float Height(N.Vector3 at,float radius) => at.Z-radius-(_book.Ground?.Invoke(-at.X,at.Y) ?? _root.Z);
    private N.Vector3 Slope(N.Vector3 at)
    {
        if (_book.Ground is not { } ground) return Z; const float s = .4f; return Unit(new((ground(-at.X+s,at.Y)-ground(-at.X-s,at.Y))/(2*s),-(ground(-at.X,at.Y+s)-ground(-at.X,at.Y-s))/(2*s),1),Z);
    }

    /// <summary>One step of a body's way; false when the ground ended it.</summary>
    private bool Move(Body b,float now,float radius,Action? landed = null)
    {
        float dt = now-b.Last; if (dt <= 0) { Stand(b); return true; } if (b.Stuck) { b.Last = now; Stand(b); return true; }
        var m = b.Motion; float u = Math.Clamp((now-b.Born)/b.Life,0,1); var keys = m.Keys; int k = Find(keys.Length,i => keys[i].Time,ref u,out float f); var a = keys[k]; var c = a.Blend && k+1 < keys.Length ? keys[k+1] : null;
        float V(int i,int vary = 0) { float first = a.W[i]+(vary > 0 && a.W[vary] != 0 ? a.W[vary]*Lot(b.KeySeed,k,vary) : 0); return c == null ? first : first+(c.W[i]+(vary > 0 && c.W[vary] != 0 ? c.W[vary]*Lot(b.KeySeed,k+1,vary) : 0)-first)*f; }
        b.Facing = a.Facing; var before = b.Speed; bool free = true; float rub = 0;
        if (m.Ground is 2 or 3 or 4 or 7 || m.Bounces <= b.Hits) { if (Height(b.World,radius) < .001f) free = false; if (b.Hits != 0 && m.Ground == 4) rub = m.Friction; }
        if (Flat(b)) rub = m.Friction;
        if (free) b.Speed.Z -= 9.8f*V(8)*dt;
        if (a.W[11] != 0 || a.W[12] != 0 || a.W[13] != 0 || c != null) b.Speed += Turn(b.Axes,new N.Vector3(V(11),V(12),V(13)))*dt;
        if (m.Homing is > 0 and < 5 && b.Of is { } home) b.Speed += Unit((m.Homing < 3 ? home.At : _root)-(b.Seat+b.At),default)*V(31)*dt;
        b.Speed += b.Speed*V(14)*dt; if (rub != 0) b.Speed -= b.Speed*Math.Min(1,rub*dt); b.Speed -= b.Speed*Math.Min(1,V(15)*dt);
        if (Math.Abs(b.Speed.X) < .01f && Math.Abs(b.Speed.Y) < .01f && Math.Abs(b.Speed.Z) < .01f) b.Speed = default;
        b.At += (before+b.Speed)*.5f*dt; b.Roll += (1-b.Slowed)*V(2,3)*dt*Tau; b.Angle += V(23,24)*dt*Tau; if (V(25,26) is var period && Math.Abs(period) > .0001f) { b.Phase += dt/period; b.Phase -= MathF.Floor(b.Phase); }
        b.RollAxis = a.W[4] == 0 && a.W[6] == 0 && a.W[5] == 0 && a.W[7] == 0 && c == null ? Y : Turn(About(Z,V(4,5))*About(X,V(6,7)),Y);
        N.Vector3 shake = default;
        if (now-b.JitterAt > b.JitterFor) { b.JitterFrom = b.JitterTo; float next = c == null ? a.JitterMs : a.JitterMs+(c.JitterMs-a.JitterMs)*f; if (next > 0) { b.JitterFor = next/1000; b.JitterAt = now; float far = c == null ? a.Jitter : a.Jitter+(c.Jitter-a.Jitter)*f; b.JitterTo = now-b.Born < b.Life-b.JitterFor*1.5f ? Ball(Any(far)) : default; } }
        if (b.JitterFor > 0) shake = N.Vector3.Lerp(b.JitterFrom,b.JitterTo,Math.Clamp((now-b.JitterAt)/b.JitterFor,0,1));
        if (m.Orbit is 1 or 2)
        {
            bool orbit = m.Orbit == 1; var axis = a.OwnAxis ? Unit(b.Speed,orbit ? Z : Y) : Turn(About(Z,V(17,18))*About(X,V(19,20)),Y); var other = orbit ? Math.Abs(axis.X) < .999f ? X : -Y : Math.Abs(axis.Z) < .999f ? Z : X;
            var arm = Unit(N.Vector3.Cross(axis,other),X)*(orbit ? V(21,22) : V(27,28)*.5f*MathF.Sin(b.Phase*Tau)); b.Orbit = Turn(About(axis,orbit ? b.Angle : V(29,30)),arm);
        }
        else b.Orbit = default;
        b.Orbit += Turn(b.Axes,shake); var old = b.World; Stand(b); b.Last = now;
        if (b.Speed.LengthSquared() > 1e-8f) b.Way = N.Vector3.Normalize(b.Speed);
        if (m.Homing is 2 or 4 && b.Of is { } goal && N.Vector3.Distance(m.Homing == 2 ? goal.At : _root,b.World) < V(32)) return false;
        if (Flat(b)) { b.World.Z -= Height(b.World,0); b.Normal = Slope(b.World); return true; }
        if (b.Sliding) { b.World.Z -= Height(b.World,radius); return true; }
        if (m.Ground != 0 && Height(b.World,radius) is < 0 and var under && Height(old,radius) >= -.02f)
        {
            float above = Math.Max(0,Height(old,radius)),part = Math.Clamp(above/Math.Max(1e-4f,above-under),0,1); var hit = N.Vector3.Lerp(old,b.World,part); hit.Z -= Height(hit,radius); var back = hit-b.World; b.At += m.Space == 2 ? Turn(N.Quaternion.Inverse(b.Turned),back) : back; b.World = hit;
            switch (m.Ground)
            {
                case 1: landed?.Invoke(); return false;
                case 2 or 3:
                    b.Hits = Math.Min(b.Hits+1,Math.Max(1,m.Bounces)); b.Slowed = b.Hits/(float)Math.Max(1,m.Bounces)*(1-m.Bounce)+m.Bounce; float fast = b.Speed.Length(); b.Speed = Unit(N.Vector3.Reflect(b.Speed,Slope(hit)),default)*(fast-fast*b.Slowed); break;
                case 4: b.Hits = 1; b.Speed.Z = 0; b.Sliding = true; break;
                case 5: b.Speed = default; b.Hits = 1; b.Stuck = true; break;
                case 7: b.Speed = default; b.Hits = 1; b.Settled = true; b.Normal = Slope(hit); break;
            }
            landed?.Invoke();
        }
        return true;
    }

    // ---- A particle's life --------------------------------------------------------------------------------------

    private bool Live(Emitter e,Particle p)
    {
        float now = _now;
        for (int guard = 0; guard < 8; guard++)
        {
            var look = p.Look; float ends = p.Born+p.Life;
            if (now >= ends)
            {
                if (look.Sync && (e.On || now < e.Stopped)) { while (p.Born+p.Life <= now) p.Born += p.Life; continue; }
                if (!Move(p,ends,Radius(p,ends),() => { }) || !Ends(p,ends,true)) return false; continue;
            }
            bool changed = false; bool alive = Move(p,now,Radius(p,now),() => { if (p.Look.Event is 1 or 3) changed = Ends(p,now,false); });
            if (alive) return true; if (changed && p.Look != look) { p.Stuck = true; return true; } return Ends(p,now,true);
        }
        return true;
    }
    /// <summary>What a particle turns into, at its end (2, 4) or on the ground (1, 3).</summary>
    private bool Ends(Particle p,float at,bool over)
    {
        var look = p.Look; int next = look.Links.Length > 0 ? look.Links[0] : -1; if (next < 0) return false;
        if (look.Event == (over ? 2 : 1) && next < _effect.Looks.Length && _effect.Looks[next] is { Keys.Length: > 0,Motion.Keys.Length: > 0 } then)
        {
            float roll = p.Roll; Start(p,then,at); if (!look.Anew) p.Roll = roll; if (look.Halt) p.Speed = default; return true;
        }
        if (look.Event == (over ? 4 : 3) && next < _effect.Movers.Length && _effect.Movers[next] is { Motion: { Keys.Length: > 0 } motion } mover && _emitters.Count < 64)
        {
            var body = new Body { Motion = motion,Born = at,Last = at,Life = Math.Max(.01f,mover.Lasts),Seed = _dice.Next(),KeySeed = _dice.Next(),At = p.At,Speed = motion.Inherit ? p.Speed : default,Seat = p.Motion.Space == 0 ? p.Seat : p.World-p.At,Axes = p.Axes };
            if (motion.Space != 0) body.Of = p.Of; Ready(body,at); Stand(body); var e = new Emitter { Source = mover,Start = at,Was = at,Lasts = body.Life,Mover = body,At = body.World }; First(e); _emitters.Add(e); if (look.Halt) p.Speed = default;
        }
        return false;
    }

    private static (SourceEffects.LookKey Key,SourceEffects.LookKey? Next,float Done,int Index) LookAt(Particle p,float now)
    {
        var keys = p.Look.Keys; float u = Math.Clamp((now-p.Born)/p.Life,0,1); int k = Find(keys.Length,i => keys[i].Time,ref u,out float f); return (keys[k],keys[k].Blend && k+1 < keys.Length ? keys[k+1] : null,f,k);
    }
    private static N.Vector3 Size(Particle p,SourceEffects.LookKey key,SourceEffects.LookKey? next,float f,int k)
    {
        N.Vector3 Of(SourceEffects.LookKey one,int i) { int j = p.Look.VaryEach ? i : 0; var v = p.Look.VaryEach ? one.Vary : p.Look.Keys[0].Vary; float x = v.X*Lot(p.KeySeed,j,101); return one.Size+new N.Vector3(x,p.Look.Even ? x : v.Y*Lot(p.KeySeed,j,102),v.Z*Lot(p.KeySeed,j,103)); }
        var size = Of(key,k); return next == null ? size : N.Vector3.Lerp(size,Of(next,k+1),f);
    }
    private static float Radius(Particle p,float now) { if (p.Motion.Ground == 0 || p.Settled) return 0; var (key,next,f,k) = LookAt(p,now); if (key.Frames == null) return 0; var s = Size(p,key,next,f,k); return Math.Max(0,Math.Max(s.X,s.Y)*.5f); }

    // ---- Pictures -----------------------------------------------------------------------------------------------

    private void Dress(Particle p,SourceEffects.Frames frames,float at)
    {
        p.FrameFrom = at; p.FrameMs = frames.Ms+(frames.MsVary > 0 ? _dice.Next(frames.MsVary) : 0); p.FrameStart = frames.Start switch { 1 => _dice.Next(frames.Count),3 => frames.Count-1,_ => 0 };
        p.Turn = frames.Any is 1 or 3 ? _dice.Next(4) : frames.Turned; p.Mirror = frames.Any is 2 or 3 ? _dice.Next(4) : frames.Mirrored; p.Scroll = frames.Scroll+new N.Vector2(Give(frames.ScrollVary.X),Give(frames.ScrollVary.Y));
    }
    private static int FrameOf(Particle p,SourceEffects.Frames frames,float now)
    {
        int n = frames.Count,ms = p.FrameMs; if (n < 2 || ms <= 0) return p.FrameStart; int gone = (int)((now-p.FrameFrom)*1000),first = p.FrameStart*ms,all = n*ms;
        switch (frames.Play)
        {
            case 1: return (first+gone)%all/ms;
            case 2: { int round = Math.Max(1,2*(n-1)); int at = (first+gone)/ms%round; return at < n ? at : round-at; }
            case 3: return Math.Clamp((first+ms-gone)/ms,0,n-1);
            case 4: return (((first+ms-gone)%all+all)%all)/ms;
            default: return Math.Min(n-1,(first+gone)/ms);
        }
    }

    private sealed class Batch { public required MultiMesh Mesh; public required MultiMeshInstance3D Node; public float[] Buffer = new float[20*16]; public int Count; public float Far; }
    private readonly Dictionary<(int Texture,int Model,bool Lies),Batch> _batches = [];
    private static readonly QuadMesh Card = new() { Size = Vector2.One },Sheet = new() { Size = Vector2.One,SubdivideWidth = 11,SubdivideDepth = 11 };
    private static readonly Dictionary<bool,Shader> Shaders = [];
    private readonly Dictionary<(int,int,bool),bool> _none = [];

    private Batch? BatchFor(int texture,int model,bool lies)
    {
        var key = (texture,model,lies); if (_batches.TryGetValue(key,out var known)) return known; if (_none.ContainsKey(key)) return null;
        var shape = model >= 0 ? _book.Shape(model) : null; var skin = model >= 0 ? shape?.Skin : _book.Wear(texture); if (skin == null) { _none[key] = true; return null; }
        if (!Shaders.TryGetValue(lies,out var shader)) Shaders[lies] = shader = new() { Code = Code(lies) }; var paint = new ShaderMaterial { Shader = shader,RenderPriority = Priority }; paint.SetShaderParameter("atlas",skin); paint.SetShaderParameter("whole",model >= 0);
        if (lies && _book.Floor is { } floor) { paint.SetShaderParameter("floor_heights",floor.Heights); paint.SetShaderParameter("floor_size",floor.Size); }
        var mesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,UseColors = true,UseCustomData = true,Mesh = shape?.Mesh ?? (lies ? Sheet : Card),InstanceCount = 16,VisibleInstanceCount = 0 };
        var node = new MultiMeshInstance3D { TopLevel = true,Multimesh = mesh,MaterialOverride = paint,CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,CustomAabb = new(-Vector3.One*8,Vector3.One*16) }; AddChild(node); return _batches[key] = new() { Mesh = mesh,Node = node,Far = 8 };
    }

    private void Draw(N.Vector3 eye,Basis view,bool shown,Vector3 at)
    {
        foreach (var batch in _batches.Values) batch.Count = 0;
        foreach (var e in _emitters) { if (e.Ribbon != null) DrawBand(e,at,shown); if (shown) foreach (var p in e.Parts) Picture(p,eye,view,at); }
        foreach (var batch in _batches.Values)
        {
            if (batch.Count > batch.Mesh.InstanceCount) batch.Mesh.InstanceCount = batch.Buffer.Length/20; batch.Mesh.VisibleInstanceCount = batch.Count; if (batch.Count == 0) continue;
            if (batch.Buffer.Length != batch.Mesh.InstanceCount*20) Array.Resize(ref batch.Buffer,batch.Mesh.InstanceCount*20);
            batch.Node.GlobalTransform = new(Basis.Identity,at); if (batch.Far > batch.Node.CustomAabb.Size.X*.5f) batch.Node.CustomAabb = new(-Vector3.One*batch.Far*1.3f,Vector3.One*batch.Far*2.6f); batch.Mesh.Buffer = batch.Buffer;
        }
    }

    private void Picture(Particle p,N.Vector3 eye,Basis view,Vector3 origin)
    {
        if (p.Born > _now) return; var (key,next,f,k) = LookAt(p,_now); bool team = key.Team; if (team && _team == null) return;
        var tone = next == null ? key.Tone : N.Vector4.Lerp(key.Tone,next.Tone,f); if (team) tone = new(_team!.Value.R,_team.Value.G,_team.Value.B,tone.W); if (tone.W <= .002f) { if (key.Frames != null && p.Key != k) Change(); return; }
        var size = Size(p,key,next,f,k); bool model = key.Frames == null; if (p.Key != k) Change();
        void Change() { if (key.Frames is { } now && (p.Key < 0 || p.Look.Keys[Math.Min(p.Key,p.Look.Keys.Length-1)].Frames != now)) Dress(p,now,p.Born+p.Life*key.Time); p.Key = k; }
        // The quad lies in its own x and z, the top of the picture towards z; the third axis is the way it faces.
        N.Vector3 right,up,face; bool flat = Flat(p); int facing = flat ? 4 : p.Motion.Keys.Length > 1 ? p.Facing : p.Motion.Keys[0].Facing;
        if (facing is 0 or 1 or > 8 or < 0) { right = In(view.X); up = In(view.Y); face = -In(view.Z); }
        else if (facing is 2 or 3) { up = facing == 2 ? p.Way : Turn(_turn,Y); right = Unit(N.Vector3.Cross(up,Unit(eye-p.World,Y)),X); face = N.Vector3.Cross(right,up); }
        else
        {
            var n = facing switch { 6 => p.Way,7 => Turn(_turn,Y),8 => Unit(p.World-_root,Y),_ => p.Normal };
            if (model) { float around = MathF.Atan2(-n.X,n.Y),lift = MathF.Asin(Math.Clamp(n.Z,-1,1)); var q = About(Z,around)*About(X,lift); right = Turn(q,X); face = Turn(q,Y); up = Turn(q,Z); }
            else { if (n.Y < 0) n = -n; up = Unit(N.Vector3.Cross(X,n),-Y); right = Unit(N.Vector3.Cross(up,n),-X); face = n; }
        }
        if (p.Roll != 0) { var roll = About(Unit(p.RollAxis,Y),p.Roll); N.Vector3 Rolled(N.Vector3 v) { v = Turn(roll,v); return right*v.X+face*v.Y+up*v.Z; } (right,face,up) = (Rolled(X),Rolled(Y),Rolled(Z)); }
        var batch = BatchFor(key.Frames?.Texture ?? -2,model ? key.Model : -1,!model && _book.Floor != null && (flat || MathF.Abs(face.Z) > (_drape ? .8f : .95f) && Height(p.World,0) is > -1 and < 1.2f)); if (batch == null) return;
        N.Vector3 across,over; float u0 = 0,v0 = 0,uw = 1,vh = 1;
        if (model) { across = right*size.Z; over = face*size.Z; face = up*size.Z; }
        else
        {
            var frames = key.Frames!; var (hx,hz) = (size.X*.5f,size.Y*.5f); Span<int> corner = p.Turn switch { 1 => [2,0,3,1],2 => [3,2,1,0],3 => [1,3,0,2],_ => [0,1,2,3] };
            if (p.Mirror == 1) (corner[0],corner[1],corner[2],corner[3]) = (corner[1],corner[0],corner[3],corner[2]); else if (p.Mirror == 2) (corner[0],corner[1],corner[2],corner[3]) = (corner[2],corner[3],corner[0],corner[1]); else if (p.Mirror == 3) (corner[0],corner[1],corner[2],corner[3]) = (corner[3],corner[2],corner[1],corner[0]);
            N.Vector3 Corner(int i) => right*((i&1) == 0 ? -hx : hx)+up*(i < 2 ? -hz : hz); across = Corner(corner[1])-Corner(corner[0]); over = Corner(corner[2])-Corner(corner[0]);
            int frame = FrameOf(p,frames,_now); uw = frames.Rect.Z; vh = frames.Rect.W; u0 = frames.Rect.X+frame%frames.PerRow*uw; v0 = frames.Rect.Y+frame/frames.PerRow*vh; if (frames.Play == 5) { u0 = Fraction(u0+p.Scroll.X*(_now-p.FrameFrom)); v0 = Fraction(v0+p.Scroll.Y*(_now-p.FrameFrom)); }
        }
        int slot = batch.Count++; if (batch.Count*20 > batch.Buffer.Length) Array.Resize(ref batch.Buffer,batch.Buffer.Length*2); var to = batch.Buffer.AsSpan(slot*20,20); var place = Out(p.World)-origin; if (flat) place.Y += .04f; Vector3 bx = Out(across),by = Out(over),bz = Out(face); batch.Far = Math.Max(batch.Far,place.Length()+bx.Length()+by.Length());
        to[0] = bx.X; to[1] = by.X; to[2] = bz.X; to[3] = place.X; to[4] = bx.Y; to[5] = by.Y; to[6] = bz.Y; to[7] = place.Y; to[8] = bx.Z; to[9] = by.Z; to[10] = bz.Z; to[11] = place.Z;
        to[12] = tone.X; to[13] = tone.Y; to[14] = tone.Z; to[15] = tone.W+(key.Add ? 2 : 0); to[16] = u0; to[17] = v0; to[18] = uw; to[19] = vh;
    }
    private static float Fraction(float v) => v-MathF.Floor(v);

    /// <summary>Texture times colour, laid over by its alpha or added by it, in the screen's own colour space as in Direct3D 8 (this renderer writes an unshaded colour as it is).</summary>
    private static string Code(bool lies) => $$"""
        shader_type spatial;
        render_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled, fog_disabled, blend_premul_alpha{{(lies ? ", world_vertex_coords" : "")}};
        uniform sampler2D atlas : filter_linear_mipmap, repeat_enable; uniform bool whole = false;
        {{(lies ? "uniform sampler2D floor_heights : filter_nearest, repeat_disable; uniform vec2 floor_size;" : "")}}
        varying flat vec4 cell; varying flat vec4 tone;
        {{(lies ? """
        float floor_at(vec2 xz) {
            ivec2 cells = textureSize(floor_heights, 0) - 1; vec2 g = clamp(vec2(-xz.x, xz.y) / floor_size, vec2(0.0), vec2(0.9999)) * vec2(cells); ivec2 c = ivec2(floor(g)); vec2 f = g - vec2(c);
            return mix(mix(texelFetch(floor_heights, c, 0).r, texelFetch(floor_heights, c + ivec2(1, 0), 0).r, f.x), mix(texelFetch(floor_heights, c + ivec2(0, 1), 0).r, texelFetch(floor_heights, c + ivec2(1, 1), 0).r, f.x), f.y);
        }
        """ : "")}}
        void vertex() { cell = INSTANCE_CUSTOM; tone = COLOR; {{(lies ? "VERTEX.y = floor_at(VERTEX.xz) + max(0.09, MODEL_MATRIX[3].y - floor_at(MODEL_MATRIX[3].xz));" : "")}} }
        void fragment() {
            vec4 texel = whole ? texture(atlas, UV) : texture(atlas, cell.xy + clamp(UV, vec2(0.01), vec2(0.99)) * cell.zw);
            bool adds = tone.a > 1.5; float a = clamp(texel.a * (adds ? tone.a - 2.0 : tone.a), 0.0, 1.0);
            ALBEDO = clamp(texel.rgb * tone.rgb, 0.0, 1.0) * a; ALPHA = adds ? 0.0 : a;
        }
        """;
}
