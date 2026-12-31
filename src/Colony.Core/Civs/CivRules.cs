using Colony.Core.Agents;
using Colony.Core.Industry;
using Colony.Core.Navigation;
using Colony.Core.Procedural;
using Colony.Core.World;

namespace Colony.Core.Civs;

/// <summary>
/// How a civilization decides: where to found a site, what to build next, where to put it and how to lay it out. Rules
/// read off the land and the people's leanings (<see cref="PeopleDef"/>), never blueprints: a site grows step by step
/// from what it lacks (housing, a higher rank, floor, stations, a second culture), each step placed where the land and
/// its roads allow, so no two sites come out alike. Every method is virtual: a race with novel behaviour (an aquatic
/// people, a hive that tunnels) subclasses these and registers itself under its <c>behaviour</c> id (<see cref="For"/>);
/// the data still says where it likes to live and what it values.
/// <para>Deterministic: every roll is a hash of (seed, site, step), never shared random state; nothing enumerates a
/// hashed container.</para>
/// </summary>
public partial class CivRules
{
    private static readonly Dictionary<string, CivRules> ByName = new() { ["settlers"] = new CivRules(), ["wild"] = new WildRules(), ["tide"] = new TideRules() };

    /// <summary>Whether a civilization founds new sites as it grows (wild folk keep to the sites they have).</summary>
    public virtual bool FoundsSites(Civilization civ) => true;

    /// <summary>Whether a behaviour id names a rule set.</summary>
    public static bool Known(string behaviour) => ByName.ContainsKey(behaviour);

    /// <summary>The rule set a people runs on.</summary>
    public static CivRules For(PeopleDef people) => ByName.TryGetValue(people.Behaviour, out var r) ? r : ByName["settlers"];

    /// <summary>The eight ways a road can run: east, north-east, north ... south-east.</summary>
    public static readonly (int X, int Y)[] Dirs = [(1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1), (0, -1), (1, -1)];

    /// <summary>A roll of 0..1 from a site (or civilization) and a few salts.</summary>
    protected static float Roll(int seed, int a, int b, int salt) => Noise.Hash(a, b, salt, seed);

    // ---- Where to settle --------------------------------------------------------------------------------------------

    /// <summary>Tiles a gap is scaled by on smaller maps (a 1024 map and larger: full gaps; down to 40% on small ones).</summary>
    public static float GapScale(ColonySim sim) => Math.Clamp(Math.Min(sim.World.Width, sim.World.Depth) / 1024f, 0.4f, 1f);

    /// <summary>How far apart a people's own sites stand at least: close (<see cref="Balance.CivSiteGap"/>, scaled to the
    /// map), but never within each other's siege ground (else a neighbour's champions held every heart on a small map).</summary>
    public static float SiteGap(ColonySim sim) => Math.Max(Balance.CivSiteGap * GapScale(sim), Balance.SiegeNear + 8);

    /// <summary>How far from one of its sites a people founds its next at most (scaled to the map; twice the gap at least).</summary>
    public static float DaughterRange(ColonySim sim) => Math.Max(Balance.CivDaughterRange * GapScale(sim), SiteGap(sim) * 2);

    /// <summary>How much a people likes a spot to found a site on (higher is better), or NaN where it can't: off the map's
    /// rim, under water, or not flat enough round its heart for the monument to grow (the plot reserved for it).</summary>
    public virtual float Habitat(ColonySim sim, Civilization civ, int x, int y, float jitter)
    {
        var w = sim.World;
        int margin = Math.Max(Balance.CivCoreRadius + 6, Math.Min(w.Width, w.Depth) / 24); // not on the map's rim
        if (x < margin || y < margin || x >= w.Width - margin || y >= w.Depth - margin) return float.NaN;
        var people = civ.People;
        var t = sim.Terrain;
        int z = Surface(sim, x, y);
        if (z < 0) return float.NaN;
        var stand = new TilePos(x, y, z + 1);
        if (!Movement.IsStandable(w, stand) || !DryFor(sim, people, stand)) return float.NaN;
        // The sky people keep to the sky islands where the world has them (and only they settle up there).
        var sky = InSky(sim, civ) ? w.Sky : null;
        if (sky != null && sky.NearKeep(x, y, Balance.CivCoreRadius + 12)) return float.NaN; // the old keeps are shunned
        // Flat enough round the heart (sampled every other column): the monument grows to 13 across.
        int lo = int.MaxValue, hi = int.MinValue, r = Balance.CivCoreRadius - 2;
        for (int dy = -r; dy <= r; dy += 2)
        for (int dx = -r; dx <= r; dx += 2)
        {
            int s = Surface(sim, x + dx, y + dy);
            if (sky != null) { if (sky.TopAt(x + dx, y + dy) != s) return float.NaN; }
            else if (t != null && t.Kind[(y + dy) * t.Width + x + dx] != SurfaceKind.Land) return float.NaN;
            lo = Math.Min(lo, s);
            hi = Math.Max(hi, s);
        }
        if (hi - lo > 1) return float.NaN;
        float score = 0;
        var biome = t != null && t.Landform != null && sky == null ? Biomes.At(t, x, y).Biome : Biome.Grassland; // an island: green whatever lies under it
        score += people.Biomes[(int)biome];
        if (t != null && sky == null)
        {
            int wd = t.WaterDistance[y * t.Width + x];
            score += people.Water * (1f - Math.Min(wd, 40) / 40f);
            if (people.Aquatic && wd > 6) return float.NaN; // a people of the water keeps to the shore
            float sea = t.SeaLevel > 0 ? t.SeaLevel : 0;
            score += people.Height * Math.Clamp((z - sea) / (w.Height * 0.35f), 0f, 1f);
        }
        score += people.Flat * (hi == lo ? 1f : 0.4f);
        return score + jitter * 1.5f;
    }

    /// <summary>Where a civilization's first site goes: the spot its people like best, far enough from the players' colonies
    /// and from the other civilizations (further from those it dislikes). Null if nowhere fits.</summary>
    public virtual TilePos? PlaceCapital(ColonySim sim, Civilizations civs, Civilization civ) => BestSpot(sim, civs, civ, daughter: false);

    /// <summary>Where a civilization founds its next site: as for its first, but within reach of one of its own and not too
    /// near any; and clear of the players' land and of other peoples' culture.</summary>
    public virtual TilePos? PlaceDaughter(ColonySim sim, Civilizations civs, Civilization civ) => BestSpot(sim, civs, civ, daughter: true);

    /// <summary>The spacing of the grid of spots <see cref="BestSpot"/> weighs, starting half a step in.</summary>
    internal static int SpotStep(VoxelWorld w) => Math.Max(6, Math.Min(w.Width, w.Depth) / 96);

    /// <summary>
    /// Reads the ground under every spot <see cref="BestSpot"/> weighs, in parallel, so the chunks it reads are generated
    /// again at once instead of one by one as it goes (a new world lets go of its land as it is made: see
    /// <see cref="VoxelWorld.EvictGenerated"/>). Lossless: only when chunks come back changes.
    /// </summary>
    internal static void WarmSpots(VoxelWorld w)
    {
        if (w.EvictedChunks == 0) return;
        int step = SpotStep(w), nx = (w.Width - step / 2 + step - 1) / step, ny = (w.Depth - step / 2 + step - 1) / step;
        int r = Balance.CivCoreRadius; // (Habitat weighs the ground round a spot, ReserveFree its plot: corners and middle)
        Parallel.For(0, nx * ny * 5, k =>
        {
            int spot = k / 5, corner = k % 5;
            int x = step / 2 + spot % nx * step + (corner == 0 ? 0 : corner <= 2 ? -r : r);
            int y = step / 2 + spot / nx * step + (corner == 0 ? 0 : (corner & 1) == 1 ? -r : r);
            if (!w.InBounds(x, y, 0)) return;
            w.GroundLevel(x, y);
            if (w.Sky != null) w.SurfaceLevel(x, y);
        });
    }

    protected TilePos? BestSpot(ColonySim sim, Civilizations civs, Civilization civ, bool daughter)
    {
        var w = sim.World;
        float scale = GapScale(sim);
        int step = SpotStep(w);
        float colonyGap = Balance.CivColonyGap * scale, siteGap = SiteGap(sim), range = DaughterRange(sim);
        // Players' land (their rooms), as boxes: a daughter keeps clear of it as of its landing.
        var land = new List<(TilePos Lo, TilePos Hi)>();
        if (daughter)
            foreach (var room in sim.Rooms.All)
                if (!sim.Factions[room.Faction].IsCiv) land.Add(Box(room));
        TilePos? best = null;
        float bestScore = float.MinValue;
        int salt = civ.Founded;
        for (int y = step / 2; y < w.Depth; y += step)
        for (int x = step / 2; x < w.Width; x += step)
        {
            // Spacing first (cheap), then the land itself.
            bool ok = true;
            float near = float.MaxValue;
            foreach (var f in sim.Factions)
                if (!f.IsCiv && f.Landing is { } l && Dist(x, y, l.X, l.Y) < colonyGap) { ok = false; break; }
            if (!ok) continue;
            foreach (var (lo, hi) in land)
                if (BoxDist(x, y, lo, hi) < colonyGap * 0.6f) { ok = false; break; }
            if (!ok) continue;
            foreach (var other in civs.All)
                foreach (var s in other.Sites)
                {
                    float d = Dist(x, y, s.Center.X, s.Center.Y);
                    if (other == civ)
                    {
                        if (d < siteGap) { ok = false; break; }
                        near = Math.Min(near, d);
                        continue;
                    }
                    int opinion = civ.Opinion(sim, other.Faction);
                    float gap = Balance.CivRivalGap * scale * (1f + Math.Max(0, -opinion) / 50f) * (1.25f - civ.Openness * 0.5f);
                    if (d < gap) { ok = false; break; }
                }
            if (!ok || (daughter && near > range)) continue;
            if (daughter && Folk.CultureOwner(sim, new TilePos(x, y, Surface(sim, x, y) + 1)) is var owner && owner >= 0 && owner != civ.Faction) continue;
            float score = Habitat(sim, civ, x, y, Roll(civ.Seed, x, y, 0x51e + salt));
            if (float.IsNaN(score) || !ReserveFree(sim, civs, x, y)) continue;
            if (daughter) score += 1.5f * (1f - near / range); // nearer home is easier to reach
            if (score > bestScore)
            {
                bestScore = score;
                best = new TilePos(x, y, Surface(sim, x, y) + 1);
            }
        }
        return best;
    }

    /// <summary>Whether the plot a heart reserves round a spot is free: no site's plot or road, nobody's room or zone.</summary>
    protected static bool ReserveFree(ColonySim sim, Civilizations civs, int cx, int cy)
    {
        int r = Balance.CivCoreRadius;
        for (int y = cy - r; y <= cy + r; y++)
        for (int x = cx - r; x <= cx + r; x++)
        {
            if (!sim.World.InBounds(x, y, 0) || civs.Claimed(x, y, roadsToo: true)) return false;
            var stand = new TilePos(x, y, Surface(sim, x, y) + 1);
            if (sim.Rooms.RoomAt(stand) != null || sim.Rooms.RoomAt(stand.Offset(0, 0, 1)) != null) return false;
            if (sim.Stockpiles.Contains(stand) || sim.Farms.Contains(stand) || sim.Conveyors.Contains(stand)) return false;
        }
        return true;
    }

    // ---- Founding a site ----------------------------------------------------------------------------------------------

    /// <summary>
    /// A new site at a spot: its character rolled round its civilization's, the plot for its heart reserved, the heart
    /// monument (the kind its people value, nudged by the land) marked out, paved and given its first station, walls round
    /// it if it walls, its first streets led out over the land, and its first hall along them.
    /// </summary>
    public virtual CivSite Found(ColonySim sim, Civilizations civs, Civilization civ, TilePos at)
    {
        var people = civ.People;
        int id = civs.NextSiteId();
        int seed = civ.Seed * 31 + id * 7919;
        var site = new CivSite
        {
            Id = id, Civ = civ.Id, Center = at, FoundedDay = civs.Day,
            Name = civs.NewSiteName(people, civ.Seed, 100 + civ.Founded),
            Density = Math.Clamp(civ.Density + (Roll(seed, 1, 0, 0x5) - 0.5f) * 0.3f, 0f, 1f),
            Straightness = Math.Clamp(civ.Straightness + (Roll(seed, 2, 0, 0x5) - 0.5f) * 0.3f, 0f, 1f),
            Spread = Math.Clamp(civ.Spread + (Roll(seed, 3, 0, 0x5) - 0.5f) * 0.3f, 0f, 1f),
            Walled = true, // every cultural site is walled (since snapshot 31; older sites wall theirs as a step)
            Plaza = Roll(seed, 5, 0, 0x5) < people.Plaza,
            Floor = people.Floors[(int)(Roll(seed, 6, 0, 0x5) * (people.Floors.Length - 1e-3f))],
            Road = people.Roads[(int)(Roll(seed, 7, 0, 0x5) * (people.Roads.Length - 1e-3f))],
            Wall = people.WallMaterials[(int)(Roll(seed, 8, 0, 0x5) * (people.WallMaterials.Length - 1e-3f))],
            Roof = people.RoofMaterials[(int)(Roll(seed, 10, 0, 0x5) * (people.RoofMaterials.Length - 1e-3f))],
        };
        // Its materials past the ground floor: the storeys over it (often another of its people's walls: stone below,
        // timber or brick above), its towers' accent (another than its walls where it can), and their roofs.
        site.Upper = Roll(seed, 11, 0, 0x5) < 0.45f ? site.Wall : Other(people.WallMaterials, site.Wall, Roll(seed, 12, 0, 0x5));
        site.Accent = Other(people.WallMaterials, site.Wall, Roll(seed, 13, 0, 0x5));
        site.AccentRoof = Other(people.RoofMaterials, site.Roof, Roll(seed, 14, 0, 0x5));
        civ.SiteList.Add(site);
        civ.Founded++;
        int r = Balance.CivCoreRadius;
        civs.Claim(site, at.X - r, at.Y - r, at.X + r, at.Y + r);
        var kind = ChooseCulture(sim, civ, site, []);
        // Its first streets (before its heart, which faces the first): a straight-laid people lays four avenues, one each
        // way from the heart (a cross of streets round its plaza); others one to three, the more they spread.
        bool avenues = site.Straightness > 0.7f;
        int spokes = avenues ? 4 : 1 + (int)MathF.Round(site.Spread * 2);
        int first = avenues ? 2 * (int)(Roll(seed, 9, 0, 0x5) * 4) : (int)(Roll(seed, 9, 0, 0x5) * 8);
        for (int k = 0; k < spokes; k++)
        {
            int dir = avenues ? (first + 2 * k) % 8 : BestDirection(sim, site, at, (first + k * 8 / spokes) % 8);
            var start = new TilePos(at.X + Dirs[dir].X * (r + 1), at.Y + Dirs[dir].Y * (r + 1), 0);
            LayRoad(sim, civs, site, start.X, start.Y, dir, RoadLength(site, k), fromCore: true, at, -1);
        }
        var heart = MarkMonument(sim, civ, site, kind, at, PlanFor(civ, site, kind, 1, at, heart: true, r - 1));
        if (heart != null)
        {
            AddStation(sim, civ, site, heart);
            WallMonument(sim, civ, site, heart);
            RaiseStoreys(sim, civ, site, heart);
            PavePlaza(sim, civs, site, heart);
        }
        TryHall(sim, civs, civ, site);
        site.Steps++;
        return site;
    }

    /// <summary>One of <paramref name="choices"/> other than <paramref name="not"/> (by a roll of 0..1), or that one if
    /// there is no other.</summary>
    protected static int Other(int[] choices, int not, float roll)
    {
        int others = 0;
        foreach (int c in choices) if (c != not) others++;
        if (others == 0) return not;
        int pick = (int)(roll * (others - 1e-3f));
        foreach (int c in choices)
            if (c != not && pick-- == 0) return c;
        return not;
    }

    /// <summary>Which cultural site to raise next: weighted by what its people value, rolled per site, nudged by the land
    /// (a garden by water and green, a war hall near rivals it dislikes), never one it already has.</summary>
    public virtual CultureKind ChooseCulture(ColonySim sim, Civilization civ, CivSite site, IReadOnlyList<CultureKind> have)
    {
        var people = civ.People;
        CultureKind? best = null;
        float bestScore = float.MinValue;
        foreach (var k in Catalog.Cultures)
        {
            if (have.Contains(k)) continue;
            float score = people.Culture[k.Index] * (0.6f + 0.8f * Roll(civ.Seed, site.Id, k.Index, 0xc0 + site.Steps));
            if (k.Id == "garden" && sim.Terrain is { } t && t.WaterDistance[site.Center.Y * t.Width + site.Center.X] < 12) score += 1.5f;
            if (k.Id == "warhall")
                foreach (var f in sim.Factions)
                    if (f.Id != civ.Faction && civ.Stance(sim, f.Id) == CivStance.Hostile) { score += 1f; break; }
            if (score > bestScore) { bestScore = score; best = k; }
        }
        return best ?? Catalog.Cultures[0];
    }

    private static Room? FirstRoomIn(ColonySim sim, RoomType type, int faction, int x0, int y0, int x1, int y1, int z)
    {
        for (int dz = 0; dz <= 1; dz++)
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
            if (sim.Rooms.RoomAt(new TilePos(x, y, z + dz)) is { } r && r.Type == type && r.Faction == faction) return r;
        return null;
    }

    // ---- A site's day ------------------------------------------------------------------------------------------------

    /// <summary>
    /// A site's day: labour and industry build up, its monuments make their good, rise when ready and buy perks, then it
    /// spends its labour on what it lacks most, a step at a time (<see cref="NextStep"/>).
    /// </summary>
    public virtual void Grow(ColonySim sim, Civilizations civs, Civilization civ, CivSite site)
    {
        int level = civ.Level;
        var folk = sim.Factions[civ.Faction].Folk;
        int housed = site.Folk(sim);
        site.Labour = Math.Min(14f, site.Labour + Balance.CivLabour[level] * (1f + (float)housed / Balance.CivLabourFolk));
        site.Industry = Math.Min(150f, site.Industry + Balance.CivIndustry[level] * (1f + (float)housed / Balance.CivIndustryFolk));
        foreach (var room in site.Monuments(sim))
        {
            if (folk.SiteNow(sim, room) is not { } s) continue;
            int stations = room.Count(PartRole.Machine);
            float made = stations * Balance.CivMade[level] * (0.6f + 0.8f * civ.Pride);
            int whole = (int)made;
            if (Roll(civ.Seed, civs.Day, room.Id, 0x3ade) < made - whole) whole++;
            if (whole > 0) Rooms.AddCulture(room, whole); // a full store loses the rest, but all of it counts toward the next rank
            if (RankReady(sim, folk, s, site))
            {
                folk.Raise(sim, s);
                if (!Storeyed(sim, civ, site, room)) RaiseStoreys(sim, civ, site, room); // a rank stands taller (and delves deeper) at once
            }
            BuyPerks(sim, civ, folk, s);
            TryGreatWork(sim, civ, folk, s, site);
        }
        Restock(sim, civs, civ, site);
        Champions(sim, civs, civ, site);
        for (int k = 0; k < 3; k++)
        {
            var step = NextStep(sim, civ, site);
            if (step is null || site.Labour < step.Value.Cost) break;
            site.Labour -= step.Value.Cost;
            if (!step.Value.Act(sim, civs, civ, site))
            {
                // Nowhere to put it: lead a street out to fresh ground instead, and leave that step a few days.
                site.Stuck = step.Value.What;
                site.StuckDay = civs.Day;
                ExtendRoads(sim, civs, site);
                break;
            }
            site.Steps++;
        }
        CivTrade.Restock(sim, civ, site); // its makings for trade, after the day's building (a new field or workshop sells at once)
    }

    /// <summary>Days a site leaves a step it found nowhere to put before trying it again.</summary>
    public const int StuckDays = 3;

    /// <summary>Whether a site is leaving a step for now (it found nowhere to put it lately).</summary>
    protected static bool Resting(Civilizations civs, CivSite site, string what) =>
        site.Stuck == what && civs.Day - site.StuckDay < StuckDays;

    /// <summary>Whether a monument can grow to its next size: its kind's plan (or a block with the floor) for the next rank
    /// fits within its footing (the heart's reserve, any other's plot).</summary>
    protected bool CanGrow(Civilization civ, CivSite site, Room room)
    {
        if (room.Type.Culture is not { } kind) return false;
        int next = Math.Min(Culture.MaxRank, room.MonumentRank + 1);
        var (center, limit) = Footing(site, room);
        return PlanFor(civ, site, kind, next, center, IsHeart(site, room), limit).Count >= BuildingPlan.Need(next);
    }

    /// <summary>Stations a monument wants: one more than its rank, as many as fit inside its edge (a cell of walkway round each).</summary>
    protected static int StationsWanted(Room room)
    {
        int inner = 0;
        foreach (var c in room.Cells)
            if (!Edge(room.CellSet, c)) inner++;
        return Math.Max(1, Math.Min(1 + room.MonumentRank, inner / 4));
    }

    /// <summary>A building step: what it costs and what it does (false when there was nowhere to do it).</summary>
    public readonly record struct Step(string What, float Cost, Func<ColonySim, Civilizations, Civilization, CivSite, bool> Act);

    /// <summary>
    /// What a site builds next, from what it lacks: a hall when its halls fill up (or it has none); a bigger monument when
    /// floor is all that holds its next rank back; another station when it has fewer than its rank and one; a second (and
    /// later third) culture once its heart is rank II (prouder peoples sooner); walls round a monument if it walls;
    /// otherwise a hall ahead of need. Null: nothing wanted today.
    /// </summary>
    public virtual Step? NextStep(ColonySim sim, Civilization civ, CivSite site)
    {
        var civs = sim.Civs;
        var heart = site.Heart(sim);
        if (heart is null)
            return Resting(civs, site, "heart") ? null : new Step("heart", Balance.CivCultureCost, (s, cs, c, st) => Rebuild(s, cs, c, st));
        int housed = site.Folk(sim), capacity = site.Capacity(sim);
        float full = capacity == 0 ? 1f : housed / (float)capacity;
        bool hallRests = Resting(civs, site, "hall");
        if ((capacity == 0 || full > 0.72f) && !hallRests) return new Step("hall", Balance.CivHallCost, (s, cs, c, st) => TryHall(s, cs, c, st));
        var folk = sim.Factions[civ.Faction].Folk;
        foreach (var room in site.Monuments(sim))
        {
            if (folk.SiteOf(room) is null || room.MonumentRank >= Math.Min(Culture.MaxRank, civ.People.MaxRank)) continue;
            int next = room.MonumentRank;
            bool floorShort = room.Cells.Count < Balance.MonumentCells[next];
            bool nearly = room.Made >= Balance.MonumentMade[next] * 0.6f;
            int id = room.Id;
            if (floorShort && nearly && CanGrow(civ, site, room) && !Resting(civs, site, $"grow {id}"))
                return new Step($"grow {id}", Balance.CivGrowCost, (s, cs, c, st) => GrowMonument(s, cs, c, st, id));
            if (room.Count(PartRole.Machine) < StationsWanted(room) && !Resting(civs, site, $"station {id}"))
                return new Step($"station {id}", Balance.CivStationCost, (s, cs, c, st) => AddStation(s, c, st, s.Rooms.ById(id)));
        }
        int rank = heart.MonumentRank, cultures = site.Monuments(sim).Count;
        if (rank >= 2 && cultures < 1 + (rank - 1) / 2 + (civ.Pride > 0.7f ? 1 : 0) && cultures < 4 && !Resting(civs, site, "culture"))
            return new Step("culture", Balance.CivCultureCost, (s, cs, c, st) => TryCulture(s, cs, c, st));
        if (site.Monuments(sim).FirstOrDefault(m => !WallsWhole(sim, site, m)) is { } open)
            return new Step("walls", Balance.CivWallCost, (s, cs, c, st) => { WallMonument(s, c, st, open); return true; });
        if (site.Monuments(sim).FirstOrDefault(m => !Storeyed(sim, civ, site, m)) is { } low)
            return new Step("storeys", Balance.CivWallCost, (s, cs, c, st) => { RaiseStoreys(s, c, st, low); return true; });
        // Its ways round the halls: fields to feed them, workshops of its trades, yards for what they make.
        int halls = site.Halls(sim).Count, fields = site.Count(CivWorkKind.Field), shops = site.Count(CivWorkKind.Workshop);
        if (fields < FieldsWanted(civ, halls) && !Resting(civs, site, "field"))
            return new Step("field", Balance.CivFieldCost, (s, cs, c, st) => TryField(s, cs, c, st));
        if (shops < WorkshopsWanted(civ, rank) && !Resting(civs, site, "workshop"))
            return new Step("workshop", Balance.CivWorkshopCost, (s, cs, c, st) => TryWorkshop(s, cs, c, st));
        if (site.Count(CivWorkKind.Yard) < YardsWanted(shops, fields) && !Resting(civs, site, "yard"))
            return new Step("yard", Balance.CivYardCost, (s, cs, c, st) => TryYard(s, cs, c, st));
        if (full > 0.5f && !hallRests) return new Step("hall", Balance.CivHallCost, (s, cs, c, st) => TryHall(s, cs, c, st));
        return null;
    }

    /// <summary>A site whose heart is gone (a cave-in, a dig beneath) raises it again where it stood.</summary>
    protected virtual bool Rebuild(ColonySim sim, Civilizations civs, Civilization civ, CivSite site)
    {
        var kind = ChooseCulture(sim, civ, site, []);
        var room = MarkMonument(sim, civ, site, kind, site.Center, PlanFor(civ, site, kind, 1, site.Center, heart: true, Balance.CivCoreRadius - 1));
        if (room is null) return false;
        site.RoomIds.Remove(room.Id);
        site.RoomIds.Insert(0, room.Id);
        AddStation(sim, civ, site, room);
        return true;
    }

    /// <summary>Whether a monument may rise: everything its next rank asks is met, the keystone stood in for by the site's
    /// industry (its people make their own).</summary>
    public virtual bool RankReady(ColonySim sim, Folk folk, FolkSite s, CivSite site)
    {
        if (s.Kind is null || s.Rank >= Math.Min(Culture.MaxRank, sim.Civs.OfFaction(s.Room.Faction)?.People.MaxRank ?? Culture.MaxRank) || !s.Built) return false;
        foreach (var need in folk.NextRank(sim, s))
        {
            if (need.Keystone) { if (site.Industry < Balance.CivKeystoneIndustry * (s.Rank + 1 >= Culture.MaxRank ? 2 : 1)) return false; }
            else if (!need.Met) return false;
        }
        return true;
    }

    /// <summary>Spends a monument's store on perks its people favour (rolled per site), cheapest levels first.</summary>
    public virtual void BuyPerks(ColonySim sim, Civilization civ, Folk folk, FolkSite s)
    {
        if (s.Kind is not { } kind) return;
        for (int tries = 0; tries < 4; tries++)
        {
            int pick = -1;
            float best = 0;
            for (int i = 0; i < kind.Perks.Count; i++)
            {
                int level = s.Room.PerkLevel(i);
                if (level >= s.Rank || s.Room.Store < CulturePerk.Cost(level + 1)) continue;
                float weight = (1 + civ.People.Perks[(int)kind.Perks[i].Gift]) * (0.75f + 0.5f * Roll(civ.Seed, s.Room.Id, i, 0x9e7)) / (1 + level);
                if (weight > best) { best = weight; pick = i; }
            }
            if (pick < 0) return;
            folk.BuyPerk(sim, s, pick);
        }
    }

    /// <summary>A rank V heart with industry and a full store to spare becomes its kind's great work, if nobody has it.</summary>
    public virtual void TryGreatWork(ColonySim sim, Civilization civ, Folk folk, FolkSite s, CivSite site)
    {
        if (s.Kind?.Great is not { } great || s.Room.Great || s.Rank < Culture.MaxRank) return;
        if (site.Industry < Balance.CivGreatIndustry || s.Room.Store < great.Store) return;
        foreach (var r in sim.Rooms.All)
            if (r.Great && r.Type == s.Room.Type) return;
        folk.MakeGreat(sim, s);
    }

    // ---- Building steps -------------------------------------------------------------------------------------------

    /// <summary>The hall a site falls back on where its rolled one fits nowhere.</summary>
    protected static readonly (int W, int D) SmallHall = (5, 4);

    /// <summary>A hall along its roads: the plot's size from the site's density, placed on the side of a road where the
    /// ground is level and free, nearer the heart the less it spreads, and within its heart's sphere. A delving people's
    /// hall is smaller on the street with an undercroft dug beneath (<see cref="DigUndercroft"/>): its folk live half
    /// underground, and its site stays compact.</summary>
    public virtual bool TryHall(ColonySim sim, Civilizations civs, Civilization civ, CivSite site)
    {
        int seed = civ.Seed * 17 + site.Id * 131 + site.Steps;
        int w = 4 + (int)MathF.Round(site.Density * 4) + (int)(Roll(seed, 1, 0, 0xa11) * 3);
        int d = 4 + (int)MathF.Round(site.Density * 3) + (int)(Roll(seed, 2, 0, 0xa11) * 2);
        if (civ.People.Delve > 0) { w = Math.Max(SmallHall.W, w * 3 / 4); d = Math.Max(SmallHall.D, d * 3 / 4); }
        if (civ.Style == CivStyle.Sky) w = d = Math.Max(w, d) | 1; // round, odd across: a middle column
        bool built = Plot(sim, civs, civ, site, Catalog.Hall!, w, d, out _)
                     // Rough ground: a small hall rather than none (a site with no hall never fills, and is abandoned).
                     || ((w > SmallHall.W || d > SmallHall.D) && Plot(sim, civs, civ, site, Catalog.Hall!, SmallHall.W, SmallHall.D, out _));
        // A site with no hall at all (its short streets on rough ground) leads more streets out until one takes it: an
        // empty site would be abandoned.
        for (int tries = 0; !built && tries < 4 && site.Halls(sim).Count == 0; tries++)
        {
            ExtendRoads(sim, civs, site);
            built = Plot(sim, civs, civ, site, Catalog.Hall!, SmallHall.W, SmallHall.D, out _);
        }
        if (built && site.RoomIds.Count > 0 && sim.Rooms.ById(site.RoomIds[^1]) is { Type.IsHall: true } hall) DigUndercroft(sim, civ, site, hall);
        return built;
    }

    /// <summary>Another cultural site, on a plot of its own along the roads, room left round it to grow: as big a plot as
    /// the land gives (13, 11 or 9 across), so its form can stand as it rises.</summary>
    public virtual bool TryCulture(ColonySim sim, Civilizations civs, Civilization civ, CivSite site)
    {
        var have = site.Monuments(sim).Select(r => r.Type.Culture!).ToList();
        var kind = ChooseCulture(sim, civ, site, have);
        (int X0, int Y0, int X1, int Y1) box = default;
        bool found = false;
        foreach (int size in new[] { 13, 11, 9 })
            if (Plot(sim, civs, civ, site, null, size, size, out box, dry: true)) { found = true; break; } // (a monument on dry ground)
        if (!found) return false;
        var center = new TilePos((box.X0 + box.X1) / 2, (box.Y0 + box.Y1) / 2, 0);
        int limit = Math.Min(box.X1 - box.X0, box.Y1 - box.Y0) / 2;
        var room = MarkMonument(sim, civ, site, kind, center, PlanFor(civ, site, kind, 1, center, heart: false, limit));
        if (room is null) return false;
        AddStation(sim, civ, site, room);
        WallMonument(sim, civ, site, room);
        RaiseStoreys(sim, civ, site, room);
        return true;
    }

    // ---- Champions ---------------------------------------------------------------------------------------------------

    /// <summary>Champions a site wants: its people's number, one more every two ranks, one more at the capital; none for
    /// wild folk.</summary>
    public virtual int ChampionsWanted(ColonySim sim, Civilization civ, CivSite site) =>
        civ.People.Champions <= 0 ? 0 : civ.People.Champions + site.Rank(sim) / 2 + (civ.SiteList.Count > 0 && civ.SiteList[0] == site ? 1 : 0);

    /// <summary>
    /// A site's champions: the fallen struck off; one more comes (at its heart) on a day it has fewer than it wants. They
    /// are colonists of its race and civilization, as learned as its heart's rank, with no needs (their people keep
    /// them), always on guard (drafted): they fight what comes and walk the site's rounds (<see cref="Round"/>).
    /// </summary>
    public virtual void Champions(ColonySim sim, Civilizations civs, Civilization civ, CivSite site)
    {
        site.ChampionIds.RemoveAll(id => ChampionOf(sim, id) is null);
        foreach (int id in site.ChampionIds)
            if (ChampionOf(sim, id) is { } c) Arm(sim, civ, site, c);
        if (site.ChampionIds.Count + civs.Wars.AwayFrom(site) >= ChampionsWanted(sim, civ, site) || ChampionSpot(sim, site) is not { } at) return;
        int education = Math.Clamp(site.Rank(sim) - 1, 0, Catalog.EducationLevels.Count - 1);
        var champion = sim.AddColonist(sim.NameFor(civ.Faction, civ.Seed + site.Id * 31, sim.ColonistsEver), at, education, noNeeds: true, faction: civ.Faction);
        champion.SetDrafted(sim, true);
        Arm(sim, civ, site, champion);
        site.ChampionIds.Add(champion.Id);
    }

    /// <summary>Where a champion comes (or comes home) to: the free standing cell of its site's heart nearest its centre.</summary>
    public virtual TilePos? ChampionSpot(ColonySim sim, CivSite site)
    {
        if (site.Heart(sim) is not { } heart) return null;
        TilePos? at = null;
        int best = int.MaxValue;
        foreach (var c in heart.Cells)
        {
            if (!Movement.IsStandable(sim.World, c) || sim.Rooms.PartAt(c) != null) continue;
            int d = Math.Abs(c.X - site.Center.X) + Math.Abs(c.Y - site.Center.Y);
            if (d < best || (d == best && (c.Y, c.X).CompareTo((at!.Value.Y, at.Value.X)) < 0)) { best = d; at = c; }
        }
        return at;
    }

    /// <summary>
    /// A champion's arms, by its site's rank (given by its people, never dropped for an upgrade): a spear and a padded
    /// jerkin at first; a sword and wooden shield from rank II; plate and an iron shield from rank III; from rank IV a
    /// war axe for one in three. One in four carries a bow instead, from rank II. Better armour it already has is kept.
    /// </summary>
    public virtual void Arm(ColonySim sim, Civilization civ, CivSite site, Colonist champion)
    {
        int rank = Math.Max(1, site.Rank(sim));
        float roll = Roll(champion.Id, civ.Seed, 0, 0xa4e);
        string weapon = rank >= 2 && roll < 0.25f ? "bow" : rank >= 4 && roll < 0.58f ? "war_axe" : rank >= 2 ? "sword" : "spear";
        string body = rank >= 3 ? "plate_armor" : "padded_jerkin";
        string? shield = rank >= 3 ? "iron_shield" : rank >= 2 ? "wooden_shield" : null;
        var w = Catalog.Item(weapon);
        var b = Catalog.Item(body);
        Items.ItemType? s = shield is null ? null : Catalog.Item(shield);
        champion.Kit(w,
            champion.Armour is { } ha && ha.Def.Protect >= b.Def.Protect ? ha : b,
            s is null ? champion.Shield : champion.Shield is { } hs && hs.Def.Block >= s.Value.Def.Block ? hs : s);
    }

    /// <summary>A levy's arms, by its site's rank: a spear; a padded jerkin from rank III; a wooden shield from rank IV.</summary>
    public virtual (Items.ItemType? Weapon, Items.ItemType? Armour, Items.ItemType? Shield) LevyArms(ColonySim sim, CivSite site)
    {
        int rank = Math.Max(1, site.Rank(sim));
        return (Catalog.Item("spear"), rank >= 3 ? Catalog.Item("padded_jerkin") : null, rank >= 4 ? Catalog.Item("wooden_shield") : null);
    }

    /// <summary>A champion of a civilization by id (alive), or null.</summary>
    public static Colonist? ChampionOf(ColonySim sim, int id)
    {
        foreach (var c in sim.Colonists)
            if (c.Id == id) return c.Dead ? null : c;
        return null;
    }

    /// <summary>
    /// A champion's round (every <see cref="Balance.CivChampionRound"/> ticks, on its own beat): what it does next by the hour
    /// and a roll (docs/design/civilizations.md, Champions at work). By day it works a station in one of the site's workshops
    /// or a row of one of its fields (it stands there working until its next round), walks a patrol to the far end of a street,
    /// or hunts a beast grazing near the site; in the evening it gathers at a monument or a market; at night it keeps to the
    /// heart. Drafted throughout, so it answers a fight at once.
    /// </summary>
    public virtual void Round(ColonySim sim, Civilization civ, CivSite site, Colonist champion)
    {
        int seed = (int)(sim.Tick / Balance.CivChampionRound);
        long until = sim.Tick + Balance.CivChampionRound - 30;
        int hour = (int)(sim.Tick % Balance.Day * 24 / Balance.Day);
        float pick = Roll(champion.Id, seed, site.Id, 0xc4a);
        if (!champion.Drafted) champion.SetDrafted(sim, true);
        var rooms = site.Rooms(sim);
        if (hour < 6 || hour >= 22)
        {
            if (site.Heart(sim) is { } heart && Stand(sim, heart, champion, seed)) return; // the night at the heart
        }
        else if (hour >= 18)
        {
            var gather = rooms.Where(r => r.Type.IsCulture || r.Type.IsMarket).ToList();
            if (gather.Count > 0 && Stand(sim, gather[(int)(Roll(champion.Id, seed, 4, 0xc4b) * gather.Count) % gather.Count], champion, seed)) return;
        }
        else
        {
            if (pick < 0.4f && AtStation(sim, site, champion, seed, until)) return;
            if (pick < 0.55f && InField(sim, site, champion, seed, until)) return;
            if (pick < 0.7f && Hunt(sim, site, champion)) return;
        }
        if (site.PavedCells.Count > 0) // a patrol: on to a street, far ends first
        {
            var to = site.PavedCells[(int)(Roll(champion.Id, seed, 3, 0xc4b) * site.PavedCells.Count) % site.PavedCells.Count];
            if (Movement.IsStandable(sim.World, to)) champion.OrderMove(to);
        }
    }

    /// <summary>Stands it somewhere in a room (a free floor cell, rolled).</summary>
    private static bool Stand(ColonySim sim, Room room, Colonist champion, int seed)
    {
        var cells = room.Cells.Where(c => Movement.IsStandable(sim.World, c) && sim.Rooms.PartAt(c) == null).OrderBy(c => (c.Z, c.Y, c.X)).ToList();
        if (cells.Count == 0) return false;
        champion.OrderMove(cells[(int)(Roll(champion.Id, seed, 2, 0xc4b) * cells.Count) % cells.Count]);
        return true;
    }

    /// <summary>To a station in one of the site's workshops, to work at it: beside the station, facing it.</summary>
    private static bool AtStation(ColonySim sim, CivSite site, Colonist champion, int seed, long until)
    {
        var shops = site.WorkList.Where(w => w.Kind == CivWorkKind.Workshop && sim.Rooms.ById(w.What) is not null).ToList();
        if (shops.Count == 0) return false;
        var room = sim.Rooms.ById(shops[(int)(Roll(champion.Id, seed, 5, 0xc4b) * shops.Count) % shops.Count].What)!;
        var stations = room.PartsWithRole(PartRole.Machine).ToList();
        if (stations.Count == 0) return false;
        var station = stations[(int)(Roll(champion.Id, seed, 6, 0xc4b) * stations.Count) % stations.Count];
        foreach (var cell in station.Cells.OrderBy(c => (c.Z, c.Y, c.X)))
            foreach (var (dx, dy) in Sides4)
            {
                var spot = cell.Offset(dx, dy, 0);
                if (!room.CellSet.Contains(spot) || sim.Rooms.PartAt(spot) != null || !Movement.IsStandable(sim.World, spot)) continue;
                champion.OrderDuty(spot, cell, until);
                return true;
            }
        return false;
    }


    private static readonly (int Dx, int Dy)[] Sides4 = [(0, 1), (1, 0), (0, -1), (-1, 0)];

    /// <summary>To a row of one of the site's fields, to work it: on a cell of it, working the next one along.</summary>
    private static bool InField(ColonySim sim, CivSite site, Colonist champion, int seed, long until)
    {
        var fields = site.WorkList.Where(w => w.Kind == CivWorkKind.Field).ToList();
        if (fields.Count == 0) return false;
        var f = fields[(int)(Roll(champion.Id, seed, 7, 0xc4b) * fields.Count) % fields.Count];
        int x = f.X0 + (int)(Roll(champion.Id, seed, 8, 0xc4b) * (f.X1 - f.X0 + 1)) % (f.X1 - f.X0 + 1);
        int y = f.Y0 + (int)(Roll(champion.Id, seed, 9, 0xc4b) * (f.Y1 - f.Y0 + 1)) % (f.Y1 - f.Y0 + 1);
        var spot = new TilePos(x, y, Surface(sim, x, y) + 1);
        if (!Movement.IsStandable(sim.World, spot)) return false;
        int nx = x < f.X1 ? x + 1 : x - 1;
        champion.OrderDuty(spot, new TilePos(nx, y, spot.Z), until);
        return true;
    }

    /// <summary>After a beast grazing near the site (prey, on land, within <see cref="Balance.CivHuntReach"/> of its heart),
    /// the nearest; it chases it until it is slain or gone.</summary>
    private static bool Hunt(ColonySim sim, CivSite site, Colonist champion)
    {
        Nature.Animal? best = null;
        int bestD = Balance.CivHuntReach + 1;
        foreach (var a in sim.Wildlife.All)
        {
            if (a.Dead || !a.Kind.IsPrey || a.Kind.IsAquatic || Math.Abs(a.Position.Z - site.Center.Z) > 4) continue;
            int d = Math.Max(Math.Abs(a.Position.X - site.Center.X), Math.Abs(a.Position.Y - site.Center.Y));
            if (d < bestD || d == bestD && best != null && a.Id < best.Id) { bestD = d; best = a; }
        }
        if (best is null) return false;
        champion.OrderHunt(best.Id);
        return true;
    }

    // ---- Its ways round the halls: fields, workshops, yards ------------------------------------------------------------

    /// <summary>Fields a site wants: by its halls and how much its people farm (one at least, if they farm at all).</summary>
    protected virtual int FieldsWanted(Civilization civ, int halls) =>
        civ.People.Farming <= 0 ? 0 : Math.Max(1, (int)MathF.Round(halls * civ.People.Farming * 1.5f));

    /// <summary>Workshops a site wants: one a rank of its heart.</summary>
    protected virtual int WorkshopsWanted(Civilization civ, int rank) => Math.Max(1, rank);

    /// <summary>Store yards a site wants: one for every two workshops, and one for every four fields.</summary>
    protected virtual int YardsWanted(int shops, int fields) => (shops + 1) / 2 + fields / 4;

    /// <summary>A field on the edge of the site (the far end of its roads), on good soil, of one crop its people sow
    /// (weighted, rolled): real farm plots of its faction, sown at once at staggered growth so it looks long worked.</summary>
    public virtual bool TryField(ColonySim sim, Civilizations civs, Civilization civ, CivSite site)
    {
        int seed = civ.Seed * 23 + site.Id * 389 + site.Steps;
        int w = 5 + (int)MathF.Round((1 - site.Density) * 3) + (int)(Roll(seed, 1, 0, 0xf1e) * 3);
        int d = 4 + (int)(Roll(seed, 2, 0, 0xf1e) * 3);
        if (!Plot(sim, civs, civ, site, null, w, d, out var box, outskirts: true, fertile: true)) return false;
        var crop = Nature.Farms.Crops[Pick(civ.People.Crops, seed, 0xf1f)];
        Clear(sim, box.X0, box.Y0, box.X1, box.Y1);
        int lo = int.MaxValue, hi = int.MinValue;
        for (int y = box.Y0; y <= box.Y1; y++)
        for (int x = box.X0; x <= box.X1; x++)
        {
            int s = Surface(sim, x, y);
            lo = Math.Min(lo, s);
            hi = Math.Max(hi, s);
        }
        sim.Farms.AddFloorBox(crop, new TilePos(box.X0, box.Y0, lo), new TilePos(box.X1, box.Y1, hi), civ.Faction);
        // Sown already, the field at one stage of growth with a little give from row to row.
        float stage = Roll(seed, 3, 0, 0xf1e);
        for (int y = box.Y0; y <= box.Y1; y++)
        for (int x = box.X0; x <= box.X1; x++)
        {
            var cell = new TilePos(x, y, Surface(sim, x, y) + 1);
            if (!sim.Farms.Contains(cell)) continue;
            float g = Math.Clamp(stage + (Roll(seed, x, y, 0xf20) - 0.5f) * 0.3f, 0.05f, 1f);
            sim.Flora.Add(new Nature.Plant(cell, crop, (byte)(g * 255), (byte)(Noise.Hash(x, y, cell.Z, 0xFA2) * 255)));
        }
        site.WorkList.Add(new CivWork(CivWorkKind.Field, box.X0, box.Y0, box.X1, box.Y1, (int)crop));
        return true;
    }

    /// <summary>A workshop of one of its people's trades (weighted, rolled; one it lacks first): a room of its faction
    /// along the roads, floored, with a station (two once its heart is rank III), walled if the site walls.</summary>
    public virtual bool TryWorkshop(ColonySim sim, Civilizations civs, Civilization civ, CivSite site)
    {
        int seed = civ.Seed * 29 + site.Id * 433 + site.Steps;
        var trades = (float[])civ.People.Trades.Clone();
        foreach (var work in site.WorkList)
            if (work.Kind == CivWorkKind.Workshop && sim.Rooms.ById(work.What) is { } had)
            {
                int i = IndexOf(Catalog.Workshops, had.Type);
                if (i >= 0) trades[i] *= 0.1f; // one of each before a second
            }
        var type = Catalog.Workshops[Pick(trades, seed, 0x3b0)];
        int w = 5 + (int)(Roll(seed, 1, 0, 0x3b1) * 3), d = 4 + (int)(Roll(seed, 2, 0, 0x3b1) * 2);
        if (civ.Style == CivStyle.Sky) w = d = Math.Max(w, d) | 1;
        if (!Plot(sim, civs, civ, site, type, w, d, out var box)) return false;
        var room = site.RoomIds.Count > 0 ? sim.Rooms.ById(site.RoomIds[^1]) : null;
        if (room is null || room.Type != type) return false;
        int rank = site.Rank(sim);
        PlaceStation(sim, civ, room, type.Stations[0], 1 + rank / 2);
        if (rank >= 3) PlaceStation(sim, civ, room, type.Stations[type.Stations.Count > 1 ? 1 : 0], 1 + rank / 3);
        BuildWorkshop(sim, civ, site, room, box, seed); // a workshop is a building: walled and roofed (some L-shaped, some of two storeys)
        site.WorkList.Add(new CivWork(CivWorkKind.Workshop, box.X0, box.Y0, box.X1, box.Y1, room.Id));
        return true;
    }

    /// <summary>A store yard along the roads, packed with the road's paving, its piles stocked from what the site makes.</summary>
    public virtual bool TryYard(ColonySim sim, Civilizations civs, Civilization civ, CivSite site)
    {
        int seed = civ.Seed * 31 + site.Id * 499 + site.Steps;
        int w = 3 + (int)(Roll(seed, 1, 0, 0x7a2) * 3), d = 2 + (int)(Roll(seed, 2, 0, 0x7a2) * 2);
        if (!Plot(sim, civs, civ, site, null, w, d, out var box)) return false;
        Clear(sim, box.X0, box.Y0, box.X1, box.Y1);
        for (int y = box.Y0; y <= box.Y1; y++)
        for (int x = box.X0; x <= box.X1; x++)
            sim.World.SetFloor(new TilePos(x, y, Surface(sim, x, y) + 1), site.Road);
        var yard = new CivWork(CivWorkKind.Yard, box.X0, box.Y0, box.X1, box.Y1, 0);
        site.WorkList.Add(yard);
        Stock(sim, civs, civ, site, yard, all: true, seed);
        return true;
    }

    /// <summary>
    /// What a site's yards show: the goods its workshops make and use (no higher a tier than its heart's rank and one) and
    /// what its fields bear; logs and stone if it makes nothing yet.
    /// </summary>
    public virtual List<Items.ItemType> GoodsOf(ColonySim sim, CivSite site)
    {
        var list = new List<Items.ItemType>();
        int top = site.Rank(sim) + 1;
        void Add(Items.ItemType t)
        {
            if (t.Def.Kind == Items.ItemKind.Good && t.Def.Tier <= top && !list.Contains(t)) list.Add(t);
        }
        foreach (var work in site.WorkList)
        {
            if (work.Kind == CivWorkKind.Field && Nature.PlantInfo.Harvest((Nature.PlantKind)work.What) is { } crop) Add(crop);
            if (work.Kind != CivWorkKind.Workshop || sim.Rooms.ById(work.What) is not { } room) continue;
            foreach (var recipe in room.Type.Recipes)
            {
                if (recipe.Output.Def.Kind != Items.ItemKind.Good || recipe.Output.Def.Tier > top) continue;
                Add(recipe.Output);
                foreach (var input in recipe.Inputs) Add(input.Item);
            }
        }
        // What its monuments' stations use (it keeps them in), and the staples of any site: a rank III hold with one field
        // and no workshop sold only grain (a playtest).
        foreach (var room in site.Monuments(sim))
            foreach (var recipe in room.Type.Recipes)
                foreach (var input in recipe.Inputs) Add(input.Item);
        if (list.Count < 4) { Add(Items.ItemType.Log); Add(Items.ItemType.Stone); Add(Items.ItemType.Fiber); }
        return list;
    }

    /// <summary>Stocks a yard: rows of piles of a kind each (a row: one good), some cells bare. With <paramref name="all"/>
    /// every cell is rolled; otherwise one, so its piles come and go a little day by day.</summary>
    protected void Stock(ColonySim sim, Civilizations civs, Civilization civ, CivSite site, CivWork yard, bool all, int seed)
    {
        var goods = GoodsOf(sim, site);
        bool rows = yard.X1 - yard.X0 >= yard.Y1 - yard.Y0;
        int cells = (yard.X1 - yard.X0 + 1) * (yard.Y1 - yard.Y0 + 1);
        int only = all ? -1 : (int)(Roll(seed, yard.X0, yard.Y0, 0x7a3) * cells);
        int k = 0;
        for (int y = yard.Y0; y <= yard.Y1; y++)
        for (int x = yard.X0; x <= yard.X1; x++, k++)
        {
            if (only >= 0 && k != only) continue;
            var cell = new TilePos(x, y, Surface(sim, x, y) + 1);
            site.GoodsList.RemoveAll(g => g.Cell.X == x && g.Cell.Y == y);
            if (Roll(seed, x, y, 0x7a4) < 0.2f) continue; // bare
            int row = rows ? y - yard.Y0 : x - yard.X0;
            var type = goods[(int)(Roll(seed / 7 + yard.X0 * 3 + yard.Y0, row, 0, 0x7a5) * goods.Count) % goods.Count];
            byte fill = (byte)(60 + Roll(seed, x, y, 0x7a6) * 195);
            site.GoodsList.Add(new CivGoods(cell, (ushort)type.Index, fill));
        }
        civs.GoodsChanged();
    }

    /// <summary>A day in its yards: a pile in each taken, brought or topped up.</summary>
    public virtual void Restock(ColonySim sim, Civilizations civs, Civilization civ, CivSite site)
    {
        foreach (var work in site.WorkList)
            if (work.Kind == CivWorkKind.Yard) Stock(sim, civs, civ, site, work, all: false, civ.Seed * 37 + site.Id * 11 + civs.Day * 101);
    }

    /// <summary>A weighted pick (by <paramref name="weights"/>, each scaled by a roll).</summary>
    protected static int Pick(float[] weights, int seed, int salt)
    {
        int best = 0;
        float bestScore = -1;
        for (int i = 0; i < weights.Length; i++)
        {
            if (weights[i] <= 0) continue;
            float score = weights[i] * (0.4f + Roll(seed, i, 0, salt));
            if (score > bestScore) { bestScore = score; best = i; }
        }
        return best;
    }

    private static int IndexOf(IReadOnlyList<RoomType> list, RoomType t)
    {
        for (int i = 0; i < list.Count; i++)
            if (list[i] == t) return i;
        return -1;
    }

    /// <summary>The road cell nearest a plot's middle (the street it fronts).</summary>
    protected static TilePos NearestRoad(CivSite site, (int X0, int Y0, int X1, int Y1) box)
    {
        int mx = (box.X0 + box.X1) / 2, my = (box.Y0 + box.Y1) / 2;
        TilePos best = site.Center;
        int bestD = int.MaxValue;
        foreach (var r in site.RoadCells)
        {
            int d = Math.Abs(r.X - mx) + Math.Abs(r.Y - my);
            if (d < bestD) { bestD = d; best = r; }
        }
        return best;
    }

    /// <summary>Grows a monument a size: its kind's plan for the next rank laid round its footing (its old floor outside
    /// the new plan taken up and paved), its walls and storeys rebuilt round the new shape.</summary>
    public virtual bool GrowMonument(ColonySim sim, Civilizations civs, Civilization civ, CivSite site, int roomId)
    {
        if (sim.Rooms.ById(roomId) is not { Type.Culture: { } kind } room) return false;
        int next = Math.Min(Culture.MaxRank, room.MonumentRank + 1);
        bool heart = IsHeart(site, room);
        var (center, limit) = Footing(site, room);
        var plan = PlanFor(civ, site, kind, next, center, heart, limit);
        if (plan.Count < BuildingPlan.Need(next)) return false; // its form (or a block) won't fit its plot
        ClearStoreys(sim, room); // before the new plan is painted: its decks would be painted in as floor
        ClearWalls(sim, room);
        int before = room.Cells.Count;
        MarkMonument(sim, civ, site, kind, center, plan);
        var grown = sim.Rooms.ById(roomId) ?? room;
        TrimToPlan(sim, site, grown, plan, center);
        WallMonument(sim, civ, site, grown);
        RaiseStoreys(sim, civ, site, grown);
        if (heart) PavePlaza(sim, civs, site, grown);
        return grown.Cells.Count > before;
    }

    /// <summary>Another station in a monument: its kind's stations in turn, larger as it rises, kept off its edge.</summary>
    public virtual bool AddStation(ColonySim sim, Civilization civ, CivSite site, Room? room)
    {
        if (room is not { Type.Culture: { } kind }) return false;
        var types = kind.Room.Stations;
        if (types.Count == 0) return false;
        int have = room.Count(PartRole.Machine);
        return PlaceStation(sim, civ, room, types[have % types.Count], 1 + room.MonumentRank / 2);
    }

    /// <summary>A built station of a type in a room, as large as fits up to <paramref name="maxSize"/>, kept off its edge
    /// (a cell of walkway round it), at a rolled spot.</summary>
    protected static bool PlaceStation(ColonySim sim, Civilization civ, Room room, PartType type, int maxSize)
    {
        int have = room.Count(PartRole.Machine);
        var cells = room.Cells.OrderBy(c => (c.Z, c.Y, c.X)).ToList();
        var inside = room.CellSet;
        int start = (int)(Roll(civ.Seed, room.Id, have, 0x57a) * cells.Count);
        for (int size = Math.Min(PartInfo.Sizes(type), maxSize); size >= 1; size--)
            for (int k = 0; k < cells.Count; k++)
            {
                var origin = cells[(start + k) % cells.Count];
                foreach (bool rotated in new[] { false, true })
                {
                    var foot = Rooms.Footprint(type, origin, rotated, size);
                    bool clear = true;
                    foreach (var c in foot)
                        if (!inside.Contains(c) || Edge(inside, c) || TileInfo.IsStair(sim.World.Get(c))) { clear = false; break; }
                    if (!clear || sim.Rooms.CanPlace(type, origin, rotated, size) != null) continue;
                    var part = sim.Rooms.Place(type, origin, rotated, size);
                    if (part is null) continue;
                    sim.Rooms.CompleteConstruction(part);
                    return true;
                }
            }
        return false;
    }

    private static bool Edge(HashSet<TilePos> inside, TilePos c)
    {
        foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            if (!inside.Contains(c.Offset(dx, dy, 0))) return true;
        return false;
    }

    // ---- Plots along the roads -------------------------------------------------------------------------------------

    /// <summary>
    /// Finds a plot of <paramref name="w"/> by <paramref name="d"/> beside a road (along it by w, back from it by d): level
    /// (a step at most), dry, free of anyone's rooms, zones and plots (a tile clear between plots), within reach of the
    /// heart and outside rivals' culture. Of the plots that fit, the one nearest the heart wins, loosened by the site's
    /// spread and a roll. With a <paramref name="type"/>, marks it out (its woods cleared); either way the plot is taken.
    /// </summary>
    protected bool Plot(ColonySim sim, Civilizations civs, Civilization civ, CivSite site, RoomType? type, int w, int d, out (int X0, int Y0, int X1, int Y1) box,
        bool outskirts = false, bool fertile = false, bool dry = false)
    {
        box = default;
        int n = site.RoadCells.Count;
        if (n == 0) return false;
        int rank = Math.Max(1, site.Rank(sim));
        float reach = Math.Max(20f, Culture.Reach(rank) * (0.45f + 0.45f * site.Spread));
        int seed = civ.Seed * 7 + site.Id * 977 + site.Steps;
        int start = (int)(Roll(seed, 3, 0, 0x910) * n);
        float bestScore = float.MaxValue;
        // The edge of what it has built (its plots past the heart): fields go just beyond it, so the way to them is short.
        float edge = Balance.CivCoreRadius + 4;
        for (int p = 1; p < site.Plots.Count; p++)
            if (!IsField(site, site.Plots[p])) // the edge of its buildings, not of its fields (else each field drives the next further out)
                edge = MathF.Max(edge, Dist(site.Center.X, site.Center.Y, (site.Plots[p].X0 + site.Plots[p].X1) / 2, (site.Plots[p].Y0 + site.Plots[p].Y1) / 2) + 4);
        bool found = false;
        int tried = 0, front = -1;
        for (int k = 0; k < n && tried < 400; k++)
        {
            int i = (start + k * 5) % n; // every fifth road cell round from a rolled start
            var rc = site.RoadCells[i];
            int dir = site.RoadDirs[i];
            // The two sides of the road: perpendicular to how it runs (a diagonal road: both of its axes).
            foreach (var (sx, sy) in Sides(dir))
            {
                tried++;
                var b = sx != 0
                    ? (X0: sx > 0 ? rc.X + 1 : rc.X - d, Y0: rc.Y - w / 2, X1: sx > 0 ? rc.X + d : rc.X - 1, Y1: rc.Y - w / 2 + w - 1)
                    : (X0: rc.X - w / 2, Y0: sy > 0 ? rc.Y + 1 : rc.Y - d, X1: rc.X - w / 2 + w - 1, Y1: sy > 0 ? rc.Y + d : rc.Y - 1);
                float far = Dist(site.Center.X, site.Center.Y, (b.X0 + b.X1) / 2, (b.Y0 + b.Y1) / 2);
                if (far + Math.Max(w, d) / 2f > reach) continue;
                // Near the heart and on a street already paved (no new road to lay) wins: the site stays compact.
                float score = (outskirts ? MathF.Abs(far - edge) : far * (2.1f - site.Spread)) + (site.RoadPaved[i] ? 0f : 6f) + Roll(seed, i, sx * 3 + sy, 0x911) * 5f;
                if (score >= bestScore) continue;
                // Built up against its neighbours (an alley between) it scores better: blocks, not scattered plots.
                if (!outskirts) score -= Neighbours(civs, b) * 0.35f;
                if (score >= bestScore || !Fits(sim, civs, civ, b, fertile, dry: dry || type is { IsCulture: true })) continue; // (a monument on dry ground: it grows by its plan)
                bestScore = score;
                box = b;
                front = i;
                found = true;
            }
        }
        if (!found) return false;
        civs.Claim(site, box.X0, box.Y0, box.X1, box.Y1);
        PaveTo(sim, site, front, civ.Style == CivStyle.Reef ? k => Torii(sim, civs, site, k) : null);
        if (type is null) return true;
        int z = int.MaxValue, any = int.MaxValue;
        for (int y = box.Y0; y <= box.Y1; y++)
        for (int x = box.X0; x <= box.X1; x++)
        {
            int s = Surface(sim, x, y) + 1;
            any = Math.Min(any, s);
            if (DryFor(sim, civ.People, new TilePos(x, y, s))) z = Math.Min(z, s); // the shore sets the floor (stilts over the water)
        }
        if (z == int.MaxValue) z = any;
        Clear(sim, box.X0, box.Y0, box.X1, box.Y1);
        StiltDecks(sim, box, z);
        if (civ.Style == CivStyle.Sky && !type.IsCulture && Platform(sim, site, box, z, seed, out int raised)) z = raised; // hung in the air
        sim.Rooms.Paint(type, new TilePos(box.X0, box.Y0, z), new TilePos(box.X1, box.Y1, z), civ.Faction);
        var room = FirstRoomIn(sim, type, civ.Faction, box.X0, box.Y0, box.X1, box.Y1, z);
        if (room != null && !site.RoomIds.Contains(room.Id)) site.RoomIds.Add(room.Id);
        return room != null;
    }

    /// <summary>A people of the water builds out over the shallows on stilts: a deck at the floor's level over every column of
    /// the plot whose bed lies a level lower under water, the water running on beneath.</summary>
    private static void StiltDecks(ColonySim sim, (int X0, int Y0, int X1, int Y1) box, int z)
    {
        var w = sim.World;
        for (int y = box.Y0; y <= box.Y1; y++)
        for (int x = box.X0; x <= box.X1; x++)
        {
            var floor = new TilePos(x, y, z);
            if (Surface(sim, x, y) + 2 == z && w.Get(floor) == TileType.Air && Wet(sim, floor.Offset(0, 0, -1))) w.Set(floor, TileType.Deck);
        }
    }

    private static bool IsField(CivSite site, (int X0, int Y0, int X1, int Y1) plot)
    {
        foreach (var w in site.WorkList)
            if (w.Kind == CivWorkKind.Field && w.X0 == plot.X0 && w.Y0 == plot.Y0 && w.X1 == plot.X1 && w.Y1 == plot.Y1) return true;
        return false;
    }

    /// <summary>How many columns of the ring two tiles out round a box (past the alley a plot keeps clear) are taken by
    /// plots: how built up its neighbourhood is (at most 12 counted).</summary>
    private static int Neighbours(Civilizations civs, (int X0, int Y0, int X1, int Y1) b)
    {
        int n = 0;
        for (int x = b.X0 - 2; x <= b.X1 + 2 && n < 12; x += 2)
        {
            if (civs.Claimed(x, b.Y0 - 2, roadsToo: false)) n++;
            if (civs.Claimed(x, b.Y1 + 2, roadsToo: false)) n++;
        }
        for (int y = b.Y0; y <= b.Y1 && n < 12; y += 2)
        {
            if (civs.Claimed(b.X0 - 2, y, roadsToo: false)) n++;
            if (civs.Claimed(b.X1 + 2, y, roadsToo: false)) n++;
        }
        return Math.Min(n, 12);
    }

    private static IEnumerable<(int X, int Y)> Sides(int dir)
    {
        var (dx, dy) = Dirs[dir];
        if (dx == 0) { yield return (1, 0); yield return (-1, 0); }
        else if (dy == 0) { yield return (0, 1); yield return (0, -1); }
        else { yield return (dx, 0); yield return (-dx, 0); yield return (0, dy); yield return (0, -dy); }
    }

    /// <summary>Whether a box of columns can take a plot: every column dry, standable and free, the ground within a step,
    /// a tile clear round it of any other plot or room, and no rival's culture over it.</summary>
    protected bool Fits(ColonySim sim, Civilizations civs, Civilization civ, (int X0, int Y0, int X1, int Y1) b, bool fertile = false, bool dry = false)
    {
        var world = sim.World;
        if (b.X0 < 2 || b.Y0 < 2 || b.X1 >= world.Width - 2 || b.Y1 >= world.Depth - 2) return false;
        int lo = int.MaxValue, hi = int.MinValue, rich = 0;
        int wetLo = int.MaxValue, wetHi = int.MinValue; // the beds of columns under shallow water (a people of the water: stilts)
        for (int y = b.Y0 - 1; y <= b.Y1 + 1; y++)
        for (int x = b.X0 - 1; x <= b.X1 + 1; x++)
        {
            bool inside = x >= b.X0 && x <= b.X1 && y >= b.Y0 && y <= b.Y1;
            if (civs.Claimed(x, y, roadsToo: inside)) return false;
            int s = Surface(sim, x, y);
            var stand = new TilePos(x, y, s + 1);
            if (sim.Rooms.RoomAt(stand) != null || sim.Rooms.RoomAt(stand.Offset(0, 0, 1)) != null) return false;
            if (!inside) continue;
            bool under = civ.People.Underwater; // a people of the deep: its fields under water, everything else as on dry ground
            if (!Movement.IsStandable(world, stand) || (fertile ? Wet(sim, stand) != under : dry ? !DryFor(sim, civ.People, stand) : !Buildable(sim, civ.People, stand))) return false; // (fields on dry ground: crops drown)
            if (!DryFor(sim, civ.People, stand)) { wetLo = Math.Min(wetLo, s); wetHi = Math.Max(wetHi, s); continue; }
            if (sim.Stockpiles.Contains(stand) || sim.Farms.Contains(stand) || sim.Conveyors.Contains(stand)) return false;
            lo = Math.Min(lo, s);
            hi = Math.Max(hi, s);
            if (hi - lo > 1) return false;
            if (fertile && (under ? TileInfo.IsSolid(world.Get(x, y, s)) : TileInfo.IsFertile(world.Get(x, y, s)))) rich++; // (a bed under water: any)
        }
        if (fertile && rich * 10 < (b.X1 - b.X0 + 1) * (b.Y1 - b.Y0 + 1) * 7) return false; // a field wants good soil
        // Out over the shallows (a people of the water): its floor level with the shore, laid on stilts over a bed a level
        // down (see StiltDecks), and the shore flat under the rest. Never all of it in the water.
        if (wetLo != int.MaxValue && (lo == int.MaxValue || hi != lo || wetLo < lo - 1 || wetHi > lo)) return false;
        int z = lo + 1;
        return Folk.BorderBlock(sim, civ.Faction, new TilePos(b.X0, b.Y0, z), new TilePos(b.X1, b.Y1, z)) is null;
    }

    // ---- Roads ---------------------------------------------------------------------------------------------------

    /// <summary>How long a street runs: longer the more the site spreads, each its own. Short: a street is planned a
    /// little ahead of the buildings that will line it.</summary>
    protected virtual int RoadLength(CivSite site, int k) => 6 + (int)(site.Spread * 7) + (int)(Roll(site.Id, k, site.Steps, 0x70ad) * 5);

    /// <summary>The way out of the heart nearest <paramref name="prefer"/> whose first stretch is the most level.</summary>
    protected int BestDirection(ColonySim sim, CivSite site, TilePos at, int prefer)
    {
        int best = prefer;
        float bestCost = float.MaxValue;
        for (int turn = -2; turn <= 2; turn++)
        {
            int dir = (prefer + turn + 8) % 8;
            float cost = Math.Abs(turn) * 0.75f;
            int prev = Surface(sim, at.X, at.Y);
            for (int s = Balance.CivCoreRadius + 1; s <= Balance.CivCoreRadius + 8; s++)
            {
                int x = at.X + Dirs[dir].X * s, y = at.Y + Dirs[dir].Y * s;
                if (!sim.World.InBounds(x, y, 0)) { cost += 50; break; }
                int h = Surface(sim, x, y);
                cost += Math.Abs(h - prev) * 2;
                if (!DryFor(sim, sim.Civs.All[site.Civ].People, new TilePos(x, y, h + 1))) cost += 6;
                prev = h;
            }
            if (cost < bestCost) { bestCost = cost; best = dir; }
        }
        return best;
    }

    /// <summary>Leads a new street off the site's roads: on from the end of one (mostly), or branching off its side.</summary>
    public virtual void ExtendRoads(ColonySim sim, Civilizations civs, CivSite site)
    {
        if (civs.All[site.Civ].Style == CivStyle.Sky) { ExtendRings(sim, civs, site); return; } // rings round the heart
        int n = site.RoadCells.Count;
        int seed = site.Id * 613 + site.Steps * 7 + n;
        if (n == 0)
        {
            int dir = (int)(Roll(seed, 1, 0, 0xe7) * 8);
            int r = Balance.CivCoreRadius + 1;
            LayRoad(sim, civs, site, site.Center.X + Dirs[dir].X * r, site.Center.Y + Dirs[dir].Y * r, dir, RoadLength(site, n), fromCore: true, site.Center, -1);
            return;
        }
        int i = (int)(Roll(seed, 2, 0, 0xe7) * n);
        var from = site.RoadCells[i];
        int run = site.RoadDirs[i];
        bool branch = Roll(seed, 3, 0, 0xe7) < 0.35f + 0.3f * (1 - site.Straightness);
        int d = branch ? (run + (Roll(seed, 4, 0, 0xe7) < 0.5f ? 2 : 6)) % 8 : run;
        LayRoad(sim, civs, site, from.X + Dirs[d].X, from.Y + Dirs[d].Y, d, RoadLength(site, n + site.Steps), fromCore: false, from, i);
        site.Steps++;
    }

    /// <summary>
    /// Plans a street from a column, a step at a time: ahead, or a turn of 45° either way, each step the cheapest of those
    /// by how much it climbs (never more than a level), whether it turns (the straighter the site, the dearer a turn),
    /// and a roll, so it bends round hills and water. Stops at water, cliffs, rooms and others' plots. Nothing is paved
    /// yet: plots are taken along the plan, and the way from each to the heart is paved as it is built (<see cref="PaveTo"/>),
    /// so a site's roads run only between its buildings. <paramref name="parent"/>: the planned cell it leads on from (-1: the heart).
    /// </summary>
    protected void LayRoad(ColonySim sim, Civilizations civs, CivSite site, int x, int y, int dir, int length, bool fromCore, TilePos from, int parent)
    {
        var world = sim.World;
        if (!RoadOk(sim, civs, site, x, y)) return;
        int prev = Surface(sim, from.X, from.Y);
        if (!fromCore && Math.Abs(Surface(sim, x, y) - prev) > 1) return;
        int last = parent;
        PlanCell(sim, civs, site, x, y, dir, ref last);
        for (int i = 1; i < length; i++)
        {
            int h = Surface(sim, x, y);
            int pick = -1;
            float best = float.MaxValue;
            foreach (int turn in new[] { 0, -1, 1 })
            {
                int nd = (dir + turn + 8) % 8;
                int nx = x + Dirs[nd].X, ny = y + Dirs[nd].Y;
                if (!world.InBounds(nx, ny, 0) || !RoadOk(sim, civs, site, nx, ny)) continue;
                int nh = Surface(sim, nx, ny);
                if (Math.Abs(nh - h) > 1) continue;
                float cost = Math.Abs(nh - h) * 1.5f + (turn != 0 ? 0.4f + 2.5f * site.Straightness : 0) + Roll(site.Id, nx, ny, 0x70ad + site.Steps) * 1.2f;
                if (cost < best) { best = cost; pick = nd; }
            }
            if (pick < 0) break;
            var (dx, dy) = Dirs[pick];
            if (dx != 0 && dy != 0)
            {
                // A diagonal step: pave the corner too, so the road stays one walkable strip.
                if (RoadOk(sim, civs, site, x + dx, y) && Math.Abs(Surface(sim, x + dx, y) - h) <= 1) PlanCell(sim, civs, site, x + dx, y, pick, ref last);
                else if (RoadOk(sim, civs, site, x, y + dy) && Math.Abs(Surface(sim, x, y + dy) - h) <= 1) PlanCell(sim, civs, site, x, y + dy, pick, ref last);
                else break;
            }
            x += dx;
            y += dy;
            dir = pick;
            PlanCell(sim, civs, site, x, y, dir, ref last);
        }
    }

    /// <summary>A cell of a planned street, led on from <paramref name="last"/> (which becomes it). Crossing one of its own
    /// streets joins it there; crossing another site's leaves a gap in the plan.</summary>
    private static void PlanCell(ColonySim sim, Civilizations civs, CivSite site, int x, int y, int dir, ref int last)
    {
        if (civs.IsRoad(x, y))
        {
            for (int k = 0; k < site.RoadCells.Count; k++)
                if (site.RoadCells[k].X == x && site.RoadCells[k].Y == y) { last = k; break; }
            return;
        }
        var cell = new TilePos(x, y, Surface(sim, x, y) + 1);
        site.RoadCells.Add(cell);
        site.RoadDirs.Add((byte)dir);
        site.RoadParent.Add(last);
        site.RoadPaved.Add(site.PavedCells.Contains(cell)); // planned over a way paved before (into the heart)
        civs.ClaimRoad(x, y);
        last = site.RoadCells.Count - 1;
    }

    /// <summary>Paves the way from a planned cell back along its street to the paved roads (or into the heart): the road
    /// a new building fronts. Woods cleared, in the site's road material.</summary>
    protected static void PaveTo(ColonySim sim, CivSite site, int i, Action<int>? paved = null)
    {
        for (int guard = 0; i >= 0 && i < site.RoadCells.Count && guard < 4096; guard++)
        {
            if (site.RoadPaved[i]) return;
            site.RoadPaved[i] = true;
            var at = site.RoadCells[i];
            var cell = new TilePos(at.X, at.Y, Surface(sim, at.X, at.Y) + 1);
            site.RoadCells[i] = cell;
            PaveCell(sim, site, cell);
            paved?.Invoke(i);
            int parent = site.RoadParent[i];
            if (parent < 0) { PaveIn(sim, site, cell, site.RoadDirs[i]); return; }
            i = parent;
        }
    }

    /// <summary>A street's first cell joined to the heart: paved straight back toward the centre till it meets a room
    /// (the heart, or its walls' door side) or the ground steps too much.</summary>
    private static void PaveIn(ColonySim sim, CivSite site, TilePos from, int dir)
    {
        var (dx, dy) = Dirs[dir];
        int x = from.X, y = from.Y, h = from.Z - 1;
        for (int s = 0; s < Balance.CivCoreRadius + 2; s++)
        {
            int nx = x - dx, ny = y - dy;
            if (!sim.World.InBounds(nx, ny, 0)) return;
            int nh = Surface(sim, nx, ny);
            var next = new TilePos(nx, ny, nh + 1);
            if (Math.Abs(nh - h) > 1 || sim.Rooms.RoomAt(next) != null) return;
            if (dx != 0 && dy != 0)
            {
                // A diagonal: pave a corner too, so the way stays one walkable strip.
                var corner = new TilePos(x - dx, y, Surface(sim, x - dx, y) + 1);
                if (sim.Rooms.RoomAt(corner) != null) return;
                PaveCell(sim, site, corner);
            }
            PaveCell(sim, site, next);
            x = nx; y = ny; h = nh;
        }
    }

    private static void PaveCell(ColonySim sim, CivSite site, TilePos cell)
    {
        if (!Movement.IsStandable(sim.World, cell) || !Buildable(sim, sim.Civs.All[site.Civ].People, cell) || sim.Rooms.RoomAt(cell) != null) return; // built over or flooded since it was planned
        if (sim.World.FloorAt(cell) == site.Road && site.PavedCells.Contains(cell)) return;
        sim.Flora.Remove(cell, out _);
        sim.World.SetFloor(cell, site.Road);
        site.PavedCells.Add(cell);
        // A planned cell paved on the way to another (a street crossed, a corner taken) is paved in the plan too.
        for (int k = 0; k < site.RoadCells.Count; k++)
            if (site.RoadCells[k].X == cell.X && site.RoadCells[k].Y == cell.Y && !site.RoadPaved[k]) { site.RoadPaved[k] = true; site.RoadCells[k] = cell; }
    }

    private bool RoadOk(ColonySim sim, Civilizations civs, CivSite site, int x, int y)
    {
        var w = sim.World;
        if (x < 2 || y < 2 || x >= w.Width - 2 || y >= w.Depth - 2) return false;
        if (civs.Claimed(x, y, roadsToo: false)) return false;
        var stand = new TilePos(x, y, Surface(sim, x, y) + 1);
        if (!Movement.IsStandable(w, stand) || !Buildable(sim, civs.All[site.Civ].People, stand)) return false;
        if (sim.Rooms.RoomAt(stand) != null || sim.Stockpiles.Contains(stand) || sim.Farms.Contains(stand) || sim.Conveyors.Contains(stand)) return false;
        return true;
    }

    /// <summary>A plaza: the heart's reserve round its monument paved in the road material (if the site lays one).</summary>
    protected void PavePlaza(ColonySim sim, Civilizations civs, CivSite site, Room heart)
    {
        if (civs.All[site.Civ].Style == CivStyle.Sky) { PaveCropCircle(sim, civs, site, heart); return; } // (always: their mark)
        if (!site.Plaza) return;
        int x0 = heart.Cells.Min(c => c.X) - 1, x1 = heart.Cells.Max(c => c.X) + 1, y0 = heart.Cells.Min(c => c.Y) - 1, y1 = heart.Cells.Max(c => c.Y) + 1;
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
        {
            if (!sim.World.InBounds(x, y, 0)) continue;
            var cell = new TilePos(x, y, Surface(sim, x, y) + 1);
            if (heart.CellSet.Contains(cell) || !Movement.IsStandable(sim.World, cell) || !Buildable(sim, civs.All[site.Civ].People, cell) || sim.Rooms.RoomAt(cell) != null) continue;
            sim.Flora.Remove(cell, out _);
            sim.World.SetFloor(cell, site.Road);
        }
    }

    // ---- The land ----------------------------------------------------------------------------------------------------

    /// <summary>The top a civilization builds on in a column: the land's (under any sky island) for a people of the ground,
    /// the very top (a sky island's, where there is one) for the sky people while their turn runs (<see cref="InLayer"/>).</summary>
    public static int Surface(ColonySim sim, int x, int y) => t_sky ? sim.World.SurfaceLevel(x, y) : sim.World.GroundLevel(x, y);

    [ThreadStatic] private static bool t_sky;

    /// <summary>Whether a civilization lives on the sky islands: the sky people, in a world that has them.</summary>
    public static bool InSky(ColonySim sim, Civilization civ) => civ.Style == CivStyle.Sky && sim.World.Sky != null;

    /// <summary>Sets the layer <see cref="Surface"/> reads for a civilization's turn (until the scope is disposed).</summary>
    public static LayerScope InLayer(ColonySim sim, Civilization civ)
    {
        var scope = new LayerScope(t_sky, t_keeps);
        t_sky = InSky(sim, civ);
        t_keeps = t_sky && sim.World.Sky is { Keeps.Count: > 0 } sky ? sky : null;
        return scope;
    }

    [ThreadStatic] private static SkyIslands? t_keeps;

    /// <summary>Whether a column is the ground of a ruined sky keep (or just round it) while a sky people's turn runs: they
    /// never build there (<see cref="Civilizations.Claimed"/>). A people of the ground builds under it as anywhere.</summary>
    public static bool ShunnedKeep(int x, int y) => t_keeps is { } sky && sky.NearKeep(x, y, 4);

    /// <summary>Puts the layer back when a civilization's turn ends.</summary>
    public readonly struct LayerScope(bool was, SkyIslands? keeps) : IDisposable
    {
        public void Dispose()
        {
            t_sky = was;
            t_keeps = keeps;
        }
    }

    public static bool Wet(ColonySim sim, TilePos p) => sim.Water.MassAt(p) >= Fluids.Water.MinMass || sim.Water.MassAt(p.Offset(0, 0, -1)) >= Fluids.Water.MinMass;

    /// <summary>Whether a people takes a standing cell for dry ground: one not wet, or any at all for a people of the deep
    /// (<see cref="PeopleDef.Underwater"/>: it breathes the water, and builds on the sea floor as others on a meadow).</summary>
    public static bool DryFor(ColonySim sim, PeopleDef people, TilePos p) => people.Underwater || !Wet(sim, p);

    /// <summary>Water in the way of a deck: in the cell or the floor below, but never for a people that builds over the
    /// shallows (its halls are flooded to the knee, and the water at their foot rises and falls).</summary>
    public static bool WetFor(ColonySim sim, PeopleDef people, TilePos p) => people.Shallows <= 0 && !people.Underwater && Wet(sim, p);

    /// <summary>Whether a people builds, paves or sows on a standing cell: dry ground, or (a people of the water: its
    /// <see cref="PeopleDef.Shallows"/>) water no deeper than that, open to the sky above.</summary>
    public static bool Buildable(ColonySim sim, PeopleDef people, TilePos p)
    {
        if (people.Underwater) return true; // the deep: anywhere, under any water
        if (!Wet(sim, p)) return true;
        if (people.Shallows <= 0) return false;
        var (depth, airless) = sim.Water.DepthAt(p);
        return !airless && depth <= people.Shallows;
    }

    /// <summary>Clears the woods and plants off a box of columns (a site builds on cleared ground).</summary>
    protected static void Clear(ColonySim sim, int x0, int y0, int x1, int y1)
    {
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
        {
            if (!sim.World.InBounds(x, y, 0)) continue;
            var cell = new TilePos(x, y, Surface(sim, x, y) + 1);
            sim.Flora.Remove(cell, out _);
        }
    }

    protected static float Dist(int ax, int ay, int bx, int by) => MathF.Sqrt((float)(ax - bx) * (ax - bx) + (float)(ay - by) * (ay - by));

    private static float BoxDist(int x, int y, TilePos lo, TilePos hi)
    {
        int gx = Math.Max(0, Math.Max(lo.X - x, x - hi.X)), gy = Math.Max(0, Math.Max(lo.Y - y, y - hi.Y));
        return MathF.Sqrt(gx * gx + gy * gy);
    }

    private static (TilePos Lo, TilePos Hi) Box(Room room)
    {
        int x0 = int.MaxValue, y0 = int.MaxValue, z0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue, z1 = int.MinValue;
        foreach (var c in room.Cells)
        {
            x0 = Math.Min(x0, c.X); y0 = Math.Min(y0, c.Y); z0 = Math.Min(z0, c.Z);
            x1 = Math.Max(x1, c.X); y1 = Math.Max(y1, c.Y); z1 = Math.Max(z1, c.Z);
        }
        return (new TilePos(x0, y0, z0), new TilePos(x1, y1, z1));
    }
}

/// <summary>
/// Wild folk (<c>behaviour: "wild"</c>): a people's folk alone, with nobody to lead them. Their sites are the ones made
/// with the world and never found others; they rise no higher than their people's <see cref="PeopleDef.MaxRank"/> and
/// build only what their data lets them (rough workshops of the lowest trades, thatch, log walls). Otherwise the
/// settlers' rules: an example of a people overriding only what differs.
/// </summary>
public class WildRules : CivRules
{
    public override bool FoundsSites(Civilization civ) => false;
}
