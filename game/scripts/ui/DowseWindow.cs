using System;
using System.Collections.Generic;
using System.Linq;
using Colony.Core.Agents;
using Colony.Core.Commands;
using Colony.Core.Orders;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// The reading of the dowsing rods (docs/design/world.md, Dowsing): opens when the colony's dowser holds out the rods. Three
/// parts, each scored: the bearing (turn until the rods cross), the depth (raise or lower the listening line
/// until the plumb swings widest) and the hum (catch each pulse as it reaches the rods), drawn as flat illustrations.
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
    internal void DevJump(int part, float freeze = -1) => _game?.Jump(part, freeze);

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

    /// <summary>The colonist reading the rods (drawn in the game as themself), if known.</summary>
    internal Colonist? Dowser()
    {
        var d = Find();
        return d != null && d.Worker >= 0 ? _ui.Sim.Colonists.FirstOrDefault(c => c.Id == d.Worker) : null;
    }
}

/// <summary>
/// The three parts of a reading, drawn as clean flat illustrations (antialiased shapes in a few tones, outlined in ink)
/// with the words in glyphs: the bearing is a cave floor seen from above with a compass ring round the dowser and two
/// brass rods; the depth is a cut through the rock's layers, the dowser in its gallery with a plumb swinging under the
/// crossed rods; the hum is a waveform lane the pulses ring along toward the rods' mark. The rock carries a grain of
/// characters (<see cref="Grain"/>) and the dowser is the colonist themself in characters (<see cref="FigureArt"/>).
/// </summary>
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
    private bool _hollows = true; // the rods feel hollows (attuned rods and better: plain rods hum only for ore)

    private Vector2 _mouse;
    private float _aim; // bearing part: where the dowser faces
    private float _gauge; // depth part: where the dowser listens (-1 below .. 1 above)
    private double _t0;

    // The hum: pulses travelling to the rods, when each was caught (or missed); words that float up from the mark.
    private readonly List<(float Due, bool Ore, float Judged)> _pulses = new();
    private readonly List<(float At, string Text, Color Colour)> _pops = new();
    private const float HumSpeed = 13f, Marker = 9f; // cells a second; the rods' column
    private const int HumPulses = 6;

    public DowseGame(DowseWindow w)
    {
        _w = w;
        MouseFilter = MouseFilterEnum.Stop;
        MouseDefaultCursorShape = CursorShape.Cross;
    }
    public DowseGame() : this(null!) { }

    public override Vector2 _GetMinimumSize() => new(Cols * Cw, Rows * Ch);

    private static double Now => Time.GetTicksMsec() / 1000.0;
    private float T => _frozen >= 0 ? _frozen : (float)(Now - _t0);
    private float _frozen = -1; // --dowse-freeze: the part's clock held still (for screenshots)

    public void Restart(Dowsing? d)
    {
        _frozen = -1;
        _part = Part.Bearing;
        _between = false;
        Array.Clear(_scores);
        _t0 = Now;
        int id = d?.Id ?? 1;
        _hollows = d?.FeelsHollows ?? true;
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
        _pops.Clear();
        float due = 2.2f;
        for (int i = 0; i < HumPulses; i++)
        {
            _pulses.Add((due, !_hollows || Hash(id, 20 + i) < 0.6f, float.NaN));
            due += 0.75f + Hash(id, 40 + i) * 0.8f;
        }
        QueueRedraw();
    }

    internal void Jump(int part, float freeze = -1)
    {
        _frozen = freeze;
        _part = (Part)Math.Clamp(part - 1, 0, 3);
        _between = false;
        for (int i = 0; i < (int)_part; i++) _scores[i] = 0.7f + 0.1f * i;
        _t0 = Now;
        _mouse = new Vector2(Cols * Cw * 0.62f, Rows * Ch * 0.4f);
    }

    private static float Hash(int a, int b) => Colony.Core.Procedural.Noise.Hash(a, b, 77, 9091);

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree()) return;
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

    // ---- Drawing: shapes and words -------------------------------------------------------------------------

    private static readonly Color Ink = new(0.05f, 0.045f, 0.055f), Brass = new(0.95f, 0.76f, 0.34f), BrassDark = new(0.58f, 0.42f, 0.18f),
        Ore = new(1f, 0.82f, 0.3f), Cave = new(0.45f, 0.75f, 1f), Night = new(0.075f, 0.07f, 0.085f),
        RockA = new(0.36f, 0.31f, 0.27f), RockB = new(0.30f, 0.26f, 0.235f), RockC = new(0.41f, 0.355f, 0.30f), RockD = new(0.265f, 0.235f, 0.22f),
        Cloak = new(0.56f, 0.30f, 0.20f), Skin = new(0.87f, 0.69f, 0.55f);

    private Vector2 Px(float c, float r) => new(c * Cw, r * Ch);
    private void Say(string text, float c, float r, Color col, bool bold = false) => GlyphDraw.Text(this, text, Px(c, r), (Cols - c) * Cw, col, bold);
    private void SayAt(string text, Vector2 at, Color col, bool bold = false) => GlyphDraw.Text(this, text, at - new Vector2(GlyphDraw.TextWidth(text, bold) / 2, Ch / 2), 999, col, bold);

    /// <summary>The stage the parts are drawn on: under the part names and hint, above the verdict.</summary>
    private Rect2 Stage => new(Px(1, 2.7f), Px(Cols - 2, Rows - 5.6f));

    private void Poly(Vector2[] pts, Color fill, Color? line = null, float width = 1.6f)
    {
        DrawColoredPolygon(pts, fill);
        if (line is { } l)
        {
            var closed = new Vector2[pts.Length + 1];
            pts.CopyTo(closed, 0);
            closed[^1] = pts[0];
            DrawPolyline(closed, l, width, true);
        }
    }

    private static Vector2[] EllipsePts(Vector2 c, float rx, float ry, int n = 28)
    {
        var p = new Vector2[n];
        for (int i = 0; i < n; i++) { float a = i * MathF.Tau / n; p[i] = c + new Vector2(MathF.Cos(a) * rx, MathF.Sin(a) * ry); }
        return p;
    }

    /// <summary>A rough round outline: radius r give or take jag, the same each frame for a seed.</summary>
    private static Vector2[] Blob(Vector2 c, float r, float jag, int seed, int n = 40, float squash = 1f)
    {
        var p = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            float a = i * MathF.Tau / n;
            float k = 1f + jag * (0.6f * MathF.Sin(a * 3 + seed) + 0.4f * MathF.Sin(a * 7 + seed * 1.7f) + 0.5f * (Hash(seed, i) - 0.5f));
            p[i] = c + new Vector2(MathF.Cos(a), MathF.Sin(a) * squash) * r * k;
        }
        return p;
    }

    /// <summary>A stick of some width with round ends, outlined in ink.</summary>
    private void Stick(Vector2 a, Vector2 b, float w, Color col)
    {
        DrawLine(a, b, Ink, w + 3f, true);
        DrawCircle(a, (w + 3f) / 2, Ink);
        DrawCircle(b, (w + 3f) / 2, Ink);
        DrawLine(a, b, col, w, true);
        DrawCircle(a, w / 2, col);
        DrawCircle(b, w / 2, col);
    }

    /// <summary>
    /// The signature texture (the map's ASCII look): a height field over the area drawn in characters, lit from the top left.
    /// Slopes facing the light get bright strokes, those turned away dark ones, the flats are left bare, so the rock reads as
    /// carved grain under the shapes rather than a fill. <paramref name="toneAt"/> gives the ground's colour at a cell's
    /// middle, or null to skip it.
    /// </summary>
    private void Grain(Rect2 area, Func<Vector2, Color?> toneAt, int seed, float scale = 0.14f)
    {
        var font = GlyphTheme.Regular;
        int size = GlyphTheme.FontSize;
        float rise = (Ch - font.GetHeight(size)) / 2f + font.GetAscent(size);
        float H(float x, float y) => Colony.Core.Procedural.Noise.Fbm2D(x * scale, y * scale * 2f, seed, 3);
        int c0 = (int)MathF.Ceiling(area.Position.X / Cw), c1 = (int)MathF.Floor(area.End.X / Cw) - 1;
        int r0 = (int)MathF.Ceiling(area.Position.Y / Ch), r1 = (int)MathF.Floor(area.End.Y / Ch) - 1;
        for (int r = r0; r <= r1; r++)
        for (int q = c0; q <= c1; q++)
        {
            if (toneAt(new Vector2((q + 0.5f) * Cw, (r + 0.5f) * Ch)) is not { } tone) continue;
            float h = H(q, r);
            float lit = (H(q - 0.6f, r - 0.6f) - H(q + 0.6f, r + 0.6f)) * 7f; // up the slope toward the light
            float jitter = Hash(q * 131 + r, seed) - 0.5f;
            float v = lit + jitter * 0.25f;
            if (MathF.Abs(v) < 0.24f) continue; // the flats: bare
            string ramp = v > 0 ? "'.:;" : ".,:;";
            int k = Math.Clamp((int)((MathF.Abs(v) - 0.24f) * 5f + h), 0, ramp.Length - 1);
            var col = v > 0 ? tone.Lightened(0.16f + 0.05f * k) : tone.Darkened(0.32f + 0.05f * k);
            DrawString(font, new Vector2(q * Cw, MathF.Round(r * Ch + rise)), ramp[k].ToString(), HorizontalAlignment.Center, Cw, size, col with { A = 0.6f });
        }
    }

    /// <summary>A loose stone: a small rough lump, a lit side to the north-west.</summary>
    private void Pebble(Vector2 c, float r, int seed, Color tone)
    {
        var pts = Blob(c, r, 0.35f, seed, 9, 0.8f);
        Poly(pts, tone.Darkened(0.25f), Ink with { A = 0.6f }, 1.2f);
        Poly(Blob(c - new Vector2(r * 0.2f, r * 0.22f), r * 0.55f, 0.3f, seed + 1, 7, 0.7f), tone.Lightened(0.12f));
    }

    public override void _Draw()
    {
        DrawTabs();
        switch (_part)
        {
            case Part.Bearing: DrawBearing(); break;
            case Part.Depth: DrawDepth(); break;
            case Part.Hum: DrawHum(); break;
            case Part.Done: DrawDone(); break;
        }
        if (_between)
        {
            var box = new Rect2(Px(1, Rows - 2.6f), Px(Cols - 2, 2.4f));
            GlyphDraw.Round(this, box, Night with { A = 0.92f }, 6);
            DrawRect(box, Brass with { A = 0.45f }, false, 1.2f);
            Say(_verdict, 2, Rows - 2.35f, Tok("text"), true);
            Say("Click to go on", 2, Rows - 1.35f, Tok("dim"));
        }
    }

    /// <summary>The three parts as pills along the top: the one being read bright, those done with their scores.</summary>
    private void DrawTabs()
    {
        string[] names = ["I  the bearing", "II  the depth", "III  the hum"];
        float x = 1;
        for (int i = 0; i < 3; i++)
        {
            bool now = i == (int)_part, done = i < (int)_part || now && _between;
            string label = names[i] + (done ? $"  {(int)MathF.Round(_scores[i] * 100)}" : "");
            float w = label.Length + 2;
            var tone = now ? Brass : done ? Tok("good") : Tok("faint");
            GlyphDraw.Round(this, new Rect2(Px(x, 0.12f), Px(w, 0.8f)), tone with { A = now ? 0.2f : 0.1f }, Ch * 0.4f);
            Say(label, x + 1, 0, tone, now);
            x += w + 1;
        }
    }

    // ---- I. The bearing: the cave floor from above --------------------------------------------------------

    private void DrawBearing()
    {
        var s = Stage;
        var c = s.GetCenter();
        float R = MathF.Min(s.Size.X, s.Size.Y) * 0.47f;
        GlyphDraw.Round(this, s, Night, 8);
        // The cave: a rough wall round a floor, a few loose stones on it.
        Poly(Blob(c, R * 1.02f, 0.07f, 11, 48, 0.94f), RockC, Ink, 2f);
        Poly(Blob(c, R * 0.9f, 0.05f, 12, 48, 0.94f), RockD, Ink with { A = 0.7f }, 1.5f);
        Grain(s, p =>
        {
            var d = (p - c) / new Vector2(R, R * 0.94f);
            float e = d.Length();
            return e < 0.86f ? RockD : e > 0.93f && e < 0.99f ? RockC : null;
        }, 31);
        for (int i = 0; i < 16; i++)
        {
            float a = Hash(i, 101) * MathF.Tau, d = (0.35f + Hash(i, 102) * 0.5f) * R;
            Pebble(c + new Vector2(MathF.Cos(a), MathF.Sin(a) * 0.94f) * d, R * (0.025f + Hash(i, 103) * 0.03f), i * 7 + 3, RockA);
        }
        // The compass ring: a tick every 10°, longer every 30°, the four winds named.
        float ring = R * 0.74f;
        DrawArc(c, ring, 0, MathF.Tau, 96, Tok("faint") with { A = 0.5f }, 1.2f, true);
        for (int deg = 0; deg < 360; deg += 10)
        {
            float a = deg * MathF.PI / 180f, len = deg % 90 == 0 ? 12 : deg % 30 == 0 ? 8 : 4;
            var dir = new Vector2(MathF.Cos(a), MathF.Sin(a));
            DrawLine(c + dir * ring, c + dir * (ring - len), Tok("faint") with { A = deg % 30 == 0 ? 0.8f : 0.45f }, deg % 90 == 0 ? 2f : 1.2f, true);
        }
        SayAt("N", c + new Vector2(0, -ring + 24), Tok("dim"), true);
        SayAt("S", c + new Vector2(0, ring - 24), Tok("dim"), true);
        SayAt("E", c + new Vector2(ring - 22, 0), Tok("dim"), true);
        SayAt("W", c + new Vector2(-ring + 22, 0), Tok("dim"), true);

        if (!_between && _mouse != Vector2.Zero) _aim = MathF.Atan2(_mouse.Y - c.Y, _mouse.X - c.X);
        // The rods spread apart away from the pull and swing shut (crossing) when the dowser faces it.
        float err = MathF.Abs(AngleDiff(_aim, _bearing)) * 180f / MathF.PI;
        float tol = 14f + Level * 0.6f;
        float wobble = MathF.Sin(T * 3.1f) * 3f + (_faint ? MathF.Sin(T * 1.3f) * 9f : 0f);
        float spread = (Math.Clamp((err - tol) / 70f, -0.4f, 1f) * 38f + wobble) * MathF.PI / 180f;
        // Where the dowser faces: a faint wedge on the floor.
        var fan = new List<Vector2> { c };
        for (int i = 0; i <= 12; i++) { float a = _aim - 0.26f + i * 0.52f / 12; fan.Add(c + new Vector2(MathF.Cos(a), MathF.Sin(a)) * ring * 0.96f); }
        DrawColoredPolygon(fan.ToArray(), Brass with { A = 0.08f });

        var fwd = new Vector2(MathF.Cos(_aim), MathF.Sin(_aim));
        var side = new Vector2(-fwd.Y, fwd.X);
        float body = R * 0.1f;
        float rodLen = R * 0.6f;
        Vector2 handL, handR;
        // The dowser from above: the colonist themself, drawn in characters (FigureArt), turned the way they face; until
        // that is painted (a few frames), a plain figure.
        const int Turns = 24;
        int step = (int)MathF.Round(_aim / MathF.Tau * Turns);
        var who = _w?.Dowser();
        if (who != null && FigureArt.Of(who, FigureArt.View.Above, this, step, Turns) is { } fig && ColonistView.Current is { } cv)
        {
            float turn = step * MathF.Tau / Turns;
            var size = FigureArt.Size(FigureArt.View.Above);
            var at = (c - FigureArt.Project(FigureArt.View.Above, Vector3.Zero, turn)).Round(); // (its feet on the middle)
            var mid = at + FigureArt.Project(FigureArt.View.Above, new Vector3(0, 0.36f, 0), turn);
            for (int i = 3; i >= 1; i--) Poly(EllipsePts(mid, body * (1.5f + 0.5f * i), body * (1.9f + 0.55f * i), 28), Night with { A = 0.16f }); // a soft dark ground it stands out on
            Poly(EllipsePts(c + new Vector2(2, 3), body * 1.5f, body * 0.8f), Ink with { A = 0.45f });
            DrawTextureRect(fig, new Rect2(at, size), false);
            handR = at + FigureArt.Project(FigureArt.View.Above, cv.Hand(who, FigureArt.Arms, 1), turn, FigureArt.Lift(who));
            handL = at + FigureArt.Project(FigureArt.View.Above, cv.Hand(who, FigureArt.Arms, -1), turn, FigureArt.Lift(who));
            rodLen = R * 0.5f;
        }
        else
        {
            Poly(EllipsePts(c + new Vector2(3, 4), body * 1.25f, body * 1.05f), Ink with { A = 0.45f });
            handL = c + fwd * body * 0.9f - side * body * 0.75f;
            handR = c + fwd * body * 0.9f + side * body * 0.75f;
            Stick(c - side * body * 0.7f, handL, body * 0.34f, Cloak.Darkened(0.15f));
            Stick(c + side * body * 0.7f, handR, body * 0.34f, Cloak.Darkened(0.15f));
            var shoulders = new Vector2[16];
            for (int i = 0; i < 16; i++)
            {
                float a = i * MathF.Tau / 16;
                var v = new Vector2(MathF.Cos(a) * body * 0.62f, MathF.Sin(a) * body); // wide across the shoulders
                shoulders[i] = c + fwd * v.X + side * v.Y;
            }
            Poly(shoulders, Cloak, Ink, 2f);
            Poly(EllipsePts(c + fwd * body * 0.18f, body * 0.46f, body * 0.46f, 16), Cloak.Lightened(0.15f), Ink, 1.8f);
            DrawCircle(handL, body * 0.2f, Skin);
            DrawCircle(handR, body * 0.2f, Skin);
        }
        var tipL = handL + new Vector2(MathF.Cos(_aim - spread), MathF.Sin(_aim - spread)) * rodLen;
        var tipR = handR + new Vector2(MathF.Cos(_aim + spread), MathF.Sin(_aim + spread)) * rodLen;
        Stick(handL, tipL, 3.2f, Brass);
        Stick(handR, tipR, 3.2f, Brass);
        if (err < tol && !_faint)
        {
            // Crossed: a glint where they meet.
            var x = (handL + handR) / 2 + fwd * rodLen * 0.55f;
            float pulse = 0.6f + 0.4f * MathF.Sin(T * 8f);
            DrawCircle(x, 7f * pulse, Brass with { A = 0.35f });
            DrawLine(x - new Vector2(9, 0) * pulse, x + new Vector2(9, 0) * pulse, Brass.Lightened(0.4f), 1.5f, true);
            DrawLine(x - new Vector2(0, 9) * pulse, x + new Vector2(0, 9) * pulse, Brass.Lightened(0.4f), 1.5f, true);
        }
        if (!_between)
        {
            Say(_faint ? "The rods hardly stir here: turn slowly, feel for any pull." : "Turn with the mouse: the rods cross where the pull is strongest.", 1, 1.3f, Tok("dim"));
            Say("Click to mark the bearing", 1, Rows - 2.2f, Brass, true);
        }
    }

    // ---- II. The depth: a cut through the rock ------------------------------------------------------------

    private float RowOf(float gauge) => 3f + (1f - gauge) / 2f * 17f; // above (row 3) .. below (row 20), as the mouse maps
    private float Closeness => Math.Clamp(1f - MathF.Abs(_gauge - _pitch) / 1.1f, 0f, 1f);

    private void DrawDepth()
    {
        var s = new Rect2(Px(1, 2.7f), Px(43, Rows - 5.6f));
        if (!_between && _mouse != Vector2.Zero) _gauge = Math.Clamp(1f - (_mouse.Y / Ch - 3f) / 17f * 2f, -1f, 1f);
        GlyphDraw.Round(this, s, Night, 8);
        // The layers of rock, each with a wavy top and a few stones set in it.
        const int bands = 7;
        Color[] tones = [RockA, RockB, RockC, RockD];
        float Edge(int i, float x) => i <= 0 ? s.Position.Y : i >= bands ? s.End.Y
            : s.Position.Y + i * s.Size.Y / bands + MathF.Sin(x * 0.021f + i * 1.7f) * 5f + MathF.Sin(x * 0.057f + i) * 2.5f;
        for (int i = 0; i < bands; i++)
        {
            var pts = new List<Vector2>();
            for (float x = s.Position.X; x <= s.End.X + 0.1f; x += 8) pts.Add(new Vector2(x, Edge(i, x)));
            for (float x = s.End.X; x >= s.Position.X - 0.1f; x -= 8) pts.Add(new Vector2(x, Edge(i + 1, x)));
            DrawColoredPolygon(pts.ToArray(), tones[i % tones.Length]);
            if (i > 0)
            {
                var top = new List<Vector2>();
                for (float x = s.Position.X; x <= s.End.X + 0.1f; x += 8) top.Add(new Vector2(x, Edge(i, x)));
                DrawPolyline(top.ToArray(), Ink with { A = 0.55f }, 1.4f, true);
            }
            for (int k = 0; k < 5; k++)
            {
                float x = s.Position.X + 14 + Hash(i * 9 + k, 201) * (s.Size.X - 28);
                float y = Mathf.Lerp(Edge(i, x), Edge(i + 1, x), 0.3f + Hash(i * 9 + k, 202) * 0.4f);
                Pebble(new Vector2(x, y), 3.5f + Hash(i * 9 + k, 203) * 4f, i * 31 + k, tones[(i + 1) % tones.Length]);
            }
        }
        // The grain of each layer, in its own tone.
        Grain(s, p =>
        {
            for (int i = 0; i < bands; i++)
                if (p.Y < Edge(i + 1, p.X) - 3) return p.Y > Edge(i, p.X) + 3 ? tones[i % tones.Length] : null;
            return null;
        }, 57);
        // Where the dowser listens: a band across the rock and a dashed line through it.
        float my = RowOf(_gauge) * Ch;
        DrawRect(new Rect2(s.Position.X, my - Ch * 0.6f, s.Size.X, Ch * 1.2f), Brass with { A = 0.1f });
        for (float x = s.Position.X + 4; x < s.End.X - 4; x += 14) DrawLine(new Vector2(x, my), new Vector2(MathF.Min(x + 8, s.End.X - 4), my), Brass, 1.6f, true);
        Say("listening", 1.4f, my / Ch - 1.05f, Brass);
        // The gallery the dowser stands in, cut at the level it is on.
        float floorY = RowOf(0) * Ch + Ch * 1.6f, galleryH = MathF.Max(Ch * 4.2f, FigureArt.Size(FigureArt.View.Side).Y * 0.92f), gx0 = s.Position.X + s.Size.X * 0.22f, gx1 = s.End.X - s.Size.X * 0.22f;
        var gallery = new List<Vector2>();
        for (int i = 0; i <= 24; i++)
        {
            float t = i / 24f, x = Mathf.Lerp(gx0, gx1, t);
            float arch = MathF.Max(0f, MathF.Sin(t * MathF.PI)); // (sin π is a hair below 0 in floats: its root would be NaN)
            gallery.Add(new Vector2(x, floorY - galleryH * (0.55f + 0.45f * MathF.Pow(arch, 0.5f)) + (Hash(i, 211) - 0.5f) * 3f));
        }
        // Filled as a fan from the middle of its floor (always a clean fill), then outlined: wall, vault, wall.
        gallery.Insert(0, new Vector2(gx0, floorY));
        gallery.Add(new Vector2(gx1, floorY));
        var hub = new Vector2((gx0 + gx1) / 2, floorY);
        var air = Night.Lightened(0.03f);
        for (int i = 0; i + 1 < gallery.Count; i++) DrawPrimitive([hub, gallery[i], gallery[i + 1]], [air, air, air], null);
        DrawPolyline(gallery.ToArray(), Ink, 2f, true);
        DrawLine(new Vector2(gx0, floorY), new Vector2(gx1, floorY), RockC.Lightened(0.1f), 2.5f, true);
        // The dowser, side on: the colonist themself in characters (FigureArt), arms out holding the crossed rods, the plumb
        // hanging from them; until that is painted, a plain figure.
        float u = Ch * 0.72f; // a unit of the figure
        var feet = new Vector2(s.GetCenter().X - u * 1.5f, floorY);
        Vector2 hand;
        var who = _w?.Dowser();
        if (who != null && FigureArt.Of(who, FigureArt.View.Side, this) is { } fig && ColonistView.Current is { } cv)
        {
            var at = (feet - FigureArt.Project(FigureArt.View.Side, Vector3.Zero)).Round();
            DrawTextureRect(fig, new Rect2(at, FigureArt.Size(FigureArt.View.Side)), false);
            hand = at + FigureArt.Project(FigureArt.View.Side, cv.Hand(who, FigureArt.Arms, 1), 0, FigureArt.Lift(who));
        }
        else
        {
            Stick(feet + new Vector2(-u * 0.35f, -u * 1.2f), feet + new Vector2(-u * 0.45f, -u * 0.1f), u * 0.36f, Ink.Lightened(0.2f));
            Stick(feet + new Vector2(u * 0.35f, -u * 1.2f), feet + new Vector2(u * 0.5f, -u * 0.1f), u * 0.36f, Ink.Lightened(0.2f));
            Poly([feet + new Vector2(-u * 0.9f, -u * 1.1f), feet + new Vector2(u * 0.9f, -u * 1.1f), feet + new Vector2(u * 0.55f, -u * 3.1f), feet + new Vector2(-u * 0.6f, -u * 3.1f)], Cloak, Ink, 2f);
            var head = feet + new Vector2(u * 0.1f, -u * 3.7f);
            Poly(EllipsePts(head, u * 0.55f, u * 0.6f, 18), Skin, Ink, 1.8f);
            Poly(EllipsePts(head + new Vector2(-u * 0.22f, -u * 0.12f), u * 0.62f, u * 0.66f, 18), Cloak.Lightened(0.12f), Ink, 1.6f); // the hood, the face peeping out ahead
            Poly(EllipsePts(head + new Vector2(u * 0.2f, u * 0.08f), u * 0.34f, u * 0.4f, 14), Skin, Ink with { A = 0.7f }, 1.2f);
            hand = feet + new Vector2(u * 1.4f, -u * 2.35f);
            Stick(feet + new Vector2(u * 0.2f, -u * 2.8f), hand, u * 0.34f, Cloak.Darkened(0.15f));
            DrawCircle(hand, u * 0.22f, Skin);
        }
        var cross = hand + new Vector2(u * 1.3f, -u * 0.45f);
        Stick(hand, cross + new Vector2(u * 0.9f, -u * 0.5f), 3f, Brass);
        Stick(hand + new Vector2(0, u * 0.2f), cross + new Vector2(u * 0.9f, u * 0.25f), 3f, Brass);
        // The plumb: swings wider, and starts to circle, as the listening line nears the depth of the pull.
        float near = Closeness, t2 = T;
        float amp = (4f + 34f * near * near + (_faint ? 6f * MathF.Sin(t2 * 0.7f) : 0f)) * MathF.PI / 180f;
        float swing = MathF.Sin(t2 * 2.6f) * amp, depthLook = MathF.Cos(t2 * 2.6f) * amp * near * 0.8f; // the circling: the bob nears and recedes
        float chain = u * 2.0f;
        var bob = cross + new Vector2(MathF.Sin(swing), MathF.Cos(swing)) * chain;
        DrawLine(cross, bob, BrassDark, 1.4f, true);
        float bobR = u * (0.42f + 0.08f * depthLook);
        DrawCircle(bob, bobR * (1.6f + 1.8f * near * near), Brass with { A = 0.08f + 0.28f * near * near });
        Poly([bob + new Vector2(0, -bobR), bob + new Vector2(bobR * 0.7f, 0), bob + new Vector2(0, bobR * 1.5f), bob + new Vector2(-bobR * 0.7f, 0)], Brass.Lerp(Colors.White, 0.25f * near), Ink, 1.6f);
        // The gauge beside the cut: above, level, below; the listening mark; how hard the plumb pulls.
        float gx = 47 * Cw;
        DrawLine(new Vector2(gx, 3 * Ch), new Vector2(gx, 20 * Ch), Tok("faint"), 1.5f, true);
        for (int i = 0; i <= 8; i++)
        {
            float y = (3 + i * 17f / 8) * Ch;
            DrawLine(new Vector2(gx - (i % 4 == 0 ? 7 : 4), y), new Vector2(gx, y), Tok("faint"), i % 4 == 0 ? 2f : 1.2f, true);
        }
        Say("above", 48.2f, 2.5f, Tok("dim"));
        Say("level", 48.2f, RowOf(0) - 0.5f, Tok("dim"));
        Say("below", 48.2f, 19.5f, Tok("dim"));
        Poly([new Vector2(gx + 2, my), new Vector2(gx + 12, my - 6), new Vector2(gx + 12, my + 6)], Brass, Ink, 1.2f);
        if (!_between)
        {
            Say("pull", 52.5f, 14.2f, Tok("dim"));
            for (int i = 0; i < 8; i++)
            {
                var seg = new Rect2(Px(52.5f + i * 1.2f, 15.4f), new Vector2(Cw * 0.95f, Ch * 0.55f));
                bool on = near * 8 > i + 0.5f;
                GlyphDraw.Round(this, seg, on ? Brass.Lerp(Ore, i / 8f) : Tok("faint") with { A = 0.25f }, 3);
            }
            Say(_faint ? "Little pulls here: watch the plumb closely." : "Mouse up and down: where the plumb swings widest is the depth.", 1, 1.3f, Tok("dim"));
            Say("Click to mark the depth", 1, Rows - 2.2f, Brass, true);
        }
    }

    // ---- III. The hum -------------------------------------------------------------------------------------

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
        float judged = Math.Clamp(1f - bestD / 4f, 0f, 1f);
        _pulses[best] = (p.Due, p.Ore, judged);
        _pops.Add((T, judged > 0.75f ? "true!" : judged > 0.3f ? "close" : "wide", judged > 0.3f ? (p.Ore ? Ore : Cave) : Tok("bad")));
        EndHumIfDone();
    }

    private void JudgeMissed()
    {
        for (int i = 0; i < _pulses.Count; i++)
        {
            var p = _pulses[i];
            if (float.IsNaN(p.Judged) && PulseX(p.Due) < Marker - 5f)
            {
                _pulses[i] = (p.Due, p.Ore, 0f);
                _pops.Add((T, "missed", Tok("bad")));
            }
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
            Say("Click as each pulse reaches the rods.", 1, 1.3f, Tok("dim"));
        }
        var lane = new Rect2(Px(2, 4.6f), Px(Cols - 4, 11f));
        float mid = lane.GetCenter().Y, amp = lane.Size.Y * 0.42f;
        GlyphDraw.Round(this, lane, Night, 8);
        for (float x = lane.Position.X + 4 * Cw; x < lane.End.X; x += 4 * Cw)
            DrawLine(new Vector2(x, lane.Position.Y + 6), new Vector2(x, lane.End.Y - 6), Tok("faint") with { A = 0.18f }, 1f);
        DrawLine(new Vector2(lane.Position.X + 6, mid), new Vector2(lane.End.X - 6, mid), Tok("faint") with { A = 0.4f }, 1f);
        // The rods' mark: a window where a catch counts, the rods above it.
        float mx = Marker * Cw;
        GlyphDraw.Round(this, new Rect2(mx - Cw * 1.1f, lane.Position.Y + 4, Cw * 2.2f, lane.Size.Y - 8), Brass with { A = 0.13f }, 5);
        DrawLine(new Vector2(mx, lane.Position.Y + 4), new Vector2(mx, lane.End.Y - 4), Brass, 2f, true);
        SayAt("Ψ", new Vector2(mx, lane.Position.Y - Ch * 0.45f), Brass, true);
        // The wave: each pulse a ringing packet, its colour the kind of pull (ore or hollow), shaded down to the line.
        Vector2? last = null;
        Color lastCol = Tok("faint");
        for (float x = lane.Position.X + 6; x <= lane.End.X - 6; x += 2.5f)
        {
            float xc = x / Cw, h = 0, ring = 0;
            Color col = Tok("faint");
            foreach (var p in _pulses)
            {
                if (!float.IsNaN(p.Judged)) continue;
                float d = xc - PulseX(p.Due), g = MathF.Exp(-d * d / 3.2f);
                if (g > h) { h = g; ring = MathF.Cos(d * 1.9f); col = p.Ore ? Ore : Cave; }
            }
            float y = mid - (h * ring * amp + MathF.Sin(xc * 0.9f + T * 5f) * 2.5f);
            var pt = new Vector2(x, y);
            var c = h > 0.12f ? col : Tok("faint");
            if (last is { } l)
            {
                if (h > 0.12f)
                {
                    var shade = c with { A = 0.16f * h }; // two triangles (a quad across the line would cross itself)
                    DrawPrimitive([l, pt, new Vector2(pt.X, mid)], [shade, shade, shade], null);
                    DrawPrimitive([l, new Vector2(pt.X, mid), new Vector2(l.X, mid)], [shade, shade, shade], null);
                }
                DrawLine(l, pt, h > 0.12f ? c : lastCol, 2.4f, true);
            }
            last = pt;
            lastCol = c;
        }
        // Words that rise from the mark as pulses are caught or missed.
        foreach (var (at, text, colour) in _pops)
        {
            float age = T - at;
            if (age < 0 || age > 1.1f) continue;
            SayAt(text, new Vector2(mx + Cw * 3, lane.Position.Y + Ch * 1.2f - age * Ch * 1.5f), colour with { A = 1f - age / 1.1f }, true);
        }
        // Caught and missed so far: a bead each.
        int shown = 0;
        foreach (var p in _pulses)
        {
            var at = Px(3 + shown * 2.4f, 17.6f);
            var col = p.Ore ? Ore : Cave;
            if (float.IsNaN(p.Judged)) DrawArc(at, Ch * 0.32f, 0, MathF.Tau, 20, Tok("faint") with { A = 0.5f }, 1.5f, true);
            else if (p.Judged > 0.75f) { DrawCircle(at, Ch * 0.34f, col); DrawArc(at, Ch * 0.34f, 0, MathF.Tau, 20, Ink, 1.5f, true); }
            else if (p.Judged > 0.3f) DrawArc(at, Ch * 0.3f, 0, MathF.Tau, 20, col, 3f, true);
            else { DrawLine(at - new Vector2(5, 5), at + new Vector2(5, 5), Tok("bad"), 2.5f, true); DrawLine(at + new Vector2(-5, 5), at + new Vector2(5, -5), Tok("bad"), 2.5f, true); }
            shown++;
        }
        Say("● ore", 3 + HumPulses * 2.4f + 1, 17.1f, Ore);
        if (_hollows) Say("● hollow", 3 + HumPulses * 2.4f + 7, 17.1f, Cave);
    }

    // ---- Done ---------------------------------------------------------------------------------------------

    private void DrawDone()
    {
        var s = Stage;
        GlyphDraw.Round(this, s, Night, 8);
        int total = Total;
        string sharp = total >= 75 ? "a sharp reading" : total >= 45 ? "a fair reading" : "a hazy reading";
        Say($"{_w.DowserName()} lowers the rods: {sharp}.", 3, 4, Tok("text"), true);
        string[] names = ["bearing", "depth", "hum"];
        for (int i = 0; i < 3; i++)
        {
            Say(names[i], 3, 7 + i * 2, Tok("dim"));
            GlyphDraw.Bar(this, new Rect2(Px(12, 7 + i * 2), Px(30, 1)), _scores[i]);
            Say($"{(int)MathF.Round(_scores[i] * 100)}", 43, 7 + i * 2, Tok("text"), true);
        }
        Say("reading", 3, 14, Tok("text"), true);
        GlyphDraw.Bar(this, new Rect2(Px(12, 14), Px(30, 1)), total / 100f, Brass);
        Say($"{total}", 43, 14, Brass, true);
        Say(_hollows ? "A haze shows round the spot: gold for ore, blue for unseen caves." : "A haze shows round the spot: gold for ore (these rods feel no caves).", 3, 17, Tok("dim"));
        Say("Click to read the rods", 3, Rows - 2.2f, Brass, true);
    }
}
