using System;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// The colonist sheet's compact rows (Inspect on a colonist): while <see cref="_compact"/> is on, <c>KV</c> and <c>BarRow</c>
/// draw these instead of the full-width leaders and bars. A fact is its label, dim, in a column of its own and its value
/// straight after it (no dotted leader across the panel to follow); a meter is an icon, a label, a short block meter of
/// <see cref="MeterCells"/> cells in its tone and the value beside it, so a column of them reads at a glance.
/// </summary>
public partial class InspectorWindow
{
    /// <summary>KV and BarRow draw the compact sheet rows (set while a colonist's tabs are built).</summary>
    private bool _compact;
    private const int MeterCells = 12, FactCols = 11;

    /// <summary>A panel tone (hi, bad, warn, dim, accent, good, faint) as a text tone.</summary>
    private static string TextTone(string tone) => tone switch
    {
        "bad" => "Bad", "warn" => "Warn", "good" => "Good", "accent" => "Accent", "faint" => "Faint", "dim" => "Text", _ => "Hi",
    };

    private void Fact(string name, string value, string tone, string? tip)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 0);
        var label = G.Text(name, "Dim", cols: FactCols);
        label.ClipText = true;
        row.AddChild(label);
        var v = G.Text(value, TextTone(tone), bold: tone is "hi" or "bad" or "accent", expand: true);
        v.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        v.CustomMinimumSize = new Vector2(8 * GlyphTheme.Cw, GlyphTheme.Ch);
        row.AddChild(v);
        if (tip != null)
        {
            row.MouseFilter = Control.MouseFilterEnum.Pass;
            row.SetMeta(GlyphWindow.HoldsTip, true);
            row.WithBanner(() => tip);
        }
        Into.AddChild(row);
    }

    private static string MeterIcon(string name) => name switch
    {
        "Health" => "♥", "Food" => "♣", "Rest" => "z", "Mood" => "☺", "Blood" => "♦", "Pain" => "!", "Breath" => "≈", _ => "•",
    };

    /// <summary>An icon, a label, a short block meter and its value: "♥ Health  ■■■■■■■■■■□□ 100/100".</summary>
    private static Control Meter(string name, float value, string label, string? tone)
    {
        value = Math.Clamp(value, 0, 1);
        string t = tone ?? (value < 0.25f ? "bad" : value < 0.5f ? "warn" : "good");
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 0);
        row.AddChild(new GlyphChip(MeterIcon(name), GlyphTheme.Tok(t)));
        row.AddChild(G.Text("", cols: 1));
        row.AddChild(G.Text(name, "Dim", cols: 8));
        Cells(row, value, t, label);
        return row;
    }

    /// <summary>The meter's cells (filled in its tone, the rest faint) and its value after them, added to a row.</summary>
    private static void Cells(HBoxContainer row, float value, string tone, string label)
    {
        value = Math.Clamp(value, 0, 1);
        int filled = value <= 0 ? 0 : Math.Max(1, (int)MathF.Round(value * MeterCells));
        row.AddChild(G.Text(new string('■', filled), TextTone(tone)));
        row.AddChild(G.Text(new string('■', MeterCells - filled), "Faint"));
        row.AddChild(G.Text("", cols: 1));
        var v = G.Text(label, TextTone(tone is "good" or "hi" ? "dim" : tone), expand: true);
        v.ClipText = true;
        row.AddChild(v);
    }
}
