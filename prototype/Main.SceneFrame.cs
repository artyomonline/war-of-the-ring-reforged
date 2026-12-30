using Godot;
using Reforged.Rendering;
using Reforged.Simulation;
using Reforged.Presentation;

/// <summary>Mac fork: the frame of the original's scenes (Screens/Cinematic_Bars.lsr): parchment bars, the speaker's own model
/// moving in the ornate frame at the left or the right, the name beneath and the words between them.</summary>
public partial class Main
{
    private Control? _sceneFrame; private readonly TextureRect[] _portraitFrames = new TextureRect[2],_portraitViews = new TextureRect[2]; private readonly Label[] _portraitNames = new Label[2]; private Label _sceneWords = null!;
    private SubViewport? _portraitStage; private Camera3D _portraitEye = null!; private Node3D? _portraitModel; private string _portraitOf = ""; private AnimationPlayer? _portraitPlayer; private string _portraitTalk = "",_portraitRest = "";

    private void CreateSceneFrame()
    {
        _sceneFrame = new Control { MouseFilter = Control.MouseFilterEnum.Ignore,Visible = false }; _missionLayer!.AddChild(_sceneFrame); _sceneFrame.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        string side = _world!.TeamFactions.GetValueOrDefault(PlayerTeam) == SimWorld.Evil ? "E" : "G"; float s = MissionScale(GetViewport().GetVisibleRect().Size);
        InstallArt.Picture(_sceneFrame,$"Cinematic/{side}_Cinematic_Bar_Top",0,0,1,.168f); InstallArt.Picture(_sceneFrame,$"Cinematic/{side}_Cinematic_Bar_Bottom",0,.7927f,1,.2085f);
        for (int i = 0; i < 2; i++)
        {
            float left = i == 0 ? .05757f : .8621f; _portraitFrames[i] = InstallArt.Picture(_sceneFrame,$"Cinematic/{side}_Cinematic_Portrait_Frame",left,.8914f,.08037f,.07f);
            _portraitViews[i] = InstallArt.Place(_sceneFrame,new TextureRect { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,MouseFilter = Control.MouseFilterEnum.Ignore },left+.0098f,.9005f,.06268f,.05177f);
            _portraitNames[i] = InstallArt.Words(_sceneFrame,Mathf.RoundToInt(17*s),Colors.White,i == 0 ? .02879f : .8314f,.9625f,.1415f,.035f,HorizontalAlignment.Center);
        }
        _sceneWords = InstallArt.Words(_sceneFrame,Mathf.RoundToInt(22*s),Colors.White,.17f,.893f,.66f,.09f,HorizontalAlignment.Center);
    }

    /// <summary>The unit an actor is: its hero or the soldier of its name.</summary>
    private string? ActorUnit(int actor)
    {
        string name = _installModels!.Value.Db["Actors"].Get(actor)?.Text("ActorName").ToUpperInvariant().Replace(' ','_').Replace('-','_').Replace('Û','U').Replace('û','U') ?? "";
        name = name switch { "ELF" => "ELVEN_ARCHER","ELVEN_KNIGHT" => "ELF_KNIGHT","DWARF_WORKER" => "DWARVEN_WORKER","GOBLIN_SLAVEMASTER" => "GOBLIN_SLAVE_MASTER","DWARF" => "DWARVEN_AXETHROWER","ORC_GROUP" or "GROSH" => "ORC_SLASHER","LORD_OF_THE_NAZGUL" => "NAZGUL_KING","SALEME" => "QAMARA","BLACK_RIDER" => "BLACK_RIDER",_ => name };
        return new[] { "UNIT_G_HERO_"+name,"UNIT_E_HERO_"+name,"UNIT_G_"+name,"UNIT_E_"+name,"UNIT_E_BONUS_"+name }.FirstOrDefault(n => _unitModels.ContainsKey(n));
    }

    private void StagePortrait(int actor,int shown = -1)
    {
        // One caught in a web speaks from his cocoon.
        string unit = ActorUnit(actor) ?? ""; bool webbed = shown >= 0 && shown < _world!.Units.Count && _world.Units[shown] is { Snare: Snare.Web } caught && caught.Definition.Name == unit;
        if (unit+(webbed ? "+" : "") == _portraitOf) return; _portraitOf = unit+(webbed ? "+" : ""); _portraitModel?.QueueFree(); _portraitModel = null; _portraitPlayer = null; if (unit == "") return;
        if (_portraitStage == null)
        {
            _portraitStage = new SubViewport { Size = new(320,176),OwnWorld3D = true,TransparentBg = true,RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,Msaa3D = Viewport.Msaa.Msaa4X }; AddChild(_portraitStage);
            _portraitEye = new Camera3D { Fov = 26,Near = .05f,Far = 40,Current = true }; _portraitStage.AddChild(_portraitEye);
            var light = new DirectionalLight3D { LightColor = Colors.White,LightEnergy = 1 }; _portraitStage.AddChild(light); light.LookAtFromPosition(new(-2,3,4),Vector3.Zero);
        }
        string file = _unitModels[unit].GetProperty("file").GetString()!; _portraitModel = LoadGlb(file,_teamColors[_world!.Units.FirstOrDefault(u => u.Definition.Name == unit)?.Team is >= 0 and var team ? team : unit.StartsWith("UNIT_E") ? 1 : 0]); _portraitStage.AddChild(_portraitModel);
        var appearance = new UnitAppearance(_portraitModel,_appearanceTables.TryGetValue(file,out var table) ? table : new AppearanceTable(ReadAppearance(file)));
        var states = ReadWork(file).States.Values.Where(v => v.Clip != null && v.Name != null).ToArray(); string Clip(string state) => states.FirstOrDefault(v => v.Name!.EndsWith(state))?.Clip ?? "";
        _portraitRest = Clip("_IDLE") is { Length: > 0 } idle ? idle : _unitModels[unit].GetProperty("idle").GetString()!; _portraitTalk = Clip("_TALK_01") is { Length: > 0 } talk ? talk : _portraitRest; appearance.Apply(_portraitRest,0);
        _portraitPlayer = Descendants(_portraitModel).OfType<AnimationPlayer>().FirstOrDefault(); PlayPortrait(true); _portraitPlayer?.Advance(.01);
        if (webbed && ReadWork(file).States.GetValueOrDefault(94) is { Clip: { } bound } state)
        {
            _portraitRest = _portraitTalk = bound; appearance.Apply(bound,0,state.Name); PlayPortrait(true); _portraitPlayer?.Advance(.01); FitCocoon(_portraitModel);
            _portraitEye.LookAtFromPosition(new(0,3.1f,-3.9f),new(0,.15f,-.35f)); return;
        }
        // The head in the frame: the joint of that name, or the top of the body.
        var bones = Descendants(_portraitModel).OfType<Skeleton3D>().FirstOrDefault(); int Joint(string part) { for (int b = 0; bones != null && b < bones.GetBoneCount(); b++) if (bones.GetBoneName(b).ToString().Contains(part,StringComparison.OrdinalIgnoreCase)) return b; return -1; }
        // A rider before his horse; hair hangs above the face; some models end at the neck and their head hangs on that joint.
        int head = Joint("JR_ Head"); if (head < 0) head = Joint("Head"); bool hair = head < 0 && (head = Joint("J_Hair")) >= 0; bool neck = head < 0 && (head = Joint("Neck")) >= 0;
        if (_testNotes) GD.Print($"PORTRAIT {unit} talk {_portraitTalk} head {(bones == null || head < 0 ? "-" : bones.GetBoneName(head)+" "+(bones.GlobalTransform*bones.GetBoneGlobalPose(head).Origin))} heads {(bones == null ? "" : string.Join(" ",Enumerable.Range(0,bones.GetBoneCount()).Where(b => (bones.GlobalTransform*bones.GetBoneGlobalPose(b).Origin).Y > 1.2f).Select(b => bones.GetBoneName(b)+":"+(bones.GlobalTransform*bones.GetBoneGlobalPose(b).Origin).Y)))}");
        var at = head >= 0 ? bones!.GlobalTransform*bones.GetBoneGlobalPose(head).Origin+new Vector3(0,neck ? .13f : hair ? -.14f : 0,0) : new Vector3(0,1.6f,0); float size = Math.Clamp(at.Y,.9f,4)*.20f;
        _portraitEye.LookAtFromPosition(at+new Vector3(size*1.2f,size*.35f,size*4.6f),at+new Vector3(0,size*.12f,0));
    }

    private void PlayPortrait(bool talks)
    {
        if (_portraitPlayer is not { } player) return; string clip = talks ? _portraitTalk : _portraitRest; if (player.GetAnimationList().FirstOrDefault(a => a == clip || a.EndsWith('/'+clip)) is not { } name || player.CurrentAnimation == name) return;
        player.GetAnimation(name).LoopMode = Animation.LoopModeEnum.Linear; player.Play(name,.15);
    }

    /// <summary>One line of a scene; false when there is no art to frame it with.</summary>
    private readonly List<(MissionSpeech Speech,string Text)> _lateWords = []; private const int WordsLinger = 38;
    /// <summary>What a scene's page shows: the line being said under the one before it, which the original leaves up for about two seconds after its end.</summary>
    private string LateWords(MissionRuntime mission)
    {
        if (mission.Speech is { Subtitle: true } now && (_lateWords.Count == 0 || _lateWords[^1].Speech.Serial != now.Serial)) _lateWords.Add((now,MissionSpeechText(now.Actor,now.Line)));
        if (mission.Skipping) _lateWords.Clear();
        _lateWords.RemoveAll(w => mission.Speech?.Serial != w.Speech.Serial && _world!.Tick > w.Speech.EndTick+WordsLinger || _world!.Tick < w.Speech.StartTick);
        return string.Join('\n',_lateWords.Select(w => w.Text));
    }

    private bool PresentSceneFrame(MissionRuntime mission,bool scene)
    {
        if (!InstallArt.Ready) return false; if (_sceneFrame == null) CreateSceneFrame();
        _sceneFrame!.Visible = scene; _barTop.Visible = _barBottom.Visible = false; if (!scene) { if (_portraitStage != null) _portraitStage.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled; return false; }
        string words = LateWords(mission); var speech = mission.Speech ?? (_lateWords.Count > 0 ? _lateWords[^1].Speech : null); bool said = words != ""; bool right = speech != null && mission.RightPortraitShown && speech.Actor == mission.RightPortraitActor && speech.Actor != mission.PortraitActor;
        if (speech != null) StagePortrait(speech.Actor,right ? mission.RightPortraitUnit : mission.PortraitUnit); bool seen = said && _portraitModel != null; if (_portraitStage != null) _portraitStage.RenderTargetUpdateMode = seen ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;
        for (int i = 0; i < 2; i++) { bool here = said && i == (right ? 1 : 0); _portraitFrames[i].Visible = _portraitViews[i].Visible = here && seen; _portraitNames[i].Visible = here && seen; if (here) { _portraitNames[i].Text = MissionActorName(speech!.Actor); if (seen) _portraitViews[i].Texture = _portraitStage!.GetTexture(); } }
        _sceneWords.Visible = said; if (said) _sceneWords.Text = words; return true;
    }
}
