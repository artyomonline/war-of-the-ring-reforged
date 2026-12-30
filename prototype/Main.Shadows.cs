using Godot;

public partial class Main
{
    private DirectionalLight3D? _shadowSun; private float _shadowReach = -1;
    /// <summary>Shadows are drawn for what the picture can show and no further. Reaching 500 m whatever the camera sees, in four layers, they took nine tenths of all the
    /// drawing there was: every tree and post of half the map, several times over. One layer over the ground in view is sharper as well.</summary>
    private void FitShadows()
    {
        if (_shadowSun == null || !IsInstanceValid(_shadowSun)) { _shadowSun = Descendants(this).OfType<DirectionalLight3D>().FirstOrDefault(l => l.ShadowEnabled); _shadowReach = -1; if (_shadowSun == null) return; }
        var eye = _camera.GlobalPosition; var ahead = -_camera.GlobalBasis.Z; var view = GetViewport().GetVisibleRect().Size; float low = _world!.Navigation.GroundHeight((int)(-_focus.X*1000),(int)(_focus.Z*1000))/1000f-8,reach = 0;
        foreach (var corner in new[] { Vector2.Zero,new Vector2(view.X,0),new Vector2(0,view.Y),view })
        {
            var ray = _camera.ProjectRayNormal(corner); float far = ray.Y < -.05f ? (eye.Y-low)/-ray.Y*ray.Dot(ahead) : 500; reach = Math.Max(reach,far <= 0 ? 500 : far);
        }
        // By steps, so that the shadows' edges do not swim while the view is drawn in or out.
        reach = Math.Clamp(Mathf.Ceil(reach/20)*20,60,500); if (reach == _shadowReach) return; _shadowReach = reach;
        _shadowSun.DirectionalShadowMode = reach <= 180 ? DirectionalLight3D.ShadowMode.Orthogonal : DirectionalLight3D.ShadowMode.Parallel4Splits; _shadowSun.DirectionalShadowMaxDistance = reach; _shadowSun.DirectionalShadowFadeStart = .95f;
    }
}
