using System;
using System.Collections.Generic;
using System.Linq;
using Colony.Core.Commands;
using Colony.Core.Orders;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// The reading of the dowsing rods (docs/design/world.md, Dowsing): opens when the colony's dowser holds out the rods. Three
/// parts, each scored: the bearing (turn until the rods cross, drawn as a glyph scene), the depth (raise or lower the plumb
/// until it swings widest, a small pixelated 3D scene) and the hum (catch each pulse as it reaches the rods, glyphs again).
/// The score (0..100) goes to the sim as <see cref="ReadDowse"/>: it, with the dowser's skill, sets how sharp the hazes are.
/// Closed before the end, the rods wait (picking the rods tool brings the reading back) until a rough reading is taken anyway.
/// </summary>
public partial class DowseWindow : GlyphWindow
{
    private readonly GameUi _ui;
    private DowseGame _game = null!;
    /// <summary>The dowsing being read (-1: none).</summary>
    public int DowsingId { get; private set; } = -1;

    public DowseWindow(GameUi ui) : base("dowse", "Dowsing rods", "Ψ", "warn", "")
    {
        _ui = ui;
        MinCols = 66;
        MinRows = 28;
        Default = new WindowState { X = 30, Y = 3, W = 68, H = 29 };
    }
    public DowseWindow() : this(null!) { }

    /// <summary>Starts (or carries on) the reading of this dowsing.</summary>
    public void Begin(int id)
    {
        if (DowsingId == id && _game != null) return;
        DowsingId = id;
        _game?.Restart(Find());
    }

    private Dowsing? Find() => DowsingId >= 0 ? _ui.Sim.Dowsings.ById(DowsingId) : null;

    protected override void Build()
    {
        Title = Tools.RodsName;
        _game = new DowseGame(this);
        Content.AddChild(_game);
        _game.Restart(Find());
        var bar = new HBoxContainer();
        bar.AddChild(G.Button(" Put the rods down ", Close,
            "The dowser keeps holding them: pick the rods tool (Shift+N) to read them later. Left too long, a rough reading is taken anyway", "Ghost"));
        bar.AddChild(G.Spacer());
        bar.AddChild(G.Button(" Call it off ", () =>
        {
            if (DowsingId >= 0) _ui.Tool.Issue(new CancelDowse(DowsingId));
            DowsingId = -1;
            Close();
        }, "No reading: the dowser goes back to work", "Ghost"));
        Footer.AddChild(bar);
    }

    public override void Tick()
    {
        if (Find() is not { Stage: DowseStage.Waiting } d)
        {
            if (DowsingId >= 0 && !_game.Finished) Close(); // read, called off, or the dowser left
            return;
        }
        int level = d.Worker >= 0 && _ui.Sim.Colonists.FirstOrDefault(c => c.Id == d.Worker) is { } c
            ? c.SkillLevel(Colony.Core.Agents.SkillBook.Dowsing) : 0;
        _game.Level = level;
    }

    /// <summary>--demo=dowse --dowse-part=N: the reading jumped to its Nth part (1..4), the parts before it played fairly well.</summary>
    internal void DevJump(int part) => _game?.Jump(part);

    /// <summary>The reading done: its score goes in.</summary>
    internal void Read(int score)
    {
        if (DowsingId >= 0) _ui.Tool.Issue(new ReadDowse(DowsingId, score));
        DowsingId = -1;
        Close();
    }

    internal string DowserName()
    {
        var d = Find();
        return d != null && d.Worker >= 0 && _ui.Sim.Colonists.FirstOrDefault(c => c.Id == d.Worker) is { } c ? c.Name : "The dowser";
    }
}

/// <summary>The three parts of a reading, drawn in one glyph grid (the depth part over a small 3D scene).</summary>
public partial class DowseGame : GlyphControl
{
    private const int Cols = 64, Rows = 24;
    private enum Part { Bearing, Depth, Hum, Done }

    private readonly DowseWindow _w;
    private Part _part;
    private bool _between; // a part just ended: its verdict shows until a click
    private string _verdict = "";
    private readonly float[] _scores = new float[3];
    /// <summary>The dowser's Dowsing level (the rods answer it a little more readily).</summary>
    public int Level;
    public bool Finished => _part == Part.Done;

    // The answer the rods feel (from the sim's pull): a bearing (radians, screen: +x east, +y south) and a pitch (-1 below .. 1 above).
    private float _bearing, _pitch;
    private bool _faint; // nothing pulls: the rods wander (the parts still score the playing)

    private Vector2 _mouse;
    private float _aim; // bearing part: where the dowser faces
    private float _gauge; // depth part: the plumb (-1 below .. 1 above)
    private double _t0;

    // The hum: pulses travelling to the rods, when each was caught (or missed).
    private readonly List<(float Due, bool Ore, float Judged)> _pulses = new();
    private const float HumSpeed = 13f, Marker = 9f; // cells a second; the rods' column
    private const int HumPulses = 6;

    // The depth part's scene.
    private SubViewport? _vp;
    private TextureRect? _view;
    private Node3D? _plumb;
    private StandardMaterial3D? _crystal;

    public DowseGame(DowseWindow w)
    {
        _w = w;
        MouseFilter = MouseFilterEnum.Stop;
        MouseDefaultCursorShape = CursorShape.Cross;
    }
    public DowseGame() : this(null!) { }

    public override Vector2 _GetMinimumSize() => new(Cols * Cw, Rows * Ch);

    private static double Now => Time.GetTicksMsec() / 1000.0;
    private float T => (float)(Now - _t0);

    public void Restart(Dowsing? d)
    {
        _part = Part.Bearing;
        _between = false;
        Array.Clear(_scores);
        _t0 = Now;
        int id = d?.Id ?? 1;
        if (d is { } x && (x.PullX != 0 || x.PullY != 0 || x.PullZ != 0))
        {
            _faint = false;
            float len = MathF.Sqrt((float)x.PullX * x.PullX + (float)x.PullY * x.PullY + (float)x.PullZ * x.PullZ);
            _bearing = x.PullX == 0 && x.PullY == 0 ? Hash(id, 3) * MathF.Tau : MathF.Atan2(x.PullY, x.PullX);
            _pitch = Math.Clamp(x.PullZ / len, -1f, 1f);
        }
        else
        {
            _faint = true;
            _bearing = Hash(id, 3) * MathF.Tau;
            _pitch = Hash(id, 5) * 2f - 1f;
        }
        _pulses.Clear();
        float due = 2.2f;
        for (int i = 0; i < HumPulses; i++)
        {
            _pulses.Add((due, Hash(id, 20 + i) < 0.6f, float.NaN));
            due += 0.75f + Hash(id, 40 + i) * 0.8f;
        }
        ShowScene(false);
        QueueRedraw();
    }

    internal void Jump(int part)
    {
        _part = (Part)Math.Clamp(part - 1, 0, 3);
        _between = false;
        for (int i = 0; i < (int)_part; i++) _scores[i] = 0.7f + 0.1f * i;
        _t0 = Now;
        _mouse = new Vector2(Cols * Cw * 0.62f, Rows * Ch * 0.4f);
        ShowScene(_part == Part.Depth);
    }

    private static float Hash(int a, int b) => Colony.Core.Procedural.Noise.Hash(a, b, 77, 9091);

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree()) return;
        if (_part == Part.Depth && !_between) AnimateScene();
        if (_part == Part.Hum && !_between) JudgeMissed();
        QueueRedraw();
    }

    public override void _GuiInput(InputEvent e)
    {
        switch (e)
        {
            case InputEventMouseMotion m:
                _mouse = m.Position;
                break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } b:
                _mouse = b.Position;
                Click();
                AcceptEvent();
                break;
        }
    }

    private void Click()
    {
        if (_between)
        {
            _between = false;
            _part++;
            _t0 = Now;
            ShowScene(_part == Part.Depth);
            return;
        }
        switch (_part)
        {
            case Part.Bearing:
            {
                float err = MathF.Abs(AngleDiff(_aim, _bearing)) * 180f / MathF.PI;
                _scores[0] = Math.Clamp(1f - (err - Level * 0.5f) / 75f, 0f, 1f);
                _verdict = err < 10 ? $"The rods snap shut: {err:0}° off. A true bearing." : err < 30 ? $"The rods dip together: {err:0}° off. Near enough."
                    : $"The rods hang loose: {err:0}° off. The pull lay elsewhere.";
                _between = true;
                break;
            }
            case Part.Depth:
            {
                float off = MathF.Abs(_gauge - _pitch);
                _scores[1] = Math.Clamp(1f - off, 0f, 1f);
                _verdict = off < 0.15f ? "The plumb spins in a wide ring: the depth rings true." : off < 0.4f ? "The plumb swings well: close to the depth."
                    : "The plumb barely stirs: the depth was off.";
                _between = true;
                ShowScene(false);
                break;
            }
            case Part.Hum:
                CatchPulse();
                break;
            case Part.Done:
                _w.Read(Total);
                break;
        }
    }

    private int Total => (int)MathF.Round(100f * (0.4f * _scores[0] + 0.3f * _scores[1] + 0.3f * _scores[2]));

    private static float AngleDiff(float a, float b)
    {
        float d = (a - b) % MathF.Tau;
        if (d > MathF.PI) d -= MathF.Tau;
        if (d < -MathF.PI) d += MathF.Tau;
        return d;
    }

    // ---- Drawing -------------------------------------------------------------------------------------------

    private Rect2 Cell(float c, float r) => new(c * Cw, r * Ch, Cw, Ch);
    private void Put(string g, float c, float r, Color col, bool bold = false) => GlyphDraw.Glyph(this, g, Cell(c, r), col, bold);
    private void Say(string text, float c, float r, Color col, bool bold = false) => GlyphDraw.Text(this, text, new Vector2(c * Cw, r * Ch), (Cols - c) * Cw, col, bold);

    public override void _Draw()
    {
        string[] names = ["I · the bearing", "II · the depth", "III · the hum"];
        for (int i = 0; i < 3; i++)
        {
            var tone = i == (int)_part ? Tok("warn") : i < (int)_part ? Tok("good") : Tok("faint");
            string score = i < (int)_part || i == (int)_part && _between ? $" {(int)MathF.Round(_scores[i] * 100)}" : "";
            Say(names[i] + score, 1 + i * 20, 0, tone, i == (int)_part);
        }
        switch (_part)
        {
            case Part.Bearing: DrawBearing(); break;
            case Part.Depth: DrawDepth(); break;
            case Part.Hum: DrawHum(); break;
            case Part.Done: DrawDone(); break;
        }
        if (_between)
        {
            Say(_verdict, 1, Rows - 2, Tok("text"), true);
            Say("Click to go on", 1, Rows - 1, Tok("dim"));
        }
    }

    /// <summary>The cave floor round the dowser, top-down: a height field lit from the north-west, cel-shaded into sparse glyphs.</summary>
    private void DrawFloor(float cx, float cy, float rx, float ry, int seed)
    {
        for (int r = 2; r < Rows - 3; r++)
            for (int c = 1; c < Cols - 1; c++)
            {
                float dx = (c - cx) / rx, dy = (r - cy) / ry, d = MathF.Sqrt(dx * dx + dy * dy);
                if (d > 1.12f) continue;
                float h = Height(c, r, seed), lit = (h - Height(c + 1, r + 1, seed)) * 3f + 0.5f;
                if (d > 0.94f)
                {
                    // The cave wall: rock faces lit on their far side.
                    string g = lit > 0.6f ? "▲" : lit > 0.4f ? "◢" : "▪";
                    Put(g, c, r, new Color(0.47f, 0.4f, 0.33f).Lerp(new Color(0.75f, 0.66f, 0.52f), Math.Clamp(lit, 0, 1)));
                    continue;
                }
                float n = Height(c * 3, r * 3, seed + 9);
                if (n < 0.55f) continue; // bare floor: most cells empty
                string f = lit > 0.62f ? "·" : lit > 0.45f ? "," : n > 0.86f ? "∘" : "'";
                Put(f, c, r, new Color(0.36f, 0.33f, 0.3f).Lerp(new Color(0.62f, 0.57f, 0.5f), Math.Clamp(lit, 0, 1)));
            }
    }

    private static float Height(int c, int r, int seed)
    {
        float x = c * 0.23f, y = r * 0.37f;
        int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
        float fx = x - ix, fy = y - iy;
        fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
        float H(int a, int b) => Colony.Core.Procedural.Noise.Hash(a, b, seed, 3301);
        return Mathf.Lerp(Mathf.Lerp(H(ix, iy), H(ix + 1, iy), fx), Mathf.Lerp(H(ix, iy + 1), H(ix + 1, iy + 1), fx), fy);
    }

    private static readonly Color Brass = new(0.93f, 0.74f, 0.32f), BrassDark = new(0.62f, 0.45f, 0.2f);

    /// <summary>A rod from a hand outward at an angle (screen radians; cells are twice as tall as wide, so y is halved).</summary>
    private void Rod(float hx, float hy, float angle, float length)
    {
        string g = RodGlyph(angle);
        for (float s = 0.6f; s <= length; s += 0.5f)
        {
            float x = hx + MathF.Cos(angle) * s, y = hy + MathF.Sin(angle) * s * 0.5f;
            Put(g, MathF.Round(x), MathF.Round(y), s > length - 0.6f ? Brass.Lightened(0.3f) : s < 1.5f ? BrassDark : Brass, true);
        }
    }

    private static string RodGlyph(float angle)
    {
        float a = (angle % MathF.PI + MathF.PI) % MathF.PI; // 0..pi
        float deg = a * 180f / MathF.PI;
        return deg < 20 || deg > 160 ? "─" : deg < 70 ? "╲" : deg < 110 ? "│" : "╱";
    }

    private void DrawBearing()
    {
        float cx = Cols / 2f, cy = 12f;
        DrawFloor(cx, cy, 26f, 9.5f, 11);
        if (!_between)
        {
            var m = _mouse / new Vector2(Cw, Ch);
            if (m != Vector2.Zero) _aim = MathF.Atan2((m.Y - cy) * 2f, m.X - cx);
        }
        // The rods spread apart away from the pull and swing shut (crossing) when the dowser faces it.
        float err = MathF.Abs(AngleDiff(_aim, _bearing)) * 180f / MathF.PI;
        float tol = 14f + Level * 0.6f;
        float wobble = MathF.Sin(T * 3.1f) * 3f + (_faint ? MathF.Sin(T * 1.3f) * 9f : 0f);
        float spread = (Math.Clamp((err - tol) / 70f, -0.4f, 1f) * 38f + wobble) * MathF.PI / 180f;
        float side = MathF.PI / 2;
        float lx = cx + MathF.Cos(_aim - side) * 1.6f, ly = cy + MathF.Sin(_aim - side) * 0.8f;
        float rx = cx + MathF.Cos(_aim + side) * 1.6f, ry = cy + MathF.Sin(_aim + side) * 0.8f;
        Rod(lx, ly, _aim - spread, 9f);
        Rod(rx, ry, _aim + spread, 9f);
        // The dowser from above: hood, shoulders, hands on the rods.
        var hood = new Color(0.55f, 0.32f, 0.22f);
        Put("●", cx, cy, hood.Lightened(0.2f), true);
        Put("(", cx - 1, cy, hood);
        Put(")", cx + 1, cy, hood);
        Put("•", MathF.Round(lx), MathF.Round(ly), new Color(0.86f, 0.68f, 0.55f));
        Put("•", MathF.Round(rx), MathF.Round(ry), new Color(0.86f, 0.68f, 0.55f));
        if (!_between)
        {
            Say(_faint ? "The rods hardly stir here: turn slowly, feel for any pull." : "Turn with the mouse: the rods cross where the pull is strongest.", 1, 1, Tok("dim"));
            Say("Click to mark the bearing", 1, Rows - 2, Tok("warn"));
        }
    }

    // ---- The depth: a pixelated 3D scene ------------------------------------------------------------------

    private void ShowScene(bool on)
    {
        if (on && _vp == null) BuildScene();
        if (_vp != null) _vp.RenderTargetUpdateMode = on ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;
        if (_view != null) _view.Visible = on;
    }

    private void BuildScene()
    {
        _vp = new SubViewport
        {
            Size = new Vector2I(168, 104), OwnWorld3D = true, TransparentBg = false, Msaa3D = Viewport.Msaa.Disabled,
            ScreenSpaceAA = Viewport.ScreenSpaceAAEnum.Disabled, GuiDisableInput = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
        };
        AddChild(_vp);
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.07f, 0.06f, 0.07f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.32f, 0.3f, 0.34f), AmbientLightEnergy = 1f,
        };
        _vp.AddChild(new WorldEnvironment { Environment = env });
        _vp.AddChild(new Camera3D { Position = new Vector3(0, 0.2f, 5.2f), Fov = 40, Current = true });
        _vp.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-35, -40, 0), LightEnergy = 1.3f });
        var lamp = new OmniLight3D { Position = new Vector3(0.4f, 0.3f, 1.6f), LightColor = new Color(1f, 0.78f, 0.45f), LightEnergy = 1.6f, OmniRange = 5 };
        _vp.AddChild(lamp);
        // The cave: a back wall of rough blocks, a floor, rock lumps to either side.
        var rock = new StandardMaterial3D { AlbedoColor = new Color(0.42f, 0.37f, 0.33f), Roughness = 1 };
        var dark = new StandardMaterial3D { AlbedoColor = new Color(0.27f, 0.24f, 0.23f), Roughness = 1 };
        void Block(Vector3 at, Vector3 size, Material m, float turn = 0)
        {
            var b = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, Position = at, MaterialOverride = m };
            b.RotationDegrees = new Vector3(turn * 0.4f, turn, turn * 0.6f);
            _vp!.AddChild(b);
        }
        Block(new Vector3(0, -1.55f, 0), new Vector3(6, 0.4f, 3), dark);
        for (int i = 0; i < 9; i++)
            Block(new Vector3(-3.2f + i * 0.8f, -0.4f + Hash(i, 61) * 2.4f, -1.2f - Hash(i, 62) * 0.5f), new Vector3(0.9f, 1.4f + Hash(i, 63), 0.6f), i % 2 == 0 ? rock : dark, Hash(i, 64) * 30 - 15);
        Block(new Vector3(-1.9f, -1.1f, 0.2f), new Vector3(0.7f, 0.6f, 0.6f), rock, 18);
        Block(new Vector3(2.0f, -1.15f, 0.4f), new Vector3(0.6f, 0.5f, 0.5f), rock, -22);
        // A glint of ore in the far wall, and the rods held out over the floor with the plumb hanging from where they cross.
        var ore = new StandardMaterial3D { AlbedoColor = new Color(0.9f, 0.75f, 0.3f), EmissionEnabled = true, Emission = new Color(0.9f, 0.7f, 0.2f), EmissionEnergyMultiplier = 0.6f };
        Block(new Vector3(1.1f, 0.9f, -0.85f), new Vector3(0.25f, 0.18f, 0.1f), ore, 25);
        var brass = new StandardMaterial3D { AlbedoColor = Brass, Metallic = 0.6f, Roughness = 0.4f };
        foreach (float s in new[] { -1f, 1f })
        {
            var rod = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.03f, BottomRadius = 0.03f, Height = 1.6f }, MaterialOverride = brass };
            rod.Position = new Vector3(s * 0.45f, 1.05f, 0.4f);
            rod.RotationDegrees = new Vector3(0, 0, s * 62f);
            _vp.AddChild(rod);
        }
        _plumb = new Node3D { Position = new Vector3(0, 1.3f, 0.4f) };
        _vp.AddChild(_plumb);
        var chain = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.012f, BottomRadius = 0.012f, Height = 1.5f }, MaterialOverride = brass, Position = new Vector3(0, -0.75f, 0) };
        _plumb.AddChild(chain);
        _crystal = new StandardMaterial3D { AlbedoColor = new Color(0.95f, 0.85f, 0.45f), EmissionEnabled = true, Emission = new Color(1f, 0.8f, 0.3f), EmissionEnergyMultiplier = 0.3f, Roughness = 0.2f };
        var bob = new MeshInstance3D { Mesh = new PrismMesh { Size = new Vector3(0.22f, 0.36f, 0.22f) }, MaterialOverride = _crystal, Position = new Vector3(0, -1.6f, 0), RotationDegrees = new Vector3(180, 0, 0) };
        _plumb.AddChild(bob);
        _view = new TextureRect
        {
            Texture = _vp.GetTexture(), TextureFilter = TextureFilterEnum.Nearest, StretchMode = TextureRect.StretchModeEnum.Scale,
            Position = new Vector2(1 * Cw, 2 * Ch), Size = new Vector2(42 * Cw, 19 * Ch), MouseFilter = MouseFilterEnum.Ignore,
        };
        AddChild(_view);
    }

    private float Closeness => Math.Clamp(1f - MathF.Abs(_gauge - _pitch) / 1.1f, 0f, 1f);

    private void AnimateScene()
    {
        if (_plumb == null || _crystal == null) return;
        if (_view != null) { _view.Position = new Vector2(1 * Cw, 2 * Ch); _view.Size = new Vector2(42 * Cw, 19 * Ch); }
        float m = _mouse.Y / Ch; // rows 3..20 run from above (top) to below
        if (_mouse != Vector2.Zero) _gauge = Math.Clamp(1f - (m - 3f) / 17f * 2f, -1f, 1f);
        float near = Closeness, amp = 4f + 34f * near * near + (_faint ? 6f * MathF.Sin(T * 0.7f) : 0f);
        float t = T;
        // Near the depth it swings wide and starts to circle.
        _plumb.RotationDegrees = new Vector3(MathF.Cos(t * 2.6f) * amp * near * 0.8f, 0, MathF.Sin(t * 2.6f) * amp);
        _crystal.EmissionEnergyMultiplier = 0.2f + 2.6f * near * near;
    }

    private void DrawDepth()
    {
        if (!_between)
        {
            Say(_faint ? "Little pulls here: watch the plumb closely." : "Mouse up and down: where the plumb swings widest is the depth.", 1, 1, Tok("dim"));
            Say("Click to mark the depth", 1, Rows - 2, Tok("warn"));
        }
        // The gauge beside the scene: above, level, below; the plumb's mark.
        float gx = 47;
        Say("above", gx + 2, 2.5f, Tok("dim"));
        Say("level", gx + 2, 11.5f, Tok("dim"));
        Say("below", gx + 2, 20.5f, Tok("dim"));
        for (int r = 3; r <= 20; r++) Put(r == 12 ? "┼" : "│", gx, r, Tok("faint"));
        float mark = 3f + (1f - _gauge) / 2f * 17f;
        Put("◄", gx + 1, MathF.Round(mark), Brass, true);
        Put("─", gx - 1, MathF.Round(mark), Brass, true);
        if (_part == Part.Depth && !_between)
        {
            // How hard the plumb pulls, as the rods feel it: a bar of eighths.
            float near = Closeness;
            const string lefts = "▏▎▍▌▋▊▉█";
            const int cells = 8;
            float fill = near * cells;
            Say("pull", gx + 2, 15, Tok("dim"));
            for (int i = 0; i < cells; i++)
            {
                float f = Math.Clamp(fill - i, 0, 1);
                if (f <= 0) break;
                Put(lefts[Math.Clamp((int)(f * 8) - 1, 0, 7)].ToString(), gx + 2 + i, 16, Brass);
            }
        }
    }

    // ---- The hum ------------------------------------------------------------------------------------------

    private float PulseX(float due) => Marker + (due - T) * HumSpeed;

    private void CatchPulse()
    {
        int best = -1;
        float bestD = 99;
        for (int i = 0; i < _pulses.Count; i++)
        {
            if (!float.IsNaN(_pulses[i].Judged)) continue;
            float d = MathF.Abs(PulseX(_pulses[i].Due) - Marker);
            if (d < bestD) { bestD = d; best = i; }
        }
        if (best < 0 || bestD > 6f) return; // nothing near the rods: a stray click costs nothing
        var p = _pulses[best];
        _pulses[best] = (p.Due, p.Ore, Math.Clamp(1f - bestD / 4f, 0f, 1f));
        EndHumIfDone();
    }

    private void JudgeMissed()
    {
        for (int i = 0; i < _pulses.Count; i++)
        {
            var p = _pulses[i];
            if (float.IsNaN(p.Judged) && PulseX(p.Due) < Marker - 5f) _pulses[i] = (p.Due, p.Ore, 0f);
        }
        EndHumIfDone();
    }

    private void EndHumIfDone()
    {
        if (_between || _pulses.Any(p => float.IsNaN(p.Judged))) return;
        _scores[2] = _pulses.Average(p => p.Judged);
        int caught = _pulses.Count(p => p.Judged > 0.5f);
        _verdict = caught == HumPulses ? "Every pulse caught as it reached the rods." : $"{caught} of {HumPulses} pulses caught cleanly.";
        _between = true;
    }

    private void DrawHum()
    {
        if (!_between)
        {
            Say("The rods hum as the pull comes and goes.", 1, 1, Tok("dim"));
            Say("Click as each pulse reaches the rods · yellow: ore, blue: hollows", 1, 2, Tok("faint"));
        }
        const int top = 6, rows = 9, left = 2, width = Cols - 4;
        float mid = top + rows / 2f;
        var ore = new Color(1f, 0.82f, 0.3f);
        var cave = new Color(0.45f, 0.75f, 1f);
        // The wave: each column's height from the pulses near it, drawn in eighth blocks above and below the line.
        for (int c = 0; c < width; c++)
        {
            float x = left + c, h = 0;
            Color col = Tok("faint");
            foreach (var p in _pulses)
            {
                if (!float.IsNaN(p.Judged)) continue;
                float d = x - PulseX(p.Due), g = MathF.Exp(-d * d / 3.2f);
                if (g > h) { h = g; col = p.Ore ? ore : cave; }
            }
            float ripple = 0.06f + 0.04f * MathF.Sin(x * 0.9f + T * 5f);
            h = MathF.Max(h, ripple);
            float cells = h * rows / 2f;
            for (int k = 0; k < (int)MathF.Ceiling(cells); k++)
            {
                float f = Math.Clamp(cells - k, 0, 1);
                string g = f >= 1 ? "█" : GlyphDraw.Eighths[Math.Clamp((int)(f * 8), 0, 7)].ToString();
                var tint = h > 0.15f ? col : Tok("faint");
                Put(g, x, mid - 1 - k, tint);
                Put(f >= 1 ? "█" : "▀", x, mid + k, tint with { A = 0.55f });
            }
        }
        // The rods' column.
        for (int r = top - 1; r <= top + rows; r++) Put(r == top - 1 ? "▼" : r == top + rows ? "▲" : "┊", Marker, r, Brass, r == top - 1 || r == top + rows);
        // Caught and missed so far.
        int shown = 0;
        foreach (var p in _pulses)
        {
            if (float.IsNaN(p.Judged)) continue;
            Put(p.Judged > 0.75f ? "◆" : p.Judged > 0.3f ? "◇" : "×", 2 + shown * 2, top + rows + 3, p.Judged > 0.3f ? (p.Ore ? ore : cave) : Tok("bad"), true);
            shown++;
        }
    }

    private void DrawDone()
    {
        float cx = Cols / 2f;
        DrawFloor(cx, 12f, 26f, 9.5f, 12);
        int total = Total;
        string sharp = total >= 75 ? "a sharp reading" : total >= 45 ? "a fair reading" : "a hazy reading";
        Say($"{_w.DowserName()} lowers the rods: {sharp} ({total}).", 2, 3, Tok("text"), true);
        Say($"bearing {(int)MathF.Round(_scores[0] * 100)} · depth {(int)MathF.Round(_scores[1] * 100)} · hum {(int)MathF.Round(_scores[2] * 100)}", 2, 5, Tok("dim"));
        Say("The haze will show round the spot: yellow for ore, blue for caves nobody has seen.", 2, 7, Tok("dim"));
        Say("Click to read the rods", 2, Rows - 2, Tok("warn"), true);
    }

}
