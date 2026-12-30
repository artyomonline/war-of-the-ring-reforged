using Godot;
using Reforged.Simulation;
using Reforged.Rendering;
/// <summary>--work-shots: pictures of buildings at work and of places of power, held and not.</summary>
public partial class Main
{
    private readonly List<Node3D> _gallery = []; private int _workShot;
    private async void WorkPictures()
    {
        if (!OS.GetCmdlineUserArgs().Contains("--work-shots") || _world is not { } world) return;
        async Task Shot(string name) { await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng($"{ProofFolder.Path}/ws-{name}.png"); }
        void Look(float x,float z,float distance) { _focus = new(x,world.Navigation.GroundHeight((int)(-x*1000),(int)(z*1000))/1000f,z); _distance = distance; UpdateCamera(); }
        var home = world.ConstructionSites.Values.First(s => s.Team == 0); var (hx,hz) = world.SitePosition(home);
        if (_workShot == 0 && world.Tick >= 20)
        {
            _workShot = 1; _revealMap = true; world.GrantResources(0,5000); world.Enqueue(0,[],OrderKind.Train,0,home.Id); world.Enqueue(0,[],OrderKind.Train,0,home.Id); _selectedStructure = home.Obstacle; Look(-hx/1000f,hz/1000f-1,17);
            foreach (var (place,i) in world.PlacesOfPower.Select((p,i) => (p,i))) if (i%2 == 0) place.Owner = i%4/2;
            GD.Print("WORK places "+string.Join(" ",world.PlacesOfPower.Select(p => $"{p.Type}:{p.Owner}")));
        }
        else if (_workShot == 1 && world.Tick >= 160) { _workShot = 2; _hud.Visible = false; GD.Print("WORK running "+string.Join(" ",_modelEffects.Values.Select(e => e.Running))); foreach (var v in _constructionViews.Values.Take(1)) foreach (var m in Descendants(v.Model).OfType<MultiMeshInstance3D>()) GD.Print($"WORK at {m.GlobalPosition-v.Root.GlobalPosition} parent {m.GetParent().GetParent().Name}/{(m.GetParent().GetParent() as BoneAttachment3D)?.BoneName} n {m.Multimesh.InstanceCount} vis {m.IsVisibleInTree()}"); await Shot("home"); var p = world.PlacesOfPower[0]; Look(-p.X/1000f,p.Z/1000f,20); }
        else if (_workShot == 2 && world.Tick >= 300) { _workShot = 3; await Shot("held"); if (world.PlacesOfPower.FirstOrDefault(p => p.Owner < 0) is { } p) Look(-p.X/1000f,p.Z/1000f,20); }
        else if (_workShot == 3 && world.Tick >= 440)
        {
            _workShot = 4; await Shot("free"); int n = 0; var centre = world.PlacesOfPower[0]; Vector3 Flat(int i) { int x = centre.X-20000+i%4*13000,z = centre.Z-16000+i/4*14000; return new(-x/1000f,world.Navigation.GroundHeight(x,z)/1000f,z/1000f); }
            foreach (var (name,file) in _constructionFiles.OrderBy(f => f.Key))
            {
                var source = ReadWork(file); if (source.Attached.Length == 0 || !name.Contains(OS.GetCmdlineUserArgs().Contains("--evil") ? "_E_" : "_G_") || name.Contains("LEVEL_") && !name.Contains("LEVEL_1")) continue; var model = LoadGlb(file,_teamColors[0]); var root = new Node3D { Position = Flat(n) }; AddChild(root); root.AddChild(model); _gallery.Add(root); n++;
                var (id,state) = StateFor(source,1,0); if (state?.Clip is { } clip) new UnitAppearance(model,ReadAppearance(file)).Apply(clip,0,state.Name);
                var running = new ModelEffects(model,source,Effects()!,_teamColors[0]); running.Show(state?.Effects ?? []); GD.Print($"WORK {n} {name} state {id} effects {running.Running}/{state?.Effects.Length}");
            }
            _focus = Flat(OS.GetCmdlineUserArgs().Contains("--evil") ? 6 : 1)+new Vector3(-6,0,2); _distance = 30; _hud.Visible = false; UpdateCamera();
        }
        else if (_workShot == 4 && world.Tick >= 560) { _workShot = 5; await Shot("gallery"); GetTree().Quit(0); }
    }
}
