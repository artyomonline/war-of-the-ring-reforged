namespace Reforged.Simulation;

/// <summary>Mac fork: what stands in an arrow's way, as in the original (Rings.exe 0x44006d): the lie of the land, the boxes of buildings and of
/// the objects that stop projectiles, each at its true height, and the decks of bridges and walls. Ground nobody can walk on stops nothing:
/// archers on a ledge shoot down over its brink and those below shoot back up.</summary>
public sealed partial class GridNavigation
{
    /// <summary>Boxes that came with no wall of their own (a building raised during play) stand on their footing, about this much higher.</summary>
    private const int WallRise = 2000;
    private readonly List<(int Id,NavigationFootprint Box)> _arrowWalls = [];
    private readonly HashSet<int> _walled = [];
    private readonly Dictionary<int,List<int>> _arrowCells = [];

    public void LoadArrowWalls(IEnumerable<(int Id,NavigationFootprint Box)> walls)
    {
        foreach (var (id,box) in walls) if (box.Polygon.Length >= 3) { _walled.Add(id); AddArrowWall(id,box); }
        foreach (var obstacle in _obstacles.Values.OrderBy(o => o.Id)) RaiseWalls(obstacle.Id,obstacle.Footprints);
        _wallsLoaded = true;
    }
    private bool _wallsLoaded;
    private void RaiseWalls(int id,NavigationFootprint[]? footprints)
    {
        if (!_walled.Add(id)) return; foreach (var foot in footprints ?? []) AddArrowWall(id,foot with { MaxHeight = foot.MaxHeight+WallRise });
    }
    private void AddArrowWall(int id,NavigationFootprint box)
    {
        int index = _arrowWalls.Count; _arrowWalls.Add((id,box));
        int xmin = Math.Max(0,box.Polygon.Min(p => p.X)/CellSize),xmax = Math.Min(Width-1,box.Polygon.Max(p => p.X)/CellSize),zmin = Math.Max(0,box.Polygon.Min(p => p.Z)/CellSize),zmax = Math.Min(Height-1,box.Polygon.Max(p => p.Z)/CellSize);
        for (int z = zmin; z <= zmax; z++) for (int x = xmin; x <= xmax; x++) { if (!_arrowCells.TryGetValue(z*Width+x,out var list)) _arrowCells[z*Width+x] = list = []; list.Add(index); }
    }

    private static bool Inside(FootprintPoint[] polygon,int x,int z)
    {
        int side = 0;
        for (int i = 0; i < polygon.Length; i++)
        {
            var a = polygon[i]; var b = polygon[(i+1)%polygon.Length]; long cross = (long)(b.X-a.X)*(z-a.Z)-(long)(b.Z-a.Z)*(x-a.X);
            if (cross == 0) continue; int sign = cross > 0 ? 1 : -1; if (side == 0) side = sign; else if (side != sign) return false;
        }
        return true;
    }

    // Surface planes and terrain block crossings; units do not block arrows.
    public bool HasLineOfFire(int ax,int ay,int az,int bx,int by,int bz)
    {
        int steps = Math.Max(1,(Math.Max(Math.Abs(bx-ax),Math.Abs(bz-az))+199)/200);
        int previousY = ay;
        for (int i = 0; i <= steps; i++)
        {
            int x = ax+(int)((long)(bx-ax)*i/steps),z = az+(int)((long)(bz-az)*i/steps);
            int y = ay+(int)((long)(by-ay)*i/steps),cell = Cell(x,z);
            if (cell < 0 || GroundHeight(x,z) >= y) return false;
            if (_arrowCells.TryGetValue(cell,out var near))
                foreach (int index in near)
                {
                    var (id,box) = _arrowWalls[index];
                    if (y <= box.MinHeight || y >= box.MaxHeight || _obstacles.ContainsKey(id) && !IsObstacleActive(id) || !Inside(box.Polygon,x,z)) continue;
                    // Whoever stands within a box (a tower's top, a gateway) is not shut in by it.
                    if (Inside(box.Polygon,ax,az) || Inside(box.Polygon,bx,bz)) continue;
                    return false;
                }
            if (_surfaceColumns.TryGetValue(cell,out var surfaces))
                foreach (int n in surfaces) if (NodeHeight(n) >= Math.Min(previousY,y) && NodeHeight(n) <= Math.Max(previousY,y)) return false;
            previousY = y;
        }
        return true;
    }
}
