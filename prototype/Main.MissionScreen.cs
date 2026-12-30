using Godot;
using Reforged.Presentation;
using Reforged.Simulation;
using Reforged.Install;

/// <summary>What a mission shows over the battlefield: its scenes (black bars, the script's camera, speech with a portrait),
/// objectives, hints, and the end. Everything is read from MissionRuntime's state each frame.</summary>
public partial class Main
{
    private CanvasLayer? _missionLayer;
    private ColorRect _missionFade = null!,_barTop = null!,_barBottom = null!;
    private Label _speechName = null!,_speechText = null!,_skipHint = null!,_hintText = null!;
    private TextureRect _speechPortrait = null!;
    private PanelContainer _hintBox = null!,_objectiveBox = null!;
    private VBoxContainer _objectiveList = null!;
    private Control? _missionEnd;
    private int _spokenSerial,_missionMusic,_missionSounds,_missionVoices,_missionFlashes,_missionFocus = -1,_shownHints,_hintUntil,_objectiveState = -1;
    private bool _wasCinematic,_objectivesHidden; private readonly Dictionary<int,(Vector3 Middle,float Radius)> _boulderBodies = [];
    private readonly Queue<string> _hintQueue = [];
    private readonly HashSet<int> _reportedTypes = [];

    private static float MissionScale(Vector2 view) => Math.Clamp(view.Y/900f,.8f,2.5f);

    private void CreateMissionScreen()
    {
        _missionLayer = new CanvasLayer { Layer = 12 }; AddChild(_missionLayer);
        var view = GetViewport().GetVisibleRect().Size; float s = MissionScale(view); int S(float v) => Mathf.RoundToInt(v*s);
        var font = FrontEndArt.Shared.Immortal(24);
        Label Text(int size,Color color,bool title = false)
        {
            var label = new Label { MouseFilter = Control.MouseFilterEnum.Ignore }; label.AddThemeFontSizeOverride("font_size",S(size)); label.AddThemeColorOverride("font_color",color);
            label.AddThemeColorOverride("font_shadow_color",new Color(0,0,0,.9f)); label.AddThemeConstantOverride("shadow_offset_x",2); label.AddThemeConstantOverride("shadow_offset_y",2);
            if (title && font != null) label.AddThemeFontOverride("font",font); return label;
        }
        PanelContainer Box(float alpha)
        {
            var box = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            box.AddThemeStyleboxOverride("panel",new StyleBoxFlat { BgColor = new Color(.06f,.05f,.035f,alpha),BorderColor = new Color("8f7444"),BorderWidthLeft = 1,BorderWidthRight = 1,BorderWidthTop = 1,BorderWidthBottom = 1,
                ContentMarginLeft = S(14),ContentMarginRight = S(14),ContentMarginTop = S(10),ContentMarginBottom = S(10) }); return box;
        }
        _objectiveBox = Box(.72f); _missionLayer.AddChild(_objectiveBox); _objectiveBox.Position = new(S(14),S(14));
        _objectiveList = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore }; _objectiveList.AddThemeConstantOverride("separation",S(3)); _objectiveBox.AddChild(_objectiveList);
        _hintBox = Box(.85f); _missionLayer.AddChild(_hintBox); _hintBox.Visible = false; _hintText = Text(17,new Color("f3e6c4")); _hintText.AutowrapMode = TextServer.AutowrapMode.WordSmart; _hintText.CustomMinimumSize = new(S(480),0); var hintRow = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore }; hintRow.AddThemeConstantOverride("separation",S(10)); _hintBox.AddChild(hintRow); if (InstallArt.Region("Console/Objectives Screen/Objectives_Hints_Button_G") is { } hand) hintRow.AddChild(new TextureRect { Texture = hand,ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,CustomMinimumSize = new(S(44),S(44)),SizeFlagsVertical = Control.SizeFlags.ShrinkBegin,MouseFilter = Control.MouseFilterEnum.Ignore }); hintRow.AddChild(_hintText);
        _barTop = new ColorRect { Color = Colors.Black }; _barBottom = new ColorRect { Color = Colors.Black }; _missionLayer.AddChild(_barTop); _missionLayer.AddChild(_barBottom);
        _speechPortrait = new TextureRect { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,MouseFilter = Control.MouseFilterEnum.Ignore }; _missionLayer.AddChild(_speechPortrait);
        _speechName = Text(22,new Color("f2d27a"),true); _speechText = Text(20,Colors.White,true); _speechText.AutowrapMode = TextServer.AutowrapMode.WordSmart; _missionLayer.AddChild(_speechName); _missionLayer.AddChild(_speechText);
        _missionFade = new ColorRect { Color = Colors.Black,MouseFilter = Control.MouseFilterEnum.Ignore }; _missionLayer.AddChild(_missionFade); _missionFade.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _skipHint = Text(14,new Color(1,1,1,.55f)); _skipHint.Text = "Esc – skip"; _missionLayer.AddChild(_skipHint);
        // A restored match has already said and shown what its orders brought back.
        _spokenSerial = _mission!.Speech?.Serial ?? 0; _missionSounds = _mission.Sounds.Count; _missionVoices = _mission.Voices.Count; _missionFlashes = _mission.Flashes.Count; _shownHints = _mission.Hints.Count;
    }

    private static readonly float SceneFov = float.TryParse(OS.GetCmdlineUserArgs().FirstOrDefault(x => x.StartsWith("--scene-fov="))?[12..],out float given) ? given : 28.65f;
    private bool MissionScene => _mission is { Cinematic: true,Ended: false };

    /// <summary>The scene holds the controls: Esc, Space, Enter or a click passes it over.</summary>
    private bool MissionInput(InputEvent input)
    {
        if (_mission is not { } mission) return false;
        if (mission.Ended) return true;
        if (input is InputEventKey { Pressed: true,Echo: false,Keycode: Key.Tab or Key.O,CtrlPressed: false,AltPressed: false,MetaPressed: false } && !MissionScene) { ToggleObjectives(); return true; }
        if (ObjectivesOpen) { if (input is InputEventKey { Pressed: true,Echo: false,Keycode: Key.Escape or Key.Enter }) CloseObjectives(); return true; }
        if (!MissionScene) return false;
        if (!mission.Skipping && input is InputEventKey { Pressed: true,Echo: false,Keycode: Key.Escape or Key.Space or Key.Enter }) _world!.Enqueue(PlayerTeam,[],OrderKind.MissionSkip);
        return true;
    }

    /// <summary>A right-click on a boulder sends the nearest selected unit to push it.</summary>
    private bool TryPushBoulder(Vector2 mouse)
    {
        if (_mission is not { } mission || _orders.Pending != null) return false;
        if (_hoveredUnit >= 0 && _world!.CanFree(PlayerTeam,_hoveredUnit))
        {
            var friends = _world.Units.Where(u => u.Team == PlayerTeam && u.Present && u.Id != _hoveredUnit && _selected.Contains(u.Id)).Select(u => u.Id).ToArray();
            if (friends.Length > 0) { _world.Enqueue(PlayerTeam,friends,OrderKind.MissionFree,target: _hoveredUnit); _status = "Cut him free"; return true; }
        }
        var thing = mission.Things.Where(t => !t.Broken && PositionOf(t.X,t.Z) is var place && !_camera.IsPositionBehind(place)).Select(t => (t,Distance: _camera.UnprojectPosition(PositionOf(t.X,t.Z)+new Vector3(0,2,0)).DistanceTo(mouse))).OrderBy(p => p.Distance).FirstOrDefault();
        // The whole of the thing answers the pointer, as any building does, and not its middle alone.
        var over = StructureAt(mouse); if (over is { } hit && mission.Things.FirstOrDefault(t => t.Id == hit.Id && !t.Broken) is { } whole) thing = (whole,0); else if (over != null) thing.Distance = float.MaxValue;
        if (thing.t != null && thing.Distance < GetViewport().GetVisibleRect().Size.Y*.07f)
        {
            var force = _world!.Units.Where(u => u.Team == PlayerTeam && u.Present && _selected.Contains(u.Id)).Select(u => u.Id).ToArray();
            if (force.Length > 0) { _world.Enqueue(PlayerTeam,force,OrderKind.MissionPush,target: thing.t.Id); _status = "Break it down"; return true; }
        }
        var boulder = mission.Boulders.Where(b => !b.Rolling && !b.Broken && _boulderViews.TryGetValue(b.Id,out var view) && !_camera.IsPositionBehind(view.GlobalPosition))
            .Select(b => (b,Distance: _camera.UnprojectPosition(_boulderViews[b.Id].GlobalPosition+new Vector3(0,1,0)).DistanceTo(mouse))).OrderBy(p => p.Distance).FirstOrDefault();
        if (boulder.b == null || boulder.Distance > GetViewport().GetVisibleRect().Size.Y*.05f) return false;
        var units = _world!.Units.Where(u => u.Team == PlayerTeam && u.Present && _selected.Contains(u.Id)).Select(u => u.Id).ToArray(); if (units.Length == 0) return false;
        _world.Enqueue(PlayerTeam,units,OrderKind.MissionPush,target: boulder.b.Id); _status = "Push the boulder"; return true;
    }

    private int _pendingCatapult = -1;
    /// <summary>The original's Launch Catapult, in the first place of its grid: the button, then the target.</summary>
    private bool ChooseCatapult()
    {
        if (_mission == null || SelectedOwnSite() is not { Building: SimWorld.CatapultName } site) return false;
        if (_pendingCatapult == site.Id && _orders.Pending == OrderKind.UsePlacePower) { CancelTargeting(); return true; }
        if (!_world!.MissionCatapultReady(site.Id,PlayerTeam,out int seconds)) { Notify(!site.Complete ? "The catapult is not finished yet" : site.Health*100L <= _world.SiteMaxHealth(site)*66L ? "The catapult must be repaired" : $"The catapult is being loaded: {seconds} s"); return true; }
        CancelTargeting(); _pendingCatapult = site.Id; _orders.Begin(OrderKind.UsePlacePower); _dragging = false; _hud.SelectionBox = null; _status = "Choose the target"; return true;
    }

    private bool CatapultMark(Vector2 mouse,out GroundHit hit)
    {
        hit = default; if (GlobalGroundAt(mouse) is not { } ground) return false; hit = new(ground.Node,ground.Position); int cell = _world!.Navigation.Cell((int)(ground.Position.X*1000),(int)(ground.Position.Z*1000)); if (cell < 0) return false;
        var (x,z) = _world.Navigation.Center(cell); return _world.MissionCatapultMayHit(_pendingCatapult,PlayerTeam,x,z);
    }
    private readonly record struct GroundHit(int Node,System.Numerics.Vector3 Position);

    private void UpdateCatapultCursor(bool overInterface)
    {
        if (!_world!.MissionCatapultReady(_pendingCatapult,PlayerTeam,out _)) { CancelTargeting(); _commands.UpdateCursor(null); return; }
        bool valid = false; if (!overInterface) { valid = CatapultMark(_pointerPosition,out var hit); if (hit.Node != 0 || valid) ShowAbilityArea(hit.Position,10_000,valid,111); }
        _commands.UpdateCursor(OrderKind.UsePlacePower,valid,overInterface,"cursor_g_attack_here");
    }

    /// <summary>Launches at the ground, the unit or the building under the pointer.</summary>
    private void TargetCatapult(Vector2 mouse)
    {
        if (_world == null || !_world.MissionCatapultReady(_pendingCatapult,PlayerTeam,out _)) { CancelTargeting(); return; }
        if (!CatapultMark(mouse,out var hit)) { Notify("The catapult cannot throw there"); return; }
        int id = _pendingCatapult; _world.Enqueue(PlayerTeam,[],OrderKind.SetRallyPoint,_world.Navigation.Cell((int)(hit.Position.X*1000),(int)(hit.Position.Z*1000)),id);
        CancelTargeting(); _status = "The Catapult has been launched"; ShowGroundCommandFeedback(new(-hit.Position.X,hit.Position.Y,hit.Position.Z));
    }

    private static Vector3 SourcePoint(double[] at) => new(-(float)at[0],(float)at[2],(float)at[1]);

    /// <summary>The moisture it rains from: the scripts only ever set 100 for a storm and 30 for its end.</summary>
    private const int RainFrom = 90; private Reforged.Rendering.Rain? _rain;
    private void PresentMission(double delta)
    {
        if (_mission is not { } mission || _missionLayer == null) return;
        var world = _world!; int tick = world.Tick; var view = GetViewport().GetVisibleRect().Size; float s = MissionScale(view); int S(float v) => Mathf.RoundToInt(v*s);
        if (mission.Error is { } error && _status != error) { if (_objectiveState != -2) GD.PushError("Mission script: "+error); _objectiveState = -2; }
        // The black over the picture.
        var fade = mission.Fade; float dark = tick >= fade.End ? fade.To : fade.From+(fade.To-fade.From)*(tick-fade.Start)/Math.Max(1,fade.End-fade.Start);
        _missionFade.Color = new Color(0,0,0,Math.Clamp(dark,0,1)); _missionFade.Visible = dark > .001f;
        LightThings();
        if (mission.Humidity >= RainFrom && _rain == null) { _rain = new(); AddChild(_rain.Node); }
        if (_rain != null) { var ahead = -_camera.GlobalBasis.Z; _rain.Update(mission.Humidity >= RainFrom,_camera.GlobalPosition+ahead*24-Vector3.Up*4,(float)delta); }
        // The scene: bars, no console, the script's camera.
        bool scene = MissionScene; float bar = view.Y*.11f;
        _barTop.Visible = _barBottom.Visible = scene; _barTop.Size = new(view.X,bar); _barBottom.Position = new(0,view.Y-bar*1.35f); _barBottom.Size = new(view.X,bar*1.35f);
        _skipHint.Visible = scene && !mission.Skipping; _skipHint.Position = new(view.X-S(110),S(12));
        if (scene != _wasCinematic) { _wasCinematic = scene; _camera.Fov = scene ? SceneFov : 48; Input.MouseMode = scene ? Input.MouseModeEnum.Hidden : Input.MouseModeEnum.Visible; _hud.Visible = !scene && !_hideHud; _camera.SetCullMaskValue(19,!scene); if (!scene) UpdateCamera(); else { _dragging = false; _hud.SelectionBox = null; } }
        if (mission.Focus.Tick > _missionFocus) { _missionFocus = mission.Focus.Tick; _focus = PositionOf(mission.Focus.X,mission.Focus.Z); UpdateCamera(); }
        if (scene && mission.CameraEnabled && PresentFlight(mission)) { }
        else if (scene && mission.CameraEnabled && _campaign!.Cameras.FirstOrDefault(c => c.Name == mission.CameraPoint) is { } point)
        {
            var eye = SourcePoint(point.Eye); eye.Y = Math.Max(eye.Y,world.Navigation.GroundHeight(Mm(point.Eye[0]),Mm(point.Eye[1]))/1000f+1);
            _camera.VOffset = 0; _camera.Position = eye; _camera.LookAt(SourcePoint(point.Target));
        }
        ShakeView(mission); FlashThings(mission);
        foreach (uint broken in mission.BrokenObjects)
            if (_thingsGone.Add(broken) && _thingNames.TryGetValue((int)(broken-MissionRuntime.ObjectHandle(0)),out var thingName) && Descendants(GetNode(".")).OfType<Node3D>().FirstOrDefault(n => n.Name.ToString() == thingName) is { } ruin) ruin.Visible = LeavesRuin(mission,broken);
        // Boulders.
        foreach (var boulder in mission.Boulders)
            if (_boulderViews.TryGetValue(boulder.Id,out var stone))
            {
                stone.Visible = !boulder.Broken; if (!boulder.Rolling) continue;
                // The stone rests on the ground by its underside, as high as the map stood it (its own middle is what is moved).
                // The stone's own middle rolls: it turns about that, at its half height over the highest ground under it.
                if (!_boulderBodies.TryGetValue(boulder.Id,out var body))
                {
                    var box = new Aabb(); bool any = false; foreach (var mesh in Descendants(stone).OfType<MeshInstance3D>().Where(m => m.Mesh != null)) { var part = mesh.GlobalTransform*mesh.GetAabb(); box = any ? box.Merge(part) : part; any = true; }
                    var middle = any ? box.GetCenter() : stone.GlobalPosition+Vector3.Up; _boulderBodies[boulder.Id] = body = (stone.GlobalTransform.AffineInverse()*middle,any ? Math.Clamp(Math.Min(box.Size.X,Math.Min(box.Size.Y,box.Size.Z))*.5f,.4f,3) : 1);
                }
                float under = (float)boulder.Y; if (boulder.SpeedY == 0) for (int a = 0; a < 6; a++) under = Math.Max(under,GroundAt(-(float)boulder.X+MathF.Cos(a*1.047f)*body.Radius*.6f,(float)boulder.Z+MathF.Sin(a*1.047f)*body.Radius*.6f));
                var axis = new Vector3((float)boulder.SpeedZ,0,(float)boulder.SpeedX); if (axis.Length() > .1f && !_paused) stone.GlobalBasis = new Basis(axis.Normalized(),(float)(delta*_speed*axis.Length()/body.Radius))*stone.GlobalBasis;
                stone.GlobalPosition = new Vector3(-(float)boulder.X,under+body.Radius,(float)boulder.Z)-stone.GlobalBasis*body.Middle;
            }
        PresentMissionThings(mission,delta);
        foreach (int id in mission.Removed) if (_views.TryGetValue(id,out var gone)) gone.Root.Visible = false;
        PresentMissionSpeech(mission,view,bar,scene,S);
        PresentMissionSound(mission);
        PresentObjectives(mission,scene,S); PresentObjectiveNews(mission,scene,delta);
        PresentHints(mission,view,scene,S);
        ReportDeeds(mission);
        foreach (var unit in world.ActiveUnits) if (_selected.Contains(unit.Id) && mission.WantsSelection(unit.Definition.Id) && _reportedTypes.Add(unit.Definition.Id)) world.Enqueue(PlayerTeam,[],OrderKind.MissionSelect,target: unit.Definition.Id);
        if (mission.Ended && _missionEnd == null) ShowMissionEnd(mission,S);
    }

    private void PresentMissionSpeech(MissionRuntime mission,Vector2 view,float bar,bool scene,Func<float,int> S)
    {
        var speech = mission.Speech; bool shown = speech is { Subtitle: true }; string? portrait = null;
        if (speech != null && speech.Serial > _spokenSerial) { _spokenSerial = speech.Serial; if (speech.Subtitle && MissionSpeechText(speech.Actor,speech.Line) is { Length: > 0 } heard) _spokenLines.Add((MissionActorName(speech.Actor),heard)); if (MissionSpeechBytes(speech.Actor,speech.Line) is { } bytes) _audio.PlayLine(bytes); }
        if (speech == null && mission.Skipping) _audio.StopLine();
        if (PresentSceneFrame(mission,scene)) shown = false;
        _speechName.Visible = _speechText.Visible = shown; if (speech != null) portrait = ActorPortrait(speech.Actor);
        bool right = speech != null && mission.RightPortraitShown && speech.Actor == mission.RightPortraitActor && speech.Actor != mission.PortraitActor;
        _speechPortrait.Visible = shown && portrait != null && (_commands.Art(portrait!) ?? FrontEndArt.Shared.Art(portrait!)) is { } art && (_speechPortrait.Texture = art) != null;
        if (!shown) return;
        // Within the play the face is as big as the hero portraits at the edge: any bigger and the picture blurs.
        float height = view.Y*(scene ? .1265f : .0665f),top = scene ? view.Y-bar*1.25f : view.Y*.13f,left = view.X*.18f;
        _speechPortrait.Size = new(height,height); _speechPortrait.FlipH = right; _speechPortrait.Position = new(right ? view.X-left+S(14) : left-height-S(14),top);
        _speechName.Text = MissionActorName(speech!.Actor); _speechText.Text = MissionSpeechText(speech.Actor,speech.Line);
        _speechName.Position = new(left,top); _speechText.Position = new(left,top+S(28)); _speechText.Size = new(view.X*.66f,height-S(28));
    }

    /// <summary>The console portrait of an actor who is also a unit (Gimli); the narrators have none.</summary>
    private string? ActorPortrait(int actor)
    {
        string name = _installModels!.Value.Db["Actors"].Get(actor)?.Text("ActorName").ToUpperInvariant().Replace(' ','_') ?? "";
        return new[] { "UNIT_G_HERO_"+name,"UNIT_E_HERO_"+name }.FirstOrDefault(_rules.Units.ContainsKey) is { } unit ? CommandPanel.PortraitName(unit) : null;
    }

    private void PresentMissionSound(MissionRuntime mission)
    {
        for (; _missionSounds < mission.Sounds.Count; _missionSounds++) _audio.Effect(mission.Sounds[_missionSounds].Sound);
        for (; _missionVoices < mission.Voices.Count; _missionVoices++) _audio.Speak(mission.Voices[_missionVoices].Unit,mission.Voices[_missionVoices].Kind,preview: true);
        if (mission.MusicSerial == _missionMusic) return;
        _missionMusic = mission.MusicSerial; var (_,archives,db,_,_,_,_) = _installModels!.Value;
        var tracks = mission.Playlist.Select(track => db["Music"].Records.Where(r => r.Int("Track") == track).OrderByDescending(r => r.Int("Theme") == 1).FirstOrDefault()).Where(r => r != null)
            .Select(r => "Music/"+System.IO.Path.ChangeExtension(r!.Text("Filename").Replace('\\','/'),".ogg")).Where(p => archives.Contains(p)).Select(p => archives.Read(p)).ToList();
        if (tracks.Count > 0) _audio.PlayTracks(tracks);
    }

    private void PresentObjectives(MissionRuntime mission,bool scene,Func<float,int> S)
    {
        PresentPins(mission);
        _objectiveBox.Visible = !InstallArt.Ready && !scene && !_objectivesHidden && mission.Objectives.Count > 0 && _hud.Visible;
        int state = mission.Objectives.Count*1000+mission.Objectives.Count(o => o.Complete);
        if (state == _objectiveState || _objectiveState == -2) return;
        bool first = _objectiveState == -1; _objectiveState = state;
        foreach (Node child in _objectiveList.GetChildren()) { _objectiveList.RemoveChild(child); child.QueueFree(); }
        void Line(string text,int size,Color color,int indent)
        {
            var label = new Label { Text = text,MouseFilter = Control.MouseFilterEnum.Ignore,AutowrapMode = TextServer.AutowrapMode.WordSmart,CustomMinimumSize = new(S(300),0) };
            label.AddThemeFontSizeOverride("font_size",S(size)); label.AddThemeColorOverride("font_color",color);
            var margin = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore }; margin.AddThemeConstantOverride("margin_left",S(indent)); margin.AddChild(label); _objectiveList.AddChild(margin);
        }
        Line("Objectives  (O – hide)",14,new Color("b9a271"),0);
        foreach (var main in mission.Objectives.Where(o => o.Parent < 0))
        {
            Line((main.Complete ? "✓ " : "• ")+MissionText(main.Text),16,main.Complete ? new Color("7fae6a") : new Color("f2d27a"),0);
            if (!main.Complete) foreach (var part in mission.Objectives.Where(o => o.Parent == main.Text)) Line((part.Complete ? "✓ " : "• ")+MissionText(part.Text),14,part.Complete ? new Color("7fae6a") : new Color("e8dcc0"),16);
        }
        _objectiveBox.ResetSize();
        }
    /// <summary>The rings on the small map: the script's own marks and the places of the aims still open, as they stand now.</summary>
    private void PresentPins(MissionRuntime mission)
    {
        var pins = mission.Markers.Order().Select(m => mission.Position(m)).Concat(mission.Objectives.Where(o => !o.Complete && o.Waypoint != 0).Select(o => mission.Position(o.Waypoint))).Where(p => p != null).Select(p => new Vector2(p!.Value.X,p.Value.Z)).ToArray();
        if (!pins.SequenceEqual(_pinsShown)) { _pinsShown = pins; _commands.SetMissionPins(pins); }
    }
    private Vector2[] _pinsShown = [];

    private void PresentHints(MissionRuntime mission,Vector2 view,bool scene,Func<float,int> S)
    {
        for (; _shownHints < mission.Hints.Count; _shownHints++) if (MissionText(mission.Hints[_shownHints].Text) is { Length: > 0 } text) _hintQueue.Enqueue(text);
        if (_world!.Tick >= _hintUntil) { _hintBox.Visible = false; if (!scene && _hintQueue.TryDequeue(out var next)) { _hintText.Text = next; _hintUntil = _world.Tick+SimWorld.TicksPerSecond*Math.Clamp(4+next.Length/18,6,16); _hintBox.Visible = true; _hintBox.ResetSize(); } }
        if (scene) _hintBox.Visible = false; else if (_world.Tick < _hintUntil) _hintBox.Visible = true;
        _hintBox.Position = new(S(14),S(14));
    }

    private void ShowMissionEnd(MissionRuntime mission,Func<float,int> S)
    {
        if (mission.Won && !_testNotes) CampaignScreen.Win(mission.Stem); CloseObjectives(); SetPaused(true); _audio.StopLine(); _objectiveBox.Visible = _hintBox.Visible = false; _missionFade.Visible = false;
        _missionEnd = new Control { MouseFilter = Control.MouseFilterEnum.Stop }; _missionLayer!.AddChild(_missionEnd); _missionEnd.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        float told = 0; byte[]? voiceOf = null; string tale = mission.Won ? GameText.TryRef(_campaignMission!.EpilogueSymbol) ?? "" : "";
        if (mission.Won && _campaignMission!.Epilogue >= 0 && _installModels!.Value.Db["Dialogue"].Get(_campaignMission.Epilogue) is { } spoken && MissionSpeechBytes(spoken.Int("Actor"),spoken.Int("Line")) is { } voice) { voiceOf = voice; told = SoundMilliseconds(voice)/1000f; }
        // The original's order: the box (unless a scene ended it), the epilogue, the credits after a side's last mission, the report.
        bool reported = InstallArt.Ready && _campaignMission!.Stem != PackMap.DarkTutorial && !PackMap.LightTutorials.Contains(_campaignMission.Stem);
        Action report = () => { if (reported) ShowMissionReport(mission); else ShowMissionChoices(mission,S); };
        Action credits = mission.Won && reported && _campaignMission!.Stem is "LS10_Balrog" or "DS10_Minas_Ithil" ? () => RollCredits(report) : report;
        Action epilogue = () => { _hud.Visible = false; _notices.Clear(); _noticeLeft = 0; if (_notice != null) _notice.Visible = false; if (voiceOf != null) _audio.PlayLine(voiceOf); if (tale.Length > 0) TellEpilogue(tale,told,credits); else credits(); };
        if (reported && !(mission.Won && mission.EndsWithScene)) TellOutcome(MissionReport.Word(mission.Won ? 4601 : 4701,mission.Won ? "You have defeated the enemy!" : "You have been defeated!"),epilogue); else epilogue();
    }

    /// <summary>The original's epilogue: the words rise over black, crossing their window (from .87 to .17 of the height) just as the voice ends, and fade at its edges. A click or a key ends it.</summary>
    private void TellEpilogue(string tale,float told,Action then)
    {
        var view = GetViewport().GetVisibleRect().Size; var page = new Control { MouseFilter = Control.MouseFilterEnum.Stop,FocusMode = Control.FocusModeEnum.All,ClipContents = true,Name = "Epilogue" }; _missionEnd!.AddChild(page); page.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var black = new ColorRect { Color = Colors.Black,MouseFilter = Control.MouseFilterEnum.Ignore }; page.AddChild(black); black.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var words = new Label { Text = tale,HorizontalAlignment = HorizontalAlignment.Center,AutowrapMode = TextServer.AutowrapMode.WordSmart,Size = new(view.X*.56f,0),Position = new(view.X*.22f,view.Y*.86f),MouseFilter = Control.MouseFilterEnum.Ignore };
        words.AddThemeFontSizeOverride("font_size",(int)(view.Y*.043f)); words.AddThemeColorOverride("font_color",Colors.White); words.AddThemeConstantOverride("line_spacing",-(int)(view.Y*.021f)); if (FrontEndArt.Shared.Immortal(24) is { } font) words.AddThemeFontOverride("font",font); page.AddChild(words);
        void Edge(float from,float to,bool top)
        {
            var veil = new TextureRect { MouseFilter = Control.MouseFilterEnum.Ignore,StretchMode = TextureRect.StretchModeEnum.Scale,ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,Position = new(0,view.Y*from),Size = new(view.X,view.Y*(to-from)),
                Texture = new GradientTexture2D { FillFrom = new(0,top ? .4f : .6f),FillTo = new(0,top ? 1 : 0),Width = 4,Height = 64,Gradient = new Gradient { Colors = [Colors.Black,new Color(0,0,0,0)],Offsets = [0,1] } } }; page.AddChild(veil);
        }
        Edge(0,.17f,true); Edge(.78f,1,false);
        float tall = words.GetCombinedMinimumSize().Y,end = view.Y*.08f-tall,way = words.Position.Y-end,pace = told > 1 ? (view.Y*.7f+tall)/told : view.Y*.045f; var rise = page.CreateTween(); rise.TweenProperty(words,"position:y",end,way/pace); bool over = false;
        void Finish() { if (over) return; over = true; rise.Kill(); _audio.StopLine(); page.QueueFree(); then(); }
        void Heard() { if (over) return; if (_audio.Speaking) page.GetTree().CreateTimer(.2).Timeout += Heard; else Finish(); }
        // The report waits for the voice; the wheel and a trackpad's touch are button events too, and are not a click.
        rise.Finished += Heard; page.GuiInput += input => { if (input is InputEventMouseButton { Pressed: true,ButtonIndex: MouseButton.Left or MouseButton.Right } or InputEventKey { Pressed: true,Echo: false }) { page.AcceptEvent(); Finish(); } }; page.GrabFocus();
    }

    private void ShowMissionChoices(MissionRuntime mission,Func<float,int> S)
    {
        if (_missionEnd == null) return;
        var shade = new ColorRect { Color = new Color(0,0,0,.72f),MouseFilter = Control.MouseFilterEnum.Ignore }; _missionEnd.AddChild(shade); shade.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var centre = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore }; _missionEnd.AddChild(centre); centre.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var box = new VBoxContainer(); box.AddThemeConstantOverride("separation",S(18)); centre.AddChild(box);
        void Line(string text,int size,Color color,bool title)
        {
            if (text.Length == 0) return; var label = new Label { Text = text,HorizontalAlignment = HorizontalAlignment.Center,AutowrapMode = TextServer.AutowrapMode.WordSmart,CustomMinimumSize = new(S(760),0) };
            label.AddThemeFontSizeOverride("font_size",S(size)); label.AddThemeColorOverride("font_color",color); if (title && FrontEndArt.Shared.Immortal(24) is { } font) label.AddThemeFontOverride("font",font); box.AddChild(label);
        }
        Line(mission.Won ? "Victory" : "Defeat",46,mission.Won ? new Color("f2d27a") : new Color("d06a5a"),true);
        if (mission.Won) Line(GameText.TryRef(_campaignMission!.EpilogueSymbol) ?? "",18,new Color("e8dcc0"),false);
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center }; row.AddThemeConstantOverride("separation",S(18)); box.AddChild(row);
        void Choice(string text,Action action) { var button = new Button { Text = text,FocusMode = Control.FocusModeEnum.None,CustomMinimumSize = new(S(200),S(44)) }; button.AddThemeFontSizeOverride("font_size",S(18)); button.Pressed += action; row.AddChild(button); }
        Choice("Play again",() => { _missionEnd.QueueFree(); _ = ReloadWithAudio(); }); Choice("Main Menu",ReturnToMainMenu);
    }
}
