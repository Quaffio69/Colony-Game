using System.Collections.Generic;
using Colony.Core.Items;
using Godot;

namespace ColonyGame;

/// <summary>
/// What each piece of gear looks like on a colonist: a model per item (by its id), in that item's frame on the body
/// (<see cref="ColonistView"/> puts it there), drawn as its own sprite part (<see cref="PartSprites"/>), so a new
/// weapon, shield or suit of armour needs only a case here: it bakes the first time someone wears it, and goes with
/// whatever else they have on. Items with no model of their own get their slot's plain shape in the item's colour.
/// <list type="bullet">
/// <item><b>Weapons:</b> the hand at the origin, the weapon along +Y (the way the fist points it), its edge or head
/// toward +X.</item>
/// <item><b>Shields:</b> a disc round +Y, its face (boss, rim) toward -Y, the outside of the left forearm.</item>
/// <item><b>Body armour:</b> round the chest, centred on the origin (0.42 up the body), facing +X.</item>
/// </list>
/// </summary>
public static class GearLooks
{
    private static readonly Dictionary<ushort, (Mesh Mesh, bool Tinted)> Models = new();

    /// <summary>The model of a piece of gear, and whether it takes the item's colour as a tint (the plain shapes).</summary>
    public static (Mesh Mesh, bool Tinted) Model(ItemType t)
    {
        if (Models.TryGetValue(t.Index, out var m)) return m;
        var own = Build(t.Id, MeshKit.Rgb(t.Def.Color));
        m = own != null ? (own, false) : (Plain(t.Def.Gear), true);
        Models[t.Index] = m;
        return m;
    }

    private static StandardMaterial3D Mat(Color c, float metal = 0f, float rough = 0.6f) => new() { AlbedoColor = c, Metallic = metal, Roughness = rough };
    private static StandardMaterial3D Mat(string hex, float metal = 0f, float rough = 0.6f) => Mat(new Color(hex), metal, rough);
    private static StandardMaterial3D Glow(string hex) =>
        new() { AlbedoColor = new Color(hex), EmissionEnabled = true, Emission = new Color(hex), EmissionEnergyMultiplier = 2.2f };

    /// <summary>A slot's plain shape (tinted by the item's colour): a rod, a disc, a padded capsule.</summary>
    private static Mesh Plain(string? slot) => slot switch
    {
        "shield" => MeshKit.Compose(new MeshKit.Parts { { MeshKit.Cyl(0.22f, 0.05f, 12), 0, 0, 0, Tint } }),
        "body" => MeshKit.Compose(new MeshKit.Parts { { MeshKit.Capsule(0.245f, 0.5f, 16), 0, 0, 0, Tint } }),
        _ => MeshKit.Compose(new MeshKit.Parts { { MeshKit.Box(0.06f, 0.62f, 0.06f), 0, 0.24f, 0, Tint } }),
    };

    /// <summary>A material that takes the instance's colour (the item's): what tinted surfaces bake as.</summary>
    public static readonly StandardMaterial3D Tint = new() { AlbedoColor = Colors.White, VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Metallic = 0.5f, Roughness = 0.45f };

    private static Mesh? Build(string id, Color colour)
    {
        var p = new MeshKit.Parts();
        var wood = Mat("#7a5634");
        var dark = Mat("#3e3530");
        var leather = Mat("#5a3a22", 0, 0.9f);
        var steel = Mat("#c9d0da", 0.8f, 0.35f);
        var iron = Mat("#5d626b", 0.7f, 0.5f);
        var brass = Mat("#c9a14a", 0.8f, 0.4f);
        switch (id)
        {
            case "sword":
                p.Add(MeshKit.Ball(0.028f, 0.05f, 8), 0, -0.085f, 0, brass);                   // pommel
                p.Add(MeshKit.Cyl(0.02f, 0.14f, 8), 0, -0.01f, 0, leather);                     // grip
                p.Add(MeshKit.Box(0.05f, 0.03f, 0.2f), 0, 0.07f, 0, brass);                     // crossguard
                p.Add(MeshKit.Box(0.022f, 0.46f, 0.07f), 0, 0.31f, 0, Mat(colour, 0.85f, 0.3f)); // blade
                p.Add(MeshKit.Cone(0.035f, 0.0f, 0.08f, 4), MeshKit.Shaped(0, 0.58f, 0, new Vector3(0.6f, 1, 1)), Mat(colour, 0.85f, 0.3f)); // point
                break;
            case "spear":
                p.Add(MeshKit.Cyl(0.02f, 1.08f, 8), 0, 0.2f, 0, Mat(colour));                  // shaft
                p.Add(MeshKit.Cyl(0.026f, 0.05f, 8), 0, 0.72f, 0, leather);                     // binding
                p.Add(MeshKit.Cone(0.05f, 0.0f, 0.2f, 4), MeshKit.Shaped(0, 0.84f, 0, new Vector3(1, 1, 0.35f)), steel); // leaf head
                break;
            case "war_axe":
                p.Add(MeshKit.Cyl(0.022f, 0.8f, 8), 0, 0.22f, 0, wood);                         // haft
                p.Add(MeshKit.Box(0.08f, 0.08f, 0.05f), 0, 0.56f, 0, Mat(colour, 0.7f, 0.45f)); // socket
                p.Add(MeshKit.Cyl(0.13f, 0.035f, 14), MeshKit.Shaped(0.1f, 0.56f, 0, new Vector3(1, 1, 1), Mathf.Pi / 2), Mat(colour, 0.8f, 0.35f)); // bearded blade
                p.Add(MeshKit.Cone(0.04f, 0.0f, 0.08f, 4), MeshKit.At(-0.07f, 0.56f, 0, 0, 0, Mathf.Pi / 2), Mat(colour, 0.8f, 0.35f));     // back spike
                break;
            case "bow":
                for (int i = 0; i < 7; i++) // the stave: an arc of short limbs bowed forward
                {
                    float a = (i - 3) / 3f * 0.95f;
                    var at = new Transform3D(Basis.FromEuler(new Vector3(0, 0, -a * 0.9f)), new Vector3(0.16f * Mathf.Cos(a) - 0.1f, 0.38f * Mathf.Sin(a), 0));
                    p.Add(MeshKit.Cyl(0.018f, 0.13f, 6), at, i == 3 ? leather : Mat(colour));
                }
                p.Add(MeshKit.Cyl(0.004f, 0.62f, 4), -0.06f, 0, 0, Mat("#e8e0cc"));            // string
                break;
            case "wooden_shield":
                p.Add(MeshKit.Cyl(0.23f, 0.04f, 16), 0, 0, 0, Mat(colour));                     // boards
                for (int i = -1; i <= 1; i += 2) p.Add(MeshKit.Box(0.46f, 0.045f, 0.012f), 0, 0, i * 0.08f, Mat(colour.Darkened(0.3f))); // seams
                p.Add(MeshKit.Ring(0.215f, 0.24f, 18), 0, 0, 0, iron);                          // rim
                p.Add(MeshKit.Ball(0.06f, 0.06f, 10), 0, -0.03f, 0, iron);                      // boss
                break;
            case "iron_shield":
                p.Add(MeshKit.Cyl(0.24f, 0.035f, 16), 0, 0, 0, Mat(colour, 0.75f, 0.4f));      // plate
                p.Add(MeshKit.Ring(0.22f, 0.255f, 18), 0, 0, 0, steel);                         // rolled rim
                p.Add(MeshKit.Box(0.035f, 0.04f, 0.4f), 0, -0.015f, 0, steel);                  // cross straps
                p.Add(MeshKit.Box(0.4f, 0.04f, 0.035f), 0, -0.015f, 0, steel);
                p.Add(MeshKit.Ball(0.065f, 0.07f, 10), 0, -0.035f, 0, brass);                   // boss
                break;
            case "padded_jerkin":
                p.Add(MeshKit.Capsule(0.245f, 0.48f, 16), 0, 0, 0, Mat(colour, 0, 0.95f));      // quilted coat
                for (int i = -1; i <= 1; i++) p.Add(MeshKit.Ring(0.245f, 0.26f, 18), 0, i * 0.11f, 0, Mat(colour.Darkened(0.25f), 0, 0.95f)); // quilting
                p.Add(MeshKit.Ring(0.24f, 0.27f, 18), MeshKit.Shaped(0, -0.15f, 0, new Vector3(1, 1.4f, 1)), leather); // belt
                break;
            case "plate_armor":
                p.Add(MeshKit.Capsule(0.25f, 0.5f, 16), 0, 0, 0, Mat(colour, 0.85f, 0.3f));     // cuirass
                p.Add(MeshKit.Box(0.04f, 0.3f, 0.05f), 0.235f, 0.02f, 0, steel);                // ridge down the breast
                foreach (float z in new[] { -0.2f, 0.2f })
                    p.Add(MeshKit.Ball(0.1f, 0.12f, 12), 0, 0.17f, z, Mat(colour.Lightened(0.1f), 0.85f, 0.3f)); // pauldrons
                p.Add(MeshKit.Ring(0.245f, 0.275f, 18), MeshKit.Shaped(0, -0.14f, 0, new Vector3(1, 1.3f, 1)), leather); // belt
                break;
            case "power_armor":
                p.Add(MeshKit.Capsule(0.29f, 0.56f, 16), 0, 0, 0, Mat(colour, 0.8f, 0.35f));    // ironclad shell
                foreach (float z in new[] { -0.24f, 0.24f })
                {
                    p.Add(MeshKit.Ball(0.13f, 0.15f, 12), 0, 0.18f, z, iron);                  // great pauldrons
                    p.Add(MeshKit.Cyl(0.035f, 0.18f, 8), -0.16f, 0.02f, z * 0.45f, brass);     // pipes up the back
                }
                p.Add(MeshKit.Cyl(0.075f, 0.04f, 14), MeshKit.At(0.27f, 0.06f, 0, 0, 0, Mathf.Pi / 2), brass); // furnace door
                p.Add(MeshKit.Ball(0.05f, 0.05f, 10), 0.29f, 0.06f, 0, Glow("#ffb347"));      // the fire in it
                p.Add(MeshKit.Box(0.12f, 0.16f, 0.2f), -0.27f, 0.08f, 0, dark);                // boiler on the back
                break;
            default:
                return null;
        }
        return MeshKit.Compose(p);
    }
}
