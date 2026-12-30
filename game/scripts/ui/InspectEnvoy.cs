using System.Linq;
using Colony.Core;
using Colony.Core.Agents;
using Colony.Core.Civs;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// Inspect on a people's envoy in person (docs/design/civilizations.md, Envoys): whose envoy it is and from which of its
/// sites, what it comes for (the tribute it demands, the pact it offers, the gift it brings), how long it will wait, and
/// buttons to answer it (in Peoples) and to show its civilization (the camera to its capital's heart).
/// </summary>
public partial class InspectorWindow
{
    private void EnvoyPanel(Colonist c, Envoy e)
    {
        var sim = _ui.Sim;
        var civ = sim.Civs.All[e.Civ];
        string from = civ.Sites.FirstOrDefault(s => s.Id == e.Site)?.Name ?? "a site now gone";
        Section("Envoy", GlyphStyle.Kin);
        KV("Envoy of", civ.Name, "accent", $"One of {civ.Name}, sent from {from} to treat with you");
        KV("Comes for", e.Purpose, e.Aim == EnvoyAim.Tribute ? "warn" : e.Aim == EnvoyAim.Gift ? "good" : "hi");
        int hours = (int)System.MathF.Ceiling(System.Math.Max(0, e.Until - sim.Tick) * 24f / Balance.Day);
        KV("Stays", e.Leg switch
        {
            EnvoyLeg.Waiting when e.Aim == EnvoyAim.Gift => "until the gift is left at your depot",
            EnvoyLeg.Waiting => $"about {G.Plural(hours, "hour")} more for your answer",
            _ => "no longer: on the way home",
        }, e.Leg == EnvoyLeg.Waiting ? "hi" : "dim");
        var row = new HFlowContainer();
        if (e.Leg == EnvoyLeg.Waiting && e.Aim != EnvoyAim.Gift && e.Colony == _ui.Me)
            row.AddChild(G.Button(" Answer ", () => _ui.OpenWindow("civs"), "Answer them in Peoples (Stats): agree, pay, haggle or refuse", "Primary"));
        int civId = civ.Id;
        row.AddChild(G.Button(" Show civilization ", () => _ui.Alerts?.GoToCiv(civId), $"Take the camera to {civ.Name}'s heart: the monument of their capital"));
        Into.AddChild(row);
    }
}
