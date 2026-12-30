using Godot;
using Reforged.Formats;
using System.Text.Json;

namespace Reforged.Rendering;

/// <summary>Mac fork: meshes that move by themselves, point by point, with no skeleton (LiquidMesh frame groups: animals, spider eggs, bow strings, chains, gears,
/// water). A mesh file holds groups of poses with the time of each; a model's state says which group each of its meshes plays, an attached model follows its owner's
/// state when it knows it and otherwise plays its own from the moment it shows. The poses between are baked once for all who wear the mesh.</summary>
public sealed partial class MeshFrames : Node
{
    /// <summary>How fast the game runs; nothing while it stands.</summary>
    public static double Pace = 1;
    private sealed record Choice(int State,string? Name,string? Clip,int[] Groups,bool Loops);
    private sealed record Model(string?[] Files,int[] Nodes,Choice[] Choices,Choice? Rest);
    private sealed record Group(double Seconds,double[] Times,Vector3[]?[] Points,Vector3[]?[] Normals,Vector2[]?[] Uvs);
    private sealed class Part { public required MeshInstance3D Node; public required Mesh Own; public required Group[] Groups; public required string File; public required int Slot,Of; public double Clock; public Choice? Playing,Asked,Same; public bool Seen; public Mesh? Now; }

    private static readonly Dictionary<string,Model[]?> Known = []; private static readonly Dictionary<string,Group[]> Read = []; private static readonly Dictionary<(string File,int Group,int Pose),ArrayMesh> Poses = []; private static readonly HashSet<ulong> Baked = []; private static readonly Dictionary<string,Mesh> Owns = []; private static Func<string,byte[]>? _read;
    private Node3D _root = null!; private Model[] _models = []; private readonly List<Part> _parts = []; private AnimationPlayer? _player; private string? _clip,_state; private int _id = int.MinValue; private Choice? _chosen;

    public MeshFrames() { }
    /// <summary>A copy of a dressed model (units are copies of one pattern) carries the node but not what it knew.</summary>
    private bool Know() { if (_models.Length > 0) return true; if (GetParent() is not Node3D root || !HasMeta("file") || _read == null || !Known.TryGetValue(GetMeta("file").AsString(),out var models) || models == null) return false; Wear(root,models,_read); return true; }
    private void Wear(Node3D root,Model[] models,Func<string,byte[]> read)
    {
        _root = root; _models = models; Name = "MeshFrames"; ProcessPriority = 1; var all = ScenePresentation.Descendants(root).ToArray(); _player = all.OfType<AnimationPlayer>().FirstOrDefault(); var meshes = new Dictionary<int,MeshInstance3D>();
        foreach (var mesh in all.OfType<MeshInstance3D>()) if (mesh.Name.ToString() is var name && name.StartsWith("WotrMesh_") && int.TryParse(name[9..],out int id)) meshes[id] = mesh;
        for (int m = 0; m < models.Length; m++) for (int slot = 0; slot < models[m].Files.Length; slot++)
        {
            if (models[m].Files[slot] is not { } file || !meshes.TryGetValue(models[m].Nodes[slot],out var node) || node.Mesh is not { } own) continue; if (Baked.Contains(own.GetInstanceId())) { if (!Owns.TryGetValue(file,out own!)) continue; } else Owns.TryAdd(file,own); if ( own.GetSurfaceCount() != 1) continue;
            var groups = Groups(file,read); if (groups.Length == 0 || own.SurfaceGetArrays(0)[(int)Mesh.ArrayType.Vertex].AsVector3Array().Length != groups[0].Points[0]!.Length) { GD.PushWarning("Frames do not fit "+file); continue; }
            _parts.Add(new() { Node = node,Own = own,Groups = groups,File = file,Slot = slot,Of = m });
        }
    }

    /// <summary>Gives a freshly loaded model the node that moves such meshes, if it has any.</summary>
    public static MeshFrames? Dress(Node3D root,string file,byte[] glb,Func<string,byte[]> read)
    {
        if (!Known.TryGetValue(file,out var models)) Known[file] = models = glb.AsSpan().IndexOf("\"frameFiles\""u8) < 0 ? null : Compile(UnitAppearance.ReadGlb(glb));
        if (models == null) return null; var made = new MeshFrames(); _read ??= read; made.SetMeta("file",file); made.Wear(root,models,read); if (made._parts.Count == 0) { made.Free(); return null; } root.AddChild(made); return made;
    }
    /// <summary>The same for the map's own standing things, whose models are laid into one scene.</summary>
    public static int Lay(Node3D scenery,Func<string,byte[]> read)
    {
        var made = new MeshFrames { _root = scenery,Name = "MeshFrames",ProcessPriority = 1 }; var models = new List<Model> { new([],[],[],null) };
        foreach (var mesh in ScenePresentation.Descendants(scenery).OfType<MeshInstance3D>().ToArray())
        {
            if (!mesh.HasMeta("extras") || mesh.GetMeta("extras").Obj is not Godot.Collections.Dictionary told || !told.TryGetValue("wotrFrames",out var file) || mesh.Mesh is not { } own || own.GetSurfaceCount() != 1) continue;
            var groups = Groups(file.AsString(),read); if (own.SurfaceGetArrays(0)[(int)Mesh.ArrayType.Vertex].AsVector3Array().Length != groups[0].Points[0]!.Length) continue;
            made._parts.Add(new() { Node = mesh,Own = own,Groups = groups,File = file.AsString(),Slot = 0,Of = models.Count }); models.Add(new([],[],[],new(0,null,null,[told["wotrGroup"].AsInt32()],true)));
        }
        made._models = [.. models]; if (made._parts.Count == 0) { made.Free(); return 0; } scenery.AddChild(made); return made._parts.Count;
    }
    public static MeshFrames? Of(Node3D root) => root.GetNodeOrNull<MeshFrames>("MeshFrames") ?? root.GetChildren().OfType<MeshFrames>().FirstOrDefault();

    /// <summary>The clip and state the whole model is in.</summary>
    public void Set(string? clip,string? state) { if (!Know() || clip == _clip && state == _state && _chosen != null) return; _clip = clip; _state = state; _id = int.MinValue; _chosen = _models[0].Choices.FirstOrDefault(c => c.Clip == clip && (state == null || c.Name == state)) ?? _models[0].Rest; }
    public void Set(int state) { if (!Know() || state == _id) return; _id = state; _clip = _state = null; _chosen = _models[0].Choices.FirstOrDefault(c => c.State == state) ?? _models[0].Rest; }

    private static Model[] Compile(JsonElement data) => [.. data.GetProperty("models").EnumerateArray().Select(model =>
    {
        int rest = model.GetProperty("defaultState").ValueKind == JsonValueKind.Number ? model.GetProperty("defaultState").GetInt32() : -1; var choices = new List<Choice>();
        foreach (var state in model.GetProperty("states").EnumerateArray()) foreach (var choice in state.GetProperty("choices").EnumerateArray()) if (choice.GetProperty("weight").GetInt32() > 0)
            choices.Add(new(state.GetProperty("id").GetInt32(),state.GetProperty("name").GetString(),choice.GetProperty("clip").GetString(),[.. choice.GetProperty("meshes").EnumerateArray().Select(v => v.GetInt32())],state.TryGetProperty("flags",out var flags) && (flags.GetInt32()&1) != 0));
        return new Model(model.TryGetProperty("frameFiles",out var files) ? [.. files.EnumerateArray().Select(f => f.ValueKind == JsonValueKind.String ? f.GetString() : null)] : [],[.. model.GetProperty("parts").EnumerateArray().Select(p => p.ValueKind == JsonValueKind.Number ? p.GetInt32() : -1)],[.. choices],choices.FirstOrDefault(c => c.State == rest) ?? choices.FirstOrDefault());
    })];

    private static Group[] Groups(string file,Func<string,byte[]> read)
    {
        if (Read.TryGetValue(file,out var known)) return known; var mesh = LmsMesh.Parse(read(file),readFooter: true);
        Vector3[] Pick(float[] all,uint[] index,int wide,bool unit) => [.. index.Select(i => new Vector3(-all[wide*i],all[wide*i+2],all[wide*i+1]) is var v && unit ? v.LengthSquared() > 1e-8f ? v.Normalized() : Vector3.Up : v)];
        // A pose tells of the first so many points; those after them stand still.
        static float[] Whole(float[] told,float[] all) { var made = (float[])all.Clone(); for (int i = 0; i < Math.Min(told.Length/4,all.Length/3); i++) for (int k = 0; k < 3; k++) made[3*i+k] = told[4*i+k]; return made; }
        Vector2[] Spots(float[] all) => [.. mesh.UvIndex.Select(i => new Vector2(all[2*i],all[2*i+1]))];
        var points = Pick(mesh.Positions,mesh.PositionIndex,3,false); var normals = Pick(mesh.Normals,mesh.NormalIndex,3,true); var spots = Spots(mesh.Uvs);
        return Read[file] = [.. mesh.Groups.Select(g =>
        {
            LmsFrame[] frames = [g.Base,.. g.Frames]; bool Same(float[][]? uv) => uv is { Length: > 0 } && uv[0].Length == mesh.Uvs.Length;
            return new Group(g.Parameter,[.. g.States.Select(s => (double)BitConverter.UInt32BitsToSingle(s))],
                [.. frames.Select((f,i) => f.Positions is { Length: > 0 } p ? Pick(Whole(p,mesh.Positions),mesh.PositionIndex,3,false) : i == 0 ? points : null)],
                [.. frames.Select((f,i) => f.Normals is { Length: > 0 } n ? Pick(Whole(n,mesh.Normals),mesh.NormalIndex,3,true) : i == 0 ? normals : null)],
                [.. frames.Select((f,i) => Same(f.Uvs) ? Spots(f.Uvs![0]) : i == 0 ? spots : null)]);
        })];
    }

    private static T[] Between<T>(T[]?[] keys,double[] times,double at,Func<T,T,float,T> mix)
    {
        int next = 0; while (next < times.Length && times[next] <= at) next++; int last = Math.Max(0,next-1); var from = keys[last] ?? keys[0]!; if (next >= times.Length || keys[next] is not { } to) return from;
        float share = (float)((at-times[last])/Math.Max(1e-6,times[next]-times[last])); if (share < .001f) return from; var mixed = new T[from.Length]; for (int i = 0; i < mixed.Length; i++) mixed[i] = mix(from[i],to[i],share); return mixed;
    }

    private static int Steps(Group group) => group.Times.Length < 2 ? 0 : Math.Clamp((int)Math.Ceiling(group.Seconds*(group.Seconds < 1.5 ? 60 : 30)),1,300);
    private static ArrayMesh Pose(Part part,int index,int pose)
    {
        if (Poses.TryGetValue((part.File,index,pose),out var made)) return made; var group = part.Groups[index]; double at = Steps(group) is > 0 and var steps ? pose/(double)steps : 0;
        var arrays = part.Own.SurfaceGetArrays(0); arrays[(int)Mesh.ArrayType.Vertex] = Between(group.Points,group.Times,at,(a,b,t) => a.Lerp(b,t)); arrays[(int)Mesh.ArrayType.Normal] = Between(group.Normals,group.Times,at,(a,b,t) => a.Lerp(b,t).Normalized());
        arrays[(int)Mesh.ArrayType.TexUV] = Between(group.Uvs,group.Times,at,(a,b,t) => a.Lerp(b,t)); var mesh = new ArrayMesh(); mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles,arrays); Baked.Add(mesh.GetInstanceId()); return Poses[(part.File,index,pose)] = mesh;
    }

    public override void _Process(double delta)
    {
        if (!Know() || !_root.IsVisibleInTree()) return; bool plays = _player != null && _player.CurrentAnimation != ""; double where = plays ? _player!.CurrentAnimationPosition : 0,length = plays ? _player!.CurrentAnimationLength : 0,passed = delta*Pace;
        var chosen = _chosen ?? _models[0].Rest;
        foreach (var part in _parts)
        {
            if (!IsInstanceValid(part.Node)) continue; bool seen = part.Node.IsVisibleInTree(); if (!seen) { part.Seen = false; continue; }
            var model = _models[part.Of]; bool follows = part.Of == 0; if (part.Asked != chosen) { part.Asked = chosen; part.Same = part.Of == 0 ? chosen : chosen == null ? null : model.Choices.FirstOrDefault(c => c.State == chosen.State); } var choice = part.Same; if (choice != null) follows = true; else choice = model.Rest;
            if (choice == null || part.Slot >= choice.Groups.Length || choice.Groups[part.Slot] is not (>= 0 and var index) || index >= part.Groups.Length) continue; if (!part.Seen || part.Playing != choice) { part.Clock = 0; part.Playing = choice; part.Seen = true; } else part.Clock += passed;
            var group = part.Groups[index]; int steps = Steps(group),pose = 0;
            if (steps > 0)
            {
                double seconds = follows && plays ? where : part.Clock,whole = follows && plays && Math.Abs(length-group.Seconds) < .12*group.Seconds ? length : group.Seconds,share = seconds/Math.Max(.01,whole);
                share = choice.Loops && !(follows && plays && whole == length) ? share-Math.Floor(share) : Math.Clamp(share,0,1); pose = (int)Math.Round(share*steps);
            }
            var wanted = Pose(part,index,pose); if (part.Now == wanted && part.Node.Mesh == wanted) continue; if (part.Node.GetSurfaceOverrideMaterial(0) == null) { var worn = part.Own.SurfaceGetMaterial(0); part.Node.Mesh = wanted; part.Node.SetSurfaceOverrideMaterial(0,worn); } else part.Node.Mesh = wanted; part.Now = wanted;
        }
    }
}
