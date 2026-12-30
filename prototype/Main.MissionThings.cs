using Godot;
using Reforged.Install;
using Reforged.Rendering;
using Reforged.Simulation;

/// <summary>Mac fork: what the mission scripts show on the field – camera flights and a camera that follows a unit, the
/// animations they give units, effects, the catapult's stones, the countdown and the messages.</summary>
public partial class Main
{
    private readonly Dictionary<int,(Node3D Node,double Until)> _missionEffects = [];
    private readonly List<(Node3D Node,MissionRuntime.CatapultStone Shot)> _stones = [];
    private int _missionEffectsShown,_stonesShown,_messagesShown,_stoneBursts = -1_000_000; private readonly List<MissionRuntime.CatapultStone> _stonesDue = [];
    private readonly Dictionary<MissionRuntime.CatapultStone,MeshInstance3D> _stoneShadows = [];
    private Label? _missionClock;
    private const string StoneFile = "models/campaign/catapult_stone.glb";

    /// <summary>The camera's flight along a path of the level, or its walk behind a unit.</summary>
    private bool PresentFlight(MissionRuntime mission)
    {
        double now = _world!.Tick+(Held ? 0 : Engine.GetPhysicsInterpolationFraction()),passed = (now-mission.CameraTick)/SimWorld.TicksPerSecond;
        if (mission.FollowUnit >= 0 && _views.TryGetValue(mission.FollowUnit,out var walker))
        {
            var offset = _camera.Position-_followed; if (_followedUnit != mission.FollowUnit) { _followedUnit = mission.FollowUnit; _followed = walker.Root.Position; offset = _camera.Position-_followed; if (mission.CameraPoint == "" || offset.Length() > 45 || offset.Length() < 4) offset = new(Mathf.Sin(_yaw)*_distance*.65f,_distance*.8f,Mathf.Cos(_yaw)*_distance*.65f); /* the play's own view of him, as the recording has it */ }
            _followed = walker.Root.Position; _camera.VOffset = 0; _camera.Position = _followed+offset; _camera.LookAt(_followed+new Vector3(0,1.2f,0)); return true;
        }
        _followedUnit = -1;
        if (mission.CameraPath == "" || _campaign!.Flights.FirstOrDefault(f => f.Name.Equals(mission.CameraPath,StringComparison.OrdinalIgnoreCase)) is not { } flight) return false;
        double length = mission.CameraSeconds > 0 ? mission.CameraSeconds : flight.Seconds; var (eye,target) = flight.At(length <= 0 ? 1 : passed/length);
        var at = SourcePoint(eye); at.Y = Math.Max(at.Y,_world.Navigation.GroundHeight(Mm(eye[0]),Mm(eye[1]))/1000f+1); var gaze = at+(SourcePoint(target)-SourcePoint(eye));
        _camera.VOffset = 0; _camera.Position = at; _camera.LookAt(gaze); return true;
    }
    private int _followedUnit = -1; private Vector3 _followed;

    /// <summary>The ground trembles (CameraJitterFull): the view shakes less and less until the time is over.</summary>
    private void ShakeView(MissionRuntime mission)
    {
        double now = _world!.Tick+(Held ? 0 : Engine.GetPhysicsInterpolationFraction()); _camera.HOffset = 0;
        foreach (var (tick,seconds,strength) in mission.Shakes)
        {
            double passed = (now-tick)/SimWorld.TicksPerSecond; if (passed < 0 || passed >= seconds || Held) continue; float left = (float)(1-passed/seconds)*strength;
            var rock = new Vector3((float)Math.Sin(passed*61),(float)Math.Sin(passed*47+1),(float)Math.Sin(passed*53+2))*left; if (MissionScene) _camera.Position += rock; else _camera.HOffset = rock.X;
        }
    }

    private readonly List<(GeometryInstance3D[] Parts,int Tick,float Seconds,int Times)> _flashes = []; private StandardMaterial3D? _flashPaint;
    /// <summary>A thing a script points out blinks so many times (ObjectFlash).</summary>
    private void FlashThings(MissionRuntime mission)
    {
        for (; _missionFlashes < mission.Flashes.Count; _missionFlashes++)
        {
            var (tick,thing,seconds,times) = mission.Flashes[_missionFlashes];
            if (_thingNames.TryGetValue((int)(thing-MissionRuntime.ObjectHandle(0)),out var name) && Descendants(GetNode(".")).OfType<Node3D>().FirstOrDefault(n => n.Name.ToString() == name) is { } still) _flashes.Add(([.. Descendants(still).OfType<GeometryInstance3D>()],tick,seconds,times));
        }
        if (_flashes.Count == 0) return; _flashPaint ??= new() { AlbedoColor = new(1,1,1,.45f),Transparency = BaseMaterial3D.TransparencyEnum.Alpha,BlendMode = BaseMaterial3D.BlendModeEnum.Add,ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        foreach (var flash in _flashes.ToArray())
        {
            double passed = (_world!.Tick-flash.Tick)/(double)SimWorld.TicksPerSecond; bool over = passed >= flash.Seconds*2*flash.Times,on = !over && (int)(passed/flash.Seconds)%2 == 0;
            foreach (var part in flash.Parts) if (IsInstanceValid(part)) part.MaterialOverlay = on ? _flashPaint : null; if (over) _flashes.Remove(flash);
        }
    }

    /// <summary>The clip and state a script gave this unit, while it lasts.</summary>
    private (string Clip,string? State,bool Loop)? MissionPose(SimUnit unit,UnitView view)
    {
        if (_mission is not { } mission || view.Player == null) return null;
        (int State,int Tick,bool Loop) pose;
        if (unit.Snare != Snare.None && !(unit.Snare == Snare.Web && mission.Poses.ContainsKey(unit.Id)))
            pose = unit.Health <= 0 ? unit.InEgg ? (93,view.ShellDied < 0 ? view.ShellDied = _world!.Tick : view.ShellDied,true) : default : unit.Snare switch { Snare.Descending => (90,unit.SnareTick,false),Snare.Hatching => (92,unit.SnareTick,false),Snare.Web => (94,0,true),_ => (91,0,true) };
        else if (!mission.Poses.TryGetValue(unit.Id,out pose)) return null;
        var model = ReadWork(view.Model.GetProperty("file").GetString()!); if (!model.States.TryGetValue(pose.State,out var state) || state.Clip is not { } clip || AnimationName(view,clip) is not { } name) return null;
        if (!pose.Loop && _world!.Tick-pose.Tick >= view.Player.GetAnimation(name).Length*SimWorld.TicksPerSecond) return null;
        return (clip,state.Name,pose.Loop);
    }

    private bool _thingsLit;
    /// <summary>The fires, smokes and waters the map's own objects carry (torches, camp fires, lamps, waterfalls); a fire also lights what stands by it.</summary>
    private void LightThings()
    {
        if (_thingsLit || Effects() is not { } effects) return; _thingsLit = true; if (!_installModels.HasValue) return;
        var burning = _campaign!.ObjectModels.Where(m => new[] { "TORCH","CAMPFIRE","LAMP","WATERFALL","WARD_TREE","CASTLE","BRAZIER" }.Any(m.Value.Contains)).ToArray(); if (burning.Length == 0) return;
        var stills = Descendants(GetNode(".")).OfType<Node3D>().GroupBy(n => n.Name.ToString()).ToDictionary(g => g.Key,g => g.First()); int lit = 0;
        foreach (var kind in burning.GroupBy(m => m.Value))
        {
            string file = $"models/campaign/thing_{kind.Key.ToLowerInvariant()}.glb"; _installModels.Value.Models.Name(file,kind.Key); var source = ReadWork(file); if (source.Attached.Length == 0) continue;
            var pattern = LoadGlb(file); var bones = Descendants(pattern).OfType<Skeleton3D>().FirstOrDefault(); var shown = source.States.GetValueOrDefault(0)?.Effects ?? NoEffects;
            var places = source.Attached.Select(a => { int bone = bones?.FindBone(a.Joint) ?? -1; var rest = Transform3D.Identity; if (bone >= 0) { rest = bones!.GetBoneGlobalRest(bone); for (Node at = bones; at is Node3D n && at != pattern.GetParent(); at = at.GetParent()) rest = n.Transform*rest; } return rest*new Transform3D(new Basis(a.Turn),a.At); }).ToArray(); pattern.Free();
            foreach (var (id,_) in kind)
            {
                if (!_thingNames.TryGetValue(id,out var name) || !stills.TryGetValue(name,out var still)) continue;
                foreach (int i in shown.Where(i => i < source.Attached.Length)) { var flame = effects.Create(source.Attached[i].Effect,warm: true); if (flame == null) continue; still.AddChild(flame); flame.Transform = places[i].Orthonormalized(); }
                if (kind.Key.Contains("TORCH") || kind.Key.Contains("CAMPFIRE")) { still.AddChild(new OmniLight3D { Position = places[0].Origin+Vector3.Up*.4f,LightColor = new Color("ffc45e"),LightEnergy = kind.Key.Contains("CAMPFIRE") ? 9f : 1.6f,OmniRange = kind.Key.Contains("CAMPFIRE") ? 14 : 6,OmniAttenuation = 1.2f,ShadowEnabled = false }); lit++; }
            }
        }
        if (_testNotes) GD.Print($"THINGS LIT {lit} of {burning.Length}");
    }

    private readonly Dictionary<uint,List<Node3D>> _kindled = [];
    /// <summary>The fires a script lights and puts out on a thing (the beacons): every effect its model carries, and their glow.</summary>
    private void PresentKindled(MissionRuntime mission)
    {
        foreach (uint cold in _kindled.Keys.Where(h => !mission.Kindled.Contains(h) || mission.BrokenObjects.Contains(h)).ToArray()) { foreach (var flame in _kindled[cold]) flame.QueueFree(); _kindled.Remove(cold); }
        foreach (uint handle in mission.Kindled)
        {
            int id = (int)(handle-MissionRuntime.ObjectHandle(0)); if (_kindled.ContainsKey(handle) || mission.BrokenObjects.Contains(handle) || Effects() is not { } effects || ThingFile(id) is not { } file || !_thingNames.TryGetValue(id,out var name)
                || Descendants(GetNode(".")).OfType<Node3D>().FirstOrDefault(n => n.Name.ToString() == name) is not { } still) continue;
            var source = ReadWork(file); var fires = _kindled[handle] = []; var pattern = LoadGlb(file); var bones = Descendants(pattern).OfType<Skeleton3D>().FirstOrDefault();
            foreach (var (effect,joint,offset,turn) in source.Attached)
            {
                int bone = bones?.FindBone(joint) ?? -1; var rest = Transform3D.Identity; if (bone >= 0) { rest = bones!.GetBoneGlobalRest(bone); for (Node at = bones; at is Node3D n && at != pattern.GetParent(); at = at.GetParent()) rest = n.Transform*rest; }
                var place = rest*offset; if (effects.Create(effect) is { } flame) { still.AddChild(flame); flame.Transform = (rest*new Transform3D(new Basis(turn),offset)).Orthonormalized(); fires.Add(flame); }
                var glow = new OmniLight3D { Position = place+Vector3.Up,LightColor = new Color("ffb04e"),LightEnergy = 6,OmniRange = 20,OmniAttenuation = 1.1f,ShadowEnabled = false }; still.AddChild(glow); fires.Add(glow);
            }
            pattern.Free(); if (_testNotes) GD.Print($"KINDLED {name} fires {source.Attached.Length}");
        }
    }

    /// <summary>A breakable thing wears its damage (object states 7 and 6, at two thirds and one third of its health) and lies in ruins (5) when broken, if its model has the look.</summary>
    private void PresentDamage(MissionRuntime mission)
    {
        foreach (var thing in mission.Things)
        {
            int look = thing.Broken ? 5 : thing.HealthMilli*100 <= thing.MaxHealth*33000L ? 6 : thing.HealthMilli*100 <= thing.MaxHealth*66000L ? 7 : 0;
            if (look == _thingLooks.GetValueOrDefault(thing.Id)) continue; _thingLooks[thing.Id] = look;
            if (ThingFile(thing.Id) is not { } file || ReadWork(file).States.GetValueOrDefault(look) is not { } state || StandUp(MissionRuntime.ObjectHandle(thing.Id)) is not { } moving) continue;
            moving.Look?.Apply(state.Clip ?? "",0,state.Name);
        }
    }
    private readonly Dictionary<int,int> _thingLooks = []; private int _raisedThings;
    private string? ThingFile(int id)
    {
        if (!_campaign!.ObjectModels.TryGetValue(id,out var model)) return null; string file = $"models/campaign/look_{model.ToLowerInvariant()}.glb"; if (!_installModels!.Value.Models.Has(file)) _installModels.Value.Models.Name(file,model); return file;
    }
    /// <summary>Whether a broken thing leaves its ruin or is simply gone.</summary>
    private bool LeavesRuin(MissionRuntime mission,uint handle)
    {
        if (mission.DeletedObjects.Contains(handle)) return false;
        int id = (int)(handle-MissionRuntime.ObjectHandle(0)); if (mission.Things.FirstOrDefault(t => t.Id == id) is { Stays: true }) return true;
        return ThingFile(id) is { } file && ReadWork(file).States.ContainsKey(5);
    }

    private sealed class MovingThing { public Node3D Model = null!; public AnimationPlayer? Player; public Transform3D[]? Rest; public string Path = ""; public (int State,int Tick,bool Loop) Pose = (-1,-1,false); public UnitAppearance? Look; }
    private readonly Dictionary<uint,MovingThing?> _movingThings = [];

    /// <summary>The thing's still node gives way to its model, once.</summary>
    private MovingThing? StandUp(uint handle)
    {
        if (_movingThings.TryGetValue(handle,out var thing)) return thing; int id = (int)(handle-MissionRuntime.ObjectHandle(0)); _movingThings[handle] = null;
        if (!_thingNames.TryGetValue(id,out var name) || ThingFile(id) is not { } file || Descendants(GetNode(".")).OfType<Node3D>().FirstOrDefault(n => n.Name.ToString() == name) is not { } still) return null;
        var moving = LoadGlb(file); foreach (var child in still.GetChildren()) if (child is Node3D part) part.Visible = false;
        still.AddChild(moving); _movingThings[handle] = thing = new() { Model = moving,Player = Descendants(moving).OfType<AnimationPlayer>().FirstOrDefault(),Look = new UnitAppearance(moving,ReadAppearance(file)) };
        var rest = ReadWork(file).States.GetValueOrDefault(0); thing.Look.Apply(rest?.Clip ?? "",0,rest?.Name);
        if (_testNotes) GD.Print($"MOVING THING {id} {name} {_campaign!.ObjectModels[id]} player {thing.Player != null} clips {string.Join(",",thing.Player?.GetAnimationList() ?? [])}");
        return thing;
    }

    /// <summary>A thing of the map a script moves: its still node gives way to its model, which plays the state's clip and holds the end.</summary>
    private void PresentObjectPoses(MissionRuntime mission,double now)
    {
        foreach (var (handle,pose) in mission.ObjectPoses)
        {
            var thing = StandUp(handle);
            if (thing == null || ThingFile((int)(handle-MissionRuntime.ObjectHandle(0))) is not { } file || ReadWork(file).States.GetValueOrDefault(pose.State) is not { } wanted) continue;
            if (thing.Pose != pose) thing.Look?.Apply(wanted.Clip ?? "",0,wanted.Name);
            if (thing.Player is not { } player || wanted.Clip is not { } clip || player.GetAnimationList().FirstOrDefault(a => a == clip || a.EndsWith('/'+clip)) is not { } play) { thing.Pose = pose; continue; }
            var moves = player.GetAnimation(play); double at = Math.Max(0,(now-pose.Tick)/SimWorld.TicksPerSecond); if (pose.Loop) at %= moves.Length; if (thing.Pose == pose && at > moves.Length+.5) continue; at = Math.Min(at,moves.Length);
            if (moves.GetTrackCount() == 0) { thing.Pose = pose; continue; }
            thing.Pose = pose; if (Descendants(thing.Model).OfType<Skeleton3D>().FirstOrDefault() is not { } bones) continue;
            // The clip keys the whole castle about another origin than it stands on: each joint takes only its own movement since the clip's start.
            Transform3D Key(int bone,double when)
            {
                int moved = moves.FindTrack($"{thing.Path}:{bones.GetBoneName(bone)}",Animation.TrackType.Position3D),turned = moves.FindTrack($"{thing.Path}:{bones.GetBoneName(bone)}",Animation.TrackType.Rotation3D);
                return new(new Basis(turned >= 0 ? moves.RotationTrackInterpolate(turned,when) : Quaternion.Identity),moved >= 0 ? moves.PositionTrackInterpolate(moved,when) : Vector3.Zero);
            }
            thing.Rest ??= [.. Enumerable.Range(0,bones.GetBoneCount()).Select(b => bones.GetBonePose(b))];
            if (thing.Path == "") thing.Path = moves.TrackGetPath(0).ToString().Split(':')[0];
            // In the clip every other joint hangs on the first one, though the model lays them side by side: what the first does they all do (the falling bridge).
            int lead = Enumerable.Range(0,thing.Rest.Length).FirstOrDefault(b => Key(b,0).IsEqualApprox(thing.Rest[b]) && !thing.Rest[b].IsEqualApprox(Transform3D.Identity),-1);
            if (lead >= 0 && !Enumerable.Range(0,thing.Rest.Length).All(b => b == lead || (thing.Rest[lead]*Key(b,0)).Origin.DistanceTo(thing.Rest[b].Origin) < .05f)) lead = -1;
            if (lead >= 0) { var led = Key(lead,at); for (int b = 0; b < thing.Rest.Length; b++) bones.SetBonePose(b,b == lead ? led : led*Key(b,at)); continue; }
            for (int b = 0; b < thing.Rest.Length; b++) { var step = Key(b,0).AffineInverse()*Key(b,at); if (step.IsEqualApprox(Transform3D.Identity)) continue; bones.SetBonePose(b,thing.Rest[b]*step); }
        }
    }
    private static readonly bool _testNotes = OS.GetCmdlineUserArgs().Contains("--mission-smoke");

    private sealed class SecondLookView { public readonly List<(byte[] One,byte[] Two,int Width,int Height,ImageTexture Shown)> Pictures = []; public int Step; }
    private readonly Dictionary<uint,SecondLookView> _secondLooks = [];
    /// <summary>A thing with a second set of pictures turns from the first to the second (ObjectStartCrossFade), its attached models with it.</summary>
    private void PresentSecondLooks(MissionRuntime mission,double now)
    {
        foreach (uint handle in mission.SecondLooks.Keys)
        {
            int step = (int)Math.Round(mission.SecondLook(handle,now)*24); if (step == (_secondLooks.TryGetValue(handle,out var view) ? view.Step : 0)) continue;
            if (view == null)
            {
                _secondLooks[handle] = view = new(); if (Effects() is not { } effects || !_thingNames.TryGetValue((int)(handle-MissionRuntime.ObjectHandle(0)),out var name) || Descendants(GetNode(".")).OfType<Node3D>().FirstOrDefault(n => n.Name.ToString() == name) is not { } root) continue;
                var (_,archives,db,_,_,_,_) = _installModels!.Value;
                foreach (var mesh in Descendants(root).OfType<MeshInstance3D>().Where(m => m.Mesh != null))
                {
                    string model = ""; for (Node? n = mesh; n != null && model == ""; n = n.GetParent()) if (n.Name.ToString().StartsWith("MODEL_")) model = n.Name.ToString();
                    var record = db["Models"].Records.FirstOrDefault(r => r.Name == model); string path = "Models/"+record?.Text("Filename").Replace('\\','/'); if (record == null || !archives.Contains(path)) continue;
                    var slots = Reforged.Formats.LmdModel.Parse(archives.Read(path)).Textures; var one = slots.FirstOrDefault(s => s.Channels.Contains(0)); var two = slots.FirstOrDefault(s => s.Channels.Contains(1)); if (one == null || two == null) continue;
                    if (effects.Picture((int)one.Texture.Id) is not { } first || effects.Picture((int)two.Texture.Id) is not { } second) continue; if (second.GetSize() != first.GetSize()) second.Resize(first.GetWidth(),first.GetHeight());
                    var shown = ImageTexture.CreateFromImage(first); view.Pictures.Add((first.GetData(),second.GetData(),first.GetWidth(),first.GetHeight(),shown));
                    for (int s = 0; s < mesh.Mesh!.GetSurfaceCount(); s++) if (mesh.GetActiveMaterial(s)?.Duplicate() is Material own) { if (own is ShaderMaterial shaded) shaded.SetShaderParameter("albedo_texture",shown); else if (own is BaseMaterial3D plain) plain.AlbedoTexture = shown; mesh.SetSurfaceOverrideMaterial(s,own); }
                }
                if (_testNotes) GD.Print($"SECOND LOOK {name}: {view.Pictures.Count} pictures");
            }
            view.Step = step;
            foreach (var (one,two,width,height,shown) in view.Pictures)
            {
                var mixed = new byte[one.Length]; for (int i = 0; i < mixed.Length; i++) mixed[i] = (byte)((one[i]*(24-step)+two[i]*step)/24);
                using var image = Image.CreateFromData(width,height,false,Image.Format.Rgba8,mixed); image.GenerateMipmaps(); shown.SetImage(image);
            }
        }
    }

    private void PresentMissionThings(MissionRuntime mission,double delta)
    {
        var world = _world!; double now = world.Tick+(Held ? 0 : Engine.GetPhysicsInterpolationFraction());
        for (; _raisedThings < mission.RaisedThings.Count; _raisedThings++)
        {
            var (type,x,z) = mission.RaisedThings[_raisedThings]; var install = _installModels!.Value; if (install.Db["Objects"].Get(type) is not { } kind || install.Db["ModelEvents"].Get(kind.Int("ModelEvent")) is not { } worn || install.Db["Models"].Get(worn.Int("AssociatedModelResource1")) is not { } shape) continue;
            string file = $"models/campaign/set_{shape.Name.ToLowerInvariant()}.glb"; if (!install.Models.Has(file)) install.Models.Name(file,shape.Name); var set = LoadGlb(file); AddChild(set); set.Position = PositionOf(x,z);
        }
        PresentObjectPoses(mission,now); PresentDamage(mission); PresentKindled(mission); PresentSecondLooks(mission,now);
        void Show(int serial,int effect,int x,int z,double until)
        {
            if (Effects()?.Create(effect,null,until < double.MaxValue) is not { } node) return;
            AddChild(node); node.Position = PositionOf(x,z);
            // A point the map sets up in the air (a tower's top) keeps its height.
            if (_campaign!.Waypoints.FirstOrDefault(w => Mm(w.Position[0]) == x && Mm(w.Position[1]) == z) is { } mark && mark.Position[2] > node.Position.Y+1.5) node.Position = node.Position with { Y = (float)mark.Position[2] };
            _missionEffects[serial] = (node,until);
        }
        for (; _missionEffectsShown < mission.Effects.Count; _missionEffectsShown++)
            if (mission.Effects[_missionEffectsShown] is var fx && !mission.StoppedEffects.Contains(fx.Serial)) Show(fx.Serial,fx.Effect,fx.X,fx.Z,Effects() is { } known && !known.Loops(fx.Effect) ? now+known.Seconds(fx.Effect)*SimWorld.TicksPerSecond : double.MaxValue);
        foreach (var (serial,shown) in _missionEffects.Where(e => mission.StoppedEffects.Contains(e.Key) || now > e.Value.Until).ToArray()) { shown.Node.QueueFree(); _missionEffects.Remove(serial); }
        // The catapult's stones: off the arm and out of sight, then down on the field, each with its burst and its crash.
        for (; _stonesShown < mission.CatapultShots.Count; _stonesShown++) if (now <= mission.CatapultShots[_stonesShown].Until) _stonesDue.Add(mission.CatapultShots[_stonesShown]);
        // Before the great stone comes its shadow (0x52af6b): for three seconds it grows on the ground from four metres to ten and darkens, with the stone's own whistle.
        foreach (var great in _stonesDue) if (great is { Up: false,Size: > 1 } && now >= great.Tick-3*SimWorld.TicksPerSecond && !_stoneShadows.ContainsKey(great) && LayPicture(40) is { } dark) { dark.Position = PositionOf(great.X,great.Z); _stoneShadows[great] = dark; _audio.Effect(107); }
        foreach (var (great,dark) in _stoneShadows.ToArray())
        {
            if (now >= great.Until) { dark.QueueFree(); _stoneShadows.Remove(great); continue; } float grown = (float)Math.Clamp((now-great.Tick)/SimWorld.TicksPerSecond/3+1,0,1); SizePicture(dark,4+6*grown,.6f*grown);
        }
        for (int i = _stonesDue.Count-1; i >= 0; i--)
        {
            var shot = _stonesDue[i]; if (now < shot.Tick) continue; _stonesDue.RemoveAt(i);
            _installModels!.Value.Models.Name(StoneFile,"MODEL_PROJECTILE_G_GIANT_CATAPULT_PROJECTILE"); var stone = LoadGlb(StoneFile); stone.Scale = Vector3.One*shot.Size; AddChild(stone); _stones.Add((stone,shot)); if (shot.Up) _audio.Effect(128); else if (shot.Size > 1) _audio.Effect(110);
        }
        foreach (var entry in _stones.ToArray())
        {
            var (stone,shot) = entry; float t = (float)((now-shot.Tick)/Math.Max(1,shot.Until-shot.Tick)); var home = PositionOf(shot.FromX,shot.FromZ)+new Vector3(0,8,0); var mark = PositionOf(shot.X,shot.Z); var way = (mark-home) with { Y = 0 }; way = way.Normalized();
            if (t >= 1)
            {
                stone.QueueFree(); _stones.Remove(entry); if (shot.Up) continue; int serial = --_stoneBursts;
                Show(serial,shot.Size > 1 ? 117 : 119,shot.X,shot.Z,now+(shot.Size > 1 ? 3 : 2)*SimWorld.TicksPerSecond); _audio.Effect(shot.Size > 1 ? 130 : shot.Size > .3f ? 124 : 125); continue;
            }
            stone.Position = shot.Up ? home+way*(60*t)+Vector3.Up*(100*t) : mark-way*(5*(1-t))+Vector3.Up*(100*(1-t)*(1+t)); if (!_paused) stone.RotateX((float)(delta*_speed*3));
        }
        for (; _messagesShown < mission.Messages.Count; _messagesShown++) if (mission.Messages[_messagesShown].Text is { Length: > 0 } text) _hintQueue.Enqueue(text);
        // The countdown.
        int left = mission.ScriptTimerTick < 0 ? -1 : Math.Max(0,(mission.ScriptTimerTick-world.Tick+SimWorld.TicksPerSecond-1)/SimWorld.TicksPerSecond);
        if (left >= 0 && _missionClock == null)
        {
            _missionClock = new Label { MouseFilter = Control.MouseFilterEnum.Ignore,HorizontalAlignment = HorizontalAlignment.Right }; _missionLayer!.AddChild(_missionClock); var view = GetViewport().GetVisibleRect().Size;
            _missionClock.AddThemeFontSizeOverride("font_size",Mathf.RoundToInt(30*MissionScale(view))); _missionClock.AddThemeColorOverride("font_color",new Color("f2d27a")); _missionClock.AddThemeColorOverride("font_shadow_color",new Color(0,0,0,.9f));
        }
        if (_missionClock != null)
        {
            _missionClock.Visible = left >= 0 && !MissionScene && !mission.Ended; _missionClock.Text = $"{left/60}:{left%60:00}"; var view = GetViewport().GetVisibleRect().Size; float s = MissionScale(view);
            _missionClock.Size = new(160*s,40*s); _missionClock.Position = new(view.X-180*s,64*s);
        }
    }
}
