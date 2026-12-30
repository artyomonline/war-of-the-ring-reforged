using Godot;
using Reforged.Rendering;
using Reforged.Simulation;
using System.Text.Json;

/// <summary>Mac fork: what the original shows on a building at work and around a held place of power. The building models name,
/// for each state (idle, training, researching, each healthy, damaged or badly damaged), the clip and which of their attached
/// effects run; the remake played only the idle clips. Also the progress bar under the health bar of a building under the pointer.</summary>
public partial class Main
{
    private SourceEffects? _sourceEffects;
    private sealed record WorkState(string? Clip,string? Name,int[] Effects);
    private sealed record WorkModel(Dictionary<int,WorkState> States,(int Effect,string Joint,Vector3 At,Quaternion Turn)[] Attached);
    private readonly Dictionary<string,WorkModel> _workModels = [];
    /// <summary>The effect nodes of one standing model, made when first needed.</summary>
    private sealed class ModelEffects(Node3D model,WorkModel source,SourceEffects effects,Color? team,bool moves = false)
    {
        private readonly Node3D?[] _nodes = new Node3D?[source.Attached.Length]; private readonly bool[] _made = new bool[source.Attached.Length]; private int[] _shown = [];
        public readonly WorkModel Source = source; public readonly Node3D Model = model;
        public int Running => _nodes.Count(n => IsInstanceValid(n) && n!.Visible);
        public void Show(int[] wanted)
        {
            if (ReferenceEquals(wanted,_shown)) return; _shown = wanted;
            // What is put out gives birth no more and fades with its last particle; lit again, it begins anew.
            for (int i = 0; i < _nodes.Length; i++)
            {
                bool on = wanted.Contains(i); if (on == _made[i]) continue; _made[i] = on; if (on) _nodes[i] = Attach(i); else { if (_nodes[i] is EffectNode node && IsInstanceValid(node)) node.Finish(); _nodes[i] = null; }
            }
        }
        private Node3D? Attach(int index)
        {
            var (id,joint,at,turn) = Source.Attached[index]; if (effects.Create(id,team,once: moves && !effects.Loops(id),warm: !moves) is not { } node) return null;
            var skeleton = Descendants(Model).OfType<Skeleton3D>().FirstOrDefault(); Node parent = skeleton ?? (Model.GetChildCount() > 0 ? Model.GetChild(0) : Model);
            if (skeleton != null && joint != "" && skeleton.FindBone(joint) >= 0) { var held = new BoneAttachment3D { BoneName = joint }; skeleton.AddChild(held); parent = held; }
            node.Position = at; node.Quaternion = turn; parent.AddChild(node); return node;
        }
    }
    private readonly Dictionary<Node3D,ModelEffects> _modelEffects = [];
    private readonly Dictionary<int,(ModelEffects? Free,ModelEffects?[] Held)> _placeEffects = [];
    private static readonly int[] NoEffects = [];
    private static Quaternion SourceTurn(float[] o) => new Quaternion(-o[1],o[3],o[2],o[0]) is var q && q.LengthSquared() > .01f ? q.Normalized() : Quaternion.Identity;
    private static Vector3 SourceAxes(float x,float y,float z) => new(-x,z,y);

    private SourceEffects? Effects()
    {
        _sourceEffects ??= _installModels is { } install ? new(install.Db,install.Archives) : null;
        if (_sourceEffects is { Floor: null } && _world?.Navigation is { } nav)
        {
            var heights = new float[(nav.Width+1)*(nav.Height+1)]; for (int i = 0; i < heights.Length; i++) heights[i] = nav.Heights[i]/1000f; var bytes = new byte[heights.Length*4]; Buffer.BlockCopy(heights,0,bytes,0,bytes.Length);
            using var image = Image.CreateFromData(nav.Width+1,nav.Height+1,false,Image.Format.Rf,bytes); _sourceEffects.Floor = (ImageTexture.CreateFromImage(image),new(nav.Width*nav.CellSize/1000f,nav.Height*nav.CellSize/1000f));
        }
        if (_sourceEffects is { Ground: null } && _world?.Navigation is { } field) _sourceEffects.Ground = (x,z) => field.GroundHeight((int)(-x*1000),(int)(z*1000))/1000f;
        return _sourceEffects;
    }

    private WorkModel ReadWork(string file)
    {
        if (_workModels.TryGetValue(file,out var known)) return known;
        var model = ReadAppearance(file).GetProperty("models")[0]; var states = new Dictionary<int,WorkState>();
        foreach (var state in model.GetProperty("states").EnumerateArray())
            if (state.GetProperty("choices").EnumerateArray().FirstOrDefault(c => c.GetProperty("weight").GetInt32() > 0) is { ValueKind: JsonValueKind.Object } choice)
                states[state.GetProperty("id").GetInt32()] = new(choice.GetProperty("clip").GetString(),state.GetProperty("name").GetString(),
                    choice.TryGetProperty("effects",out var on) && on.ValueKind == JsonValueKind.Array ? [.. on.EnumerateArray().Select(v => v.GetInt32())] : []);
        var attached = !model.TryGetProperty("effects",out var list) ? [] : list.EnumerateArray().Select(a =>
        {
            int id = a.TryGetProperty("effect",out var e) && e.ValueKind == JsonValueKind.Object && e.GetProperty("id") is { ValueKind: JsonValueKind.Number } n ? n.GetInt32() : -1;
            var o = a.GetProperty("offset").EnumerateArray().Select(v => v.GetSingle()).ToArray();
            return (id,a.TryGetProperty("joint_name",out var j) && j.ValueKind == JsonValueKind.String ? j.GetString()! : "",SourceAxes(o[4],o[5],o[6]),SourceTurn(o));
        }).ToArray();
        return _workModels[file] = new(states,attached);
    }

    /// <summary>1 training, 2 researching or upgrading, 0 at rest, and how far the work is.</summary>
    private (int Kind,float Done) BuildingWork(ConstructionSite site)
    {
        var world = _world!; if (!site.Complete) return (0,0);
        if (site.Building == SimWorld.CatapultName)
        {
            // Swinging, at rest without its stone, being loaded, ready with the stone on the arm (states 14, 0, 11 and 3 of its model).
            int left = world.MissionReload.GetValueOrDefault(site.Id)-world.Tick,load = SimWorld.CatapultRestTicks/2;
            return left > SimWorld.CatapultReloadTicks-SimWorld.CatapultClipTicks ? (3,0) : left > load ? (0,0) : left > 0 ? (4,0) : (5,0);
        }
        if (site.Upgrading && world.UpgradeRules(site) is { } upgrade) return (2,site.UpgradeTicks/(float)Math.Max(1,upgrade.DurationTicks));
        if (site.Research is { } name && world.Techniques.FirstOrDefault(t => t.Name == name) is { } technique) return (2,site.ResearchTicks/(float)Math.Max(1,technique.DurationTicks));
        if (world.Producers.TryGetValue(site.Id,out var producer) && producer.Queue.Count > 0 && world.ProductionRules.TryGetValue(producer.Queue[0].Unit,out var unit))
            return (1,producer.ProgressTicks/(float)Math.Max(1,unit.DurationTicks));
        return (0,0);
    }

    /// <summary>The source state a standing building is in: its idle one when the model has none for the work.</summary>
    private static (int Id,WorkState? State) StateFor(WorkModel model,int work,int damage)
    {
        if (work >= 3 && damage == 0) { int wanted = work switch { 3 => 14,4 => 11,_ => 3 }; if (model.States.TryGetValue(wanted,out var pose)) return (wanted,pose); }
        int[] ids = work switch { 1 => [.. new[] {3,5,4}.Skip(damage).Take(1),3,.. new[] {6,8,7}.Skip(damage).Take(1),6],2 => [.. new[] {6,8,7}.Skip(damage).Take(1),6,.. new[] {3,5,4}.Skip(damage).Take(1),3],_ => [] };
        foreach (int id in ids.Append(damage)) if (model.States.TryGetValue(id,out var state)) return (id,state);
        return (0,model.States.GetValueOrDefault(0));
    }

    /// <summary>Runs the building's effects and, where the work has one of its own, its clip; returns the state's key for the caller's view.</summary>
    private int PresentBuildingWork(ConstructionSite site,BuildingVisual view,int stage,int damage,out WorkState? state)
    {
        state = null; if (stage < 3 || Effects() is not { } effects) { ShowModelEffects(view.Model,NoEffects); return 0; }
        var source = ReadWork(_constructionFiles[view.Building]); var (kind,_) = BuildingWork(site); (int id,state) = StateFor(source,kind,damage);
        if (source.Attached.Length > 0)
        {
            if (!_modelEffects.TryGetValue(view.Model,out var running)) _modelEffects[view.Model] = running = new(view.Model,source,effects,TeamColor(site.Team));
            running.Show(state?.Effects ?? NoEffects);
        }
        return kind == 0 ? 0 : id;
    }
    private void ShowModelEffects(Node3D model,int[] wanted) { if (_modelEffects.TryGetValue(model,out var running)) running.Show(wanted); }

    private void PresentWorkBar(ConstructionSite site,BuildingVisual view)
    {
        // The violet bar stands over one's own building for as long as something waits in its line (Rings.exe 0x5299d5); one still going up has its health alone.
        bool mine = site.Team == PlayerTeam || _observing,near = mine && (_hoveredStructure == site.Obstacle || _selectedStructure == site.Obstacle);
        view.Bar.Forced = site.Complete && (near || AllBars); var (kind,done) = mine && !NoBars ? BuildingWork(site) : (0,0);
        if (kind > 2) kind = 0;
        if (kind == 0) { view.Work?.Conceal(); return; }
        if (view.Work == null) { view.Work = new HealthBar(view.Bar.Size.X,view.Bar.Size.Y) { Forced = true }; view.Root.AddChild(view.Work); }
        view.Work.Refresh(Math.Max(1,(int)(done*1000)),1000);
        var down = view.Root.GlobalBasis.Inverse()*-_camera.GlobalBasis.Y; view.Work.SetStyle(new Color("b06fc4"),view.Bar.Position+down*view.Bar.Size.Y*1.25f);
    }

    /// <summary>A place of power's own sparks and leaves; once held, also the tracks in its holder's colour. In a mission that is gold for the player's side, as in the recording of The Grey Ledge (24:00), not the blue of his banners.</summary>
    private void PresentPlaceEffects()
    {
        if (_world is not { } world || Effects() is not { } effects) return;
        foreach (var place in world.PlacesOfPower)
        {
            if (!_placeModels.TryGetValue(place.Type,out string? file) || !_obstacleViews.TryGetValue(place.Id,out var root) || !root.Visible) continue;
            if (!_placeEffects.TryGetValue(place.Id,out var made))
            {
                _placeEffects[place.Id] = made = (null,new ModelEffects?[_teamColors.Length]);
                // The recording's Tower Guardian stands in a pool of warm light of its own; no other place of power does. Its source in the map is not found: matched by eye.
                if (_campaign != null && root.Name.ToString().StartsWith("OBJECT_POP_TOWER")) { var glow = new OmniLight3D { Name = "GuardianLight",LightColor = new Color("fff0b4"),LightEnergy = 3.2f,OmniRange = 19,OmniAttenuation = .9f,ShadowEnabled = false }; root.AddChild(glow); glow.GlobalPosition = root.GlobalPosition+Vector3.Up*7; }
            }
            var source = ReadWork(file); var all = source.States.GetValueOrDefault(0)?.Effects ?? NoEffects; int owner = place.Owner >= 0 && place.Owner < made.Held.Length ? place.Owner : -1;
            bool seen = !Fogged || world.InSight(ViewTeam,place.X,place.Z);
            if (owner < 0 && made.Free == null) _placeEffects[place.Id] = made = (new(root,source,effects,null),made.Held);
            if (owner >= 0) made.Held[owner] ??= new(root,source,effects,_mission != null ? new Color(_world!.Enemies(PlayerTeam,owner) ? "e65045" : "f0c040") : TeamColor(owner).Lightened(.18f));
            made.Free?.Show(seen && owner < 0 ? all : NoEffects);
            for (int i = 0; i < made.Held.Length; i++) made.Held[i]?.Show(seen && i == owner ? all : NoEffects);
        }
    }
}
