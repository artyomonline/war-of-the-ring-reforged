using Godot;

/// <summary>Mac fork: the original's recharge on a power's button (Rings.exe 0x496e14, 0x4b9b17): while the power gathers itself its picture lies there bright under its
/// own dark twin, and a hand that starts at the top uncovers it clockwise. The gold border comes back when the power is ready.</summary>
public partial class RechargeSweep : Control
{
    private Texture2D? _dark; private float _done = 1;
    public RechargeSweep() { MouseFilter = MouseFilterEnum.Ignore; Visible = false; }

    /// <param name="done">How much of the recharge is over, from 0 to 1.</param>
    /// <returns>Whether the sweep shows.</returns>
    public bool Show(Texture2D? dark,float done)
    {
        done = Math.Clamp(done,0,1); bool shows = dark != null && done < 1; if (shows && (dark != _dark || Math.Abs(done-_done) > .0005f)) { _dark = dark; _done = done; QueueRedraw(); }
        Visible = shows; return shows;
    }

    /// <summary>The picture's dark twin: each borderless or bordered icon of the original has one in the folder beside it.</summary>
    public static Texture2D? DarkOf(string icon)
    {
        foreach (string end in new[] { "_Borderless","_Bordered" })
        {
            if (!icon.EndsWith(end,StringComparison.OrdinalIgnoreCase)) continue; string dark = icon[..^end.Length]+"_Dark";
            foreach (string folder in new[] { "Unit Abilities/Dark","SpellButtons/Good","SpellButtons/Evil","Place of Power Abilities" }) if (InstallArt.Region($"Console/{folder}/{dark}") is { } found) return found;
        }
        return null;
    }

    public override void _Draw()
    {
        if (_dark == null || _done >= 1) return; var middle = Size/2; float from = _done*Mathf.Tau;
        // From the hand on round to the top again, over the corners it passes.
        Vector2 Edge(float turn) { var way = new Vector2(Mathf.Sin(turn),-Mathf.Cos(turn)); float reach = Math.Min(Math.Abs(way.X) < 1e-5f ? 1e9f : middle.X/Math.Abs(way.X),Math.Abs(way.Y) < 1e-5f ? 1e9f : middle.Y/Math.Abs(way.Y)); return middle+way*reach; }
        var points = new List<Vector2> { middle,Edge(from) };
        for (int corner = 0; corner < 4; corner++) { float turn = Mathf.Tau*(corner*2+1)/8; if (turn > from+.001f) points.Add(Edge(turn)); }
        if (from < Mathf.Tau-.001f) points.Add(new(middle.X,0));
        if (_dark is AtlasTexture { Atlas: { } atlas } cut)
        {
            var whole = atlas.GetSize(); DrawColoredPolygon([.. points],Colors.White,[.. points.Select(p => (cut.Region.Position+p/Size*cut.Region.Size)/whole)],atlas);
        }
        else DrawColoredPolygon([.. points],Colors.White,[.. points.Select(p => p/Size)],_dark);
    }
}
