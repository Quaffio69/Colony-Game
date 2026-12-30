using Colony.Core.Agents;
using Colony.Core.Civs;
using Colony.Core.Combat;
using Colony.Core.Industry;
using Colony.Core.Navigation;
using Colony.Core.Procedural;
using Colony.Core.World;

namespace Colony.Core.Relics;

/// <summary>The relics at work: who bears what (powers rebuilt when anything changes hands), relics lying about taken up,
/// the active powers (sunfire, wither, starfall, hollow step, mending word), a day of slow ones (insight, gilding,
/// beckoning, tongues, traits revealing themselves), and the peoples making, arming and coveting theirs.</summary>
public sealed partial class Relics
{
    private (int Version, int Roster) _builtFor = (-1, -1);
    private readonly List<Colonist> _powered = new();
    private readonly Dictionary<int, RelicPowers> _roomPowers = new();
    private readonly Dictionary<int, int> _grandeur = new();
    private readonly List<(Relic Relic, Colonist Bearer)> _active = new();
    private readonly List<(Colonist Bearer, int Strength)> _commanders = new();
    /// <summary>Colonists slowed by frost (by id): until when, and how much longer their steps take.</summary>
    private readonly Dictionary<int, (long Until, float Factor)> _slowed = new();

    private static readonly Trait[] ActiveTraits = [Trait.MendingWord, Trait.Sunfire, Trait.Wither, Trait.Starfall, Trait.HollowStep];

    /// <summary>Before the colonists act: their powers follow what they bear (rebuilt only when relics changed hands or the
    /// roster changed: a bearer back from a war band takes its powers up again).</summary>
    internal void Prepare(ColonySim sim)
    {
        if (_all.Count == 0 && _powered.Count == 0) return;
        var key = (Version, sim.Roster);
        if (_builtFor == key) return;
        _builtFor = key;
        foreach (var c in _powered) c.Powers = null;
        _powered.Clear();
        _roomPowers.Clear();
        _grandeur.Clear();
        _active.Clear();
        _commanders.Clear();
        var bearers = new Dictionary<int, List<Relic>>();
        foreach (var r in _all)
        {
            if (r.Place == RelicPlace.Bearer)
            {
                if (!bearers.TryGetValue(r.Holder, out var list)) bearers[r.Holder] = list = new List<Relic>();
                list.Add(r);
            }
            else if (r.Place == RelicPlace.Room)
            {
                if (r.Def.Slot == RelicSlot.Installed)
                {
                    if (!_roomPowers.TryGetValue(r.Holder, out var rp)) _roomPowers[r.Holder] = rp = new RelicPowers();
                    rp.Add(r);
                }
                _grandeur[r.Holder] = _grandeur.GetValueOrDefault(r.Holder) + Balance.RelicGrandeur[(int)r.Rarity] + 10 * r.Strength(Trait.Pilgrimage);
            }
        }
        if (bearers.Count == 0) return;
        foreach (var c in sim.Colonists)
        {
            if (!bearers.TryGetValue(c.Id, out var list)) continue;
            var p = new RelicPowers();
            foreach (var r in list.OrderByDescending(r => r.Worth).ThenBy(r => r.Id))
            {
                switch (r.Def.Slot)
                {
                    case RelicSlot.Weapon when p.Weapon is null: p.Weapon = r; break;
                    case RelicSlot.Body when p.Body is null: p.Body = r; break;
                    case RelicSlot.Shield when p.Shield is null: p.Shield = r; break;
                    case RelicSlot.Carried: break;
                    default: continue; // a second sword is carried, not wielded; a bed or an idol does nothing until laid in a room
                }
                p.Add(r);
                if (ActiveTraits.Any(t => r.Strength(t) > 0)) _active.Add((r, c));
            }
            if (p.Shield is not null && p.Weapon?.Def.Gear is { Def.TwoHanded: true }) // no hand free for it
            {
                foreach (var (t, s) in p.Shield.TraitList) p.S[(int)t] -= s;
                p.Shield = null;
            }
            c.Powers = p;
            _powered.Add(c);
            if (p[Trait.Command] > 0) _commanders.Add((c, p[Trait.Command]));
        }
    }

    /// <summary>What the relics laid in a room give those in it or living in it (beds, idols), or null.</summary>
    internal RelicPowers? RoomPowers(int room) => _roomPowers.Count > 0 && _roomPowers.TryGetValue(room, out var p) ? p : null;

    /// <summary>Grandeur a monument has from the relics enshrined in it.</summary>
    public int GrandeurOf(Room room) => _grandeur.Count > 0 ? _grandeur.GetValueOrDefault(room.Id) : 0;

    /// <summary>How much longer a frostbitten colonist's steps take (1: not slowed).</summary>
    internal float Slowness(int colonist, long tick) =>
        _slowed.Count > 0 && _slowed.TryGetValue(colonist, out var s) && s.Until > tick ? s.Factor : 1f;

    internal void Chill(int colonist, long until, float factor)
    {
        if (_slowed.TryGetValue(colonist, out var s) && s.Until > until && s.Factor >= factor) return;
        _slowed[colonist] = (until, factor);
    }

    /// <summary>The command a bearer of a horn or crown lends a drafted colonist near it: percent harder blows.</summary>
    internal int CommandFor(Colonist c)
    {
        if (_commanders.Count == 0 || !c.Drafted) return 0;
        int best = 0;
        foreach (var (b, s) in _commanders)
            if (b.Faction == c.Faction && !b.Dead && Math.Max(Math.Abs(b.Position.X - c.Position.X), Math.Abs(b.Position.Y - c.Position.Y)) <= 6 && Math.Abs(b.Position.Z - c.Position.Z) <= 2)
                best = Math.Max(best, 5 * s);
        return best;
    }

    /// <summary>A bearer's blow felled a foe: its weapon remembers (hunger feeds on the count).</summary>
    internal void Felled(ColonySim sim, Colonist striker, Colonist foe)
    {
        if (striker.Powers?.Weapon is not { } w) return;
        w.Felled++;
        if (w.Felled is 1 or 10 or 25 or 50 or 100) w.Tell(sim.Tick, w.Felled == 1 ? $"first blood: {foe.Name}, felled by {striker.Name}" : $"{w.Felled} felled; the last, {foe.Name}");
    }

    /// <summary>Whether a colonist can take up and bear a relic: a person on its feet (no folk, machine, child or captive).</summary>
    internal static bool CanBear(ColonySim sim, Colonist c) =>
        !c.Dead && !c.Downed && !c.IsFolk && !c.IsMachine && !c.IsChild && !c.IsCaptive && !sim.Leaving(c);

    internal void Tick(ColonySim sim)
    {
        if (_all.Count == 0 && _commissions.Count == 0) return;
        long t = sim.Tick;
        if (_commissions.Count > 0) FinishCommissions(sim);
        if (t % 10 == 3) TakeUp(sim);
        if (_active.Count > 0) Work(sim);
        if (_slowed.Count > 0 && t % 120 == 0)
            foreach (var id in _slowed.Where(kv => kv.Value.Until <= t).Select(kv => kv.Key).OrderBy(id => id).ToList()) _slowed.Remove(id);
        if (t % Balance.Day == Balance.Day / 4) Daily(sim);
    }

    /// <summary>Relics lying about go to the first who stands over them (within a step); one laid in a room is taken by a
    /// drafted foe of its owner standing in that room (looted).</summary>
    private void TakeUp(ColonySim sim)
    {
        bool war = sim.Civs.Wars.Any;
        foreach (var r in _all)
        {
            if (r.Place == RelicPlace.Ground)
            {
                Colonist? best = null;
                foreach (var c in sim.Colonists)
                {
                    if (Math.Max(Math.Abs(c.Position.X - r.Cell.X), Math.Abs(c.Position.Y - r.Cell.Y)) > 1 || Math.Abs(c.Position.Z - r.Cell.Z) > 1) continue;
                    if (!CanBear(sim, c) || (best is not null && best.Id < c.Id)) continue;
                    best = c;
                }
                if (best is null) continue;
                bool theirs = r.Faction == best.Faction; // (its own, dropped: no finding)
                Give(sim, r, best, $"taken up by {best.Name} of {sim.Factions[best.Faction].Name}");
                sim.Announce($"{best.Name} takes up «{r.Name}»", best, EventKind.Good);
                if (!theirs)
                    sim.Chronicle.Record(sim, best, Lore.ChronicleKind.RelicFound, $"The Finding of «{r.Name}»",
                        $"{best.Name} took up «{r.Name}», {Lore.Chronicle.A(r.Describe(sim.Factions[best.Faction].Race))}", RelicWeight(r.Rarity));
                if (r.OriginCiv >= 0 && sim.Civs.All[r.OriginCiv].Faction != best.Faction && !sim.Factions[best.Faction].IsCiv)
                    sim.Announce($"«{r.Name}» was made by {sim.Civs.All[r.OriginCiv].Name}: they will want it back", best.Faction);
            }
            else if (war && r.Place == RelicPlace.Room && sim.Rooms.ById(r.Holder) is { } room)
            {
                foreach (var c in sim.Colonists)
                {
                    if (!c.Drafted || !CanBear(sim, c) || !room.CellSet.Contains(c.Position) || !sim.Civs.Wars.AtWar(sim, c.Faction, room.Faction)) continue;
                    Give(sim, r, c, $"looted from {room.Name} by {c.Name} of {sim.Factions[c.Faction].Name}");
                    sim.Announce($"{c.Name} of {sim.Factions[c.Faction].Name} has looted «{r.Name}» from {room.Name}!", room.Faction, EventKind.Loss, c.Id, c.Position);
                    sim.Chronicle.Record(sim, c, Lore.ChronicleKind.RelicLooted, $"The Looting of «{r.Name}»", $"{c.Name} looted «{r.Name}» from {room.Name}", RelicWeight(r.Rarity) + 1);
                    sim.Chronicle.Record(sim, room.Faction, Lore.ChronicleKind.RelicLooted, $"The Loss of «{r.Name}»",
                        $"{c.Name} of {sim.Factions[c.Faction].Name} looted «{r.Name}» from {room.Name}", RelicWeight(r.Rarity) + 1, at: c.Position);
                    break;
                }
            }
        }
    }

    private static bool Foe(ColonySim sim, Colonist me, Colonist c) =>
        c != me && !c.Dead && !c.Downed && !c.IsMachine && !c.IsCaptive && !c.IsChild && sim.Civs.Wars.AtWar(sim, me.Faction, c.Faction);

    private static int Dist(TilePos a, TilePos b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)) + Math.Abs(a.Z - b.Z);

    /// <summary>The active powers of relics borne, each on its own beat.</summary>
    private void Work(ColonySim sim)
    {
        long t = sim.Tick;
        bool war = sim.Civs.Wars.Any;
        int day = (int)(t / Balance.Day);
        foreach (var (r, c) in _active)
        {
            if (c.Dead || c.Downed || r.Place != RelicPlace.Bearer || r.Holder != c.Id) continue;
            if (r.Strength(Trait.MendingWord) is var mw and > 0 && (t + c.Id) % 60 == 0)
                foreach (var f in sim.Colonists)
                    if (f.Faction == c.Faction && !f.Dead && f.Health < f.HealthCap && Dist(f.Position, c.Position) <= 3 + mw)
                        f.HealBy(mw);
            if (!war) continue;
            if (r.Strength(Trait.Sunfire) is var sf and > 0 && t >= r.Ready)
            {
                Colonist? target = null;
                int bestD = int.MaxValue;
                foreach (var f in sim.Colonists)
                {
                    if (!Foe(sim, c, f)) continue;
                    int d = Dist(f.Position, c.Position);
                    if (d > 8 || d > bestD || (d == bestD && f.Id > target!.Id)) continue;
                    if (!Gear.LineOfSight(sim.World, c.Position, f.Position)) continue;
                    (target, bestD) = (f, d);
                }
                r.Ready = t + (target is null ? 20 : 200 - 20 * sf);
                target?.TakeHit(sim, 4 + 3 * sf, $"the sunfire of «{r.Name}»", c.Id, c.Faction, type: Agents.DamageType.Burn);
            }
            if (r.Strength(Trait.Wither) is var wi and > 0 && (t + c.Id) % (40 - 5 * wi) == 0)
                foreach (var f in sim.Colonists.Where(f => Foe(sim, c, f) && Dist(f.Position, c.Position) <= 2 + wi / 2).ToList())
                    f.TakeHit(sim, 1, $"the withering of «{r.Name}»", c.Id, c.Faction, type: Agents.DamageType.Frost);
            if (r.Strength(Trait.Starfall) is var st and > 0 && r.StarDay != day && c.FoeId >= 0 && sim.Colonists.FirstOrDefault(x => x.Id == c.FoeId) is { } foe && Foe(sim, c, foe))
            {
                r.StarDay = day;
                var struck = sim.Colonists.Where(f => Foe(sim, c, f) && Dist(f.Position, foe.Position) <= 2).ToList();
                foreach (var f in struck) f.TakeHit(sim, 15 + 5 * st, $"a star called down by «{r.Name}»", c.Id, c.Faction, type: Agents.DamageType.Burn);
                sim.Announce($"A star falls from a clear sky where {c.Name} points «{r.Name}»", c.Faction);
                sim.Announce($"A star falls on your people, called down by {c.Name}'s «{r.Name}»", foe, EventKind.Attack);
            }
            if (r.Strength(Trait.HollowStep) is var hs and > 0 && t >= r.Ready && c.FoeId >= 0 && sim.Colonists.FirstOrDefault(x => x.Id == c.FoeId) is { } chased
                && Foe(sim, c, chased) && !Gear.InReach(c.Position, chased.Position, c.Attack.Reach) && Dist(c.Position, chased.Position) <= 12)
            {
                r.Ready = t + 180 - 20 * hs;
                if (c.StepBeside(sim, chased.Position)) r.Tell(t, $"{c.Name} stepped through stone after {chased.Name}");
            }
        }
    }

    /// <summary>A day of the relics: what has lost its room or site lies where it was; a colony's relics reveal their traits
    /// over the days it holds them; and the slow powers (insight, gilding, beckoning, tongues).</summary>
    private void Daily(ColonySim sim)
    {
        int day = (int)(sim.Tick / Balance.Day);
        foreach (var r in _all.ToList())
        {
            switch (r.Place)
            {
                case RelicPlace.Room when sim.Rooms.ById(r.Holder) is not { } room:
                    Drop(sim, r, r.Cell, "left lying when its room was lost");
                    continue;
                case RelicPlace.Room:
                    if (sim.Rooms.ById(r.Holder)!.Faction != r.Faction) { r.Faction = sim.Rooms.ById(r.Holder)!.Faction; r.HeldDays = 0; Version++; }
                    break;
                case RelicPlace.Site when SiteById(sim, r.Holder) is null:
                    Drop(sim, r, r.Cell, "left lying when its site fell");
                    continue;
                case RelicPlace.Lost or RelicPlace.Ground:
                    continue;
            }
            if (r.Faction < 0 || r.Faction >= sim.Factions.Count) continue;
            bool colony = !sim.Factions[r.Faction].IsCiv;
            if (colony) Reveal(sim, r);
            Colonist? bearer = r.Place == RelicPlace.Bearer ? sim.Colonists.FirstOrDefault(c => c.Id == r.Holder && !c.Dead) : null;
            bool working = bearer is not null && bearer.Powers is { } p && (p.Weapon == r || p.Body == r || p.Shield == r || r.Def.Slot == RelicSlot.Carried)
                           || r.Place == RelicPlace.Room && r.Def.Slot == RelicSlot.Installed;
            if (!working) continue;
            float Roll(int salt) => Noise.Hash(day, r.Id, salt, 0x41c3);
            if (bearer is not null && r.Strength(Trait.Insight) is var ins and > 0 && Roll(1) * 100 < 2 * ins && bearer.Education < Catalog.EducationLevels.Count - 1)
            {
                bearer.Education++;
                r.Tell(sim.Tick, $"{bearer.Name} learned from it, and became {Catalog.EducationName(bearer.Education)}");
                sim.Announce($"{bearer.Name} has learned from «{r.Name}»: now {Catalog.EducationName(bearer.Education)}", bearer, EventKind.Good);
            }
            if (r.Strength(Trait.Gilding) is var gi and > 0 && Catalog.TryItem("gold_ingot", out var gold))
            {
                if (bearer is not null) sim.Items.Drop(bearer.Position, gold, gi);
                else if (r.Place == RelicPlace.Room) sim.Items.Drop(r.Cell, gold, gi);
            }
            if (colony && r.Strength(Trait.Beckoning) is var be and > 0 && Roll(3) * 100 < be) Beckon(sim, r);
            if (colony && r.Strength(Trait.Tongues) is var to and > 0 && day % (6 - to) == 0)
                foreach (var civ in sim.Civs.All)
                {
                    civ.Ensure(sim.Factions.Count);
                    civ.Regard[r.Faction] = Math.Min(Balance.DiploRegardMax, civ.Regard[r.Faction] + 1);
                }
        }
    }

    /// <summary>One more trait known, once its holder colony has had it long enough (the strange one of a mythic twice as long).</summary>
    private void Reveal(ColonySim sim, Relic r)
    {
        r.HeldDays++;
        if (r.Revealed >= r.TraitList.Count) return;
        var (t, s) = r.TraitList[r.Revealed];
        int need = Balance.RelicRevealDays * (r.Revealed + 1) * (RelicData.MythicOnly(t) ? 2 : 1);
        if (r.HeldDays < need) return;
        r.Revealed++;
        Version++;
        var def = RelicData.TraitOf(t);
        r.Tell(sim.Tick, $"its {def.Name.ToLowerInvariant()} was understood");
        sim.Announce($"«{r.Name}» reveals a power: {def.Name} {RelicData.Numeral(s)}, {def.Does(s)}", r.Faction, EventKind.Relic);
    }

    /// <summary>A wandering champion comes to the colony that holds a beckoning relic.</summary>
    private static void Beckon(ColonySim sim, Relic r)
    {
        var at = sim.ArrivalSpots(1, r.Faction) is [var spot] ? spot : (TilePos?)null;
        if (at is null) return;
        int education = Math.Max(0, Catalog.EducationLevels.Count - 2);
        var c = sim.AddColonist(sim.NameFor(r.Faction, unchecked((int)sim.Tick * 61 + r.Id), sim.ColonistsEver), at.Value, education, faction: r.Faction);
        foreach (var gear in new[] { "sword", "plate_armor" })
            if (Catalog.TryItem(gear, out var g)) c.PutOn(sim, g);
        r.Tell(sim.Tick, $"{c.Name}, a wanderer, came to it");
        sim.Announce($"{c.Name}, a wandering champion, comes to join you: «{r.Name}» called to them in their sleep", c, EventKind.Arrival);
        sim.Chronicle.Record(sim, c, Lore.ChronicleKind.Arrival, $"The Coming of {c.Name}", $"{c.Name}, a wandering champion, came to {sim.Factions[c.Faction].Name}, called in their sleep by «{r.Name}»", 1);
    }

    // ---- The peoples ------------------------------------------------------------------------------------------------

    /// <summary>
    /// A people's day of relics (in its history too): each of its sites' monuments of rank II or more with the cost in store
    /// and a learned champion may, rarely, make one (spending its store); its champions take up the arms and things to carry
    /// in its treasury, and what lies loose in its streets; and it covets every relic of its own making that others hold
    /// (a grudge against the holder, by rarity: a reason for war).
    /// </summary>
    internal void CivDay(ColonySim sim, Civilizations civs, Civilization civ, bool live)
    {
        if (civ.Wild) return;
        foreach (var site in civ.Sites)
        {
            if (site.Outpost) continue;
            var champions = site.ChampionIds.Select(id => CivRules.ChampionOf(sim, id)).Where(c => c is not null).Select(c => c!).ToList();
            foreach (var room in site.Monuments(sim))
            {
                if (room.Type.Culture is not { } kind || room.MonumentRank < Balance.RelicMinRank || room.Store < Cost(room.MonumentRank)) continue;
                if (!RelicData.MadeAt(kind.Id).Any()) continue;
                int cooldown = Balance.RelicCooldownDays * (kind.Id == "library" ? 2 : 1);
                if (_lastMade.TryGetValue(room.Id, out int last) && civs.Day - last < cooldown) continue;
                float chance = Balance.RelicCivChance * (kind.Id == "library" ? 0.5f : 1f);
                if (Noise.Hash(civs.Day, room.Id, civ.Seed, 0x7e1) >= chance) continue;
                var maker = champions.Where(c => c.Education >= Balance.RelicMinEducation).OrderByDescending(c => c.Education).ThenBy(c => c.Id).FirstOrDefault();
                if (maker is null) continue;
                room.Store -= Cost(room.MonumentRank);
                var relic = Make(sim, room, maker.Name, civ.Race, maker.Education, civ.Faction, civ.Id, maker.Id, live);
                _lastMade[room.Id] = civs.Day;
                if (relic is null) continue;
                ToSite(sim, relic, site, null);
            }
            // Its champions take up what the treasury holds (one each of arms, armour, shield; anything to carry), and what
            // lies loose in its streets.
            foreach (var r in _all)
            {
                if (r.Place == RelicPlace.Ground && civ.Sites.Contains(site) && site.Plots.Any(p => r.Cell.X >= p.X0 && r.Cell.X <= p.X1 && r.Cell.Y >= p.Y0 && r.Cell.Y <= p.Y1)
                    && champions.FirstOrDefault(c => CanBear(sim, c)) is { } finder)
                    Give(sim, r, finder, $"recovered by {finder.Name} of {civ.Name}");
                if (r.Place != RelicPlace.Site || r.Holder != site.Id || r.Def.Slot == RelicSlot.Installed) continue;
                var slot = r.Def.Slot;
                var to = champions.Where(c => CanBear(sim, c) && (slot == RelicSlot.Carried
                        ? BorneBy(c.Id).Count(x => x.Def.Slot == RelicSlot.Carried) < 2
                        : !BorneBy(c.Id).Any(x => x.Def.Slot == slot)))
                    .OrderByDescending(c => c.Education).ThenBy(c => c.Id).FirstOrDefault();
                if (to is not null) Give(sim, r, to, $"taken up by {to.Name} of {site.Name}");
            }
        }
        // Covets what of its making others hold.
        if (civs.Day % Balance.RelicCovetDays != 0) return;
        civ.Ensure(sim.Factions.Count);
        foreach (var r in _all)
        {
            if (r.OriginCiv != civ.Id || r.Faction < 0 || r.Faction == civ.Faction || r.Faction >= sim.Factions.Count || r.Rarity == Rarity.Storied) continue;
            if (r.Place is RelicPlace.Ground or RelicPlace.Lost) continue;
            civ.Grudge[r.Faction] = Math.Max(-60, civ.Grudge[r.Faction] - (int)r.Rarity);
        }
    }

    /// <summary>The relics of a people's making that a faction holds (what it covets of them).</summary>
    public IEnumerable<Relic> Coveted(Civilization civ, int faction) =>
        _all.Where(r => r.OriginCiv == civ.Id && r.Faction == faction && r.Rarity > Rarity.Storied && r.Place is RelicPlace.Bearer or RelicPlace.Room or RelicPlace.Site);
}
