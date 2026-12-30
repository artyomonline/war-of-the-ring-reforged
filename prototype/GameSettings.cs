using Godot;

/// <summary>The player's choices on the in-game Settings screen (build-96), kept in user://settings.cfg.</summary>
public sealed class GameSettings
{
    /// <summary>Build-222: the camera level a match starts at (Main.CameraLevels); build-224: far is the original's.</summary>
    public enum CameraLevel { Close,Medium,Far }

    public const string DefaultPath = "user://settings.cfg";
    public const int DefaultCursorSizePercent = 50;
    public static IReadOnlyList<int> CursorSizes { get; } = Array.AsReadOnly(new[] { 50,75,100 });
    private int _cursorSizePercent = DefaultCursorSizePercent;
    public int CursorSizePercent
    {
        get => _cursorSizePercent;
        set => _cursorSizePercent = CursorSizes.Contains(value) ? value : DefaultCursorSizePercent;
    }
    public bool PlayerColoredBars { get; set; } = true;
    public bool OverheadBars { get; set; } = true;
    /// <summary>Mac fork: whose bars show – the wounded's (the prototype's way), the chosen's and the one's under the pointer (the original's), or everyone's.</summary>
    public enum BarRule { Wounded,Hidden,Everyone }
    private BarRule _barsOf = BarRule.Wounded; public BarRule BarsOf { get => _barsOf; set => _barsOf = Enum.IsDefined(value) ? value : BarRule.Wounded; }
    /// <summary>Mac fork: the letter on each command button.</summary>
    public bool ButtonKeys { get; set; } = true;
    /// <summary>Mac fork: the original's two ways with the mouse. Off (its default): the right button gives every order and picks every target, the left gives it up.
    /// On (its "Left-click style"): the left button picks the target, the right gives it up.</summary>
    public bool LeftClickStyle { get; set; }
    public bool PlayerColoredUnitSelectors { get; set; } = true;
    /// <summary>Build-129: hit blood, death blood pools and bloody weapons, the effects and decals the source flags
    /// IsMature ("will not be seen if player turns off maturity in the options").</summary>
    public bool Blood { get; set; } = true;
    /// <summary>Harder hits throw more blood and the badly hurt bleed more often; off, every hit bleeds alike.</summary>
    public bool ScaledBlood { get; set; } = true;
    private CameraLevel _cameraDistance = CameraLevel.Medium;
    public CameraLevel CameraDistance { get => _cameraDistance; set => _cameraDistance = Enum.IsDefined(value) ? value : CameraLevel.Medium; }
    public bool Muted { get; set; }
    private double _masterVolume = 80,_musicVolume = 45,_effectsVolume = 80,_voiceVolume = 90;
    public double MasterVolume { get => _masterVolume; set => _masterVolume = Volume(value,80); }
    public double MusicVolume { get => _musicVolume; set => _musicVolume = Volume(value,45); }
    public double EffectsVolume { get => _effectsVolume; set => _effectsVolume = Volume(value,80); }
    public double VoiceVolume { get => _voiceVolume; set => _voiceVolume = Volume(value,90); }
    private static double Volume(double value,double fallback) => double.IsFinite(value) ? Math.Clamp(value,0,100) : fallback;
    public GameSettings Copy() => new() { PlayerColoredBars = PlayerColoredBars,OverheadBars = OverheadBars,BarsOf = BarsOf,ButtonKeys = ButtonKeys,LeftClickStyle = LeftClickStyle,Blood = Blood,ScaledBlood = ScaledBlood,CursorSizePercent = CursorSizePercent,
        PlayerColoredUnitSelectors = PlayerColoredUnitSelectors,Muted = Muted,
        CameraDistance = CameraDistance,
        MasterVolume = MasterVolume,MusicVolume = MusicVolume,EffectsVolume = EffectsVolume,VoiceVolume = VoiceVolume };

    public static GameSettings Load(string path = DefaultPath)
    {
        var settings = new GameSettings(); var config = new ConfigFile();
        if (config.Load(path) != Error.Ok) return settings;
        settings.PlayerColoredBars = config.GetValue("health_bars","player_colored",true).AsBool();
        settings.OverheadBars = config.GetValue("health_bars","overhead",true).AsBool();
        if (Enum.TryParse<BarRule>(config.GetValue("health_bars","of","").AsString(),out var barsOf)) settings.BarsOf = barsOf; settings.ButtonKeys = config.GetValue("interface","button_keys",true).AsBool(); settings.LeftClickStyle = config.GetValue("interface","left_click_style",false).AsBool();
        settings.PlayerColoredUnitSelectors = config.GetValue("game","player_colored_unit_selectors",true).AsBool();
        settings.Blood = config.GetValue("game","blood",true).AsBool(); settings.ScaledBlood = config.GetValue("game","scaled_blood",true).AsBool();
        settings.CursorSizePercent = config.GetValue("interface","cursor_size_percent",DefaultCursorSizePercent).AsInt32();
        if (Enum.TryParse<CameraLevel>(config.GetValue("game","camera_distance","").AsString(),out var camera)) settings.CameraDistance = camera;
        settings.Muted = config.GetValue("audio","muted",false).AsBool();
        settings.MasterVolume = config.GetValue("audio","master",80.0).AsDouble();
        settings.MusicVolume = config.GetValue("audio","music",45.0).AsDouble();
        settings.EffectsVolume = config.GetValue("audio","effects",80.0).AsDouble();
        settings.VoiceVolume = config.GetValue("audio","voices",90.0).AsDouble();
        return settings;
    }

    public void Save(string path = DefaultPath)
    {
        var config = new ConfigFile();
        config.SetValue("health_bars","player_colored",PlayerColoredBars);
        config.SetValue("health_bars","overhead",OverheadBars);
        config.SetValue("health_bars","of",BarsOf.ToString()); config.SetValue("interface","button_keys",ButtonKeys); config.SetValue("interface","left_click_style",LeftClickStyle);
        config.SetValue("game","player_colored_unit_selectors",PlayerColoredUnitSelectors);
        config.SetValue("game","blood",Blood); config.SetValue("game","scaled_blood",ScaledBlood);
        config.SetValue("game","camera_distance",CameraDistance.ToString());
        config.SetValue("interface","cursor_size_percent",CursorSizePercent);
        config.SetValue("audio","muted",Muted);
        config.SetValue("audio","master",MasterVolume);
        config.SetValue("audio","music",MusicVolume);
        config.SetValue("audio","effects",EffectsVolume);
        config.SetValue("audio","voices",VoiceVolume);
        config.Save(path);
    }
}
