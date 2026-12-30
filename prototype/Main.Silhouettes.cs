using Godot;
using Reforged.Rendering;
using Reforged.Simulation;
/// <summary>Who stands behind a building or a wall shows through it as a flat shape in his side's colour. The original casts a ray from the
/// eye to each unit (Rings.exe 0x43367a), leaves out the hidden ones the viewer has not found, and switches it all off for a scene
/// (Enable/DisableSilhouettes). Here the ray only picks who may need it; the depth picture then says which pixels are covered.</summary>
public partial class Main
{
    private const string SilhouetteCode = """
        shader_type spatial;
        render_mode unshaded, cull_back, depth_draw_never, depth_test_disabled, fog_disabled, shadows_disabled;
        uniform sampler2D depth_tex : hint_depth_texture, filter_nearest;
        uniform vec4 side : source_color = vec4(0.8, 0.1, 0.1, 1.0);
        uniform float thick = 1.6;
        void fragment() {
            float depth = texture(depth_tex, SCREEN_UV).r;
            vec4 view = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, depth * 2.0 - 1.0, 1.0);
            if (view.z / view.w < VERTEX.z + thick) discard;
            ALBEDO = side.rgb; ALPHA = 0.9;
        }
        """;
    private Shader? _silhouetteShader; private readonly Dictionary<(Color Side,int Thick),ShaderMaterial> _silhouettes = [];
    private Node3D? _scenery; private Dictionary<(int X,int Z),List<Aabb>>? _covers; private const float CoverCell = 16;
    /// <summary>The map's own standing things, by the squares they stand over. The database says which of them show who is behind (Objects.ShowUnitsBehind).</summary>
    private Dictionary<(int X,int Z),List<Aabb>> Covers()
    {
        if (_covers != null) return _covers; _covers = []; if (_scenery == null) return _covers;
        foreach (var mesh in Descendants(_scenery).OfType<MeshInstance3D>().Where(m => m.Mesh != null))
        {
            bool covers = false; for (Node? n = mesh; n != null && n != _scenery && !covers; n = n.GetParent()) covers = n.HasMeta("extras") && n.GetMeta("extras").Obj is Godot.Collections.Dictionary told && told.ContainsKey("wotrShowUnitsBehind"); if (!covers) continue;
            var box = mesh.GlobalTransform*mesh.GetAabb(); if (box.Size.Y < 1.6f || box.Size.X > 200 || box.Size.Z > 200) continue;
            for (int x = Mathf.FloorToInt(box.Position.X/CoverCell); x <= Mathf.FloorToInt(box.End.X/CoverCell); x++) for (int z = Mathf.FloorToInt(box.Position.Z/CoverCell); z <= Mathf.FloorToInt(box.End.Z/CoverCell); z++)
                (_covers.TryGetValue((x,z),out var list) ? list : _covers[(x,z)] = []).Add(box);
        }
        if (OS.GetCmdlineUserArgs().Contains("--mission-smoke")) GD.Print($"COVERS {_covers.Values.SelectMany(b => b).Distinct().Count()}");
        return _covers;
    }
    private bool Covered(Vector3 at)
    {
        var eye = _camera.GlobalPosition; var way = at-eye; float length = way.Length(); if (length < 1) return false; way /= length;
        // Only what stands between: the last metres of the ray, where buildings are, seen from the unit.
        var back = -way; float reach = Math.Min(length,back.Y > .05f ? 30/back.Y : length);
        foreach (var entry in _structureViews.Values) if (StructureVisible(entry)) foreach (var (mesh,_) in entry.Meshes)
        {
            if (!IsInstanceValid(mesh)) continue; var place = mesh.GlobalTransform; if (new Vector2(place.Origin.X-at.X,place.Origin.Z-at.Z).LengthSquared() > 1600) continue;
            var inverse = place.AffineInverse(); if (RayHitsBounds(mesh.GetAabb(),inverse*(at+back),inverse.Basis*back)) return true;
        }
        var covers = Covers(); (int,int) last = (int.MinValue,0);
        for (float t = 0; t <= reach; t += 6) { var p = at+back*t; var cell = (Mathf.FloorToInt(p.X/CoverCell),Mathf.FloorToInt(p.Z/CoverCell)); if (cell == last) continue; last = cell; if (covers.TryGetValue(cell,out var boxes)) foreach (var box in boxes) if (RayHitsBounds(box,at+back,back)) return true; }
        return false;
    }
    // ---- Trees that thin out ----
    private sealed class ThinTree(MeshInstance3D[] meshes,float least) { public readonly MeshInstance3D[] Meshes = meshes; public readonly float Least = least; public float Left = .99f; public bool Before,Thin; }
    private Dictionary<(int X,int Z),List<ThinTree>>? _thinTrees; private readonly HashSet<ThinTree> _thinning = [];
    private Dictionary<(int X,int Z),List<ThinTree>> ThinTrees()
    {
        if (_thinTrees != null) return _thinTrees; _thinTrees = []; if (_scenery == null) return _thinTrees; int count = 0;
        foreach (var node in Descendants(_scenery).OfType<Node3D>())
        {
            if (!node.HasMeta("extras") || node.GetMeta("extras").Obj is not Godot.Collections.Dictionary told || !told.TryGetValue("wotrFadesTo",out var least)) continue;
            var meshes = Descendants(node).Prepend(node).OfType<MeshInstance3D>().Where(m => m.Mesh != null).ToArray(); if (meshes.Length == 0) continue; var tree = new ThinTree(meshes,Math.Clamp(least.AsSingle(),.05f,.95f)); count++;
            var box = meshes.Select(m => m.GlobalTransform*m.GetAabb()).Aggregate((a,b) => a.Merge(b));
            for (int x = Mathf.FloorToInt(box.Position.X/CoverCell); x <= Mathf.FloorToInt(box.End.X/CoverCell); x++) for (int z = Mathf.FloorToInt(box.Position.Z/CoverCell); z <= Mathf.FloorToInt(box.End.Z/CoverCell); z++) (_thinTrees.TryGetValue((x,z),out var list) ? list : _thinTrees[(x,z)] = []).Add(tree);
        }
        if (OS.GetCmdlineUserArgs().Contains("--mission-smoke")) GD.Print($"THIN TREES {count}"); return _thinTrees;
    }
    /// <summary>As in the original (Rings.exe 0x435afc, 0x4d1ea3, 0x4d1c0c; Objects.FadesIfBlockingUnit, MinFadeAlpha): a leafy tree between the eye and one of the player's own units
    /// thins out to the share its record gives, in a little over a second, and closes again as fast. Pines, walls and buildings do not: there the unit shows as a shape.</summary>
    private void PresentThinTrees(double delta)
    {
        var trees = ThinTrees(); if (trees.Count == 0) return;
        if (Engine.GetProcessFrames()%4 == 0)
        {
            foreach (var tree in _thinning) tree.Before = false; var eye = _camera.GlobalPosition;
            if (!MissionScene) foreach (var unit in _world!.ActiveUnits)
            {
                if (unit.Team != PlayerTeam || !unit.Present || !_views.TryGetValue(unit.Id,out var view) || !view.Drawn) continue; var at = view.Root.GlobalPosition+Vector3.Up*Math.Max(.5f,unit.Definition.BodyHeightMm/2000f); if (!_camera.IsPositionInFrustum(at)) continue;
                var back = eye-at; float length = back.Length(); if (length < 1) continue; back /= length; float reach = Math.Min(length,back.Y > .05f ? 30/back.Y : length); (int,int) last = (int.MinValue,0);
                for (float t = 0; t <= reach; t += 6)
                {
                    var p = at+back*t; var cell = (Mathf.FloorToInt(p.X/CoverCell),Mathf.FloorToInt(p.Z/CoverCell)); if (cell == last) continue; last = cell; if (!trees.TryGetValue(cell,out var near)) continue;
                    foreach (var tree in near) if (!tree.Before && tree.Meshes.Any(m => IsInstanceValid(m) && m.GlobalTransform.AffineInverse() is var inverse && RayHitsBounds(m.GetAabb(),inverse*at,inverse.Basis*back))) { tree.Before = true; _thinning.Add(tree); }
                }
            }
        }
        foreach (var tree in _thinning.ToArray())
        {
            float step = (.99f-tree.Least)*(float)delta/1.2f; tree.Left = tree.Before ? Math.Max(tree.Least,tree.Left-step) : tree.Left+step; bool thin = tree.Left < .99f;
            if (thin != tree.Thin) { tree.Thin = thin; foreach (var mesh in tree.Meshes) if (IsInstanceValid(mesh)) for (int i = 0; i < mesh.Mesh.GetSurfaceCount(); i++) DressThin(mesh,i,thin); }
            if (thin) foreach (var mesh in tree.Meshes) if (IsInstanceValid(mesh)) mesh.SetInstanceShaderParameter("thin",tree.Left); if (!thin) { tree.Left = .99f; _thinning.Remove(tree); }
        }
    }
    private readonly Dictionary<(ulong Mesh,int Surface),Material?> _thickOf = [];
    private void DressThin(MeshInstance3D mesh,int surface,bool thin)
    {
        var key = (mesh.GetInstanceId(),surface); if (!thin) { if (_thickOf.Remove(key,out var was)) mesh.SetSurfaceOverrideMaterial(surface,was); return; }
        if (_thickOf.ContainsKey(key) || ClassicLighting.Thin(mesh.GetActiveMaterial(surface)) is not { } made) return; _thickOf[key] = mesh.GetSurfaceOverrideMaterial(surface); mesh.SetSurfaceOverrideMaterial(surface,made);
    }
    private GameSettings.BarRule _barsOf; private bool _barHidden;
    /// <summary>Whose bars show: a setting; Alt (Option) held shows everyone's.</summary>
    private bool AllBars => _barsOf == GameSettings.BarRule.Everyone || Input.IsKeyPressed(Key.Alt);
    private bool NoBars => _barsOf == GameSettings.BarRule.Hidden && !Input.IsKeyPressed(Key.Alt);
    private void RuleBar(SimUnit unit,UnitView view) { if (view.Health != null) view.Health.Forced = AllBars; _barHidden = NoBars; }
    private void PresentSilhouette(SimUnit unit,UnitView view)
    {
        if ((unit.Id+(int)(Engine.GetProcessFrames()%6))%6 != 0 && view.Silhouette == null) return;
        bool found = unit.Team == PlayerTeam || !_world!.Enemies(PlayerTeam,unit.Team) || !unit.Hidden && !unit.Camouflaged;
        bool shown = unit.Present && unit.Health > 0 && !unit.InEgg && unit.Snare != Snare.Hatching && view.Drawn && found && _mission is not { Cinematic: true };
        if (shown && (unit.Id+(int)(Engine.GetProcessFrames()%6))%6 == 0) shown = Covered(view.Root.GlobalPosition+Vector3.Up*Math.Max(.6f,unit.Definition.BodyHeightMm/2000f)); else if (shown) return;
        var wanted = shown ? Silhouette(TeamColor(unit.Team),Math.Clamp(unit.Definition.BodyRadiusMm*3/100,12,60)) : null; if (view.Silhouette == wanted) return;
        view.Silhouette = wanted; view.Shapes ??= [.. Descendants(view.Root).OfType<MeshInstance3D>().Where(m => m != view.Ring && m != view.HeroGlow?.Ground && m.Mesh != null)];
        foreach (var mesh in view.Shapes) if (IsInstanceValid(mesh)) mesh.MaterialOverlay = wanted;
    }
    /// <summary>One material for a side and a build of body: the body's own far side is not "behind" its near one.</summary>
    private ShaderMaterial Silhouette(Color side,int thick)
    {
        if (_silhouettes.TryGetValue((side,thick),out var made)) return made;
        var material = new ShaderMaterial { Shader = _silhouetteShader ??= new() { Code = SilhouetteCode },RenderPriority = 90 };
        material.SetShaderParameter("side",side); material.SetShaderParameter("thick",thick/10f); return _silhouettes[(side,thick)] = material;
    }
}
