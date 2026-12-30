using System.Collections.Generic;
using Colony.Core;
using Colony.Core.Civs;
using Colony.Core.Navigation;
using Colony.Core.World;
using Godot;

namespace ColonyGame;

/// <summary>
/// The civilizations' folk on their roads: a few of each site's folk (one per 20, 3 to 30) walk from their halls out to
/// its monuments, workshops, fields and yards and back, linger at the far end (longest in the fields) and stay home more
/// at night. Routes are found over the real ground once per change to the site (a couple a frame, so a world of many
/// sites never stalls), in the view only: the sim keeps a civilization's folk as counts.
/// </summary>
public partial class FolkView
{
    private sealed class SiteRoutes
    {
        public int Signature;
        public readonly List<(TilePos From, TilePos To, float Linger)> Pending = new();
        public readonly List<(List<TilePos> Way, float Linger)> Routes = new();
        public int Faction;
        public Color Color;
        public int Want;
    }

    private readonly Dictionary<int, SiteRoutes> _siteRoutes = new();
    private readonly Dictionary<int, int> _travellers = new();
    private double _sinceRoads = 1;
    private const int MaxRoutes = 8;

    /// <summary>Twice a second: each site's routes brought up to date (a few found a frame) and its walkers matched to its folk.</summary>
    private void Roads(double delta)
    {
        if (!_sim.Civs.Any) return;
        SyncCaravans();
        _sinceRoads += delta;
        bool pending = false;
        foreach (var sr in _siteRoutes.Values)
            if (sr.Pending.Count > 0) { pending = true; break; }
        if (_sinceRoads < 0.5 && !pending) return;
        bool refresh = _sinceRoads >= 0.5;
        if (refresh) _sinceRoads = 0;
        int budget = 2;
        foreach (var civ in _sim.Civs.All)
            foreach (var site in civ.Sites)
            {
                int sig = site.Works.Count * 7919 + site.Roads.Count * 31 + site.Halls(_sim).Count * 131;
                if (!_siteRoutes.TryGetValue(site.Id, out var sr) || sr.Signature != sig)
                {
                    sr = Plan(site, civ.Faction, sig);
                    _siteRoutes[site.Id] = sr;
                    DropTravellers(site.Id);
                    refresh = true;
                }
                while (sr.Pending.Count > 0 && budget > 0)
                {
                    var (from, to, linger) = sr.Pending[^1];
                    sr.Pending.RemoveAt(sr.Pending.Count - 1);
                    budget--;
                    var way = Pathfinder.FindPath(_sim.World, from, to, 12_000);
                    if (way is { Count: > 2 }) { sr.Routes.Add((way, linger)); refresh = true; }
                }
                if (refresh) sr.Want = sr.Routes.Count == 0 ? 0 : System.Math.Clamp(site.Folk(_sim) / 20, 3, 30);
            }
        if (!refresh) return;

        // Walkers matched to each site's want: the spare go, the missing appear somewhere along a route.
        _travellers.Clear();
        _drop.Clear();
        for (int i = 0; i < _figs.Count; i++)
        {
            var f = _figs[i];
            if (f.Kind != Kind.Traveller) continue;
            int have = _travellers.GetValueOrDefault(f.Room);
            if (!_siteRoutes.TryGetValue(f.Room, out var sr) || have >= sr.Want || f.Path >= sr.Routes.Count) { _drop.Add(i); continue; }
            _travellers[f.Room] = have + 1;
        }
        RemoveDropped();
        foreach (var (siteId, sr) in _siteRoutes)
        {
            for (int k = _travellers.GetValueOrDefault(siteId); k < sr.Want; k++)
            {
                int route = _rng.RandiRange(0, sr.Routes.Count - 1);
                var way = sr.Routes[route].Way;
                int step = _rng.RandiRange(0, way.Count - 1);
                var f = NewFig(way[step], sr.Color);
                f.Kind = Kind.Traveller;
                f.Faction = sr.Faction;
                f.Room = siteId;
                f.Path = route;
                f.Step = _rng.Randf() < 0.5f ? step : -step - 1;
                f.Wait = _rng.RandfRange(0, 4);
                f.Pos = f.Goal = new Vector3(way[step].X + 0.5f, way[step].Y + 0.5f, way[step].Z);
                _figs.Add(f);
            }
        }
        _changed = true;
    }

    private void DropTravellers(int site)
    {
        _drop.Clear();
        for (int i = 0; i < _figs.Count; i++)
            if (_figs[i].Kind == Kind.Traveller && _figs[i].Room == site) _drop.Add(i);
        RemoveDropped();
    }

    /// <summary>Where a site's folk walk: from a hall (in turn) to each monument, workshop, field and yard (up to
    /// <see cref="MaxRoutes"/>, the places taken in turn so every kind shows), each to be found over the ground.</summary>
    private SiteRoutes Plan(CivSite site, int faction, int sig)
    {
        var sr = new SiteRoutes { Signature = sig, Faction = faction };
        var halls = site.Halls(_sim);
        if (halls.Count == 0) return sr;
        var folk = _sim.Factions[faction].Folk;
        sr.Color = folk.DistrictOf(halls[0]) is { } d ? Rgb(d.TierInfo.Color) : Rgb(Colony.Core.Industry.Catalog.FolkTiers[0].Color);
        var places = new List<(TilePos At, float Linger)>();
        foreach (var m in site.Monuments(_sim)) places.Add((Middle(m), 4f));
        foreach (var w in site.Works)
        {
            var (mx, my) = w.Middle;
            if (w.Kind == CivWorkKind.Workshop && _sim.Rooms.ById(w.What) is { } room) places.Add((Middle(room), 6f));
            else if (w.Kind != CivWorkKind.Workshop) places.Add((Stand(mx, my, site.Center.Z), w.Kind == CivWorkKind.Field ? 12f : 3f));
        }
        // Spread the routes over the kinds of place: every few, not the first few.
        int stride = System.Math.Max(1, places.Count / MaxRoutes);
        for (int i = 0, n = 0; i < places.Count && n < MaxRoutes; i += stride, n++)
        {
            var hall = halls[n % halls.Count];
            var to = places[i].At;
            sr.Pending.Add((Door(hall, to), to, places[i].Linger));
        }
        return sr;
    }

    /// <summary>The standing cell of a column in a site's layer (the land, or the sky island it stands on).</summary>
    private TilePos Stand(int x, int y, int layer) => new(x, y, _sim.World.LayerTop(x, y, layer) + 1);

    /// <summary>A free floor cell near the middle of a room.</summary>
    private TilePos Middle(Colony.Core.Industry.Room room)
    {
        int sx = 0, sy = 0;
        foreach (var c in room.Cells) { sx += c.X; sy += c.Y; }
        int mx = sx / room.Cells.Count, my = sy / room.Cells.Count;
        TilePos best = System.Linq.Enumerable.First(room.Cells);
        int bestD = int.MaxValue;
        foreach (var c in room.Cells)
        {
            if (_sim.Rooms.PartAt(c) != null || !Movement.IsStandable(_sim.World, c)) continue;
            int d = System.Math.Abs(c.X - mx) + System.Math.Abs(c.Y - my);
            if (d < bestD) (best, bestD) = (c, d);
        }
        return best;
    }

    /// <summary>The cell of a hall nearest where its folk are headed.</summary>
    private TilePos Door(Colony.Core.Industry.Room hall, TilePos toward)
    {
        TilePos best = System.Linq.Enumerable.First(hall.Cells);
        int bestD = int.MaxValue;
        foreach (var c in hall.Cells)
        {
            if (!Movement.IsStandable(_sim.World, c)) continue;
            int d = System.Math.Abs(c.X - toward.X) + System.Math.Abs(c.Y - toward.Y);
            if (d < bestD) (best, bestD) = (c, d);
        }
        return best;
    }

    /// <summary>A walker goes out along its route, lingers at the far end (at work), comes home, rests, and goes again;
    /// by night it mostly stays home.</summary>
    private void Travel(ref Fig f, float dt, bool night)
    {
        if (!_siteRoutes.TryGetValue(f.Room, out var sr) || f.Path < 0 || f.Path >= sr.Routes.Count) return;
        var (way, linger) = sr.Routes[f.Path];
        if (f.Walking) { Walk(ref f, dt); if (f.Walking) return; }
        if (f.Wait > 0) { f.Wait -= dt; return; }
        bool outward = f.Step >= 0;
        int at = outward ? f.Step : -f.Step - 1;
        int next = outward ? at + 1 : at - 1;
        if (next >= way.Count) { f.Step = -way.Count; f.Wait = _rng.RandfRange(linger * 0.5f, linger * 1.5f); return; } // at work
        if (next < 0)
        {
            f.Step = 0;
            f.Wait = night ? _rng.RandfRange(20f, 40f) : _rng.RandfRange(2f, 7f); // home
            if (SameStart(sr, way[0], out int p)) f.Path = p; // another errand from the same hall
            return;
        }
        f.Step = outward ? next : -next - 1;
        var c = way[next];
        f.Goal = new Vector3(c.X + 0.5f + (f.Phase - 0.5f) * 0.4f, c.Y + 0.5f + (f.Scale - 1f) * 2f, c.Z);
        f.Speed = 1.3f;
        f.Walking = true;
    }

    /// <summary>A route starting where a walker stands (home), or the walker keeps its route.</summary>
    private bool SameStart(SiteRoutes sr, TilePos start, out int route)
    {
        int n = sr.Routes.Count, from = _rng.RandiRange(0, n - 1);
        for (int k = 0; k < n; k++)
        {
            int i = (from + k) % n;
            if (sr.Routes[i].Way[0] == start) { route = i; return true; }
        }
        route = -1;
        return false;
    }
}


/// <summary>
/// Caravans (<see cref="Caravans"/>) and envoys (<see cref="Diplomacy"/>) on the way: a caravan is a file of the site's
/// folk, an envoy one of its champions walking alone, between its site and the colony, as far along as the sim says (it
/// keeps only when they set out and when they arrive), waiting at the colony, then walking home. Their way is the straight
/// line over the ground (found at once: no long search). War bands too (champions in file, on the road out and home; on the
/// map they are colonists). Figures are keyed by the caravan's deal id, an envoy's id negated, or a band's below BandKey.
/// </summary>
public partial class FolkView
{
    private const int CaravanFolk = 5;
    private (int Caravans, int Envoys, int Bands) _caravansDrawn = (-1, -1, -1);
    /// <summary>War bands on the road are keyed from here down (an envoy's key is its id negated).</summary>
    private const int BandKey = -1_000_000;
    private readonly Dictionary<int, List<Vector3>> _caravanWays = new();

    /// <summary>A caravan or envoy as the view walks it: where from and to, how far along, and whether waiting or going home.</summary>
    private readonly record struct Trek(TilePos From, TilePos To, float Along, bool Waiting, bool Going);

    private bool TrekOf(int key, out Trek trek)
    {
        if (key >= 0)
        {
            foreach (var c in _sim.Civs.Caravans.All)
                if (c.Deal == key) { trek = new Trek(c.From, c.To, c.Along(_sim.Tick), c.Leg == CaravanLeg.AtDepot, c.Leg == CaravanLeg.Going); return true; }
        }
        else if (key <= BandKey)
        {
            foreach (var b in _sim.Civs.Wars.Bands)
                if (BandKey - b.Id == key) { trek = b.Leg == BandLeg.Returning ? new Trek(b.From, b.Entry, b.Along(_sim.Tick), false, true) : new Trek(b.From, b.Goal, b.Along(_sim.Tick), false, false); return true; }
        }
        else
            foreach (var e in _sim.Civs.Diplomacy.Envoys)
                if (-e.Id == key) { trek = new Trek(e.From, e.Entry, e.Along(_sim.Tick), e.Leg == EnvoyLeg.Waiting, e.Leg == EnvoyLeg.Going); return true; } // (its road ends where it comes onto the map)
        trek = default;
        return false;
    }

    private void SyncCaravans()
    {
        var caravans = _sim.Civs.Caravans;
        var envoys = _sim.Civs.Diplomacy;
        var wars = _sim.Civs.Wars;
        if ((caravans.Version, envoys.Version, wars.Version) == _caravansDrawn) return;
        _caravansDrawn = (caravans.Version, envoys.Version, wars.Version);
        var live = new HashSet<int>();
        foreach (var c in caravans.All) live.Add(c.Deal);
        foreach (var e in envoys.Envoys) if (!e.Here) live.Add(-e.Id); // on the map an envoy is a colonist
        foreach (var b in wars.Bands) if (b.Leg is BandLeg.Marching or BandLeg.Returning) live.Add(BandKey - b.Id); // on the map they are colonists
        _drop.Clear();
        var have = new HashSet<int>();
        for (int i = 0; i < _figs.Count; i++)
        {
            if (_figs[i].Kind != Kind.Caravan) continue;
            if (!live.Contains(_figs[i].Room)) _drop.Add(i);
            else have.Add(_figs[i].Room);
        }
        RemoveDropped();
        foreach (var id in new List<int>(_caravanWays.Keys))
            if (!live.Contains(id)) _caravanWays.Remove(id);
        foreach (var c in caravans.All)
            if (!have.Contains(c.Deal))
                AddTrekkers(c.Deal, c.From, _sim.Civs.SiteById(c.Site) is { } found ? found.Civ.Faction : 0, CaravanFolk, 0.45f);
        foreach (var e in envoys.Envoys)
            if (!e.Here && !have.Contains(-e.Id))
                AddTrekkers(-e.Id, e.From, _sim.Civs.All[e.Civ].Faction, 1, 0f);
        foreach (var b in wars.Bands)
            if (b.Leg is BandLeg.Marching or BandLeg.Returning && !have.Contains(BandKey - b.Id))
                AddTrekkers(BandKey - b.Id, b.Leg == BandLeg.Returning ? b.Entry : b.From, _sim.Civs.All[b.Civ].Faction, System.Math.Max(1, b.Members.Count), 0f);
        _changed = true;
    }

    private void AddTrekkers(int key, TilePos from, int faction, int count, float plain)
    {
        for (int k = 0; k < count; k++)
        {
            var f = NewFig(from, ColonistView.FactionColor(faction).Lerp(Pilgrim, plain));
            f.Kind = Kind.Caravan;
            f.Faction = faction;
            f.Room = key;
            f.Lane = k;
            f.Walking = true;
            _figs.Add(f);
        }
    }

    /// <summary>The straight way over the ground between a site and the colony, a point a tile.</summary>
    private List<Vector3> CaravanWay(int key, Trek t)
    {
        if (_caravanWays.TryGetValue(key, out var way)) return way;
        way = new List<Vector3>();
        int dx = t.To.X - t.From.X, dy = t.To.Y - t.From.Y;
        int n = System.Math.Max(1, System.Math.Max(System.Math.Abs(dx), System.Math.Abs(dy)));
        for (int i = 0; i <= n; i++)
        {
            float x = t.From.X + dx * (float)i / n + 0.5f, y = t.From.Y + dy * (float)i / n + 0.5f;
            int z = _sim.World.LayerTop((int)x, (int)y, t.From.Z) + 1; // over the land (a caravan doesn't walk the sky islands' tops)
            way.Add(new Vector3(x, y, z));
        }
        _caravanWays[key] = way;
        return way;
    }

    private void CaravanStep(ref Fig f, float dt)
    {
        if (!TrekOf(f.Room, out var t)) return;
        var way = CaravanWay(f.Room, t);
        float along = t.Going ? 1 - t.Along : t.Along;
        // Each in file behind the leader, a tile apart (at the colony: gathered round it).
        float at = along * (way.Count - 1) - (t.Going ? -f.Lane : f.Lane) * 0.9f;
        at = Mathf.Clamp(at, 0, way.Count - 1);
        int i = Mathf.Min((int)at, way.Count - 2);
        var p = i < 0 ? way[0] : way[i].Lerp(way[i + 1], at - i);
        if (t.Waiting) p = way[^1] + new Vector3(Mathf.Cos(f.Lane * 1.3f) * 1.2f, Mathf.Sin(f.Lane * 1.3f) * 1.2f, 0);
        var step = p - f.Pos;
        f.Walking = !t.Waiting && step.LengthSquared() > 1e-6f;
        if (f.Walking) f.Yaw = Mathf.Atan2(step.X, step.Y);
        f.Pos = f.Pos.DistanceTo(p) > 3 ? p : f.Pos.Lerp(p, Mathf.Min(1, dt * 8));
        f.Scale = f.Room < 0 ? 1.2f : 1.05f; // an envoy or a war band's are champions: a head taller
    }
}
