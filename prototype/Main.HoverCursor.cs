using Godot;
using Reforged.Simulation;

/// <summary>Mac fork: the original's pointer tells what a right-click will do: a sword or a bow over an enemy, a hammer over the
/// player's damaged building, a pick over ore, a bucket over a well, a door, a boulder, and arrows while the view scrolls.</summary>
public partial class Main
{
    private string? HoverCursor()
    {
        if (_world is not { } world || _panning) return null;
        if (_constructionTargeting) return _constructionPreview == null || !_placementAim ? null : _previewValid ? _constructionBuilding is { } raised && ResourceBuildingKind(raised) != null ? "repair" : null : "negative";
        var edge = EdgePan(); if (edge != Vector2.Zero && !_gameMenu.Visible)
            return "scroll_arrow_"+(edge.X != 0 && edge.Y != 0 ? $"diagonal_{(edge.Y < 0 ? "top" : "bottom")}{(edge.X < 0 ? "left" : "right")}" : edge.X != 0 ? edge.X < 0 ? "left" : "right" : edge.Y < 0 ? "up" : "down");
        var mine = world.ActiveUnits.Where(u => _selected.Contains(u.Id) && u.Team == PlayerTeam && u.Present).ToArray(); if (mine.Length == 0) return null;
        bool workers = mine.Any(u => world.Workers.ContainsKey(u.Definition.Name)); var fighters = mine.Where(u => u.Definition.Attacks.Length > 0).ToArray();
        string Strike(bool can) => (can ? "attack_" : "cannot_attack_")+(fighters.Count(u => u.Definition.IsRanged)*2 > fighters.Length ? "missile" : "melee");
        if (_hoveredUnit >= 0 && _hoveredUnit < world.Units.Count)
        {
            var under = world.Units[_hoveredUnit]; if (fighters.Length > 0 && world.CanFree(PlayerTeam,under.Id) && fighters.Any(u => u.Id != under.Id)) return "get_object"; if (world.Enemies(PlayerTeam,under.Team)) return fighters.Length == 0 ? null : Strike(fighters.Any(u => !world.Rules.Pair(u.Definition.Id,under.Definition.Id).Invincible));
        }
        if (_mission is { } mission && !mission.Cinematic)
        {
            float reach = GetViewport().GetVisibleRect().Size.Y*.05f; bool Near(Vector3 at) => !_camera.IsPositionBehind(at) && _camera.UnprojectPosition(at).DistanceTo(_pointerPosition) < reach;
            if (mission.Boulders.Any(b => !b.Rolling && !b.Broken && _boulderViews.TryGetValue(b.Id,out var view) && Near(view.GlobalPosition+new Vector3(0,1,0)))) return "push_boulder";
            if (fighters.Length > 0 && mission.Things.Any(t => !t.Broken && (t.Id == _hoveredStructure || Near(PositionOf(t.X,t.Z)+new Vector3(0,2,0))))) return Strike(true);
        }
        if (_hoveredStructure >= 0)
        {
            var site = world.ConstructionSites.Values.FirstOrDefault(s => s.Obstacle == _hoveredStructure && s.Health > 0 && s.Team >= 0);
            if (site != null && world.Enemies(PlayerTeam,site.Team)) return fighters.Length > 0 ? Strike(true) : null;
            if (site != null && site.Team == PlayerTeam)
            {
                if (workers && (!site.Complete || site.Health < world.SiteRules(site).MaxHealth)) return "repair";
                // Over his own Mill or Foundry the worker's pointer stays what it is over the well or the ore.
                if (workers && _structureViews.TryGetValue(site.Obstacle,out var seen) && seen.Resource is int stock && stock >= 0 && world.Resources.TryGetValue(stock,out var worked)) return worked.Kind == ResourceKind.Ore ? "mining" : "get_water";
                if (site.Complete && mine.Any(u => world.CanGarrison(u,site))) return "enter_building";
                if (workers && mine.Any(u => u.CargoMilli > 0) && world.OwnedDropOff(PlayerTeam,site.Obstacle) != null) return "return_resource";
                return null;
            }
        }
        if (workers && ResourceAt(_pointerPosition) is { } source) return source.Kind == ResourceKind.Ore ? "mining" : "get_water";
        return null;
    }
}
