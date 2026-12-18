using System;
using System.Collections.Generic;
using Colony.Core;
using Colony.Core.Agents;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// What colonists say (<see cref="Talk"/>), in little bubbles over their heads for as long as a line lasts: words in passing
/// and chats at leisure. Only for colonists drawn near enough to read (the nearest few when many talk at once), faded in
/// and out, wrapped to a few short lines, with a tail down to the speaker and its colour along the bottom.
/// </summary>
public partial class SpeechBubbles : Control
{
    private const int MaxShown = 14, Wrap = 26, MaxLines = 3;
    private const float MaxDistance = 90f;

    private readonly GameUi _ui;
    private readonly List<(Vector2 At, float Dist, float Alpha, int Speaker, string[] Lines)> _shown = new();
    private readonly Dictionary<int, Colonist> _byId = new();
    private readonly Dictionary<string, string[]> _wrapped = new();
    private bool _drawn;

    public SpeechBubbles(GameUi ui)
    {
        _ui = ui;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
    }
    public SpeechBubbles() : this(null!) { }

    public override void _Process(double delta)
    {
        _shown.Clear();
        if (_ui != null && ColonistView.Current is { } view && GetViewport().GetCamera3D() is { } camera && !(GlyphManager.Instance?.MenuOpen ?? false)
            && DwarfRender.DwarfRenderer.Instance?.FarViewIsText != true)
        {
            var sim = _ui.Sim;
            var log = sim.Talk.Log;
            long now = sim.Tick;
            bool any = false;
            for (int i = log.Count - 1; i >= 0; i--)
            {
                var u = log[i];
                if (u.Tick + Balance.TalkLineTicks * 2 < now) break;
                if (u.Tick > now || now >= u.Tick + Balance.TalkLineTicks) continue;
                if (!any)
                {
                    any = true;
                    _byId.Clear();
                    foreach (var c in sim.Colonists) _byId[c.Id] = c;
                }
                if (!_byId.TryGetValue(u.Speaker, out var speaker) || !view.HeadOf(speaker, out var head) || camera.IsPositionBehind(head)) continue;
                float dist = camera.GlobalPosition.DistanceTo(head);
                // Too far out to read: by distance in perspective, by the view's size in iso (where the camera stands far back).
                if (camera.Projection == Camera3D.ProjectionType.Orthogonal ? camera.Size > MaxDistance * 1.3f : dist > MaxDistance) continue;
                long age = now - u.Tick, left = u.Tick + Balance.TalkLineTicks - now;
                float alpha = Math.Clamp(Math.Min(age / 5f, left / 8f), 0f, 1f);
                _shown.Add((camera.UnprojectPosition(head).Round(), dist, alpha, u.Speaker, WrapText(u.Text)));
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

    private string[] WrapText(string text)
    {
        if (_wrapped.TryGetValue(text, out var lines)) return lines;
        var result = new List<string>();
        var line = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Length > 0 && line.Length + 1 + word.Length > Wrap)
            {
                result.Add(line);
                line = word;
            }
            else line = line.Length == 0 ? word : line + " " + word;
        }
        if (line.Length > 0) result.Add(line);
        if (result.Count > MaxLines)
        {
            result.RemoveRange(MaxLines, result.Count - MaxLines);
            result[^1] = result[^1].TrimEnd('.', ',', '!', '?') + "…";
        }
        if (_wrapped.Count > 512) _wrapped.Clear();
        return _wrapped[text] = result.ToArray();
    }

    public override void _Draw()
    {
        float cw = GlyphTheme.Cw, ch = GlyphTheme.Ch;
        // Farthest first, so nearer bubbles sit on top.
        _shown.Sort((a, b) => b.Dist.CompareTo(a.Dist));
        foreach (var (at, _, alpha, speaker, lines) in _shown)
        {
            int widest = 0;
            foreach (var l in lines) widest = Math.Max(widest, l.Length);
            float w = (widest + 2) * cw, h = (lines.Length + 0.3f) * ch;
            var box = new Rect2(MathF.Round(at.X - w / 2), MathF.Round(at.Y - h - 0.55f * ch), w, h);
            var fill = new Color(0.07f, 0.06f, 0.05f, 0.88f * alpha);
            GlyphDraw.Round(this, box, fill, 6);
            DrawColoredPolygon([new Vector2(at.X - 5, box.End.Y), new Vector2(at.X + 5, box.End.Y), new Vector2(at.X, box.End.Y + 0.45f * ch)], fill);
            var tone = GlyphTheme.Person(speaker);
            DrawRect(new Rect2(box.Position + new Vector2(6, h - 2), new Vector2(w - 12, 2)), tone with { A = 0.75f * alpha });
            var ink = GlyphTheme.Tok("hi");
            for (int i = 0; i < lines.Length; i++)
                GlyphDraw.Text(this, lines[i], box.Position + new Vector2(0, (0.15f + i) * ch), w, ink with { A = ink.A * alpha }, false, HorizontalAlignment.Center);
        }
    }
}
