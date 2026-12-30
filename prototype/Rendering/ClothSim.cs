using Godot;

namespace Reforged.Rendering;

/// <summary>Mac fork: a flag or banner as the cloth its own file (.cth) describes: a grid of points, the springs between them with their lengths, and
/// the points it hangs by. The file gives the cloth; the way it is stepped here (positions, then the springs pulled to their lengths) and the
/// strength of the breeze are this fork's own.</summary>
public sealed class ClothSim
{
    public MeshInstance3D Node { get; }
    private readonly int _width,_height; private readonly Vector3[] _rest,_now,_was; private readonly bool[] _held; private readonly (int A,int B,float Length)[] _springs;
    private readonly int[] _of; private readonly Vector3[] _vertices,_normals; private readonly Godot.Collections.Array _arrays; private readonly ArrayMesh _mesh = new(); private Vector3[] _before = []; private double _ran; private bool _placed; private double _owed; private readonly float _scale; private readonly Mesh.ArrayFormat _format;

    public ClothSim(MeshInstance3D node,int width,int height,Vector3[] rest,int[] pins,(int A,int B,float Length)[] springs)
    {
        Node = node; _width = width; _height = height; _rest = rest;
        _springs = springs; _now = new Vector3[rest.Length]; _was = new Vector3[rest.Length]; _held = new bool[rest.Length]; foreach (int pin in pins) if (pin >= 0 && pin < rest.Length) _held[pin] = true;
        var source = node.Mesh; _arrays = source.SurfaceGetArrays(0); _vertices = _arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array(); _normals = new Vector3[_vertices.Length];
        _of = [.. _vertices.Select(v => Enumerable.Range(0,rest.Length).MinBy(i => rest[i].DistanceSquaredTo(v)))];
        // The remake's own quick wave (CUSTOM0, ClassicLighting.ClothWave) would beat on top of the cloth: it is laid flat.
        if (_arrays[(int)Mesh.ArrayType.Custom0] is { VariantType: Variant.Type.PackedFloat32Array } wave) _arrays[(int)Mesh.ArrayType.Custom0] = new float[wave.AsFloat32Array().Length];
        if (source is ArrayMesh made) _format = (Mesh.ArrayFormat)((long)made.SurfaceGetFormat(0) & (0xFFFL<<13)); _arrays[(int)Mesh.ArrayType.Tangent] = default; var material = node.GetActiveMaterial(0); _mesh.ResourceName = source.ResourceName; _mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles,_arrays,flags: _format); if (material != null) _mesh.SurfaceSetMaterial(0,material);
        node.Mesh = _mesh; if (material != null && node.MaterialOverride == null) node.SetSurfaceOverrideMaterial(0,material); _scale = Math.Max(.01f,node.GlobalBasis.Scale.X);
        var box = new Aabb(rest[0],Vector3.Zero); foreach (var p in rest) box = box.Expand(p); node.CustomAabb = box.Grow(box.GetLongestAxisSize());
    }

    private const double Step = 1/45.0;
    public void Advance(double delta,double time)
    {
        var frame = Node.GlobalTransform; if (!_placed || (_now[0]-frame*_rest[0]).LengthSquared() > 9) { for (int i = 0; i < _rest.Length; i++) _now[i] = _was[i] = frame*_rest[i]; _before = [.. _now]; _placed = true; _owed = .5; _ran = time; }
        _owed = Math.Min(.7,_owed+delta); int steps = Math.Min(_owed > .2 ? 32 : 3,(int)(_owed/Step)); _owed -= steps*Step; if (steps == 3) _owed = Math.Min(_owed,Step);
        for (int s = 0; s < steps; s++)
        {
            // Its own even clock, and airs of unlike length over each other: no beat to be seen in it.
            _ran += Step; double at = _ran; float dt = (float)Step,here = _now[0].X*.05f+_now[0].Z*.07f; if (s == steps-1) System.Array.Copy(_now,_before,_now.Length);
            float gust = 2.7f+.85f*Mathf.Sin((float)(at*.31)+here)+.55f*Mathf.Sin((float)(at*.73)+here*1.7f+1.3f)+.3f*Mathf.Sin((float)(at*1.61)-here+4); var breeze = new Vector3(.86f,0,.5f)*gust;
            for (int i = 0; i < _now.Length; i++)
            {
                if (_held[i]) { _was[i] = _now[i]; _now[i] = frame*_rest[i]; continue; }
                // A ripple runs down the cloth with the wind.
                float along = _now[i].X*.86f+_now[i].Z*.5f; var normal = Across(i); var flutter = breeze+new Vector3(-.5f,0,.86f)*(gust*(.3f*Mathf.Sin((float)(at*3.7)-along*2.1f)+.17f*Mathf.Sin((float)(at*5.9)-along*3.3f+2)))+Vector3.Up*(gust*.12f*Mathf.Sin((float)(at*4.1)-along*1.9f));
                var push = normal*(normal.Dot(flutter)*2.2f)+flutter*.5f; var next = _now[i]+(_now[i]-_was[i])*.975f+(push+Vector3.Down*4.6f)*dt*dt; _was[i] = _now[i]; _now[i] = next;
            }
            for (int round = 0; round < 6; round++) foreach (var (a,b,length) in _springs)
            {
                var gap = _now[b]-_now[a]; float far = gap.Length(); if (far < 1e-5f) continue; var pull = gap*(1-length*_scale/far); if (_held[a]) { if (!_held[b]) _now[b] -= pull; } else if (_held[b]) _now[a] += pull; else { _now[a] += pull*.5f; _now[b] -= pull*.5f; }
            }
        }
        // Drawn between the last two steps, or the picture would jerk wherever its rate and the steps' part.
        float share = (float)Math.Clamp(_owed/Step,0,1); var back = frame.AffineInverse(); for (int v = 0; v < _vertices.Length; v++) { _vertices[v] = back*_before[_of[v]].Lerp(_now[_of[v]],share); _normals[v] = (back.Basis*Across(_of[v])).Normalized(); }
        _arrays[(int)Mesh.ArrayType.Vertex] = _vertices; _arrays[(int)Mesh.ArrayType.Normal] = _normals; var material = _mesh.SurfaceGetMaterial(0); _mesh.ClearSurfaces(); _mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles,_arrays,flags: _format); if (material != null) _mesh.SurfaceSetMaterial(0,material);
    }

    private Vector3 Across(int i)
    {
        int x = i%_width,y = i/_width; var along = _now[y*_width+Math.Min(_width-1,x+1)]-_now[y*_width+Math.Max(0,x-1)]; var down = _now[Math.Min(_height-1,y+1)*_width+x]-_now[Math.Max(0,y-1)*_width+x]; var n = along.Cross(down); return n.LengthSquared() > 1e-10f ? n.Normalized() : Vector3.Up;
    }
}
