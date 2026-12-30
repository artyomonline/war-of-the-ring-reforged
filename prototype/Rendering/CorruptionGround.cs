using Godot;

namespace Reforged.Rendering;

/// <summary>The blackened ground an Evil building spreads (build-133, redone build-136): a skin cut from the map's own terrain triangles
/// inside the radius and laid a hand above them, so it follows every bump the terrain has. The source paints corruption into the
/// terrain textures with three dark cracked-ash tiles (TerrainSetTextures/Corruption); the skin tiles those and mixes two of them. The radius is the simulation's (Factions.cs).</summary>
public sealed class CorruptionGround
{
    private const float Lift = .07f; private const int Most = 96; private readonly Vector2[] _state = new Vector2[Most];
    private sealed record Surface(Vector3[] Vertices,Vector3[] Normals,Color[] Colors,int[] Indices);
    private readonly List<Surface> _surfaces = [];
    private readonly ShaderMaterial _material;

    /// <param name="terrain">The map's Terrain mesh; its triangles are the ground the patch follows.</param>
    /// <param name="tiles">The corruption tiles; the first two are mixed over the patch.</param>
    public CorruptionGround(MeshInstance3D terrain,Texture2D[] tiles,Texture2D? clouds = null,bool mission = false)
    {
        if (terrain.Mesh is not ArrayMesh mesh) throw new InvalidOperationException("Terrain mesh is unavailable");
        var transform = terrain.GlobalTransform;
        for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
        {
            if (mesh.SurfaceGetPrimitiveType(surface) != Mesh.PrimitiveType.Triangles) continue;
            var arrays = mesh.SurfaceGetArrays(surface);
            var vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array().Select(v => transform*v).ToArray();
            var normals = arrays[(int)Mesh.ArrayType.Normal].VariantType == Variant.Type.Nil ? new Vector3[vertices.Length]
                : arrays[(int)Mesh.ArrayType.Normal].AsVector3Array().Select(n => (transform.Basis*n).Normalized()).ToArray();
            var colors = arrays[(int)Mesh.ArrayType.Color].VariantType == Variant.Type.Nil ? Enumerable.Repeat(Colors.White,vertices.Length).ToArray()
                : arrays[(int)Mesh.ArrayType.Color].AsColorArray();
            var indices = arrays[(int)Mesh.ArrayType.Index].VariantType == Variant.Type.Nil ? Enumerable.Range(0,vertices.Length).ToArray()
                : arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            _surfaces.Add(new(vertices,normals,colors,indices));
        }
        // Drawn before every other blended thing, so selection rings, rally lines and placement ghosts stay on top of it.
        _material = new ShaderMaterial { Shader = new Shader { Code = mission ? MissionCode : ShaderCode },RenderPriority = -20 };
        if (mission && clouds != null) _material.SetShaderParameter("cloud_map",clouds);
        _material.SetShaderParameter("tile_a",tiles[0]); _material.SetShaderParameter("tile_b",tiles[Math.Min(1,tiles.Length-1)]);
    }

    /// <summary>One place the blight comes from: its middle, how far it reaches, how far it has grown and how strong it is.</summary>
    public sealed class Blight(Vector3 at,float radius) { public readonly Vector3 At = at; public readonly float Radius = radius; public double Born = double.NaN,Died = double.NaN; public float Grown = 1,Strength = 1; }

    /// <summary>The skin over every blighted spot, as the original paints it into the terrain (Rings.exe 0x53e796 and about it): each point of the ground belongs to one source only,
    /// so where two reach there is no second coat; the earlier in the list has it.</summary>
    public MeshInstance3D Create(IReadOnlyList<Blight> sources)
    {
        var vertices = new List<Vector3>(); var normals = new List<Vector3>(); var colors = new List<Color>(); var marks = new List<Vector2>(); var indices = new List<int>();
        foreach (var surface in _surfaces)
        {
            var remap = new int[surface.Vertices.Length]; Array.Fill(remap,-1); var mark = new Vector2[surface.Vertices.Length]; var near = new bool[surface.Vertices.Length];
            for (int i = 0; i < near.Length; i++) for (int k = 0; k < Math.Min(Most,sources.Count); k++)
            {
                float dx = surface.Vertices[i].X-sources[k].At.X,dz = surface.Vertices[i].Z-sources[k].At.Z,far = MathF.Sqrt(dx*dx+dz*dz)/sources[k].Radius; if (far > 1) continue; near[i] = true; mark[i] = new(far,k); break;
            }
            for (int t = 0; t+2 < surface.Indices.Length; t += 3)
            {
                int a = surface.Indices[t],b = surface.Indices[t+1],c = surface.Indices[t+2]; if (!near[a] && !near[b] && !near[c]) continue;
                foreach (int index in (ReadOnlySpan<int>)[a,b,c])
                {
                    if (remap[index] < 0) { remap[index] = vertices.Count; vertices.Add(surface.Vertices[index]+Vector3.Up*Lift); normals.Add(surface.Normals[index]); colors.Add(surface.Colors[index]); marks.Add(near[index] ? mark[index] : new(9,0)); }
                    indices.Add(remap[index]);
                }
            }
        }
        var arrays = new Godot.Collections.Array(); arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices.ToArray(); arrays[(int)Mesh.ArrayType.Normal] = normals.ToArray(); arrays[(int)Mesh.ArrayType.Color] = colors.ToArray(); arrays[(int)Mesh.ArrayType.TexUV] = marks.ToArray(); arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();
        var mesh = new ArrayMesh(); if (indices.Count > 0) mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles,arrays);
        Refresh(sources); return new MeshInstance3D { Mesh = mesh,MaterialOverride = _material,CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,Name = "Corruption" };
    }

    /// <summary>How far each source has grown and how strong it is, in the list's order.</summary>
    public void Refresh(IReadOnlyList<Blight> sources)
    {
        for (int k = 0; k < Most; k++) _state[k] = k < sources.Count ? new(sources[k].Grown,sources[k].Strength) : Vector2.Zero; _material.SetShaderParameter("state",_state);
    }

    /// <summary>A plain dark ash tile for a pack that predates the exported ones.</summary>
    public static Texture2D FallbackTile()
    {
        var image = Image.CreateEmpty(8,8,true,Image.Format.Rgb8); image.Fill(new Color(.13f,.1f,.07f)); image.GenerateMipmaps();
        return ImageTexture.CreateFromImage(image);
    }

    private static string MissionCode => ClassicLighting.GroundShader(Uniforms,Marks,Ash+"ALBEDO = mix(a, b, pick);\n"+Cover);
    private static string ShaderCode => "shader_type spatial;\nrender_mode blend_mix, cull_disabled, diffuse_lambert, specular_disabled;\n"+Uniforms+"void vertex() { vec3 world_position = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;\n"+Marks+"}\nvoid fragment() {\n"+Ash+"ALBEDO = mix(a, b, pick) * 1.7 * COLOR.rgb;\nROUGHNESS = 1.0;\n"+Cover+"}\n";

    private const string Uniforms = """
        uniform sampler2D tile_a : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
        uniform sampler2D tile_b : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
        uniform vec2 state[96];
        varying vec2 ground; varying float cover;
        float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
        float value_noise(vec2 p) {
            vec2 i = floor(p), f = fract(p);
            f = f * f * (3.0 - 2.0 * f);
            return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), f.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), f.x), f.y);
        }

        """;
    // The original's own shares: eight tenths where the blight has come, half of that ahead of it while it grows (0x53e796's callers).
    private const string Marks = """
        ground = world_position.xz;
        vec2 now = state[int(UV.y + 0.5)];
        cover = UV.x > 1.0 ? 0.0 : mix(0.8, now.x >= 1.0 ? 0.8 : 0.4, smoothstep(now.x - 0.03, now.x + 0.03, UV.x)) * now.y;

        """;
    private const string Ash = """
        if (cover <= 0.004) discard;
        float pick = smoothstep(0.3, 0.7, value_noise(ground * 0.09));
        vec3 a = texture(tile_a, ground / 5.0).rgb;
        vec3 b = texture(tile_b, ground / 5.85 + vec2(0.37, 0.61)).rgb;

        """;
    private const string Cover = "ALPHA = cover;\n";
}
