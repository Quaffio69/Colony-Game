namespace Colony.Core.Procedural;

/// <summary>How much of the world is sea (oceanic plates).</summary>
public enum Oceans : byte { None, Coasts, Seas, Islands }

/// <summary>How strongly the plates push up mountains.</summary>
public enum Relief : byte { Gentle, Rolling, Mountainous, Alpine }

/// <summary>The world's temperature band (its latitude).</summary>
public enum Climate : byte { Frozen, Cold, Temperate, Warm, Tropical }

/// <summary>How much moisture the prevailing wind brings.</summary>
public enum Rainfall : byte { Arid, Dry, Normal, Wet }

/// <summary>How readily streams gather into rivers.</summary>
public enum Rivers : byte { Few, Normal, Many }

/// <summary>
/// The world-generation choices (the New colony menu's World options) and which generator makes the world. Part of a
/// world's recipe: saves and multiplayer games carry it, and every peer builds the same world from it.
/// <see cref="Generator"/> 1 is the first generator (noise and drainage), kept so worlds saved before the tectonic one
/// rebuild exactly; 2 is the tectonic generator (<see cref="Landform"/>), which reads the rest; 3 the same with banks
/// that dig or raise the natural ground instead of reshaping it, and lakes that flood the valleys below them (2 is kept
/// so its worlds rebuild exactly); 4 derives lakes and rivers from the fine heights (Priority-Flood, breach and fill: see
/// Terrain.Hydrology.cs) instead of painting them on and patching the ground; 5 the same with rivers a level below their
/// banks (4 ran flush with them and spilled over the flats); 6 the same with every biome's own trees; 7 the same with ore lodes in the cavern
/// walls and lakes in cavern hollows (<see cref="CavernFeatures"/>); 8 the same with peaks sized by the Peaks setting
/// (Landform.PeakRise: 7 and before clipped every setting at the world's ceiling); 9 the same shaped at the scale it is walked:
/// broader, lower swells, hills and detail, wider ranges, and biomes that vary by region (Landform.Broad); 10 the same with
/// life on the lake and sea beds (kelp, oyster beds, fish shoals: FloraGenerator.Underwater); 11 the same with islands of
/// cloud floating over the land, vines hanging from them (<see cref="SkyIslands"/>: on worlds tall and wide enough); 12 the
/// same with clay and sand in the beds of rivers and lakes and along their banks (Biomes.Banks); 13 the
/// same with the ruined keeps of the old lords of the air on a few of the islands (<see cref="SkyKeep"/>); 14 the same with
/// rivers widening with their flow from the first confluence on (Terrain.RiverWidth); 15 the same with rivers that wander
/// (Terrain.Meander, flats drained by a noisy flood) and coasts frayed at every scale over continuous plate seams
/// (Landform.Frayed).
/// </summary>
public sealed record WorldShape(
    int Generator = WorldShape.Current,
    Oceans Oceans = Oceans.Seas,
    Relief Relief = Relief.Mountainous,
    Climate Climate = Climate.Temperate,
    Rainfall Rainfall = Rainfall.Normal,
    Rivers Rivers = Rivers.Normal)
{
    /// <summary>The generator new worlds use.</summary>
    public const int Current = 15;

    public static readonly WorldShape Default = new();
    /// <summary>The first generator (worlds saved before version 2 of the recipe).</summary>
    public static readonly WorldShape Legacy = new(Generator: 1);

    public bool IsLegacy => Generator < 2;

    public void Write(BinaryWriter w)
    {
        w.Write((byte)Generator);
        w.Write((byte)Oceans);
        w.Write((byte)Relief);
        w.Write((byte)Climate);
        w.Write((byte)Rainfall);
        w.Write((byte)Rivers);
    }

    public static WorldShape Read(BinaryReader r) =>
        new(r.ReadByte(), (Oceans)r.ReadByte(), (Relief)r.ReadByte(), (Climate)r.ReadByte(), (Rainfall)r.ReadByte(), (Rivers)r.ReadByte());

    /// <summary>Short summary for save lists ("temperate, seas, mountainous").</summary>
    public string Describe() => IsLegacy ? "classic terrain"
        : $"{Climate.ToString().ToLowerInvariant()}, {Rainfall.ToString().ToLowerInvariant()}, {Oceans.ToString().ToLowerInvariant()}, {Relief.ToString().ToLowerInvariant()}";
}
