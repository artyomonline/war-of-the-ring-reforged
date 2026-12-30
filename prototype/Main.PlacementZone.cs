using Godot;
using Reforged.Rendering;
using Reforged.Simulation;

/// <summary>Mac fork: what the original draws while a building is being placed: all the ground where new ones may stand (each
/// building's MaxRadiusAllowingNewBuildings) under one flat green, and the building's own plot, dark, with whatever bars it in red.</summary>
public partial class Main
{
    private MeshInstance3D? _placementZone,_placementPlot; private string _zoneFor = "",_plotFor = "";

    private void PresentPlacementZone(bool aiming)
    {
        if (!aiming || _constructionBuilding is not { } building || _constructionPreview == null) { if (_placementZone != null) _placementZone.Visible = false; if (_placementPlot != null) _placementPlot.Visible = false; _zoneFor = ""; _plotFor = ""; return; }
        var world = _world!; bool near = world.Placements.TryGetValue(building,out var rule) && rule.MustBeNear && ResourceBuildingKind(building) == null;
        bool dark = world.Corruption is { } corruption && corruption.Only.Contains(building) && !world.CorruptedTeams.Contains(PlayerTeam);
        // The dark side builds on corrupted ground.
        var anchors = near ? world.BuildingZones(PlayerTeam).ToArray() : dark ? world.CorruptedAreas(PlayerTeam).ToArray() : []; string key = string.Join(';',anchors);
        if (key != _zoneFor)
        {
            _zoneFor = key; _placementZone?.QueueFree(); _placementZone = null;
            if (anchors.Length > 0) { _placementZone = new MeshInstance3D { Mesh = ZoneMesh(anchors),CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,MaterialOverride = GroundMark(null,new Color(.05f,.42f,.24f,.58f),-10) }; AddChild(_placementZone); }
        }
        if (_placementZone != null) _placementZone.Visible = true;
        if (!_placementAim || rule == null || ResourceBuildingKind(building) != null) { if (_placementPlot != null) _placementPlot.Visible = false; return; }
        if (_placementPlot == null) { _placementPlot = new MeshInstance3D { Mesh = new ArrayMesh(),CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,MaterialOverride = GroundMark(null,Colors.White,-8) }; AddChild(_placementPlot); }
        _placementPlot.Visible = true; int cell = PlacementCellAt(_pointerPosition); if (cell < 0) return; string plot = $"{building}:{cell}:{world.Tick/10}"; if (plot == _plotFor) return; _plotFor = plot;
        var (x,z) = world.Navigation.Center(cell); LayPlot((ArrayMesh)_placementPlot.Mesh,rule,x,z,dark);
    }

    /// <summary>The plot under the building: dark, softer to its edges, red where the ground is barred.</summary>
    private void LayPlot(ArrayMesh mesh,BuildingPlacement rule,int x,int z,bool dark)
    {
        const int N = 28; int left = rule.Polygon.Min(p => p.X),right = rule.Polygon.Max(p => p.X),low = rule.Polygon.Min(p => p.Z),high = rule.Polygon.Max(p => p.Z);
        var points = new Vector3[(N+1)*(N+1)]; var tones = new Color[points.Length]; var indices = new List<int>();
        for (int j = 0; j <= N; j++) for (int i = 0; i <= N; i++)
        {
            int px = x+left+(right-left)*i/N,pz = z+low+(high-low)*j/N; float edge = Math.Min(Math.Min(i,N-i),Math.Min(j,N-j))/(N/2f);
            bool barred = !_world!.PlotOpen(PlayerTeam,rule,x,z,px,pz,dark); points[j*(N+1)+i] = new(-px/1000f,GroundAt(-px/1000f,pz/1000f)+.17f,pz/1000f);
            tones[j*(N+1)+i] = barred ? new Color(.72f,.20f,.10f,edge == 0 ? .3f : .78f) : new Color(.01f,.07f,.04f,edge == 0 ? .15f : .5f+.3f*Math.Min(1,edge*1.6f));
            if (i < N && j < N) { int k = j*(N+1)+i; indices.AddRange([k,k+1,k+N+1,k+1,k+N+2,k+N+1]); }
        }
        Fill(mesh,points,new Vector2[points.Length],tones,[.. indices]);
    }

    private static StandardMaterial3D GroundMark(Texture2D? picture,Color color,int priority) => new()
    {
        AlbedoTexture = picture,AlbedoColor = color,Transparency = BaseMaterial3D.TransparencyEnum.Alpha,ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,CullMode = BaseMaterial3D.CullModeEnum.Disabled,RenderPriority = priority,
        TextureRepeat = false,VertexColorUseAsAlbedo = true,DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled
    };

    private float GroundAt(float x,float z) => _world!.Navigation.GroundHeight((int)(-x*1000),(int)(z*1000))/1000f;

    private static void Fill(ArrayMesh mesh,Vector3[] points,Vector2[] uvs,Color[] tones,int[] indices)
    {
        var arrays = new Godot.Collections.Array(); arrays.Resize((int)Mesh.ArrayType.Max); arrays[(int)Mesh.ArrayType.Vertex] = points; arrays[(int)Mesh.ArrayType.TexUV] = uvs; arrays[(int)Mesh.ArrayType.Color] = tones; arrays[(int)Mesh.ArrayType.Index] = indices;
        mesh.ClearSurfaces(); mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles,arrays);
    }

    /// <summary>The discs' union as one sheet over the ground, so that where they overlap it is no brighter.</summary>
    private ArrayMesh ZoneMesh((int X,int Z,int Radius)[] zones)
    {
        const float Step = .75f; float left = zones.Min(d => d.X-d.Radius)/1000f-1,right = zones.Max(d => d.X+d.Radius)/1000f+1,low = zones.Min(d => d.Z-d.Radius)/1000f-1,high = zones.Max(d => d.Z+d.Radius)/1000f+1;
        int wide = (int)((right-left)/Step)+2,deep = (int)((high-low)/Step)+2; var points = new Vector3[wide*deep]; var tones = new Color[points.Length]; var indices = new List<int>();
        for (int z = 0; z < deep; z++) for (int x = 0; x < wide; x++)
        {
            float mx = left+x*Step,mz = low+z*Step; float inside = zones.Max(d => d.Radius/1000f-Mathf.Sqrt((mx-d.X/1000f)*(mx-d.X/1000f)+(mz-d.Z/1000f)*(mz-d.Z/1000f)));
            points[z*wide+x] = new(-mx,GroundAt(-mx,mz)+.12f,mz); tones[z*wide+x] = new(1,1,1,Math.Clamp(inside/Step+.5f,0,1));
        }
        for (int z = 0; z+1 < deep; z++) for (int x = 0; x+1 < wide; x++) { int i = z*wide+x; if (tones[i].A+tones[i+1].A+tones[i+wide].A+tones[i+wide+1].A > 0) indices.AddRange([i,i+1,i+wide,i+1,i+wide+1,i+wide]); }
        var mesh = new ArrayMesh(); if (indices.Count > 0) Fill(mesh,points,new Vector2[points.Length],tones,[.. indices]); return mesh;
    }
}
