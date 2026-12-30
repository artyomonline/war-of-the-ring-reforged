using Godot;

namespace Reforged.Rendering;

/// <summary>Mac fork: the rain a mission's script asks for (WeatherSetHumidity): thin streaks falling through a box round
/// the point looked at. Each streak keeps its place in the world as the camera moves.</summary>
public sealed class Rain
{
    private const int Streaks = 900; private const float Box = 44,High = 20;
    private const string Code = """
        shader_type spatial;
        render_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled, fog_disabled, blend_mix;
        uniform vec3 around; uniform float share = 0.0; varying float along;
        float random(float seed, float salt) { return fract(sin(seed * 12.9898 + salt * 78.233) * 43758.5453); }
        void vertex() {
            float seed = CUSTOM0.x; along = UV.y;
            vec3 half_box = vec3(22.0, 0.0, 22.0), place = vec3(random(seed, 1.0) * 44.0, 0.0, random(seed, 2.0) * 44.0);
            vec3 at = mod(place - around + half_box, 44.0) - half_box + around;
            at.y = around.y - 2.0 + mod(random(seed, 3.0) * 20.0 - TIME * (17.0 + 5.0 * random(seed, 4.0)), 20.0);
            vec3 side = normalize(INV_VIEW_MATRIX[0].xyz);
            float shown = random(seed, 5.0) < share ? 1.0 : 0.0;
            VERTEX = at + (side * VERTEX.x * 0.014 + vec3(0.05, 1.0, 0.02) * VERTEX.y * 0.62) * shown;
            MODELVIEW_MATRIX = VIEW_MATRIX;
        }
        void fragment() { ALBEDO = vec3(0.32, 0.38, 0.46); ALPHA = 0.30 * (1.0 - abs(along * 2.0 - 1.0)); }
        """;
    private readonly ShaderMaterial _material; private float _share;
    public MeshInstance3D Node { get; }

    public Rain()
    {
        var points = new Vector3[Streaks*6]; var spans = new Vector2[Streaks*6]; var seeds = new float[Streaks*6]; (float X,float Y)[] corners = [(-1,0),(1,0),(1,1),(-1,0),(1,1),(-1,1)];
        for (int i = 0; i < Streaks; i++) for (int c = 0; c < 6; c++) { points[i*6+c] = new(corners[c].X,corners[c].Y,0); spans[i*6+c] = new(corners[c].X,corners[c].Y); seeds[i*6+c] = i+1; }
        var arrays = new Godot.Collections.Array(); arrays.Resize((int)Mesh.ArrayType.Max); arrays[(int)Mesh.ArrayType.Vertex] = points; arrays[(int)Mesh.ArrayType.TexUV] = spans; arrays[(int)Mesh.ArrayType.Custom0] = seeds;
        var mesh = new ArrayMesh(); mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles,arrays,flags: (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RFloat << (int)Mesh.ArrayFormat.FormatCustom0Shift));
        _material = new ShaderMaterial { Shader = new Shader { Code = Code } };
        Node = new MeshInstance3D { Name = "Rain",Mesh = mesh,MaterialOverride = _material,CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,Visible = false,CustomAabb = new(new(-100000,-100000,-100000),new(200000,200000,200000)) };
    }

    /// <summary>Eases the rain in or out; <paramref name="around"/> is the ground looked at.</summary>
    public void Update(bool falls,Vector3 around,float delta)
    {
        _share = Mathf.MoveToward(_share,falls ? 1 : 0,delta/6); Node.Visible = _share > 0; if (!Node.Visible) return;
        _material.SetShaderParameter("around",around); _material.SetShaderParameter("share",_share);
    }
}
