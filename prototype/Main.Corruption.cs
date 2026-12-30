using Godot;
using Reforged.Rendering;
using Reforged.Simulation;

/// <summary>Corrupted ground on screen (build-133, terrain skin build-136): the source's dark ash tiles over the map's own terrain
/// under every finished War Post and every Hovel the map started an Evil team with; it grows and goes as in the original.</summary>
public partial class Main
{
    private readonly Dictionary<(int X,int Z,int Radius),CorruptionGround.Blight> _blights = []; private MeshInstance3D? _blightSkin; private List<CorruptionGround.Blight> _blightLine = []; private bool _blightBegun;
    private MeshInstance3D? _terrainMesh;
    private CorruptionGround? _corruptionGround;

    private CorruptionGround? CorruptionSkin()
    {
        if (_corruptionGround != null || _terrainMesh == null) return _corruptionGround;
        var tiles = new List<Texture2D>();
        for (int n = 1; n <= 3; n++)
            try
            {
                var image = InstallFiles.LoadImage(CachePath($"terrain/corruption_tile_0{n}.png"));
                if (image == null) continue;
                image.GenerateMipmaps(); tiles.Add(ImageTexture.CreateFromImage(image));
            }
            catch (Exception) { break; }
        return _corruptionGround = new CorruptionGround(_terrainMesh,tiles.Count > 0 ? [.. tiles] : [CorruptionGround.FallbackTile()],ClassicLighting.CloudMap(_lighting),_campaignMission != null);
    }

    private void PresentCorruption()
    {
        var world = _world;
        if (world?.Corruption == null || OS.GetCmdlineUserArgs().Contains("--no-corruption")) return;
        var wanted = world.TeamFactions.Where(p => p.Value == SimWorld.Evil).SelectMany(p => world.CorruptedAreas(p.Key)).ToHashSet(); if (CorruptionSkin() is not { } skin) return;
        // The original's times: a post raised in play blights the ground about it in ten seconds, fast at first; one that falls keeps it two seconds more and gives it up in four.
        const double Grows = 10,Stays = 2,Fades = 4; double now = world.Tick/(double)SimWorld.TicksPerSecond; bool changed = false;
        foreach (var (key,blight) in _blights.ToArray())
        {
            if (!wanted.Contains(key)) { if (double.IsNaN(blight.Died)) { blight.Died = now; changed = true; } else if (now-blight.Died >= Stays+Fades) { _blights.Remove(key); changed = true; } }
            else if (!double.IsNaN(blight.Died)) { blight.Died = double.NaN; changed = true; }
        }
        foreach (var key in wanted.Where(k => !_blights.ContainsKey(k))) { _blights[key] = new(PositionOf(key.X,key.Z),key.Radius/1000f) { Born = _blightBegun ? now : double.NaN }; changed = true; }
        _blightBegun = true; bool moves = false;
        foreach (var blight in _blights.Values)
        {
            float grown = double.IsNaN(blight.Born) ? 1 : (float)Math.Clamp((now-blight.Born)/Grows,0,1),strength = double.IsNaN(blight.Died) ? 1 : (float)Math.Clamp(1-(now-blight.Died-Stays)/Fades,0,1); grown = 1-(1-grown)*(1-grown);
            if (grown != blight.Grown || strength != blight.Strength) { moves = true; blight.Grown = grown; blight.Strength = strength; }
        }
        if (changed)
        {
            // Ground two of them reach stays with the one that stands and has grown.
            _blightLine = [.. _blights.Values.OrderBy(b => double.IsNaN(b.Died) ? 0 : 1).ThenByDescending(b => b.Grown)]; _blightSkin?.QueueFree(); _blightSkin = _blightLine.Count > 0 ? skin.Create(_blightLine) : null; if (_blightSkin != null) AddChild(_blightSkin);
        }
        else if (moves) skin.Refresh(_blightLine);
    }
}
