using Godot;
using Colony.Core;
using Colony.Core.World;
using DwarfRender;

namespace ColonyGame;

/// <summary>
/// The fog of war (docs/design/world.md): land the viewing colony has not explored is drawn as a board of giant symbols
/// (<see cref="FogOfWar"/>). Cells newly explored redraw (their chunk columns and the ones round them); the hint texture
/// the shaders read (what the ground is just past the edge) is repainted at most a few times a second.
/// </summary>
public partial class WorldView
{
    private FogOfWar? _fog;
    private int _fogFaction = -1;
    private bool _fogWanted;
    private Image? _fogImage;
    private ImageTexture? _fogTexture;
    private byte[] _fogCodes = [];
    private bool _fogPaint;
    private double _fogPaintedAt = -1;
    private readonly System.Collections.Generic.HashSet<int> _fogExplored = new();
    private bool _fogHooked;
    private ImageTexture? _chartTexture;
    private int _chartStep;
    private bool _chartRead;

    /// <summary>Glyph size (tiles per giant symbol): about what one art pixel covers at the furthest zoom, a power of two.</summary>
    public static float FogGlyph(int worldSpan)
    {
        float far = Mathf.Max(900f, worldSpan * 0.72f + 64f); // CameraRig.MaxDistance
        float tiles = far * 0.00364f;                          // an art pixel's width there (measured)
        return Mathf.Clamp(Mathf.Pow(2f, Mathf.Round(Mathf.Log(tiles) / Mathf.Log(2f))), FogOfWar.Block, 64f);
    }

    /// <summary>Shows the fog of war of a colony (or none: <paramref name="on"/> false). A colony that keeps no record yet
    /// (not landed) gets its fog when it starts one.</summary>
    public void SetFog(int faction, bool on)
    {
        if (!_fogHooked)
        {
            _fogHooked = true;
            _sim.Exploration.Explored += OnExplored;
            _sim.Exploration.Began += OnExplorationBegan;
        }
        _fogWanted = on;
        _fogFaction = faction;
        var fog = on && _sim.Exploration.Tracks(faction) ? new FogOfWar(_sim, faction) : null;
        bool had = World.Fog != null;
        _fog = fog;
        World.Fog = fog;
        _fogExplored.Clear();
        if (fog != null) { PaintFog(); ApplyFogUniforms(_terrainMaterial); ApplyFogUniforms(_capMaterial); }
        if (had || fog != null) RedrawEverything();
    }

    private void OnExplorationBegan(int faction)
    {
        if (_fogWanted && faction == _fogFaction && _fog == null) SetFog(faction, true);
    }

    private void OnExplored(int faction, int cx, int cy)
    {
        if (_fog == null || faction != _fogFaction) return;
        _fogExplored.Add(cy * _sim.Exploration.CellsX + cx);
        _fogPaint = true;
    }

    /// <summary>Each frame: newly explored cells redraw; the hint texture repaints (at most 4 times a second).</summary>
    private void UpdateFog()
    {
        if (_fog == null) return;
        if (_fogExplored.Count > 0)
        {
            int cellsX = _sim.Exploration.CellsX, ccx = World.ChunksX, ccy = World.ChunksY, ccz = World.ChunksZ;
            var chunks = new System.Collections.Generic.HashSet<int>();
            foreach (int cell in _fogExplored)
            {
                int cx = cell % cellsX, cy = cell / cellsX;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int kx = cx + dx, ky = cy + dy; // a cell is a chunk column (Exploration.Shift == Chunk.Shift)
                    if ((uint)kx >= (uint)ccx || (uint)ky >= (uint)ccy) continue;
                    for (int kz = 0; kz < ccz; kz++) chunks.Add(World.ChunkIndex(kx, ky, kz));
                }
            }
            _fogExplored.Clear();
            Redraw(chunks);
        }
        if (_fogPaint && _now - _fogPaintedAt >= 0.25)
        {
            _fogPaint = false;
            _fogPaintedAt = _now;
            PaintFog();
        }
    }

    private void PaintFog()
    {
        if (_fog == null) return;
        int n = _fog.BlocksX * _fog.BlocksY;
        if (_fogCodes.Length != n) _fogCodes = new byte[n];
        _fog.Paint(_fogCodes);
        if (_fogImage == null || _fogImage.GetWidth() != _fog.BlocksX || _fogImage.GetHeight() != _fog.BlocksY)
        {
            _fogImage = Image.CreateFromData(_fog.BlocksX, _fog.BlocksY, false, Image.Format.R8, _fogCodes);
            _fogTexture = ImageTexture.CreateFromImage(_fogImage);
        }
        else
        {
            _fogImage.SetData(_fog.BlocksX, _fog.BlocksY, false, Image.Format.R8, _fogCodes);
            _fogTexture!.Update(_fogImage);
        }
    }

    private void ApplyFogUniforms(ShaderMaterial? m)
    {
        if (m == null || _fog == null) return;
        m.SetShaderParameter("fog_tex", _fogTexture);
        m.SetShaderParameter("fog_glyphs", GlyphAtlas.Texture);
        m.SetShaderParameter("fog_blocks", new Vector2(_fog.BlocksX, _fog.BlocksY));
        m.SetShaderParameter("fog_glyph", FogGlyph(Mathf.Max(World.Width, World.Depth)));
        m.SetShaderParameter("fog_group", (float)GameLooks.Fog);
        ChartTexture();
        m.SetShaderParameter("fog_chart", _chartTexture);
        m.SetShaderParameter("fog_chart_step", _chartTexture != null ? (float)_chartStep : 0f);
        _fogLight = new Vector2(-1, -1); // the hour's light set again next frame
    }

    /// <summary>
    /// Whether a section holds part of the fog's board: its top or the steps between its cells (the board's top within
    /// the section's levels, in a fogged column of it or the cells round it). Such a section is meshed even with nothing
    /// solid in it (a lake's water over a low bed) or buried in rock (under a mountain the board cuts off).
    /// </summary>
    private bool FogBoardIn(Section s)
    {
        if (World.FogShown is not { } fog) return false;
        int lo = int.MaxValue, hi = int.MinValue, cell = FogOfWar.Cell;
        for (int y = s.Y0 - cell; y < s.Y0 + s.SY + cell; y += cell)
        for (int x = s.X0 - cell; x < s.X0 + s.SX + cell; x += cell)
        {
            if ((uint)x >= (uint)World.Width || (uint)y >= (uint)World.Depth || !fog.Hides(x, y)) continue;
            int top = fog.BoardTop(x, y);
            lo = System.Math.Min(lo, top);
            hi = System.Math.Max(hi, top);
        }
        return hi >= 0 && s.Z0 <= hi + 1 && s.Z0 + s.SZ - 1 >= lo;
    }

    /// <summary>The land's shape under the whole fog (coasts, sea, rivers, lakes: <see cref="FogOfWar.Chart"/>), read once:
    /// the loading screen showed it already. With mipmaps, for the ripples off the coast.</summary>
    private void ChartTexture()
    {
        if (_chartRead) return;
        _chartRead = true;
        if (FogOfWar.Chart(_sim.Terrain) is not { } chart) return;
        var image = Image.CreateFromData(chart.Width, chart.Height, false, Image.Format.Rg8, chart.Data);
        image.GenerateMipmaps();
        _chartTexture = ImageTexture.CreateFromImage(image);
        _chartStep = chart.Step;
    }

    private Vector2 _fogLight = new(-1, -1);

    /// <summary>The hour's light on the fog's map (the renderer's sun: 0 night .. 1 day, and how low it is).</summary>
    public void FogLight(float day, float dusk)
    {
        var light = new Vector2(day, dusk);
        if (_fog == null || light.DistanceSquaredTo(_fogLight) < 1e-5f) return;
        _fogLight = light;
        foreach (var m in new[] { _terrainMaterial, _capMaterial })
        {
            if (m == null) continue;
            m.SetShaderParameter("fog_day", day);
            m.SetShaderParameter("fog_dusk", dusk);
        }
    }

    /// <summary>Every section, far block and the cut surface rebuild (the fog came, went or changed hands).</summary>
    private void RedrawEverything()
    {
        foreach (var s in _live.Values) { s.BuiltVersions = []; Enqueue(s); }
        foreach (var b in _far.Values) b.Dirty = true;
        if (_capLevel >= 0) RebuildCapFull();
    }

    private void UnhookFog()
    {
        if (!_fogHooked) return;
        _fogHooked = false;
        _sim.Exploration.Explored -= OnExplored;
        _sim.Exploration.Began -= OnExplorationBegan;
        World.Fog = null;
    }
}
