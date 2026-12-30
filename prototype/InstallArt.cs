using Godot;
using Reforged.Formats;
using Reforged.Install;

/// <summary>Mac fork: pictures of the original's own screens (cinematic bars, objectives, the map of Middle-earth), read from the
/// player's install when a screen first needs them. Null when there is no install; the callers then draw plainly.</summary>
public static class InstallArt
{
    private static GameArchives? _archives; private static LqrDatabase? _db;
    private static readonly Dictionary<string,Texture2D?> Sheets = new(StringComparer.OrdinalIgnoreCase),Regions = new(StringComparer.OrdinalIgnoreCase);
    public static bool Ready => _archives != null;
    public static void Use(GameArchives? archives,LqrDatabase? db) { _archives = archives; _db = db; Sheets.Clear(); Regions.Clear(); }

    private static Texture2D? Sheet(string file)
    {
        if (Sheets.TryGetValue(file,out var known)) return known; Texture2D? made = null; string path = "Textures/"+file.Replace('\\','/');
        if (_archives is { } archives)
        {
            foreach (string name in new[] { path,System.IO.Path.ChangeExtension(path,".dds"),System.IO.Path.ChangeExtension(path,".tga") })
                if (archives.Contains(name)) { var picture = Images.Decode(archives.Read(name),name); using var image = Image.CreateFromData(picture.Width,picture.Height,false,Image.Format.Rgba8,picture.Rgba); image.GenerateMipmaps(); made = ImageTexture.CreateFromImage(image); break; }
        }
        return Sheets[file] = made;
    }

    public static Texture2D? File(string file) => Sheet(file);
    public static byte[]? Bytes(string path) => _archives is { } a && a.Contains(path) ? a.Read(path) : null;

    /// <summary>A cursor of the original by its name (attack_melee) and its hotspot in pixels.</summary>
    public static (Texture2D? Texture,Vector2 Hotspot) Cursor(string name,bool evil)
    {
        string side = evil ? "Evil" : "Good",file = $"cursor_{(evil ? 'e' : 'g')}_{name}"; if (Region($"Cursors/{side}/{file}") is not { } region) return (null,default);
        using var image = region.GetImage(); image.ClearMipmaps(); var spot = new Vector2(.5f,.5f); string path = $"Cursors/{side}/{file}.lcr";
        if (_archives!.Contains(path) && _archives.Read(path) is { Length: >= 32 } raw) spot = new(BitConverter.ToSingle(raw,24),BitConverter.ToSingle(raw,28));
        return (ImageTexture.CreateFromImage(image),spot*new Vector2(image.GetWidth(),image.GetHeight()));
    }

    /// <summary>A named region (UVAs/Interface/….uva) of its sheet.</summary>
    public static Texture2D? Region(string name)
    {
        if (Regions.TryGetValue(name,out var known)) return known; Texture2D? made = null; string path = "UVAs/Interface/"+name+".uva";
        if (_archives is { } archives && archives.Contains(path))
        {
            var uva = PresentationAssets.Uva(archives.Read(path)); var rect = ((List<object?>)uva["rect"]!).Select(Convert.ToSingle).ToArray();
            if (_db!["Textures"].Get(Convert.ToInt32(uva["texture"]))?.Text("Filename") is { Length: > 0 } file && Sheet(file) is { } sheet)
            {
                var size = sheet.GetSize(); made = new AtlasTexture { Atlas = sheet,Region = new(rect[0]*size.X,rect[1]*size.Y,rect[2]*size.X,rect[3]*size.Y),FilterClip = true };
                // Some pictures lie on their side in the sheet: quarter turns to the right (1 right, 2 down, 3 left).
                if (((List<object?>)uva["parameters"]!)[5] is { } turned && Convert.ToInt32(turned)%4 is > 0 and var turn)
                {
                    using var picture = made.GetImage(); picture.ClearMipmaps(); if (turn == 2) picture.Rotate180(); else picture.Rotate90(turn == 1 ? ClockDirection.Clockwise : ClockDirection.Counterclockwise); made = ImageTexture.CreateFromImage(picture);
                }
            }
        }
        return Regions[name] = made;
    }

    /// <summary>A control on the original's screen, whose places are shares of the picture's width and height.</summary>
    public static T Place<T>(Control parent,T control,float x,float y,float width,float height) where T : Control
    {
        parent.AddChild(control); control.AnchorLeft = x; control.AnchorTop = y; control.AnchorRight = x+width; control.AnchorBottom = y+height;
        control.OffsetLeft = control.OffsetTop = control.OffsetRight = control.OffsetBottom = 0; return control;
    }
    public static TextureRect Picture(Control parent,string region,float x,float y,float width,float height)
        => Place(parent,new TextureRect { Texture = Region(region),ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,StretchMode = TextureRect.StretchModeEnum.Scale,MouseFilter = Control.MouseFilterEnum.Ignore },x,y,width,height);
    public static TextureButton Key(Control parent,string normal,string lit,float x,float y,float width,float height,Action pressed)
    {
        var key = Place(parent,new TextureButton { TextureNormal = Region(normal),TextureHover = Region(lit),TexturePressed = Region(lit),IgnoreTextureSize = true,StretchMode = TextureButton.StretchModeEnum.Scale,FocusMode = Control.FocusModeEnum.None },x,y,width,height);
        key.Pressed += pressed; return key;
    }
    /// <summary>Lettering of the original's screens: its Immortal font, or the plain one, with the dark edge that keeps it readable.</summary>
    public static Label Words(Control parent,int size,Color color,float x,float y,float width,float height,HorizontalAlignment align = HorizontalAlignment.Left,bool immortal = true)
    {
        var label = Place(parent,new Label { HorizontalAlignment = align,AutowrapMode = TextServer.AutowrapMode.WordSmart,MouseFilter = Control.MouseFilterEnum.Ignore },x,y,width,height);
        Letter(label,size,color,immortal); return label;
    }
    public static void Letter(Control label,int size,Color color,bool immortal = true)
    {
        label.AddThemeFontSizeOverride("font_size",size); label.AddThemeColorOverride("font_color",color); label.AddThemeColorOverride("font_outline_color",new Color(0,0,0,.9f)); label.AddThemeConstantOverride("outline_size",Math.Max(2,size/5));
        if (immortal && FrontEndArt.Shared.Immortal(size) is { } font) label.AddThemeFontOverride("font",font);
    }
}
