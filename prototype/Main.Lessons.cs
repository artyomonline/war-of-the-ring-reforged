using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Reforged.Simulation;

/// <summary>The lessons: what the script waits to see done on the screen, a held camera, and places of power raised by a script.</summary>
public partial class Main
{
    private readonly HashSet<int> _reportedDeeds = []; private int _dropsHeeded,_raisedShown,_scrolledAt = -1,_mapScrolledAt = -1;
    private bool LessonHoldsCamera => _world?.Mission is { CameraHeld: true };

    private void ReportDeeds(MissionRuntime mission)
    {
        var world = _world!;
        if (mission.Dropped > _dropsHeeded) { _dropsHeeded = mission.Dropped; _selected.Clear(); _selectedStructure = null; }
        for (; _raisedShown < mission.RaisedPlaces.Count; _raisedShown++) ShowRaisedPlace(mission.RaisedPlaces[_raisedShown]);
        foreach (var ((what,id),(_,serial)) in mission.Awaited) if (Done(mission,what,id) && _reportedDeeds.Add(serial)) world.Enqueue(PlayerTeam,[],OrderKind.MissionSelect,(int)what,id);
    }

    private bool Done(MissionRuntime mission,MissionRuntime.Deed what,int id) => what switch
    {
        MissionRuntime.Deed.Pick => _selected.Contains(id),
        MissionRuntime.Deed.Drop => !_selected.Contains(id),
        MissionRuntime.Deed.PickBuilding => _selectedStructure is { } picked && _world!.ConstructionSites.GetValueOrDefault(id)?.Obstacle == picked,
        MissionRuntime.Deed.Plan => _constructionTargeting && _constructionBuilding != null && mission.PlannedBuilding(id) == _constructionBuilding,
        MissionRuntime.Deed.Scroll => _scrolledAt > mission.ScrollForgotten,
        MissionRuntime.Deed.ScrollMap => _mapScrolledAt > mission.MapForgotten && mission.Awaited[(what,id)].Of is var point && mission.Position(point) is { } to && Math.Abs(-_focus.X-to.X/1000f) < 20 && Math.Abs(_focus.Z-to.Z/1000f) < 20,
        MissionRuntime.Deed.AimPower => _pendingGlobalPower >= 0 && _world!.GlobalPower(_pendingGlobalPower,PlayerTeam)?.Id == id,
        _ => _commands.GlobalAbilitiesOpen,
    };

    private void ShowRaisedPlace((int Id,double Angle) raised)
    {
        if (_world!.PlacesOfPower.FirstOrDefault(p => p.Id == raised.Id) is not { } place) return;
        var root = new Node3D { Name = "RaisedPlace"+raised.Id }; AddChild(root); root.GlobalPosition = PositionOf(place.X,place.Z); root.RotationDegrees = new(0,(float)raised.Angle,0);
        DressPlace(place,root); _obstacleViews[place.Id] = root; RegisterStructure(place.Id,-1,place.Type,root);
    }
}
