using DwarfRender;
using Godot;

namespace ColonyGame;

/// <summary>
/// The look (the Dwarf Render kit in <c>addons/dwarf_render</c>): the 3D world is drawn at low resolution through the
/// kit's post pass (outlines, grade, palette, dither) and presented under the UI, turning into glyphs when zoomed right
/// in and Dwarf-Fortress symbols when zoomed far out. Our own camera rig, picking and UI are untouched. F10 tunes it
/// (Save keeps the look in user://dwarf_render_settings.tres). --classic-render keeps the old full-resolution look.
/// </summary>
public partial class Main
{
    private DirectionalLight3D _sun = null!;
    private DwarfRenderer? _renderer;

    /// <summary>The kit is on (not --classic-render): views use its materials and the terrain its textures.</summary>
    public static bool StyledRender
    {
        get
        {
            UI.GlyphTheme.EnsureLoaded();
            return Arg("--classic-render") == null && UI.GlyphTheme.Options.PixelArt;
        }
    }

    /// <summary>Rebuilds the scene on the same world (a renderer switch): the sim carries on untouched.</summary>
    public void ReloadView()
    {
        s_launch = _sim;
        s_launchResult = null;
        GetTree().ReloadCurrentScene();
    }

    /// <summary>--mouse=X,Y: parks the mouse there (hover cards, the building reveal).</summary>
    private void ParkMouse()
    {
        if (Arg("--mouse")?.Split(',') is [var mx, var my] && float.TryParse(mx, out float x) && float.TryParse(my, out float y))
            GetViewport().WarpMouse(new Vector2(x, y));
    }

    private void SetUpRenderer()
    {
        if (Arg("--no-sun-shadows") != null) _sun.ShadowEnabled = false; // dev: compare looks and cost
        if (Arg("--shadow-filter") is { } sf && int.TryParse(sf, out int q)) // dev: 0 hard .. 5 ultra
            RenderingServer.DirectionalSoftShadowFilterSetQuality((RenderingServer.ShadowQuality)q);
        if (!StyledRender) return;
        GameLooks.RegisterBlocks();
        _renderer = new DwarfRenderer
        {
            Name = "DwarfRenderer",
            Settings = LoadLook() ?? GameDefaults(),
            GameCamera = _rig.Camera.GetPath(),
            SunLight = _sun.GetPath(),
            CreateTuningPanel = false, // the Graphics window (F10) is in the game's own UI
            IdsSkipSun = Arg("--ids-sun") == null, // dev: the old ids pass with the sun (and its shadow cascades)
            DevNoIds = Arg("--no-ids") != null,    // dev: what the ids pass costs (glyphs read garbage)
            IdsFromArtPass = Arg("--ids-viewport") == null, // dev: the old second render for ids
            DevBothIds = Arg("--ids-check") != null, // dev: both, diffed in the zoom sweep
        };
        AddChild(_renderer);
        // Dev overrides for benches (never saved): the game's defaults, a projection, a pixel size.
        if (Arg("--default-look") != null) _renderer.Settings = GameDefaults();
        if (Arg("--ortho") != null) _renderer.Settings.Orthographic = true;
        if (Arg("--persp") != null) _renderer.Settings.Orthographic = false;
        if (float.TryParse(Arg("--pixel"), out float px)) _renderer.Settings.PixelSize = px;
        if (Arg("--no-shadows") != null) _renderer.Settings.SunShadows = false;
        if (float.TryParse(Arg("--sun"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float sunAt)) { _renderer.Settings.DayNightCycle = false; _renderer.Settings.SunAngle = sunAt; } // dev: the sun held at an angle (0 sunrise, 90 noon, 180 sunset, 270 midnight)
        _renderer.ApplySettings();
        if (Arg("--profiler") != null) _renderer.Settings.ShowProfiler = true; // dev: the profiler from the start
        if (Arg("--no-profiler") != null) _renderer.Settings.ShowProfiler = false; // dev: UI screenshots without it
        GameLooks.Watch(this);
    }

    /// <summary>
    /// The diorama's defaults; zoom 1x is 45 tiles from the pivot (symbols from ~50 out). Zoomed in, the art pixels grow
    /// with the square root of the zoom (more detail as it nears, crisp pixel art down to ~4 tiles), and the view turns
    /// to glyphs from 12x (under 4 tiles) to wholly by 36x (the rig's closest, <see cref="CameraRig.MinDistance"/>).
    /// </summary>
    public static DwarfRenderSettings GameDefaults() => new() { ReferenceDistance = 45f, PixelGrowth = 0.5f, ZoomInStart = 12f, ZoomInLength = 3f };

    public const string LookPath = "user://dwarf_render_settings.tres";

    /// <summary>The look in use (null in the classic renderer).</summary>
    public DwarfRenderSettings? Look => _renderer?.Settings;
    public DwarfRenderer? Renderer => _renderer;

    private static DwarfRenderSettings? LoadLook() =>
        FileAccess.FileExists(LookPath) ? ResourceLoader.Load<DwarfRenderSettings>(LookPath, null, ResourceLoader.CacheMode.Ignore) : null;

    /// <summary>Saves the look (it loads with every world from then on).</summary>
    public void SaveLook() { if (_renderer != null) ResourceSaver.Save(_renderer.Settings, LookPath); }

    /// <summary>Puts a look in use (a saved one, defaults, or a changed copy) and pushes it to the shaders.</summary>
    public void UseLook(DwarfRenderSettings look)
    {
        if (_renderer == null) return;
        _renderer.Settings = look;
        _renderer.ApplySettings();
    }

    /// <summary>The saved look again (false if none was saved).</summary>
    public bool RevertLook()
    {
        if (LoadLook() is not { } saved) return false;
        UseLook(saved);
        return true;
    }

    private int _shadowMapApplied;
    private float _ceiling;

    /// <summary>Each frame: the renderer zooms about the rig's pivot (the ground under the view), not where the ray lands.</summary>
    private void UpdateRenderer()
    {
        if (_renderer == null) return;
        var look = _renderer.Settings;
        _renderer.FocusOverride = _rig.GlobalPosition;
        _renderer.ZoomOverride = look.ReferenceDistance / Mathf.Max(1f, _rig.Distance); // same zoom whatever the projection
        _rig.Orthographic = look.Orthographic;
        _rig.OrbitStep = look.OrbitStep;
        _rig.TopDownAt = look.TopDownZoom > 0 ? look.ReferenceDistance / look.TopDownZoom : 0f; // the map view, eased in from half that distance
        _rig.TopDownFrom = _rig.TopDownAt * 0.5f;
        // The iso camera stands back to clear the highest drawable terrain: the local tops (far block samples round the view;
        // the world top only made it, and its shadow cascades, reach hundreds of tiles through empty air, losing shadows and
        // drawing more), never above the cut. Rises at once (nothing gets sliced), lowers gently (shadows don't twitch).
        float ceiling = Mathf.Min(_world.ViewLevel + 1, _world.TopAround(_rig.GlobalPosition.X, _rig.GlobalPosition.Z, _rig.Distance * 2.5f + 32f) + 2f);
        _ceiling = ceiling >= _ceiling ? ceiling : Mathf.Lerp(_ceiling, ceiling, 1f - Mathf.Exp(-(float)GetProcessDeltaTime() * 2f));
        _rig.Ceiling = _ceiling;
        _flora.RangeOffset = _rig.CameraBack - _rig.Distance;            // detail ranges measure from the pivot, not the iso camera
        // Full-detail plants only while a tile is 3+ art pixels across (in iso every tree on screen is the same size, so further
        // out the whole map's 130k trees drew in full and again into the shadows; at 2 pixels a tile, 0.5 tiles/px, a kit tree is
        // a few pixels the 20-triangle marker matches), and not once the far view is mostly symbols. From 5 pixels a tile down,
        // tree shadows come from the opaque markers (each cascade redraws every caster, and the foliage's dithered cut-outs make
        // its shadow passes dear per pixel); with the markers there are none (a pixel or two each over the long low-angle shadow
        // range). Hysteresis so a zoom near an edge doesn't flip them. --no-shadow-proxies compares.
        _flora.Detail = _renderer.TexelWorld < (_flora.Detail ? 0.42f : 0.34f) && !(_renderer.Zoom < 1f && _renderer.AsciiAmount > 0.6f);
        // The coarsest trees (8-face blobs) once a tile is 10 art pixels or fewer: at 8 px a tile, 25k trees in range at a low
        // pitch were most of the GPU frame (Godot's own LOD, in iso, can't tell zooms apart). --no-coarsest compares.
        _flora.Coarsest = Arg("--no-coarsest") == null && _renderer.TexelWorld > (_flora.Coarsest ? 0.08f : 0.1f);
        _flora.ShadowProxies = Arg("--no-shadow-proxies") == null && _renderer.TexelWorld > (_flora.ShadowProxies ? 0.17f : 0.2f);
        _flora.TreeShadows = _renderer.TexelWorld < (_flora.TreeShadows ? 0.42f : 0.34f);
        // Once an art pixel covers more than a tile, coarse far blocks (cells of 2 tiles) draw the terrain and water instead
        // of ten thousand sections. On from 1.5 tiles a pixel, off below 1.2, so a zoom near the edge doesn't flip it.
        _world.FarView = _renderer.TexelWorld > (_world.FarView ? 1.2f : 1.5f);
        // From half a tile an art pixel (iso), the far blocks cast the terrain's shadows: 64 draws a cascade instead of
        // thousands of sections, for shadow edges a pixel or two coarser. --no-far-shadows compares.
        _world.FarShadows = look.Orthographic && Arg("--no-far-shadows") == null && _renderer.TexelWorld > (_world.FarShadows ? 0.42f : 0.49f);
        _renderer.TimeOfDay = _sim.Tick % Colony.Core.Agents.Needs.Day / (float)Colony.Core.Agents.Needs.Day;
        _world.FogLight(_renderer.Daylight, _renderer.Dusk); // the fog of war's map takes the hour's light
        // Shadows reach as far as the view does (Godot measures from the camera, which ortho puts further back).
        // Iso: the farthest ground in view is ~0.65 x the zoom past the pivot (Godot extends casters towards the sun itself),
        // so camera + 1 x zoom; 2 x drew a much bigger shadow region for nothing. Perspective keeps 3 x.
        _sun.DirectionalShadowMaxDistance = Mathf.Clamp(_rig.CameraBack + _rig.Distance * (look.Orthographic ? 1f : 2f), 100f, 2500f);
        if ((int)look.ShadowMap != _shadowMapApplied)
        {
            _shadowMapApplied = (int)look.ShadowMap;
            RenderingServer.DirectionalShadowAtlasSetSize(_shadowMapApplied, true);
        }
    }

    /// <summary>
    /// Each frame: tells the world view where the camera looks. The ground under the four screen corners (at the pivot's
    /// height) gives how far the view reaches; full sections go as far as that (iso) or as far as an art pixel covers less
    /// than 1.5 tiles (perspective, whose top corners may see to the horizon), far blocks as far as anything shows.
    /// </summary>
    private void UpdateWorldWindow()
    {
        var cam = _rig.Camera;
        if (cam == null) return;
        var size = GetViewport().GetVisibleRect().Size;
        var pivot = _rig.GlobalPosition;
        float reach = 0f;
        // The lowest ground the view may show: the sea (or the cut, if lower). Over a sky island or a hilltop at a low
        // pitch, the land seen past the pivot lies far below it: the far blocks are drawn over the screen's footprint down
        // to there too (a strip along the view), not only round the pivot.
        float low = Mathf.Min(pivot.Y, Mathf.Max(0f, Mathf.Min(_sim.Terrain?.SeaLevel ?? 0, _world.ViewLevel + 1)));
        _footprint.Clear();
        foreach (var corner in Corners(size))
        {
            var from = cam.ProjectRayOrigin(corner);
            var dir = cam.ProjectRayNormal(corner);
            float d = cam.Far;
            if (dir.Y < -1e-4f)
            {
                var hit = from + dir * ((pivot.Y - from.Y) / dir.Y);
                d = Mathf.Min(d, new Vector2(hit.X - pivot.X, hit.Z - pivot.Z).Length());
                _footprint.Add(new Vector2(hit.X, hit.Z));
                float t = Mathf.Min((low - from.Y) / dir.Y, cam.Far);
                var deep = from + dir * t;
                _footprint.Add(new Vector2(deep.X, deep.Z));
            }
            else
            {
                var flat = from + dir * cam.Far;
                _footprint.Add(new Vector2(flat.X, flat.Z));
            }
            reach = Mathf.Max(reach, d);
        }
        bool ortho = _renderer?.Settings.Orthographic ?? cam.Projection == Camera3D.ProjectionType.Orthogonal;
        // Tiles per art pixel at the pivot (without the styled renderer: per screen pixel across the view).
        float texel = _renderer?.TexelWorld ?? 2f * reach / Mathf.Max(1f, size.X);
        float near = ortho ? reach + 64f : 1.5f * _rig.Distance / Mathf.Max(0.01f, texel) + WorldView.FarBlock * 0.71f;
        _world.SetView(new Vector2(pivot.X, pivot.Z), Mathf.Min(near, reach + 64f), reach + WorldView.FarBlock, cam.GlobalPosition, texel, ortho, _rig.Distance, _footprint);
    }

    private readonly System.Collections.Generic.List<Vector2> _footprint = new();
    private readonly Vector2[] _cornerScratch = new Vector2[4];
    private Vector2[] Corners(Vector2 size)
    {
        _cornerScratch[0] = Vector2.Zero; _cornerScratch[1] = new Vector2(size.X, 0);
        _cornerScratch[2] = new Vector2(0, size.Y); _cornerScratch[3] = size;
        return _cornerScratch;
    }
}
