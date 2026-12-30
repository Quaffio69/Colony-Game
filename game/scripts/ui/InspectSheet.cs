using System;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// The colonist sheet's compact rows (Inspect on a colonist): while <see cref="_compact"/> is on, <c>KV</c> and <c>BarRow</c>
/// draw these instead of the full-width leaders and bars. A fact is its label, dim, in a column of its own and its value
/// straight after it, bright or in its status colour (no dotted leader across the panel to follow); a meter is a
/// <see cref="GlyphMeter"/>: an icon, a label, a short run of <see cref="MeterCells"/> cells in its tone (GlyphStyle) and
/// the value beside it, so a column of them reads at a glance. Sections are frames in the tab's hue (GLYPH_UI.md 4b).
/// </summary>
public partial class InspectorWindow
{
    /// <summary>KV and BarRow draw the compact sheet rows (set while a colonist's tabs are built).</summary>
    private bool _compact;
    private const int MeterCells = 12, FactCols = 11;
    /// <summary>Meta on a compact fact row.</summary>
    internal const string SheetRow = "sheet_row";

    /// <summary>A panel tone (hi, bad, warn, dim, accent, good, faint, or a hue) as a text tone.</summary>
    private static string TextTone(string tone) => tone == "dim" ? "Text" : GlyphStyle.Label(tone);

    private void Fact(string name, string value, string tone, string? tip)
    {
        // A row of its own for the mouse (the UI self-test finds it by SheetRow: hovers survive the rebuild).
        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Pass };
        row.SetMeta(SheetRow, true);
        row.AddThemeConstantOverride("separation", 0);
        var label = G.Text(name, "Dim", cols: FactCols);
        label.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin; // level with the first line of a wrapped value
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
    private static Control Meter(string name, float value, string label, string? tone) =>
        new GlyphMeter(MeterIcon(name), name, value, label, tone ?? GlyphStyle.Level(Math.Clamp(value, 0, 1)), 8, MeterCells);

    /// <summary>A meter row without an icon (constitution, skills): its label in a column, cells and value; a tip if given.</summary>
    private static GlyphMeter CellRow(string label, int labelCols, float value, string tone, string valueText, string? valueTone = null, string labelTone = "dim", string? tip = null)
    {
        var m = new GlyphMeter(null, label, value, valueText, tone, labelCols, MeterCells) { ValueTone = valueTone, LabelTone = labelTone };
        if (tip != null)
        {
            m.MouseFilter = Control.MouseFilterEnum.Pass;
            m.SetMeta(GlyphWindow.HoldsTip, true);
            m.WithBanner(() => tip);
        }
        return m;
    }
}
