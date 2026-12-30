using Godot;
using Reforged.Simulation;

/// <summary>An ore pile shrinks as it is mined: whole above 4000, then four ever smaller heaps
/// (Objects.UsesDepletionStates, DepletionLevel1-4; the model keeps one mesh for each: Depleted_00-03, Healthy).</summary>
public partial class Main : Node3D
{
    private const string OrePile = "OBJECT_RESOURCE_ORE_PILE";
    private static readonly (string Mesh,string Level)[] OreHeaps = [("WotrMesh_4","DepletionLevel1"),("WotrMesh_3","DepletionLevel2"),("WotrMesh_2","DepletionLevel3"),("WotrMesh_1","DepletionLevel4")];
    private sealed class OreHeap { public required MeshInstance3D[] Meshes; public string Shown = ""; }
    private readonly Dictionary<int,OreHeap> _oreHeaps = [];
    private int[]? _oreLevels; private int _oreTick = -1;

    private void PresentDepletion()
    {
        if (_world is not { } world || _installModels is not { } install || _oreTick == world.Tick/10) return; _oreTick = world.Tick/10;
        if (_oreLevels == null)
        {
            var record = install.Db["Objects"].Records.FirstOrDefault(r => r.Name == OrePile);
            _oreLevels = record == null ? [] : [.. OreHeaps.Select(h => (int)Math.Round(Convert.ToDouble(record[h.Level])*1000))];
        }
        if (_oreLevels.Length == 0) return;
        foreach (var ore in world.Resources.Values.Where(r => r.Kind == ResourceKind.Ore))
        {
            int at = Array.FindIndex(_oreLevels,level => ore.RemainingMilli < level); string mesh = at < 0 ? "WotrMesh_5" : OreHeaps[at].Mesh;
            if (!_oreHeaps.TryGetValue(ore.Id,out var heap))
            {
                if (at < 0 || !_structureViews.TryGetValue(ore.Id,out var view) || view.Type != OrePile) continue;
                const string file = "models/campaign/thing_object_resource_ore_pile.glb"; install.Models.Name(file,"MODEL_RESOURCE_ORE_PILE"); var model = LoadGlb(file);
                foreach (var child in view.Root.GetChildren()) if (child is Node3D part && part != view.Ring) part.Visible = false;
                view.Root.AddChild(model); _oreHeaps[ore.Id] = heap = new() { Meshes = [.. Descendants(model).OfType<MeshInstance3D>()] };
                if (_testNotes) GD.Print($"ORE {ore.Id} meshes {string.Join(" ",heap.Meshes.Select(m => m.Name+"/"+m.GetParent().Name))}");
            }
            if (heap.Shown == mesh) continue; heap.Shown = mesh;
            foreach (var part in heap.Meshes) part.Visible = part.Name.ToString() == mesh;
        }
    }
}
