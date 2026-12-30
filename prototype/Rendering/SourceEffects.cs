using Godot;
using Reforged.Formats;
using N = System.Numerics;

namespace Reforged.Rendering;

/// <summary>Mac fork: the original's own effects (LIQDEFTD, .lfx), read from the install's files and played by EffectNode the way
/// Rings.exe does it (readers 0x656314, 0x654013, 0x6543f9, 0x6541e1, 0x654552, 0x653de3; births 0x64a8a3; motion 0x647fdd; pictures 0x64eaf9).
/// Ribbons (the beam tracks: weapon swipes and arrow trails) are drawn by CombatPresentation.</summary>
public sealed class SourceEffects(LqrDatabase db,GameArchives archives)
{
    /// <summary>One moment of a particle's motion: the file's own words, floats by their place.</summary>
    internal sealed record MotionKey(float Time,bool Blend,bool OwnAxis,int Facing,float Jitter,float JitterMs,float[] W);
    internal sealed record Motion(int Space,int Orbit,int Homing,int Ground,float Turn,float TurnVary,float Tilt,float TiltVary,float Bounce,float Friction,int Bounces,bool AnyPhase,bool Inherit,MotionKey[] Keys);
    internal sealed record Frames(int Texture,int Count,int PerRow,int Ms,int MsVary,N.Vector4 Rect,N.Vector2 Scroll,N.Vector2 ScrollVary,int Start,int Turned,int Play,int Mirrored,int Any);
    internal sealed record LookKey(float Time,bool Blend,Frames? Frames,int Model,N.Vector3 Size,N.Vector3 Vary,N.Vector4 Tone,bool Team,bool Add);
    internal sealed record Look(string Name,float Life,float LifeVary,int Event,bool Halt,bool Anew,int[] Links,bool Sync,bool VaryEach,bool Even,LookKey[] Keys,Motion Motion);
    internal sealed record BirthKey(float Time,bool First,bool Blend,bool Pick,float Interval,float Speed,float SpeedVary,int Shape,int Aim,bool Edge,bool Spaced,float Line,float Radius,float Height,N.Vector3 Box,N.Vector2 Spread,
        float Mouth,float Reach,float Rise,int Path,float Spin,N.Vector3 SpinAxis,int[] Uses);
    /// <summary>A ribbon behind a moving thing: a weapon's swipe, an arrow's trail (the beam track, and the trail track that says how each piece of it fades).</summary>
    internal sealed record Ribbon(float Lasts,float Fades,int Sides,int Texture,N.Vector4 Rect,bool ByAge,(float Time,float Wide,N.Vector4 Tone,bool Team,bool Add)[] Keys);
    internal sealed record PathKey(float Time,bool Blend,N.Vector3 At,N.Quaternion Turn);
    /// <summary>Births: for ever (0), for its time (1), all at once (2), or always the full number (3).</summary>
    internal sealed record Source(int Kind,int Mode,float Lasts,float LastsVary,int Most,bool WorldSpin,int Spins,BirthKey[] Keys,PathKey[] Path,Motion? Motion);
    internal sealed record Effect(float Lasts,bool Loop,Look[] Looks,Source[] Sources,Source[] Movers,Ribbon?[] Ribbons);

    private readonly Dictionary<int,Effect?> _read = [];
    private readonly Dictionary<int,Texture2D> _textures = [];
    private readonly Dictionary<int,(Mesh Mesh,Texture2D Skin)?> _models = [];
    /// <summary>The ground's height (metres) under a place of the scene.</summary>
    public Func<float,float,float>? Ground { get; set; }
    /// <summary>The map's ground heights (metres, a texel a corner) and the map's size, for the pictures that lie on it.</summary>
    public (Texture2D Heights,Vector2 Size)? Floor { get; set; }

    /// <summary>The effects' clock follows the game's: it stands while paused and runs at the match's speed.</summary>
    public static void Advance(double seconds) => EffectNode.Advance((float)seconds);

    private static float F(object? word) => BitConverter.Int32BitsToSingle(unchecked((int)(uint)Convert.ToInt64(word)));
    private static float Fin(object? word,float limit = 1000) => F(word) is var v && float.IsFinite(v) ? Math.Clamp(v,-limit,limit) : 0;
    private static List<object?> L(object? list) => (List<object?>)list!;
    private static Dictionary<string,object?> D(object? map) => (Dictionary<string,object?>)map!;
    private static long I(object? word) => Convert.ToInt64(word);
    private static bool B(object? word,int at) => (I(word)>>(at*8)&255) != 0;

    /// <summary>Whether the effect goes on until it is stopped.</summary>
    public bool Loops(int id) => Read(id) is not { } effect || effect.Loop;

    /// <summary>One of the install's pictures by its number, for code that mixes two of them.</summary>
    public Image? Picture(int id)
    {
        if (db["Textures"].Get(id)?.Text("Filename") is not { Length: > 0 } file) return null;
        string path = "Textures/"+file; if (!archives.Contains(path)) path = System.IO.Path.ChangeExtension(path,".dds"); if (!archives.Contains(path)) return null;
        var picture = Images.Decode(archives.Read(path),path); return Image.CreateFromData(picture.Width,picture.Height,false,Image.Format.Rgba8,picture.Rgba);
    }

    /// <summary>What one of the install's ground pictures (Decals) shows.</summary>
    public Texture2D? DecalPicture(int decal) => db["Decals"].Get(decal) is { } record ? Texture(record.Int("FirstStageTexture")) : null;

    private Texture2D? Texture(int id)
    {
        if (_textures.TryGetValue(id,out var known)) return known;
        if (db["Textures"].Get(id)?.Text("Filename") is not { Length: > 0 } file) return null;
        string path = "Textures/"+file; if (!archives.Contains(path)) path = System.IO.Path.ChangeExtension(path,".dds"); if (!archives.Contains(path)) return null;
        var picture = Images.Decode(archives.Read(path),path); var image = Image.CreateFromData(picture.Width,picture.Height,false,Image.Format.Rgba8,picture.Rgba); if (file.Contains("Death_Blood",StringComparison.OrdinalIgnoreCase)) image = CrispPicture.Make(image);
        image.GenerateMipmaps(); return _textures[id] = ImageTexture.CreateFromImage(image);
    }

    internal Effect? Read(int id)
    {
        if (_read.TryGetValue(id,out var known)) return known;
        string path = "Effects/"+db["Effects"].Get(id)?.Text("Filename").Replace('\\','/');
        if (!archives.Contains(path)) return _read[id] = null;
        var file = PresentationAssets.Lfx(archives.Read(path));
        var movers = L(file["mesh_emitters"]).Select(D).Select(m => ReadSource(D(m["emitter"]),[],ReadMotion(D(m["transform"])),0)).ToArray();
        var sources = L(file["particle_emitters"]).Select(D).Select(e => ReadSource(e,[.. L(e["particle_keys"]).Select(D).Select(k => ReadPath(L(k["words"])))],null,(int)I(e["parameter"]))).ToArray();
        return _read[id] = new(I(file["duration_ms"])/1000f,file["loop"] is not false,[.. L(file["texture_tracks"]).Select(t => ReadLook(D(t)))],sources,movers,[.. L(file["beam_tracks"]).Select(t => ReadRibbon(D(t),L(file["trail_tracks"])))]);
    }
    private static Ribbon? ReadRibbon(Dictionary<string,object?> beam,List<object?> trails)
    {
        var own = L(beam["parameters"]); var keys = L(beam["keys"]).Select(D).ToArray(); if (keys.Length == 0 || I(own[0]) == 2) return null; int piece = (int)I(L(keys[0]["words"])[8]); if (piece < 0 || piece >= trails.Count) return null;
        var trail = D(trails[piece]); var look = D(keys[0]["uva"]); var r = L(look["rect"]).Select(Convert.ToSingle).ToArray();
        return new(I(beam["duration_ms"])/1000f,Math.Max(.02f,I(trail["duration_ms"])/1000f),(int)Math.Clamp(I(own[3]),2,8),Convert.ToInt32(look["texture"]),new(r[0],r[1],r[2],r[3]),I(own[4]) == 0,
            [.. L(trail["keys"]).Select(D).Select(k => { var w = L(k["words"]); uint tone = (uint)I(w[5]); return (Convert.ToSingle(k["time"]),Fin(w[3]),new N.Vector4((tone>>16&255)/255f,(tone>>8&255)/255f,(tone&255)/255f,(tone>>24)/255f),B(w[6],0),B(w[6],1)); }).OrderBy(k => k.Item1)]);
    }
    private static PathKey ReadPath(List<object?> w)
    {
        var turn = new N.Quaternion(Fin(w[6]),Fin(w[7]),Fin(w[8]),Fin(w[5])); turn = turn.LengthSquared() < .001f ? N.Quaternion.Identity : N.Quaternion.Normalize(turn);
        return new(Fin(w[1]),B(w[0],0),new(Fin(w[2]),Fin(w[3]),Fin(w[4])),turn);
    }
    private static Source ReadSource(Dictionary<string,object?> emitter,PathKey[] path,Motion? motion,int spins)
    {
        var h = L(emitter["words"]);
        var keys = L(emitter["keys"]).Select(k => L(D(k)["words"])).Select(w => new BirthKey(Fin(w[1]),B(w[0],0),B(w[0],1),B(w[2],0),Math.Max(.001f,I(w[3])/1000f),Fin(w[4]),Fin(w[5]),(int)I(w[6]),(int)I(w[7]),B(w[8],0),B(w[8],1),
            Fin(w[9]),Fin(w[10]),Fin(w[11]),new(Fin(w[12]),Fin(w[13]),Fin(w[14])),new(Fin(w[15]),Fin(w[16])),Fin(w[17]),Fin(w[18]),Fin(w[19]),(int)I(w[20]),Fin(w[21]),new(Fin(w[22]),Fin(w[23]),Fin(w[24])),
            [.. Enumerable.Range(0,(int)Math.Clamp(I(w[25]),0,8)).Select(i => (int)I(w[26+i]))])).OrderBy(k => k.Time).ToArray();
        return new((int)I(h[16]),(int)I(h[17]),I(h[18])/1000f,I(h[19])/1000f,(int)Math.Clamp(I(h[20]),0,600),B(h[21],0),spins,keys,path,motion);
    }
    private static Motion ReadMotion(Dictionary<string,object?> transform)
    {
        var h = L(transform["words"]);
        return new((int)I(h[0]),(int)I(h[1]),(int)I(h[2]),(int)I(h[3]),Fin(h[4]),Fin(h[5]),Fin(h[6]),Fin(h[7]),Fin(h[8]),Fin(h[9]),(int)Math.Min(1000,I(h[10])),B(h[11],0),B(h[11],1),
            [.. L(transform["keys"]).Select(D).Select(k => { var w = L(k["words"]); return new MotionKey(Convert.ToSingle(k["time"]),B(w[0],0),B(w[16],0),(int)I(w[34]),w.Count > 36 ? Fin(w[35]) : 0,w.Count > 36 ? I(w[36]) : 0,
                [.. w.Take(34).Select((v,i) => i is 0 or 16 or 33 ? 0 : Fin(v))]); }).OrderBy(k => k.Time)]);
    }
    private static Look ReadLook(Dictionary<string,object?> track)
    {
        var own = L(track["track_flags"]).Select(I).ToArray(); var ends = L(track["flags"]).Select(I).ToArray(); bool Own(int i) => i < own.Length && own[i] != 0;
        return new((string)track["name"]!,Math.Max(.01f,I(track["duration_ms"])/1000f),I(track["delay_ms"])/1000f,(int)I(track["parameter"]),ends[0] != 0,ends[1] != 0,[.. L(track["bindings"]).Select(v => (int)I(v))],Own(0),Own(1),Own(2),
            [.. L(track["keys"]).Select(D).Select(ReadLookKey).OrderBy(k => k.Time)],ReadMotion(D(track["transform"])));
    }
    private static LookKey ReadLookKey(Dictionary<string,object?> key)
    {
        var w = L(key["words"]); uint tone = (uint)I(w[10]); Frames? frames = null; bool model = Convert.ToInt32(key["texture_kind"]) == 1;
        if (!model && key.GetValueOrDefault("uva") is Dictionary<string,object?> u)
        {
            var p = L(u["parameters"]); var r = L(u["rect"]).Select(Convert.ToSingle).ToArray();
            frames = new(Convert.ToInt32(u["texture"]),Math.Clamp(Convert.ToInt32(u["frame_count"]),1,1024),Math.Max(1,Convert.ToInt32(u["frames_per_row"])),Convert.ToInt32(u["frame_ms"]),Convert.ToInt32(u["parameter"]),new(r[0],r[1],r[2],r[3]),
                new(Fin(p[0]),Fin(p[1])),new(Fin(p[2]),Fin(p[3])),(int)I(p[4]),(int)I(p[5]),(int)I(p[6]),(int)I(p[7]),(int)I(p[9]));
        }
        return new(Convert.ToSingle(key["time"]),B(w[0],1),frames,model ? Convert.ToInt32(key["texture"]) : -1,new(Fin(w[4]),Fin(w[5]),Fin(w[6])),new(Fin(w[7]),Fin(w[8]),Fin(w[9])),
            new((tone>>16&255)/255f,(tone>>8&255)/255f,(tone&255)/255f,(tone>>24)/255f),B(w[11],0),B(w[11],1));
    }

    private static Texture2D? _plain;
    /// <summary>What a picture particle wears: a plain white one where the file names no texture.</summary>
    internal Texture2D? Wear(int id)
    {
        if (id >= 0) return Texture(id); if (_plain == null) { var image = Image.CreateEmpty(2,2,false,Image.Format.Rgba8); image.Fill(Colors.White); _plain = ImageTexture.CreateFromImage(image); } return _plain;
    }
    internal (Mesh Mesh,Texture2D Skin)? Shape(int id) => _models.TryGetValue(id,out var known) ? known : _models[id] = Model(id);

    /// <summary>One of the install's effect models (the prison of ice, the glob on a dazed unit, the blast's sphere) as one mesh in the scene's axes.</summary>
    private (Mesh Mesh,Texture2D Skin)? Model(int id)
    {
        if (db["Models"].Get(id)?.Text("Filename") is not { Length: > 0 } file) return null; string path = "Models/"+file.Replace('\\','/'); if (!archives.Contains(path)) return null;
        var model = LmdModel.Parse(archives.Read(path)); if (model.Textures.Count == 0 || Texture(model.Textures[0].Texture.Id) is not { } skin) return null;
        string form = "Meshes/"+(db["Meshes"].Get(model.Meshes[0].Mesh.Id)?.Text("Filename") ?? "").Replace('\\','/'); if (!archives.Contains(form)) return null;
        var mesh = LmsMesh.Parse(archives.Read(form)); var tool = new SurfaceTool(); tool.Begin(Mesh.PrimitiveType.Triangles);
        foreach (int corner in mesh.Triangles)
        {
            int p = (int)mesh.PositionIndex[corner]*3,n = (int)mesh.NormalIndex[corner]*3,u = (int)mesh.UvIndex[corner]*2;
            tool.SetNormal(new(mesh.Normals[n],mesh.Normals[n+1],mesh.Normals[n+2])); tool.SetUV(new(mesh.Uvs[u],mesh.Uvs[u+1])); tool.AddVertex(new(mesh.Positions[p],mesh.Positions[p+1],mesh.Positions[p+2]));
        }
        return (tool.Commit(),skin);
    }

    /// <summary>Whether the effect has tracks in its owner's colour.</summary>
    public bool TeamColoured(int id) => Read(id) is { } effect && effect.Looks.Any(t => t.Keys.Any(k => k.Team));

    /// <summary>The effect as a node to stand where it belongs; it turns with the node. <paramref name="once"/> ends it after its own time, <paramref name="warm"/> shows
    /// it as if it had been running a while. Without a team its team-coloured tracks are left out. <paramref name="drape"/>: its flat pictures follow uneven ground.</summary>
    public EffectNode? Create(int id,Color? team = null,bool once = false,double delay = 0,bool drape = false,bool warm = false,int priority = 0)
        => Seconds(id) <= 0 ? null : new EffectNode(this,Read(id)!,team,once,(float)delay,drape,warm && !once) { Name = "Effect_"+id,Priority = priority }.Told();

    public string Describe(int id) => Read(id) is not { } e ? "none" : $"lasts {e.Lasts} loop {e.Loop}"+string.Concat(e.Sources.Concat(e.Movers).Select(s => $"\n  source kind {s.Kind} mode {s.Mode} lasts {s.Lasts} most {s.Most} uses {string.Join('/',s.Keys.SelectMany(k => k.Uses).Distinct())}"))
        +string.Concat(e.Looks.Select(t => $"\n   {t.Name} life {t.Life}+{t.LifeVary} event {t.Event} space {t.Motion.Space} ground {t.Motion.Ground} facing {t.Motion.Keys.FirstOrDefault()?.Facing} sizes {string.Join(' ',t.Keys.Select(k => $"{k.Size.X:0.##}x{k.Size.Y:0.##}"))}"));

    /// <summary>How long the one-shot effect is seen: 0 when there is nothing of it to play.</summary>
    public double Seconds(int id)
    {
        if (Read(id) is not { } e) return 0; float longest = 0;
        float Ends(int look,int deep) => look < 0 || look >= e.Looks.Length || deep > 4 ? 0 : e.Looks[look].Life+e.Looks[look].LifeVary+(e.Looks[look].Event is 1 or 2 ? Ends(e.Looks[look].Links[0],deep+1) : 0);
        foreach (var s in e.Sources.Where(s => s.Kind == 2)) foreach (int look in s.Keys.SelectMany(k => k.Uses)) longest = Math.Max(longest,Ends(look,0));
        foreach (var s in e.Sources.Where(s => s.Kind == 4)) foreach (int id2 in s.Keys.SelectMany(k => k.Uses)) if (id2 >= 0 && id2 < e.Ribbons.Length && e.Ribbons[id2] is { } ribbon) longest = Math.Max(longest,ribbon.Fades);
        return longest <= 0 ? 0 : longest+Math.Max(e.Lasts,e.Movers.Select(m => m.Lasts).DefaultIfEmpty().Max());
    }
}
