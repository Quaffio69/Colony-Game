using System;
using Colony.Core.Lore;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// A council seat drawn in ASCII: the throne's back framing the holder's face, a plaque with their name, and around it
/// the flair of its field. Blocks and lines are drawn as shapes so they join in any font; other glyphs come from the font.
/// </summary>
public partial class CouncilSeatArt : GlyphControl
{
    public const int W = 27, H = 19;
    private const int FrameX = 5, FrameY = 2, FrameW = 17, FrameH = 13; // the throne's back: the face sits inside it
    private const int PlaqueY = 15;

    private readonly Seat _seat;
    private readonly Texture2D? _face;
    private readonly string _name;
    private readonly bool _honoured;
    /// <summary>A seat not open yet: drawn faint, its plaque saying when it opens.</summary>
    public string? Closed { get; init; }

    public CouncilSeatArt(Seat seat, Texture2D? face, string name, bool honoured)
    {
        _seat = seat;
        _face = face;
        _name = name;
        _honoured = honoured;
        MouseFilter = MouseFilterEnum.Ignore;
    }
    public CouncilSeatArt() : this(Seat.Steward, null, "", false) { }

    public static string Tone(Seat seat) => seat switch
    {
        Seat.Steward => "Warn",
        Seat.Warden => "Bad",
        Seat.Loremaster => "Info",
        Seat.Envoy => "Good",
        Seat.Guildmaster => "Craft",
        Seat.Marshal => "Arms",
        Seat.Sovereign => "Legend",
        _ => "Accent",
    };

    public static string Token(Seat seat) => seat switch
    {
        Seat.Steward => "warn",
        Seat.Warden => "bad",
        Seat.Loremaster => "info",
        Seat.Envoy => "good",
        Seat.Guildmaster => "craft",
        Seat.Marshal => "arms",
        Seat.Sovereign => "legend",
        _ => "accent",
    };

    /// <summary>A seat's flair: two crest lines over the throne, its left side by rows (the right mirrors it), two base lines.</summary>
    private readonly record struct Flair(string[] Crest, string[] Side, string[] Base);

    private static Flair Of(Seat seat) => seat switch
    {
        Seat.Steward => new(
            ["τ    ▄▄▄▄▄▄▄▄▄    τ", "│     ▀▀▀█▀▀▀     │"],
            ["  ☼  ", " ☼ ☼ ", "  ☼  ", "     ", "  ▬  ", " ▬▬▬ ", "▬▬▬▬▬", "     ", "  τ  ", "  │  ", "  │  ", "  │  ", "     "],
            ["  █▌    ☼   ☼   ☼    ▐█  ", "▄▄█▄▄ ▬▬▬ ▬▬▬ ▬▬▬ ▬▬▬▄▄█▄▄"]),
        Seat.Warden => new(
            ["▲    ▄ ▄ ▄ ▄ ▄    ▲", "│    █████████    │"],
            ["  ▲  ", "  │  ", " ▄▄▄ ", " █Θ█ ", " ▀█▀ ", "  │  ", "  │  ", "     ", " ↑ ↑ ", " │ │ ", " │ │ ", " │ │ ", "     "],
            ["  █▌   >─┼─<   >─┼─<  ▐█  ", "▄▄█▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄█▄▄"]),
        Seat.Loremaster => new(
            ["¡   ▄▄▄▄▄▄ ▄▄▄▄▄▄   ¡", "║   █≡≡≡≡≡█≡≡≡≡≡█   ║"],
            ["  ¡  ", "  ║  ", "     ", "█▌█▐█", "▀▀▀▀▀", "▐█▌██", "▀▀▀▀▀", "█▐██▌", "▀▀▀▀▀", "     ", "  §  ", "  ¶  ", "     "],
            ["  █▌  ≡  ≡  ≡  ≡  ≡  ▐█  ", "▄▄█▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄█▄▄"]),
        Seat.Envoy => new(
            ["►     ─────┬─────     ◄", "│     ▀▀   │   ▀▀     │"],
            ["▐►   ", "▐    ", "▐    ", "     ", " ○ ○ ", "  ♦  ", " ○ ○ ", "     ", "  ∞  ", "     ", "  ↔  ", "     ", "     "],
            ["  █▌   ═══════════   ▐█  ", "▄▄█▄▄ ○  ♦  ○  ♦  ○ ▄▄█▄▄"]),
        Seat.Guildmaster => new(
            ["⚙    ▄▄▄▄▄▄▄▄▄    ⚙", "│    ═══╤═╤═══    │"],
            ["  ⚙  ", " ⚙ ⚙ ", "  ⚙  ", "     ", " ┬┬┬ ", " │││ ", "▀▀▀▀▀", "     ", "  τ  ", "  │  ", "  │  ", "     ", "     "],
            ["  █▌  ⚙  ≡  ⚙  ≡  ⚙  ▐█  ", "▄▄█▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄█▄▄"]),
        Seat.Marshal => new(
            ["►    ▄ ▄ ▄ ▄ ▄    ◄", "│    ▀█▀█▀█▀█▀    │"],
            ["▐►   ", "▐    ", "▐    ", "     ", " ╲ ╱ ", "  ╳  ", " ╱ ╲ ", "     ", " ↑ ↑ ", " │ │ ", " │ │ ", "     ", "     "],
            ["  █▌   >─┼─<   >─┼─<  ▐█  ", "▄▄█▄▄ ▲ ▲ ▲ ▲ ▲ ▲ ▲ ▲ ▄▄█▄▄"]),
        Seat.Sovereign => new(
            ["♦  ▲  ▲  ▲  ▲  ▲  ♦", "   ▀▀▀▀▀▀▀▀▀▀▀▀▀   "],
            [" ♦ ♦ ", "  ♦  ", " ▲▲▲ ", "█♦█♦█", "▀▀▀▀▀", "     ", "  ♦  ", " ♦♦♦ ", "     ", "  ○  ", "     ", "  ♦  ", "     "],
            ["  █▌  ▒▓♦▓♦▓♦▓♦▓♦▓▒  ▐█  ", "▄▄█▄▄▄▓▓▓▓▓▓▓▓▓▓▓▓▓▄▄█▄▄"]),
        _ => new(
            ["°  ⌂  ⌂  ⌂  ⌂  ⌂  °", "   ▀▀▀▀▀▀▀▀▀▀▀▀▀   "],
            [" ° ° ", "  °  ", " ▄█▄ ", "▐⌂⌂⌂▌", " ▀▀▀ ", "     ", "  ⌂  ", " ⌂⌂⌂ ", "     ", "  ♥  ", "     ", "  ⌂  ", "     "],
            ["  █▌  ▒▓▲▓▲▓▲▓▲▓▲▓▒  ▐█  ", "▄▄█▄▄▄▓▓▓▓▓▓▓▓▓▓▓▓▓▄▄█▄▄"]),
    };

    private float Aw => Cw;
    private float Ah => MathF.Round(GlyphTheme.Regular.GetHeight(GlyphTheme.FontSize) * 1.02f);

    public override Vector2 _GetMinimumSize() => new(W * Aw, H * Ah);

    public override void _Draw()
    {
        float aw = Aw, ah = Ah;
        var accent = Closed != null ? Tok("faint") : Tok(Token(_seat));
        var wood = Tok("wood").Lerp(accent, 0.25f);
        var warm = Closed != null ? Tok("faint") : Tok("warn");
        var flair = Of(_seat);
        bool Warm(char c) => c is '°' or '¡' or '▲' or '♥' && (_seat is Seat.Hearthkeeper or Seat.Loremaster) || c == '☼' && _seat == Seat.Steward;
        void Line(int row, string s, bool centre)
        {
            int x0 = centre ? (W - s.Length) / 2 : 0;
            for (int i = 0; i < s.Length && x0 + i < W; i++)
                Cell(s[i], x0 + i, row, Warm(s[i]) ? warm : accent);
        }
        // The crest and the base.
        Line(0, flair.Crest[0], true);
        Line(1, flair.Crest[1], true);
        Line(H - 2, flair.Base[0], true);
        Line(H - 1, flair.Base[1], true);
        // The sides: the left as written, the right mirrored.
        for (int r = 0; r < flair.Side.Length && FrameY + r < PlaqueY + 1; r++)
        {
            string left = flair.Side[r].PadRight(FrameX)[..FrameX];
            for (int i = 0; i < FrameX; i++)
            {
                Cell(left[i], i, FrameY + r, Warm(left[i]) ? warm : accent);
                Cell(Mirror(left[i]), W - 1 - i, FrameY + r, Warm(left[i]) ? warm : accent);
            }
        }
        // The throne's back: a double frame round the face.
        var outer = new Rect2(FrameX * aw + aw * 0.5f, FrameY * ah + ah * 0.5f, (FrameW - 1) * aw, (FrameH - 1) * ah);
        float d = MathF.Max(2, MathF.Round(aw * 0.18f));
        DrawRect(outer.Grow(-d), Tok("bg").Darkened(0.25f));
        DrawRect(outer, wood, false, 1.5f);
        DrawRect(outer.Grow(-d), wood, false, 1);
        // Its finials.
        Cell('▲', FrameX, FrameY - 1, accent);
        Cell('▲', FrameX + FrameW - 1, FrameY - 1, accent);
        var inner = new Rect2(outer.Position + new Vector2(aw * 0.6f, ah * 0.4f), outer.Size - new Vector2(aw * 1.2f, ah * 0.8f));
        if (_face is { } face)
        {
            TextureFilter = FaceArt.Filter(face, inner.Size);
            FaceArt.Draw(this, face, inner);
        }
        else
        {
            for (int y = FrameY + 1; y < FrameY + FrameH - 1; y++)
                for (int x = FrameX + 1; x < FrameX + FrameW - 1; x++)
                    if ((x + y) % 2 == 0) Cell('·', x, y, Tok("faint"));
            GlyphDraw.Text(this, "?", new Vector2(FrameX * aw, (FrameY + FrameH / 2) * ah), FrameW * aw, Tok("faint"), true, HorizontalAlignment.Center, ah);
        }
        // The plaque with the name, and the seat under it.
        var plaque = new Rect2(2 * aw, PlaqueY * ah + 1, (W - 4) * aw, ah - 2);
        DrawRect(plaque, wood.Darkened(0.45f));
        DrawRect(plaque, wood, false, 1);
        string label = Closed ?? (_name.Length == 0 ? "— empty —" : (_honoured ? "★ " : "") + _name);
        if (label.Length > W - 6) label = label[..(W - 7)] + "…";
        GlyphDraw.Text(this, label, new Vector2(plaque.Position.X, PlaqueY * ah), plaque.Size.X, _name.Length == 0 ? Tok("dim") : Tok("hi"), true, HorizontalAlignment.Center, ah);
        // The seat: a cushion between the arms.
        DrawRect(new Rect2(1.5f * aw, (PlaqueY + 1) * ah + ah * 0.25f, (W - 3) * aw, ah * 0.5f), wood);
        DrawRect(new Rect2(1.5f * aw, (PlaqueY + 1) * ah + ah * 0.25f, (W - 3) * aw, ah * 0.18f), accent.Darkened(0.2f));
    }

    private static char Mirror(char c) => c switch
    {
        '▌' => '▐', '▐' => '▌', '►' => '◄', '◄' => '►', '(' => ')', ')' => '(', '<' => '>', '>' => '<', '/' => '\\', '\\' => '/',
        '┌' => '┐', '┐' => '┌', '└' => '┘', '┘' => '└', '├' => '┤', '┤' => '├',
        _ => c,
    };

    /// <summary>One art cell: blocks and lines as shapes, any other glyph from the font.</summary>
    private void Cell(char c, int x, int y, Color color)
    {
        if (c == ' ') return;
        float aw = Aw, ah = Ah;
        var r = new Rect2(x * aw, y * ah, aw, ah);
        float cx = MathF.Floor(r.Position.X + aw / 2) + 0.5f, cy = MathF.Floor(r.Position.Y + ah / 2) + 0.5f;
        float t = MathF.Max(1, MathF.Round(aw * 0.12f));
        switch (c)
        {
            case '█': DrawRect(r, color); return;
            case '▄': DrawRect(new Rect2(r.Position.X, r.Position.Y + ah / 2, aw, ah / 2), color); return;
            case '▀': DrawRect(new Rect2(r.Position, new Vector2(aw, ah / 2)), color); return;
            case '▌': DrawRect(new Rect2(r.Position, new Vector2(aw / 2, ah)), color); return;
            case '▐': DrawRect(new Rect2(r.Position.X + aw / 2, r.Position.Y, aw / 2, ah), color); return;
            case '░': DrawRect(r, new Color(color, 0.25f)); return;
            case '▒': DrawRect(r, new Color(color, 0.5f)); return;
            case '▓': DrawRect(r, new Color(color, 0.75f)); return;
            case '▬': DrawRect(new Rect2(r.Position.X, r.Position.Y + ah * 0.35f, aw, ah * 0.3f), color); return;
            case '─': DrawLine(new Vector2(r.Position.X, cy), new Vector2(r.End.X, cy), color, t); return;
            case '│': DrawLine(new Vector2(cx, r.Position.Y), new Vector2(cx, r.End.Y), color, t); return;
            case '┼': DrawLine(new Vector2(r.Position.X, cy), new Vector2(r.End.X, cy), color, t); DrawLine(new Vector2(cx, r.Position.Y), new Vector2(cx, r.End.Y), color, t); return;
            case '┬': DrawLine(new Vector2(r.Position.X, cy), new Vector2(r.End.X, cy), color, t); DrawLine(new Vector2(cx, cy), new Vector2(cx, r.End.Y), color, t); return;
            case '═': DrawLine(new Vector2(r.Position.X, cy - t * 1.5f), new Vector2(r.End.X, cy - t * 1.5f), color, t); DrawLine(new Vector2(r.Position.X, cy + t * 1.5f), new Vector2(r.End.X, cy + t * 1.5f), color, t); return;
            case '║': DrawLine(new Vector2(cx - t * 1.5f, r.Position.Y), new Vector2(cx - t * 1.5f, r.End.Y), color, t); DrawLine(new Vector2(cx + t * 1.5f, r.Position.Y), new Vector2(cx + t * 1.5f, r.End.Y), color, t); return;
            // Symbols the UI's fonts may lack, drawn as shapes.
            case '○': DrawArc(new Vector2(cx, cy), aw * 0.3f, 0, MathF.Tau, 16, color, t, true); return;
            case '♦':
                float dw = aw * 0.38f, dh = ah * 0.32f;
                DrawColoredPolygon([new Vector2(cx, cy - dh), new Vector2(cx + dw, cy), new Vector2(cx, cy + dh), new Vector2(cx - dw, cy)], color);
                return;
            case '☼':
                float sr = aw * 0.22f;
                DrawCircle(new Vector2(cx, cy), sr, color);
                for (int k = 0; k < 8; k++)
                {
                    var dir = Vector2.FromAngle(k * MathF.Tau / 8);
                    DrawLine(new Vector2(cx, cy) + dir * sr * 1.4f, new Vector2(cx, cy) + dir * MathF.Min(aw * 0.48f, ah * 0.4f), color, 1);
                }
                return;
            case '♥':
                float hr = aw * 0.17f;
                DrawCircle(new Vector2(cx - hr, cy - hr * 0.6f), hr, color);
                DrawCircle(new Vector2(cx + hr, cy - hr * 0.6f), hr, color);
                DrawColoredPolygon([new Vector2(cx - hr * 2, cy - hr * 0.4f), new Vector2(cx + hr * 2, cy - hr * 0.4f), new Vector2(cx, cy + hr * 2.2f)], color);
                return;
        }
        GlyphDraw.Text(this, c.ToString(), r.Position, aw, color, false, HorizontalAlignment.Center, ah); // the regular face: it has more of the symbols
    }
}
