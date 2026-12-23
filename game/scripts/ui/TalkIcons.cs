using System;
using System.Collections.Generic;
using Colony.Core;
using Colony.Core.Agents;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// Colonists talking (<see cref="Talk"/>), shown as little icons over the heads of both of them rather than words: the
/// speaker gets a glyph for what the line is (<see cref="TalkTone"/>: ☺ a greeting, ♥ agreeing, ‼ a quarrel, ☼ a joke...)
/// on a small plate with a tail, popping in as the line starts; the one listening a smaller, fainter copy. Only for
/// colonists drawn near enough (the nearest few when many talk at once), and drawn under the windows. The words themselves
/// are in Inspect ("Overheard").
/// </summary>
public partial class TalkIcons : Control
{
    private const int MaxShown = 40;
    private const float MaxDistance = 150f;

    private readonly GameUi _ui;
    private readonly List<(Vector2 At, float Dist, float Alpha, float Pop, bool Speaking, TalkTone Tone)> _shown = new();
    private readonly Dictionary<int, Colonist> _byId = new();
    private readonly Dictionary<int, (TalkTone Tone, float Alpha, float Pop, bool Speaking)> _heads = new();
    private bool _drawn;

    public TalkIcons(GameUi ui)
    {
        _ui = ui;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
    }
    public TalkIcons() : this(null!) { }

    /// <summary>The glyph and colour token for a kind of line.</summary>
    public static (string Glyph, string Tone) Look(TalkTone tone) => tone switch
    {
        TalkTone.Greet => ("☺", "info"),
        TalkTone.Remark => ("…", "dim"),
        TalkTone.Small => ("…", "text"),
        TalkTone.Favorite => ("♦", "accent"),
        TalkTone.Bond => ("♥", "good"),
        TalkTone.Quarrel => ("‼", "bad"),
        TalkTone.News => ("!", "warn"),
        TalkTone.History => ("⌂", "info"),
        TalkTone.Gossip => ("?", "accent"),
        TalkTone.Complaint => ("▼", "warn"),
        TalkTone.Sympathy => ("♥", "info"),
        TalkTone.Work => ("τ", "furn"),
        TalkTone.Lore => ("♫", "accent"),
        TalkTone.Joke => ("☼", "warn"),
        TalkTone.Laugh => ("☺", "good"),
        TalkTone.Groan => ("×", "dim"),
        _ => ("•", "dim"),
    };

    public override void _Process(double delta)
    {
        _shown.Clear();
        if (_ui != null && ColonistView.Current is { } view && GetViewport().GetCamera3D() is { } camera && !(GlyphManager.Instance?.MenuOpen ?? false)
            && DwarfRender.DwarfRenderer.Instance?.FarViewIsText != true
            // Too far out to make out: by the view's size in iso (where the camera stands far back).
            && !(camera.Projection == Camera3D.ProjectionType.Orthogonal && camera.Size > MaxDistance * 1.3f))
        {
            var sim = _ui.Sim;
            var log = sim.Talk.Log;
            long now = sim.Tick;
            _heads.Clear();
            for (int i = log.Count - 1; i >= 0; i--)
            {
                var u = log[i];
                if (u.Tick + Balance.TalkLineTicks * 2 < now) break;
                if (u.Tick > now || now >= u.Tick + Balance.TalkLineTicks) continue;
                long age = now - u.Tick, left = u.Tick + Balance.TalkLineTicks - now;
                float alpha = Math.Clamp(Math.Min(age / 4f, left / 6f), 0f, 1f);
                float pop = Math.Clamp(age / 6f, 0f, 1f);
                if (!_heads.TryGetValue(u.Speaker, out var had) || !had.Speaking) _heads[u.Speaker] = (u.Tone, alpha, pop, true);
                if (!_heads.ContainsKey(u.Listener)) _heads[u.Listener] = (u.Tone, alpha, 1f, false);
            }
            if (_heads.Count > 0)
            {
                _byId.Clear();
                foreach (var c in sim.Colonists) _byId[c.Id] = c;
                foreach (var (id, h) in _heads)
                {
                    if (!_byId.TryGetValue(id, out var who) || !view.HeadOf(who, out var head) || camera.IsPositionBehind(head)) continue;
                    float dist = camera.GlobalPosition.DistanceTo(head);
                    if (camera.Projection != Camera3D.ProjectionType.Orthogonal && dist > MaxDistance) continue;
                    _shown.Add((camera.UnprojectPosition(head).Round(), dist, h.Alpha, h.Pop, h.Speaking, h.Tone));
                }
            }
            if (_shown.Count > MaxShown)
            {
                _shown.Sort((a, b) => a.Dist.CompareTo(b.Dist));
                _shown.RemoveRange(MaxShown, _shown.Count - MaxShown);
            }
        }
        if (_shown.Count > 0 || _drawn) QueueRedraw();
        _drawn = _shown.Count > 0;
    }

    public override void _Draw()
    {
        float ch = GlyphTheme.Ch;
        // Farthest first, so nearer icons sit on top.
        _shown.Sort((a, b) => b.Dist.CompareTo(a.Dist));
        foreach (var (at, _, alpha, pop, speaking, tone) in _shown)
        {
            var (glyph, token) = Look(tone);
            var color = GlyphTheme.Tok(token);
            // The speaker's plate pops in a touch larger and settles; the listener's is smaller and fainter.
            float side = MathF.Round(ch * (speaking ? 1.25f + 0.25f * (1 - pop) * (1 - pop) : 0.95f));
            float a = alpha * (speaking ? 1f : 0.55f);
            float tail = MathF.Round(ch * (speaking ? 0.3f : 0.22f));
            var box = new Rect2(MathF.Round(at.X - side / 2), MathF.Round(at.Y - side - tail - ch * 0.15f), side, side);
            var fill = new Color(0.07f, 0.06f, 0.05f, 0.86f * a);
            DrawStyleBox(GlyphTheme.Box(fill, side * 0.3f, color with { A = 0.7f * a }), box);
            float mid = box.Position.X + side / 2;
            DrawColoredPolygon([new Vector2(mid - tail * 0.8f, box.End.Y - 1), new Vector2(mid + tail * 0.8f, box.End.Y - 1), new Vector2(mid, box.End.Y + tail)], fill);
            float g = side * 0.9f;
            GlyphDraw.Glyph(this, glyph, new Rect2(mid - g / 2, box.Position.Y + (side - g) / 2, g, g), color with { A = color.A * a }, true);
        }
    }
}
