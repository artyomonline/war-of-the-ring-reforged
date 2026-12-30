using Godot;
using Reforged.Formats;
using Reforged.Install;
using Reforged.Rendering;
using Reforged.Simulation;

/// <summary>Mac fork: what the original's own tables tell about the world round the fight, read from the player's install: the narrator's
/// warnings of each side (Clans), what a building shows and sounds like as it is hurt and falls and the shadow it lays on the ground (Buildings,
/// Decals), feet in water and heavy treads (UnitTerrainEffects), the effects standing on a map (fog, fireflies, shafts of light, falling
/// leaves), its small wildlife (AmbientLife) and the sound of its rain and wind (Precipitation, Wind).</summary>
public partial class Main
{
    private LqrDatabase? SourceDb => _installModels?.Db;
    private bool EvilPlayer => EvilTeam(PlayerTeam);

    // ---- The narrator ---------------------------------------------------------------------------------------------

    /// <summary>WorldVariables.PauseTimeCombatAlert: seconds between two warnings of one kind.</summary>
    private const double AlertPause = 10;
    private readonly Dictionary<string,double> _alertAt = []; private double _alertClock;
    private readonly Dictionary<int,(int Health,bool Complete,bool Upgrading,string? Research,int Team,string? Building)> _alertSites = [];
    private readonly Dictionary<int,int> _alertPlaces = [],_alertStores = [];
    private bool Narrate(string what,double pause = AlertPause)
    {
        if (_observing || MissionScene || _gameMenu.Visible || _alertAt.TryGetValue(what,out double at) && _alertClock < at+pause || !_audio.Narrate(EvilPlayer,what)) return false;
        _alertAt[what] = _alertClock; if (OS.GetCmdlineUserArgs().Contains("--mission-smoke")) GD.Print($"NARRATOR {_world!.Tick/20}s {what}"); return true;
    }
    /// <summary>A blow the player may not see: outside the view.</summary>
    private bool OutOfView(int x,int z) { var at = PositionOf(x,z); return _camera.IsPositionBehind(at) || !GetViewport().GetVisibleRect().HasPoint(_camera.UnprojectPosition(at)); }

    /// <summary>Once per simulated tick.</summary>
    private void PresentWarnings()
    {
        var world = _world!; _alertClock = world.Tick/(double)SimWorld.TicksPerSecond; _audio.EvilSide = EvilPlayer; bool scene = MissionScene;
        foreach (var hit in world.CombatEvents)
        {
            if (hit.Kind != CombatEventKind.Hit || hit.DamageMilli <= 0 || hit.Target < 0) continue; var struck = world.Units[hit.Target];
            if (hit.Unit >= 0 && !world.Enemies(world.Units[hit.Unit].Team,struck.Team) || struck.Team < 0) continue;
            if (struck.Team == PlayerTeam) { if (OutOfView(struck.X,struck.Z)) Warn("UnitsUnderAttack"); }
            else if (!world.Enemies(PlayerTeam,struck.Team) && struck.Team != PlayerTeam && OutOfView(struck.X,struck.Z)) Narrate("AlliedUnitsUnderAttack",30);
        }
        foreach (var site in world.ConstructionSites.Values)
        {
            var now = (site.Health,site.Complete,site.Upgrading,site.Research,site.Team,site.Building); bool known = _alertSites.TryGetValue(site.Id,out var was); _alertSites[site.Id] = now; if (!known || scene) continue;
            var (x,z) = world.SitePosition(site); bool catapult = site.Building == SimWorld.CatapultName;
            if (site.Team == PlayerTeam && was.Team == PlayerTeam)
            {
                if (site.Health < was.Health && was.Complete && OutOfView(x,z)) Warn("BaseUnderAttack");
                if (site.FirePpm > 0 && !_alertAt.ContainsKey("fire"+site.Id)) { _alertAt["fire"+site.Id] = _alertClock; _audio.Effect(290); } else if (site.FirePpm == 0) _alertAt.Remove("fire"+site.Id);
                if (site.Complete && !was.Complete) Narrate("BuildingFinished",3);
                else if (was.Upgrading && !site.Upgrading && site.Building != was.Building) Narrate("BuildingUpgraded",3);
                if (was.Research is { } learned && site.Research == null && world.HasResearched(PlayerTeam,learned)) Narrate("UpgradeFinished",3);
            }
            else if (catapult && site.Team == PlayerTeam) Narrate("TakenControlOfCatapult",3);
            else if (catapult && was.Team == PlayerTeam && site.Health > 0) Narrate("LostControlOfCatapult",3);
            else if (site.Team >= 0 && site.Team != PlayerTeam && site.Team == was.Team && !world.Enemies(PlayerTeam,site.Team) && site.Health < was.Health && was.Complete && OutOfView(x,z)) Narrate("AlliedBaseUnderAttack",30);
        }
        foreach (var place in world.PlacesOfPower)
        {
            bool known = _alertPlaces.TryGetValue(place.Id,out int was); _alertPlaces[place.Id] = place.Owner; if (!known || scene || was == place.Owner) continue;
            if (place.Owner == PlayerTeam) Narrate("TakenControlOfPOP",3); else if (was == PlayerTeam) Narrate("LostControlOfPOP",3);
        }
        if (world.Tick%20 == 0) foreach (var store in world.Resources.Values)
        {
            // WorldVariables: OreDepletionThreshold and WellDepletionThreshold are 750 both.
            int state = store.RemainingMilli <= 0 ? 2 : store.RemainingMilli <= 750_000 ? 1 : 0; bool known = _alertStores.TryGetValue(store.Id,out int was); _alertStores[store.Id] = state;
            if (!known || state <= was || scene || !world.ConstructionSites.TryGetValue(store.Id,out var mill) || mill.Team != PlayerTeam || !mill.Complete) continue; bool ore = store.Kind == ResourceKind.Ore;
            Narrate(state == 2 ? ore ? "OreDepleted" : "WellDepleted" : ore ? "OreLow" : "WellLow",20);
        }
        void Warn(string what) { if (Narrate(what)) _audio.Effect(255); }
    }

    /// <summary>Why a press on a dark button did nothing, in the narrator's words.</summary>
    private void NarrateRefusal(string? reason,bool? ore = null)
    {
        if (reason == null || _world == null || !_world.Economies.TryGetValue(PlayerTeam,out var bank)) return;
        if (reason.Contains("Population limit")) Narrate(_world.PopulationCapacity(PlayerTeam) >= _world.MaxPopulation ? "MaxPopulation" : "PopulationLimit",4);
        else if (reason.Contains("Insufficient resources")) Narrate(ore ?? bank.OreMilli < bank.FoodMilli ? "OutOfOre" : "OutOfFood",4);
        else if (reason.Contains("Fate")) Narrate("NotEnoughPower",4);
    }

    // ---- Buildings ------------------------------------------------------------------------------------------------

    /// <summary>What a building shows and sounds as its health falls through 66 and 33 per cent and to nothing. False when the install gives none.</summary>
    private bool PlaySourceDamage(BuildingVisual view,int team,int stage)
    {
        if (SourceDb?["Buildings"].Get(view.Building) is not { } record) return false; var (effect,sound) = stage switch { 1 => ("HealthyToDamagedDmgEffect","SndHealthyToDamaged"),2 => ("DamagedToBadlyDamagedDmgEffect","SndDamagedToBadlyDamaged"),_ => ("DestructionDmgEffect","SndDestruction") };
        if (!ShowsBuildingEffect(team,view.Root.Position,view.Radius)) return true; if (record.Int(sound) is >= 0 and var heard) _audio.Effect(heard,view.Root.GlobalPosition);
        return record.Int(effect) is >= 0 and var shown && PlaySpellEffect(shown,-1,view.Root.Position);
    }

    /// <summary>The soft shadow the original paints on the ground round a building's foot (Buildings.BibDecal): the picture turned with it, laid on the ground, fading in as it is founded.</summary>
    private void PresentBib(BuildingVisual view,double delta)
    {
        if (view.BibOf != view.Building)
        {
            view.BibOf = view.Building; HangCloth(view.Root); view.Bib?.QueueFree(); view.Bib = null; if (SourceDb is not { } db || Effects() is not { Floor: { } floor } effects || db["Buildings"].Get(view.Building) is not { } record || db["Decals"].Get(record.Int("BibDecal")) is not { } decal || effects.DecalPicture(decal.Id) is not { } picture) return;
            var size = new Vector2(decal.Float("StartWidth"),decal.Float("StartHeight")); if (size.X <= 0) return;
            var material = new ShaderMaterial { Shader = _bibShader ??= new() { Code = BibCode },RenderPriority = -4 }; material.SetShaderParameter("picture",picture); material.SetShaderParameter("floor_heights",floor.Heights); material.SetShaderParameter("floor_size",floor.Size);
            view.Bib = new MeshInstance3D { Name = "GroundShadow",CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,Mesh = new QuadMesh { Size = size,SubdivideWidth = 15,SubdivideDepth = 15 },MaterialOverride = material,CustomAabb = new(new(-size.X,-10,-size.X),new(size.X*2,20,size.X*2)) };
            view.Root.AddChild(view.Bib); view.BibShown = view.Live || _world!.Tick > 40 ? view.BibShown : 1; view.BibFade = decal.Float("FadeInDuration");
        }
        if (view.Bib == null || view.BibShown >= 1 && view.BibSet) return; view.BibShown = Math.Min(1,view.BibShown+(float)(_paused ? 0 : delta*_speed)/Math.Max(.01f,view.BibFade)); view.BibSet = true; ((ShaderMaterial)view.Bib.MaterialOverride!).SetShaderParameter("shown",view.BibShown);
    }
    private static Shader? _bibShader;
    private const string BibCode = """
        shader_type spatial;
        render_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled, fog_disabled, blend_mix;
        uniform sampler2D picture : filter_linear_mipmap, repeat_disable; uniform sampler2D floor_heights : filter_nearest, repeat_disable; uniform vec2 floor_size; uniform float shown = 1.0;
        float floor_at(vec2 xz) {
            ivec2 cells = textureSize(floor_heights, 0) - 1; vec2 g = clamp(vec2(-xz.x, xz.y) / floor_size, vec2(0.0), vec2(0.9999)) * vec2(cells); ivec2 c = ivec2(floor(g)); vec2 f = g - vec2(c);
            return mix(mix(texelFetch(floor_heights, c, 0).r, texelFetch(floor_heights, c + ivec2(1, 0), 0).r, f.x), mix(texelFetch(floor_heights, c + ivec2(0, 1), 0).r, texelFetch(floor_heights, c + ivec2(1, 1), 0).r, f.x), f.y);
        }
        void vertex() { vec3 at = (MODEL_MATRIX * vec4(-VERTEX.x, 0.0, VERTEX.y, 1.0)).xyz; at.y = floor_at(at.xz) + 0.06; VERTEX = at; MODELVIEW_MATRIX = VIEW_MATRIX; }
        void fragment() { vec4 t = texture(picture, UV); ALBEDO = t.rgb; ALPHA = t.a * shown; }
        """;

    private readonly Dictionary<string,(int Width,int Height,Vector3[] Points,int[] Pins,(int,int,float)[] Springs)?> _clothFiles = []; private readonly List<(ClothSim Cloth,Node3D Under)> _cloths = []; private bool _clothScanned; private double _clothClock;
    /// <summary>The flags and banners under a node start to hang and blow as the cloth their files describe.</summary>
    private void HangCloth(Node under)
    {
        if (SourceDb is not { } db || _installModels is not { } install || OS.GetCmdlineUserArgs().Contains("--still-flags")) return;
        foreach (var mesh in Descendants(under).OfType<MeshInstance3D>())
        {
            if (mesh.Mesh is not { } shape || !shape.ResourceName.TrimStart('_').StartsWith("CLOTH_",StringComparison.OrdinalIgnoreCase) || mesh.HasMeta("hangs") || shape.GetSurfaceCount() != 1) continue; mesh.SetMeta("hangs",true); string name = shape.ResourceName.TrimStart('_').ToUpperInvariant(); if (db["Cloths"].Get(name) == null) name = name.TrimEnd('0','1','2','3','4','5','6','7','8','9');
            if (!_clothFiles.TryGetValue(name,out var file))
            {
                file = null; string path = "Cloths/"+db["Cloths"].Get(name)?.Text("Filename").Replace('\\','/');
                if (install.Archives.Contains(path)) { var read = PresentationAssets.Cloth(install.Archives.Read(path)); var plan = (Dictionary<string,object?>)read["configuration"]!; static float F(object? v) => Convert.ToSingle(v);
                    // Pins and springs name the points by the ids they carry, and most files number them the other way across than they store them.
                    var ids = ((List<object?>)read["particles"]!).Select(p => (int)((Dictionary<string,object?>)p!)["id"]!).ToArray(); var at = new Dictionary<int,int>(); for (int n = 0; n < ids.Length; n++) at[ids[n]] = n; int Point(int id) => at.GetValueOrDefault(id,id);
                    file = ((int)plan["width"]!,(int)plan["height"]!,[.. ((List<object?>)read["particles"]!).Select(p => (List<object?>)((Dictionary<string,object?>)p!)["position"]!).Select(p => new Vector3(-F(p[0]),F(p[2]),F(p[1])))],[.. ((List<object?>)plan["pins"]!).Select(p => Point(Convert.ToInt32(((System.Collections.IEnumerable)p!).Cast<object>().First())))],
                        [.. ((List<object?>)read["springs"]!).Select(p => (Dictionary<string,object?>)p!).Select(p => (Point((int)p["a"]!),Point((int)p["b"]!),F(((List<object?>)p["parameters"]!)[0])))]); }
                _clothFiles[name] = file;
            }
            if (file is { } cloth) _cloths.Add((new ClothSim(mesh,cloth.Width,cloth.Height,shape.SurfaceGetArrays(0)[0].AsVector3Array() is { } hung && hung.Length == cloth.Points.Length ? hung : cloth.Points,cloth.Pins,cloth.Springs),mesh));
        }
    }
    private void PresentCloth(double delta)
    {
        if (!_clothScanned) { _clothScanned = true; HangCloth(GetNode(".")); if (_cloths.Count > 0) GD.Print($"Map: {_cloths.Count} cloths hung"); } double step = _paused ? 0 : delta*Math.Min(_speed,2); _clothClock += step;
        for (int i = _cloths.Count-1; i >= 0; i--)
        {
            var (cloth,node) = _cloths[i]; if (!IsInstanceValid(node)) { _cloths.RemoveAt(i); continue; } if (step <= 0 || !node.IsInsideTree() || !node.IsVisibleInTree()) continue; var at = node.GlobalPosition; if (!_camera.IsPositionInFrustum(at) && !_camera.IsPositionInFrustum(at+Vector3.Up*3) && !_camera.IsPositionInFrustum(at-Vector3.Up*3)) continue; if (new Vector2(at.X-_focus.X,at.Z-_focus.Z).LengthSquared() < (MissionScene ? 80*80 : 45*45)) cloth.Advance(step,_clothClock);
        }
    }

    // ---- Water and treads -----------------------------------------------------------------------------------------

    /// <summary>The height of the water's face over a point, or NaN on dry land.</summary>
    private float WaterFace(float x,float z)
    {
        if (_installMap?.Map.World is not { } world || !_mapFromInstall) return float.NaN;
        foreach (var lake in world.Lakes)
        {
            if (lake.Surface is not { } face) continue; int gx = (int)face.Grid[0],gy = (int)face.Grid[1],cx = (int)Math.Floor((x-face.Offset[0])/face.CellSize),cy = (int)Math.Floor((z-face.Offset[1])/face.CellSize);
            if (cx < 0 || cy < 0 || cx >= gx-1 || cy >= gy-1 || (face.Vertices[cy*gx+cx].Flags & 1) != 0) continue; return (float)face.Offset[2]+face.Vertices[cy*gx+cx].Height;
        }
        return float.NaN;
    }
    private sealed record Tread(int Idle,int Walk,int Run,int WalkSound,int RunSound,int FallSound,int StepEffect,int StepSound,int StepDecal);
    private Dictionary<(int Unit,int Ground),Tread>? _treads; private readonly Dictionary<int,(int Effect,Node3D? Node)> _wading = []; private readonly Dictionary<int,(Vector3 At,float Gone,double Heard)> _steps = [];
    /// <summary>TerrainCompositions: water is 3. The rows for other grounds name no sound for ordinary feet, so those are silent as in the original.</summary>
    private Tread? TreadOf(string unit,bool water)
    {
        if (_treads == null)
        {
            _treads = []; if (SourceDb is not { } db) return null;
            foreach (var r in db["UnitTerrainEffects"].Records) _treads[(r.Int("UnitType"),r.Int("TerrainCompositionType") is 3 ? 3 : 0)] = new(r.Int("IdleEffect"),r.Int("WalkEffect"),r.Int("RunEffect"),r.Int("WalkSound"),r.Int("RunSound"),r.Int("FallImpactSound"),r.Int("Footstep_Effect"),r.Int("Footstep_Sound"),r.Int("Footstep_Decal"));
        }
        int id = SourceDb?["Units"].Get(unit)?.Id ?? -1; if (_treads.TryGetValue((id,water ? 3 : 0),out var own)) return own; return water ? _treads.GetValueOrDefault((-1,3)) : null;
    }

    private void PresentTreads(double delta)
    {
        if (_world is not { } world || SourceDb == null || Effects() is not { } effects) return; double step = _paused ? 0 : delta*_speed; _treadClock += step;
        foreach (int id in _presented)
        {
            var unit = world.Units[id]; var view = _views[id]; var at = view.Root.Position; bool seen = unit.Health > 0 && unit.Present && view.Drawn && !view.Buried;
            float face = seen ? WaterFace(-at.X,at.Z) : float.NaN; bool water = !float.IsNaN(face) && face > at.Y+.08f && face < at.Y+3; var tread = seen ? TreadOf(unit.Definition.Name,water) : null;
            var was = _steps.GetValueOrDefault(id,(At: at,Gone: 0f,Heard: 0d)); float moved = new Vector2(at.X-was.At.X,at.Z-was.At.Z).Length(); if (moved > 3) moved = 0; bool moving = unit.Moving,running = moving && !unit.Walking;
            int wanted = tread == null || !water ? -1 : !moving ? tread.Idle : running ? tread.Run : tread.Walk; var held = _wading.GetValueOrDefault(id,(Effect: -1,Node: null));
            if (held.Effect != wanted)
            {
                held.Node?.QueueFree(); held = (wanted,null); if (wanted >= 0 && effects.Create(wanted) is { } made) { AddChild(made); held.Node = made; }
                if (wanted < 0) _wading.Remove(id); else _wading[id] = held;
            }
            if (held.Node != null) { held.Node.Position = at with { Y = face+.03f }; }
            float gone = was.Gone+moved; double heard = was.Heard;
            if (tread != null && moving && step > 0 && at.DistanceSquaredTo(_focus) < 45*45)
            {
                // Looped steps: started anew as the last one ends, shared between all who run together (SoundEvents.MaxSimultaneous).
                int sound = running ? tread.RunSound : tread.WalkSound; if (sound >= 0 && _treadClock > heard) { heard = _treadClock+(_audio.Effect(sound,at) ? Math.Max(.3,_audio.Seconds(sound)) : .4); }
                float stride = Math.Max(1.2f,unit.Definition.BodyHeightMm/1000f*.55f);
                if ((tread.StepSound >= 0 || tread.StepEffect >= 0) && gone >= stride)
                {
                    gone = 0; if (tread.StepSound >= 0) _audio.Effect(tread.StepSound,at); if (tread.StepEffect >= 0) PlaySpellEffect(tread.StepEffect,-1,water ? at with { Y = face } : at);
                    if (tread.StepDecal >= 0) LayMark(tread.StepDecal,at,view.Root.Rotation.Y);
                }
            }
            _steps[id] = (at,gone,heard);
        }
        for (int i = _marks.Count-1; i >= 0; i--)
        {
            var (node,left,fade) = _marks[i]; left -= step; if (left <= 0) { node.QueueFree(); _marks.RemoveAt(i); continue; } _marks[i] = (node,left,fade); if (left < fade) ((ShaderMaterial)node.MaterialOverride!).SetShaderParameter("shown",(float)(left/fade));
        }
        if (_wading.Count > 0 && world.Tick%40 == 0) foreach (int id in _wading.Keys.Where(k => !world.Units[k].Present || world.Units[k].Health <= 0 || !_views[k].Drawn).ToArray()) { _wading[id].Node?.QueueFree(); _wading.Remove(id); }
    }
    private double _treadClock; private readonly List<(MeshInstance3D Node,double Left,double Fade)> _marks = [];

    /// <summary>A picture left on the ground for a while (a Balrog's scorched footprint).</summary>
    private void LayMark(int id,Vector3 at,float yaw)
    {
        if (SourceDb?["Decals"].Get(id) is not { } decal || Effects() is not { Floor: { } floor } effects || effects.DecalPicture(id) is not { } picture) return; var size = new Vector2(decal.Float("StartWidth"),decal.Float("StartHeight"));
        var material = new ShaderMaterial { Shader = _bibShader ??= new() { Code = BibCode },RenderPriority = -3 }; material.SetShaderParameter("picture",picture); material.SetShaderParameter("floor_heights",floor.Heights); material.SetShaderParameter("floor_size",floor.Size);
        var node = new MeshInstance3D { CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,Mesh = new QuadMesh { Size = size,SubdivideWidth = 5,SubdivideDepth = 5 },MaterialOverride = material,CustomAabb = new(new(-size.X,-10,-size.X),new(size.X*2,20,size.X*2)),Position = at,Rotation = new(0,yaw,0) };
        AddChild(node); double fade = Math.Max(.1,decal.Float("FadeOutDuration")); _marks.Add((node,decal.Float("FadeOutStartOffset")+fade,fade));
    }

    // ---- What stands on the map -----------------------------------------------------------------------------------

    private readonly List<(Node3D Node,float Reach)> _mapEffects = []; private bool _mapEffectsMade; private int _mapEffectsAt;
    /// <summary>The effects the map's makers placed on it. Only those about the view run.</summary>
    private void PresentMapEffects()
    {
        if (!_mapEffectsMade)
        {
            _mapEffectsMade = true; if (!_mapFromInstall || _installMap?.Map.World is not { } source || Effects() is not { } effects || SourceDb is not { } db) return;
            foreach (var placed in source.Placements.OtherPlaceables)
            {
                if (db["Effects"].Get((int)placed.RawWords[3]) is not { } record || effects.Create(record.Id,warm: true) is not { } node) continue;
                node.Position = new(-placed.Position[0],placed.Position[2],placed.Position[1]); node.Scale = new(Math.Max(.05f,placed.Scale[0]),Math.Max(.05f,placed.Scale[2]),Math.Max(.05f,placed.Scale[1])); node.Name = "MapEffect_"+placed.Name; node.Visible = false; AddChild(node); _mapEffects.Add((node,12));
            }
            if (_mapEffects.Count > 0) GD.Print($"Map: {_mapEffects.Count} of {source.Placements.OtherPlaceables.Count} effects placed on it");
        }
        for (int i = 0; i < Math.Min(24,_mapEffects.Count); i++)
        {
            var (node,_) = _mapEffects[_mapEffectsAt++%_mapEffects.Count]; float far = MissionScene ? 110 : 60; bool near = new Vector2(node.Position.X-_focus.X,node.Position.Z-_focus.Z).LengthSquared() < far*far;
            node.Visible = near && (_world!.IsExplored(ViewTeam,(int)(-node.Position.X*1000),(int)(node.Position.Z*1000)) || MissionScene);
        }
    }

    private sealed class Wild { public required LqrRecord Kind; public required Node3D Root; public required AnimationPlayer? Player; public MeshFrames? Frames; public required Dictionary<int,string> Clips; public required Vector3 Home; public required float Range; public Vector3 At,To; public double Rest; public float Yaw,Lift; public bool Going,Fleeing; public int State = -1; public Dictionary<int,float> Speeds = []; }
    private readonly List<Wild> _wild = []; private bool _wildMade; private readonly Random _wildDice = new(4711); private readonly Dictionary<string,(Dictionary<int,string> Clips,Dictionary<string,float> Speeds)> _wildKinds = [];
    /// <summary>AmbientLife: how long each kind waits before it wanders, what frightens it and from how near, how high it flies. Nothing of the fight depends on it.</summary>
    private void PresentWildlife(double delta)
    {
        var world = _world!; if (SourceDb is not { } db || _installModels is not { } install || !_mapFromInstall || _installMap?.Map.World is not { } source) return;
        if (!_wildMade)
        {
            _wildMade = true;
            foreach (var spot in PackMap.WildSpots(source))
            {
                if (db["AmbientLife"].Get(spot.Kind) is not { } kind || db["Units"].Get(kind.Int("UnitType")) is not { } unit || db["Models"].Get(unit.Int("Model")) is not { } model) continue;
                string file = "wild/"+model.Name+".glb"; if (!_wildKinds.ContainsKey(file)) { install.Models.NameWalker(file,model.Name); if (!install.Models.Has(file) || InstallModel(file) == null) continue; _wildKinds[file] = (WildClips(file),install.Models.Strides(file)); }
                for (int i = 0; i < spot.Count; i++)
                {
                    var home = new Vector3(-(float)spot.X,(float)spot.Height,(float)spot.Z); var root = LoadGlb(file); AddChild(root); root.Name = "Wild_"+_wild.Count; var one = new Wild { Kind = kind,Root = root,Player = Descendants(root).OfType<AnimationPlayer>().FirstOrDefault(),Frames = MeshFrames.Of(root),Clips = _wildKinds[file].Clips,Home = home,Range = (float)spot.Radius };
                    var strides = _wildKinds[file]; foreach (var (state,clip) in strides.Clips) if (strides.Speeds.Count > 0 && _wildSpeed(strides.Speeds,clip) is > 0 and var pace) one.Speeds[state] = pace;
                    one.At = one.To = WildPoint(one); one.Yaw = (float)_wildDice.NextDouble()*Mathf.Tau; one.Rest = _wildDice.NextDouble()*kind.Int("WanderTimeInterval")/1000.0; one.Lift = kind.Float("HeightAboveGround")+((float)_wildDice.NextDouble()*2-1)*kind.Float("HeightAboveGroundVariance"); _wild.Add(one);
                    if (kind.Int("HasShadow") == 0) foreach (var mesh in Descendants(root).OfType<GeometryInstance3D>()) mesh.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                }
            }
            if (_wild.Count > 0) GD.Print($"Map: {_wild.Count} small creatures: "+string.Join(", ",_wild.GroupBy(w => w.Kind.Text("Name")).Select(g => $"{g.Key} {g.Count()} ("+string.Join(" ",g.First().Speeds.Select(s => $"{s.Key}:{s.Value:0.0}"))+")")));
            float _wildSpeed(Dictionary<string,float> speeds,string clip) => speeds.TryGetValue(clip,out float own) ? own : 0;
        }
        float step = _paused ? 0 : (float)delta*_speed;
        foreach (var one in _wild)
        {
            var kind = one.Kind; bool near = new Vector2(one.At.X-_focus.X,one.At.Z-_focus.Z).LengthSquared() < (MissionScene ? 90*90 : 55*55),shown = near && world.InSight(ViewTeam,(int)(-one.At.X*1000),(int)(one.At.Z*1000)); one.Root.Visible = shown; if (!near) { if (one.Player != null) one.Player.SpeedScale = 0; continue; }
            bool flies = kind.Int("IgnorePathing") == 1 && kind.Int("BindToWater") == 0,swims = kind.Int("BindToWater") == 1; int hurry = 87,move = 96,idle = 35; // UNIT_ANIM_STATE_ of the creatures' own models if (!one.Clips.ContainsKey(hurry)) hurry = move; if (!one.Clips.ContainsKey(move)) move = hurry;
            if (kind.Int("ShouldSpook") == 1 && !one.Fleeing && step > 0)
            {
                float fear = kind.Float("SpookRadius"); int ax = (int)(-one.At.X*1000),az = (int)(one.At.Z*1000); SimUnit? near2 = null; foreach (int id in _presented) { var u = world.Units[id]; if (u.Present && u.Health > 0 && SimWorld.DistanceSquared(u.X,u.Z,ax,az) < (long)(fear*1000)*(long)(fear*1000)) { near2 = u; break; } }
                if (near2 != null) { var away = one.At-UnitPosition(near2); away.Y = 0; if (away.LengthSquared() < .01f) away = Vector3.Right; for (int turn = 0; turn < 7; turn++) { var to = one.At+away.Normalized().Rotated(Vector3.Up,(turn+1)/2*(turn%2 == 0 ? .5f : -.5f))*(fear+3); if (!WildMay(one,to)) continue; one.To = to; one.Going = one.Fleeing = true; break; } }
            }
            if (!one.Going && step > 0 && (one.Rest -= step) <= 0)
            {
                one.To = WildPoint(one); one.Going = (one.To-one.At).LengthSquared() > 1; one.Rest = (kind.Int("WanderTimeInterval")+(_wildDice.NextDouble()*2-1)*kind.Int("WanderTimeIntervalVariance"))/1000.0; if (kind.Int("AlwaysWanders") == 1) one.Rest = 0;
            }
            int state = one.Going ? one.Fleeing ? hurry : move : idle; if (!one.Clips.ContainsKey(state)) state = one.Clips.ContainsKey(idle) ? idle : one.Clips.Keys.DefaultIfEmpty(-1).First();
            if (one.Going && step > 0)
            {
                float pace = one.Speeds.GetValueOrDefault(one.Fleeing ? hurry : move,flies ? 3 : 1.2f); var way = one.To-one.At; way.Y = 0; float left = way.Length(); one.Yaw = Mathf.RotateToward(one.Yaw,Mathf.Atan2(way.X,way.Z),step*(flies ? 1.6f : 5)); var ahead = flies || swims ? new Vector3(Mathf.Sin(one.Yaw),0,Mathf.Cos(one.Yaw)) : way/Math.Max(.001f,left); var next = one.At+ahead*pace*step;
                if (left < (flies ? 2.5f : .3f) || !WildMay(one,next)) { one.Going = one.Fleeing = false; } else one.At = next;
            }
            float y = GroundAt(one.At.X,one.At.Z); if (flies) y += one.Lift; else if (swims && WaterFace(-one.At.X,one.At.Z) is var face && !float.IsNaN(face)) y = Mathf.Lerp(y,face,kind.Float("WaterDepthPercentage"))-.15f;
            one.At.Y = one.At.Y == 0 || Math.Abs(one.At.Y-y) > 6 ? y : Mathf.Lerp(one.At.Y,y,flies ? Math.Min(1,step*1.5f) : 1); one.Root.Position = one.At; one.Root.Rotation = new(0,one.Yaw,0);
            if (one.Player == null || !shown) continue; one.Player.SpeedScale = _paused ? 0 : _speed;
            one.Frames?.Set(state); if (one.State != state && one.Clips.TryGetValue(state,out var play)) { one.State = state; string? found = one.Player.GetAnimationList().FirstOrDefault(a => a == play || a.EndsWith('/'+play)); if (found != null) { one.Player.GetAnimation(found).LoopMode = Animation.LoopModeEnum.Linear; one.Player.Play(found,.2); } }
        }
    }
    private Vector3 WildPoint(Wild one) { for (int i = 0; i < 12; i++) { double turn = _wildDice.NextDouble()*Math.Tau,far = Math.Sqrt(_wildDice.NextDouble())*one.Range; var at = new Vector3(one.Home.X+(float)(Math.Cos(turn)*far),one.At.Y,one.Home.Z+(float)(Math.Sin(turn)*far)); if (WildMay(one,at)) return at; } return one.At == Vector3.Zero ? one.Home : one.At; }
    private bool WildMay(Wild one,Vector3 at)
    {
        int cell = _world!.Navigation.Cell((int)(-at.X*1000),(int)(at.Z*1000)); if (cell < 0) return false; float face = WaterFace(-at.X,at.Z),depth = float.IsNaN(face) ? 0 : face-GroundAt(at.X,at.Z);
        if (one.Kind.Int("BindToWater") == 1) return depth >= one.Kind.Float("MinWaterDepth")*.6f; return one.Kind.Int("IgnorePathing") == 1 || _world.Navigation.CanStand(cell) && depth < .2f;
    }
    private Dictionary<int,string> WildClips(string file)
    {
        var clips = new Dictionary<int,string>(); foreach (var state in ReadAppearance(file).GetProperty("models")[0].GetProperty("states").EnumerateArray()) if (state.GetProperty("choices").GetArrayLength() > 0 && state.GetProperty("choices")[0].GetProperty("clip").GetString() is { Length: > 0 } clip) clips.TryAdd(state.GetProperty("id").GetInt32(),clip); return clips;
    }

    // ---- Rain and wind --------------------------------------------------------------------------------------------

    private double _nextThunder;
    private void PresentWeatherSound(double delta)
    {
        if (SourceDb is not { } db || _installMap?.Map.World is not { } source || !_mapFromInstall) return; string set = source.TerrainSet.ToLowerInvariant(); bool mirk = set.Contains("mirk"),mordor = set.Contains("mordor");
        // The tables' rows are matched to the map's ground by their names: the game names no other link.
        var wind = db["Wind"].Get(mirk ? 3 : mordor ? 2 : 1); var fall = db["Precipitation"].Get(mirk ? 2 : mordor ? 0 : 1); if (wind == null || fall == null) return;
        int wet = _mission?.Humidity ?? 0; bool rains = wet >= Math.Max(RainFrom,fall.Int("PrecipHumidityLevel")); float share = rains ? Math.Clamp((wet-fall.Int("PrecipHumidityLevel"))/20f,0,1) : 0;
        _audio.Loop("wind",wind.Int("GentleSoundType"),wind.Float("MinSoundVolumePct"),delta); _audio.Loop("rain",fall.Int("SoundType"),rains ? Mathf.Lerp(fall.Float("MinSoundVolumePct"),fall.Float("MaxSoundVolumePct"),share) : 0,delta);
        if (!rains || _paused) { _nextThunder = 0; return; } double each = 60.0/Math.Max(.5,fall.Int("MaxLightningStrikesPerMinute")*Math.Max(.2f,share)); if (_nextThunder == 0) _nextThunder = _wildDice.NextDouble()*each;
        if ((_nextThunder -= delta) > 0) return; _nextThunder = each*(.5+_wildDice.NextDouble()); _audio.Effect(fall.Int(_wildDice.Next(3) switch { 0 => "ThunderSoundClose",1 => "ThunderSoundMedium",_ => "ThunderSoundDistant" }));
    }
}
