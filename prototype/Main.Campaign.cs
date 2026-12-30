using Godot;
using Reforged.Formats;
using Reforged.Install;
using Reforged.Presentation;
using Reforged.Simulation;
using System.Text.Json;

/// <summary>Loading a campaign mission: the map's own army and buildings in place of a skirmish's start bases, and the original
/// script of the install running over them (Simulation/Missions).</summary>
public partial class Main
{
    private CampaignContent? _campaign;
    private CampaignMission? _campaignMission;
    private MissionRuntime? _mission;
    private readonly Dictionary<int,int> _campaignUnits = [];
    private readonly Dictionary<int,Node3D> _boulderViews = [];
    /// <summary>How much darker and less green the original's picture is than the remake's, measured on recordings of it.</summary>
    private static readonly Vector3 MissionTone = new(1,1,1);
    private readonly Dictionary<int,string> _thingNames = []; private readonly HashSet<uint> _thingsGone = [];
    private IEnumerable<int> CampaignTeams => _campaign?.Sides.Keys ?? Enumerable.Empty<int>();

    private void PrepareCampaign(JsonElement manifest)
    {
        if (!manifest.TryGetProperty("campaign",out _) || _installMap?.Map is not { Campaign: { } campaign } map) return;
        _campaign = campaign; _campaignMission = _installModels!.Value.Maps.Mission(map.Stem);
        _factions = [.. Enumerable.Range(0,campaign.Sides.Keys.Max()+1).Select(t => campaign.Sides.GetValueOrDefault(t,SimWorld.Good))];
    }

    private static int Mm(double metres) => (int)Math.Round(metres*1000);

    /// <summary>The buildings the map starts with: complete construction sites on the footprints the map layout gave them.</summary>
    private async Task LoadCampaignBuildings()
    {
        var world = _world!; world.InitialPopulationCapacity = 0;
        foreach (var piece in _campaign!.Buildings)
        {
            // A Mill or Slaughterhouse standing on open ground: the map may do what a worker may not.
            if (piece.Resource < 0 && !world.BuildingRules.ContainsKey(piece.Type) && world.FactionConstructionRules.Values.FirstOrDefault(r => r.Name == piece.Type) is { } gathering)
            {
                world.BuildingRules.Add(piece.Type,gathering);
                int obstacle = PackMap.CampaignBuildingBase+piece.Id,left = Mm(piece.X),top = Mm(piece.Z);
                var ground = _obstacleLayers.EnumerateArray().First(o => o.GetProperty("id").GetInt32() == obstacle).GetProperty("footprints").EnumerateArray()
                    .Select(f => f.GetProperty("polygon").EnumerateArray().Select(p => new FootprintPoint(Mm(p[0].GetDouble())-left,Mm(p[1].GetDouble())-top)).ToArray()).MaxBy(f => f.Length)!;
                world.Placements.Add(piece.Type,new(ground,0,3000,SkirmishInteractionRadius(obstacle,left,top),false,false));
            }
            if (!world.BuildingRules.ContainsKey(piece.Type) && piece.Resource < 0) { GD.PushWarning("Mission building without rules: "+piece.Type); continue; }
            if (piece.Resource >= 0) { world.MissionResourceBuilding(piece.Resource,piece.Team); continue; } // the construction pass draws it
            int id = PackMap.CampaignBuildingBase+piece.Id,x = Mm(piece.X),z = Mm(piece.Z);
            var site = world.MissionBuilding(id,piece.Type,piece.Team,x,z);
            var turn = MapScene.Rotation(piece.Angles);
            var root = new Node3D { Name = "Building_"+_buildingViews.Count,Position = PositionOf(x,z),Quaternion = new Quaternion((float)turn[0],(float)turn[1],(float)turn[2],(float)turn[3]) };
            if (Math.Abs(piece.Height-root.Position.Y) > .25 && _testNotes) GD.Print($"HEIGHT {piece.Name} map {piece.Height:0.0} ground {root.Position.Y:0.0}");
            string file = _constructionFiles[piece.Type];
            var model = LoadGlb(file,_teamColors[piece.Team]); root.AddChild(model);
            var appearance = ReadAppearance(file);
            var whole = BuildingStateClips(appearance)[3]; new Reforged.Rendering.UnitAppearance(model,appearance).Apply(whole.Clip,0,whole.State);
            AddChild(root); _buildingViews.Add(root); RegisterStructure(id,piece.Team,piece.Type,root); _obstacleViews[id] = root;
            var (barWidth,barHeight) = SiteBarSize(site);
            var bar = new Reforged.Rendering.HealthBar(barWidth,barHeight) { Position = new(0,.14f,0) }; root.AddChild(bar);
            _constructionViews.Add(id,new BuildingVisual(root,model,new Reforged.Rendering.UnitAppearance(model,appearance),Descendants(model).OfType<AnimationPlayer>().FirstOrDefault(),BuildingStateClips(appearance),bar,piece.Type,site));
            await LoadingStep(null,null);
        }
    }

    /// <summary>A mission's script in the install, whatever the case of its letters.</summary>
    private static string MissionScript(string install,string script)
    {
        // An installer that stopped short can leave a script empty: a folder named "Scripts..." beside the game's holds the player's whole copy.
        string own = System.IO.Path.Combine(install,"Scripts"); var beside = System.IO.Path.GetDirectoryName(install.TrimEnd('/','\\')) is { Length: > 0 } above ? System.IO.Directory.GetDirectories(above,"Scripts*").Order() : Enumerable.Empty<string>();
        foreach (string folder in beside.Prepend(own)) if (System.IO.Directory.Exists(folder) && System.IO.Directory.GetFiles(folder).FirstOrDefault(f => System.IO.Path.GetFileName(f).Equals(script,StringComparison.OrdinalIgnoreCase) && new System.IO.FileInfo(f).Length > 0) is { } found) return found;
        return System.IO.Path.Combine(own,script);
    }

    /// <summary>The TechLevel column of what a side can build, train or learn, by name.</summary>
    private static Func<string,int> TechLevels(Reforged.Formats.LqrDatabase db)
    {
        var levels = new Dictionary<string,int>(); foreach (var (table,column) in new[] { ("Buildings","TechLevel"),("Units","Techlevel"),("Techniques","TechLevel") }) foreach (var record in db[table].Records) levels[record.Name] = record.Int(column);
        return name => levels.GetValueOrDefault(name);
    }

    private void StartMission()
    {
        var world = _world!; var campaign = _campaign!; var (_,archives,db,_,_,_,_) = _installModels!.Value;
        string scripts = MissionScript(_installModels.Value.Install,_campaignMission!.Script);
        if (!System.IO.File.Exists(scripts)) throw new InvalidOperationException("The mission script is missing: "+scripts);
        var objects = new Dictionary<string,uint>();
        Reforged.Rendering.ClassicLighting.Tone(MissionTone); Reforged.Rendering.ClassicLighting.Ground((_campaignMission!.Stem.Contains("Dol_Guldur") || _campaignMission.Stem.StartsWith("DS04")) != OS.GetCmdlineUserArgs().Contains("--other-light"),_lighting.Clouds); foreach (var (name,id) in campaign.Objects) objects[name] = MissionRuntime.ObjectHandle(id);
        foreach (var piece in campaign.Buildings) objects[piece.Name] = MissionRuntime.BuildingHandle(piece.Resource >= 0 ? piece.Resource : PackMap.CampaignBuildingBase+piece.Id);
        foreach (var piece in campaign.Units) if (_campaignUnits.TryGetValue(piece.Id,out int unit)) { objects[piece.Name] = MissionRuntime.UnitHandle(unit); world.Units[unit].Facing = world.Units[unit].PreviousFacing = (((int)Math.Round(piece.Angles[2]*1000)%UnitFacing.FullTurn)+UnitFacing.FullTurn)%UnitFacing.FullTurn; }
        string? Name(string table,int id) => db[table].Get(id)?.Name;
        foreach (var (one,other) in _campaign!.Allies) world.SetFriendly(one,other,1,true);
        foreach (var (one,other) in _campaign.Neutrals) world.SetFriendly(one,other,2,true);
        foreach (var w in campaign.Waypoints) world.MissionLevels[(Mm(w.Position[0]),Mm(w.Position[1]))] = Mm(w.Position[2]);
        if (OS.GetCmdlineUserArgs().Contains("--mission-smoke")) GD.Print("MISSION allies "+string.Join(" ",_campaign.Allies)+" neutrals "+string.Join(" ",_campaign.Neutrals));
        _mission = world.Mission = new MissionRuntime(world,new MissionData
        {
            Stem = _campaignMission.Stem,Script = System.IO.File.ReadAllBytes(scripts),Objects = objects,
            Waypoints = [.. campaign.Waypoints.Select(w => new MissionPoint(w.Name,Mm(w.Position[0]),Mm(w.Position[1])))],
            UnitType = id => Name("Units",id),BuildingType = id => Name("Buildings",id),ObjectType = id => Name("Objects",id),Technique = id => Name("Techniques",id),
            TechLevelOf = TechLevels(db),
            HintOf = (asked,id) => db[asked == "AddNewUnitHint" ? "Units" : asked == "AddNewBattleGearHint" ? "BattleGear" : "Techniques"].Get(id)?.Int("InterfaceTextIDHint") ?? -1,
            GearCost = id => db["BattleGear"].Get(id)?.Int("PurchaseCostPower") ?? -1,
            Boundaries = [.. campaign.Boundaries.Select(b => (b.Name,(b.Limits[0],world.Navigation.Width*world.Navigation.CellSize/1000f-b.Limits[2],b.Limits[3],world.Navigation.Height*world.Navigation.CellSize/1000f-b.Limits[1])))],
            SpeechMs = (actor,line) => MissionSpeechBytes(actor,line) is { } data ? SoundMilliseconds(data) : 0,
            Traits = campaign.ObjectTraits,
            Places = campaign.ObjectPlaces.ToDictionary(p => p.Key,p => (Mm(p.Value.X),Mm(p.Value.Z))),
            Things = [.. campaign.Breakables.Select(b => new MissionThing(b.Piece.Id,b.Piece.Name,Mm(b.Piece.X),Mm(b.Piece.Z),b.Health) { Sound = b.Sound > 0 ? b.Sound : 91,Effect = b.Effect > 0 ? b.Effect : -1,Stays = b.Stays != 0 })],
            Boulders = [.. campaign.Boulders.Select(b => new MissionBoulder(b.Id,b.Name,b.X,world.Navigation.GroundHeight(Mm(b.X),Mm(b.Z))/1000.0,b.Z,b.Team))],
        });
        if (OS.GetCmdlineUserArgs().Contains("--mission-smoke")) GD.Print("LIMITS "+string.Join(" ",campaign.Boundaries.Select(b => $"{b.Name}={string.Join("/",b.Limits.Select(v => v.ToString("0")))}"))+$" of {world.Navigation.Width*world.Navigation.CellSize/1000}x{world.Navigation.Height*world.Navigation.CellSize/1000}");
        if (OS.GetCmdlineUserArgs().Contains("--points")) foreach (var w in campaign.Waypoints) GD.Print($"POINT {w.Name} {w.Position[0]:0} {w.Position[1]:0}");
        if (OS.GetCmdlineUserArgs().Contains("--census")) foreach (var kind in campaign.Census.GroupBy(c => c).OrderBy(g => g.Key)) GD.Print($"CENSUS {kind.Count()} {kind.Key}");
        if (OS.GetCmdlineUserArgs().Contains("--census"))
        {
            foreach (var kind in world.Units.GroupBy(u => $"Units {u.Definition.Name} team {u.Team}").OrderBy(g => g.Key)) GD.Print($"HAVE {kind.Count()} {kind.Key}");
            foreach (var place in world.PlacesOfPower) GD.Print($"PLACE {place.Name}");
            foreach (var kind in world.ConstructionSites.Values.Where(b => b.Building != null && b.Team >= 0).GroupBy(b => $"Buildings {b.Building} team {b.Team}").OrderBy(g => g.Key)) GD.Print($"HAVE {kind.Count()} {kind.Key}");
        }
        world.MissionDifficulty = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--difficulty=")) is { } level && int.TryParse(level[13..],out int chosen) ? chosen : _chosenSetup?.Difficulty ?? 1;
        if (!OS.GetCmdlineUserArgs().Contains("--wide") && PackMap.TightMissions.Contains(_campaignMission.Stem) && world.Rules.Units.TryGetValue("UNIT_E_GOBLIN_SLAVE",out var slim)) world.Navigation.Narrow = (slim.BodyRadiusMm,slim.BodyHeightMm);
        world.CampAlarm = !OS.GetCmdlineUserArgs().Contains("--no-alarm") && (_chosenSetup?.CampAlarm ?? true);
        ListenToMission();
        foreach (var (number,runs) in campaign.Roadblocks)
        {
            int size = world.Navigation.CellSize;
            world.Navigation.AddObstacle(PackMap.RoadblockBase+number,[.. runs.Select(r =>
            {
                var corners = new FootprintPoint[] { new(r.From*size+1,r.Row*size+1),new((r.To+1)*size-1,r.Row*size+1),new((r.To+1)*size-1,(r.Row+1)*size-1),new(r.From*size+1,(r.Row+1)*size-1) };
                var heights = corners.Select(c => world.Navigation.GroundHeight(c.X,c.Z)).ToArray(); return new NavigationFootprint(corners,heights.Min()-3000,heights.Max()+6000);
            })],stopsArrows: false);
        }
        _mission.Roadblock = (number,open) => { if (campaign.Roadblocks.ContainsKey(number)) world.Navigation.SetObstacle(PackMap.RoadblockBase+number,!open); };
        foreach (var boulder in campaign.Boulders)
            if (Descendants(GetNode(".")).OfType<Node3D>().FirstOrDefault(n => n.Name.ToString() == boulder.Name) is { } view) _boulderViews[boulder.Id] = view;
        foreach (var (name,id) in campaign.Objects) _thingNames[id] = name;
        CreateMissionScreen(); PictureMission();
    }

    /// <summary>Takes the minimap's picture: the ground, its decals and its water from straight above, a frame after the map stands.</summary>
    private async void PictureMission()
    {
        if (DisplayServer.GetName() == "headless" || _world is not { } world) return; const uint GroundLayer = 1u << 18;
        var nav = world.Navigation; float wide = nav.Width*nav.CellSize/1000f,deep = nav.Height*nav.CellSize/1000f; var given = new List<(VisualInstance3D Node,uint Layers)>();
        foreach (var node in Descendants(GetNode(".")).OfType<Node3D>().Where(n => n.Name == "Terrain" || n.Name.ToString().StartsWith("DECAL_") || n is MeshInstance3D m && m.GetActiveMaterial(0) is ShaderMaterial { ResourceName: var name } && name.StartsWith("WATER") || n is DirectionalLight3D).ToArray())
            foreach (var part in Descendants(node).Append(node).OfType<VisualInstance3D>()) { given.Add((part,part.Layers)); part.Layers |= GroundLayer; }
        var view = new SubViewport { Size = OS.GetCmdlineUserArgs().Contains("--mission-shots") ? new(1536,(int)(1536*deep/wide)) : new(384,Math.Max(64,(int)(384*deep/wide))),OwnWorld3D = false,World3D = GetViewport().World3D,RenderTargetUpdateMode = SubViewport.UpdateMode.Once,TransparentBg = false };
        var eye = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal,KeepAspect = Camera3D.KeepAspectEnum.Height,Size = deep,Near = 1,Far = 600,CullMask = GroundLayer };
        AddChild(view); view.AddChild(eye); eye.Position = new(-wide/2,300,deep/2); eye.RotationDegrees = new(-90,180,0); eye.Current = true;
        await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw); await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
        if (_closing || !IsInstanceValid(view)) return; var picture = view.GetTexture().GetImage(); foreach (var (node,layers) in given) if (IsInstanceValid(node)) node.Layers = layers; view.QueueFree();
        if (picture == null || _world != world) return; picture.AdjustBcs(1.35f,1.05f,1.1f); _commands.SetMapPicture(picture); if (OS.GetCmdlineUserArgs().Contains("--mission-shots")) { picture.SavePng(ProofFolder.Path+"/minimap.png"); using var ways = Image.CreateEmpty(nav.Width,nav.Height,false,Image.Format.Rgb8); int home = nav.Cell(Mm(-_focus.X),Mm(_focus.Z));
            for (int z = 0; z < nav.Height; z++) for (int x = 0; x < nav.Width; x++) { int node = z*nav.Width+x; ways.SetPixel(x,nav.Height-1-z,!nav.CanStand(node) ? Colors.Black : home >= 0 && nav.IsConnected(nav.Nearest(home),node) ? Colors.White : Colors.Red); } ways.SavePng(ProofFolder.Path+"/ways.png"); GD.Print($"WALLS {string.Join(" ",_campaign!.Roadblocks.Select(r => $"{r.Key}:{r.Value.Count} at {r.Value[0]}"))}"); GD.Print($"WAYS cell {nav.CellSize} home {_focus} places {string.Join(" ",world.PlacesOfPower.Select(p => (p.X/1000,p.Z/1000)))}"); }
    }

    private void ColourMissionSides()
    {
        _teamColors = [.. _teamColors];
        foreach (var (team,row) in _campaign!.Colours) if (team >= 0 && team < _teamColors.Length && _installModels!.Value.Db["TeamColors"].Get(row) is { } colour) _teamColors[team] = new(Convert.ToSingle(colour["Red"])/255f,Convert.ToSingle(colour["Green"])/255f,Convert.ToSingle(colour["Blue"])/255f);
    }

    private readonly Dictionary<(int,int),byte[]?> _speechFiles = [];
    /// <summary>A spoken line as the install keeps it (Ogg), or null.</summary>
    private byte[]? MissionSpeechBytes(int actor,int line)
    {
        if (_speechFiles.TryGetValue((actor,line),out var known)) return known;
        var (_,archives,db,_,_,_,_) = _installModels!.Value;
        var record = db["Dialogue"].Records.FirstOrDefault(r => r.Int("Actor") == actor && r.Int("Line") == line);
        string? path = record == null ? null : "Dialogue/"+record.Text("Filename").Replace('\\','/');
        if (path != null && !archives.Contains(path)) path = System.IO.Path.ChangeExtension(path,".ogg");
        if (path == null || !archives.Contains(path)) return _speechFiles[(actor,line)] = null;
        var data = archives.Read(path);
        return _speechFiles[(actor,line)] = data[0] == 'R' && MsAdpcm.FormatTag(data) != 1 ? MsAdpcm.Decode(data) : data;
    }

    /// <summary>A line's subtitle: its actor's own text table, by the line's number.</summary>
    private string MissionSpeechText(int actor,int line)
    {
        var db = _installModels!.Value.Db; var record = db["Actors"].Get(actor); if (record == null) return "";
        string table = System.IO.Path.GetFileNameWithoutExtension(db["Text"].Get(record.Int("TextResource"))?.Text("Filename") ?? "");
        return GameText.TryRef($"{table}:{line}") ?? "";
    }
    private string MissionActorName(int actor) => _installModels!.Value.Db["Actors"].Get(actor) is { } record ? GameText.TryRef($"Game:{record.Int("ActorNameTextID")}") ?? record.Text("ActorName") : "";
    private string MissionText(int id) => _installModels!.Value.Db["InterfaceTextIDs"].Get(id) is { } record ? GameText.TryRef(record.Name.Replace("INTERFACE_TEXT_ID_","")) ?? "" : "";

    /// <summary>A sound file's length: a wave's data over its byte rate, or an Ogg's last sample position over its rate.</summary>
    private static int SoundMilliseconds(byte[] data)
    {
        if (data[0] == 'R') { int at = data.AsSpan().IndexOf("data"u8),bytes = BitConverter.ToInt32(data,28); return at < 0 || bytes <= 0 ? 0 : (int)(Math.Min(BitConverter.ToUInt32(data,at+4),data.Length-at-8)*1000L/bytes); }
        int rate = 0; long samples = 0; var span = data.AsSpan();
        int head = span.IndexOf("\u0001vorbis"u8); if (head >= 0) rate = BitConverter.ToInt32(data,head+12);
        int last = span.LastIndexOf("OggS"u8); if (last >= 0) samples = BitConverter.ToInt64(data,last+6);
        return rate <= 0 ? 0 : (int)(samples*1000/rate);
    }
}
