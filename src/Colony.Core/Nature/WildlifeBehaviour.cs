using Colony.Core.Agents;
using Colony.Core.Combat;
using Colony.Core.Navigation;
using Colony.Core.World;

namespace Colony.Core.Nature;

/// <summary>
/// How animals behave (docs/design/wildlife.md, Behaviour). Every tick an animal finishes the step it is on; every
/// <see cref="SenseEvery"/> ticks it looks about (<see cref="Sense"/>: what is near, what that means for its kind), and
/// between steps it acts on its mode (<see cref="Act"/>). Herds share alarms; packs share hunts.
/// </summary>
public sealed partial class Wildlife
{
    private const int SenseEvery = 8;
    /// <summary>A stalking predator rushes its prey from this close.</summary>
    private const int Rush = 6;

    /// <summary>How close a stalking predator comes before prey of a kind notices it (the skittish are warier).</summary>
    private static int Alert(AnimalKind k) => k.Behaviour == AnimalBehaviour.Skittish ? 5 : 4;

    /// <summary>
    /// Whether prey notices a predator: one not hunting within 4 (it keeps an eye on it); a stalker only within its alert range
    /// (<see cref="Alert"/>), and then not always: the nearer, the likelier (a rush from 6 often takes it unawares).
    /// </summary>
    private static bool Spots(ColonySim sim, Animal prey, Animal hunter)
    {
        int d = Dist(hunter.Position, prey.Position);
        if (hunter.Mode != AnimalMode.Hunt) return d <= 4;
        if (d > Alert(prey.Kind)) return false;
        return d <= 1 || Roll(sim.Tick, prey.Id, hunter.Id, 0x86) < 1f - (d - 1) / (float)Alert(prey.Kind);
    }
    private readonly List<(TilePos To, float Cost)> _moves = new(12);

    private void Step(ColonySim sim, Animal a)
    {
        long t = sim.Tick;
        if (a.Caged >= 0) return; // in a net trap: it waits there
        bool sense = (t + a.Id) % SenseEvery == 0;
        if (sense && Spawning && a.Kept < 0 && (t + a.Id) % 40 == 0 && (FarFromEveryone(a.Position) ||
            a.Kind.Realm != AnimalRealm.Surface && a.Mode is not (AnimalMode.Raid or AnimalMode.Leave) && NobodyInRealm(a)))
        {
            a.Gone = true; // wandered off
            Log(sim, $"{Who(a)} wandered off");
            return;
        }
        if (a.NextStep is { } step)
        {
            if (++a.StepDone < a.StepTotal)
            {
                if (sense) Sense(sim, a);
                return;
            }
            a.Position = step;
            a.NextStep = null;
        }
        if (sense) Sense(sim, a);
        if (!a.Dead && !a.Gone) Act(sim, a);
    }

    // ---- Looking about ------------------------------------------------------------------------------------------------

    private void Sense(ColonySim sim, Animal a)
    {
        var k = a.Kind;
        if (k.IsAquatic && WaterCheck(sim, a)) return; // stranded: nothing matters but the water
        if (a.Kept >= 0) return; // kept: it minds its own business
        if (k.Exotic && !a.Sighted && NearestColonist(a.Position, 30, c => IsPlayers(sim, c)) is { } seer)
        {
            a.Sighted = true;
            sim.Announce(Lore.Voice.Say(sim, k.IsAquatic ? "beast_sighted_water" : "beast_sighted", seer.Faction, a.Id, ("beast", Cap(k.A)), ("colony", sim.Factions[seer.Faction].Name)),
                seer.Faction, EventKind.Bad, at: a.Position);
        }
        switch (k.Behaviour)
        {
            case AnimalBehaviour.Ravager: SenseRavager(sim, a); break;
            case AnimalBehaviour.Predator: SensePredator(sim, a); break;
            default: SensePrey(sim, a); break;
        }
    }

    /// <summary>The herbivores: run from predators on the hunt, ravagers and (by kind) people; defenders and brutes stand
    /// up to predators and charge people who come too near.</summary>
    private void SensePrey(ColonySim sim, Animal a)
    {
        if (a.Mode == AnimalMode.Fight) return; // (its fight is checked as it acts)
        long t = sim.Tick;
        var k = a.Kind;
        if (k.Behaviour != AnimalBehaviour.Gentle)
        {
            var danger = NearestAnimal(a, 12, o =>
                o.Kind.IsRavager && Dist(o.Position, a.Position) <= 10 && CanReach(sim, o.Kind, a) ||
                o.Kind.IsPredator && !k.Naive && CanEat(o, a, Pack(o)) && CanReach(sim, o.Kind, a) && Spots(sim, a, o));
            if (danger is not null)
            {
                // A defender stands up to its own size (a gaggle of geese sees off a fox, not wolves); a brute to one bigger.
                if (StandsUpTo(k, danger.Kind))
                    Engage(sim, a, null, danger, Balance.AnimalFightTicks, herd: true); // stands up to it, and so does its herd
                else Flee(sim, a, danger.Position, 160, alarm: true, why: Who(danger));
                return;
            }
        }
        int flee = k.Behaviour switch { AnimalBehaviour.Skittish => 9, AnimalBehaviour.Grazer => 7, AnimalBehaviour.Defender => 4, _ => 0 };
        int look = Math.Max(flee + 3, k.Behaviour == AnimalBehaviour.Brute ? Balance.BruteWarn : 0);
        if (look == 0) return;
        var c = NearestColonist(a.Position, look, Afoot);
        if (c is null)
        {
            if (a.Mode == AnimalMode.Warn) a.ModeUntil = Math.Min(a.ModeUntil, t + 10);
            return;
        }
        int d = Dist(c.Position, a.Position);
        // The herd shares the cooldown (its leader keeps the clock): one goose of a gaggle sees a passer-by off, not each in turn.
        long charged = Math.Max(a.ChargedAt, ById(a.Herd)?.ChargedAt ?? long.MinValue / 2);
        // (a jelly or a pike can only get at someone in the water)
        bool ready = t - charged >= Balance.ChargeCooldown && Quarry(sim, c) && CanReach(sim, k, c);
        if (k.IsAquatic && k.Behaviour == AnimalBehaviour.Brute && !CanReach(sim, k, c)) return; // nothing to stare down on the shore
        switch (k.Behaviour)
        {
            case AnimalBehaviour.Defender when d <= Balance.DefenderCharge && ready:
                Charge(sim, a, c, 100);
                break;
            case AnimalBehaviour.Brute when d <= Balance.BruteCharge && a.Mode == AnimalMode.Warn && ready:
                Charge(sim, a, c, Balance.AnimalFightTicks);
                break;
            case AnimalBehaviour.Brute when d <= Balance.BruteWarn:
                a.Mode = AnimalMode.Warn;
                a.Threat = c.Position;
                a.ModeUntil = t + 60;
                StopIfIdle(a);
                break;
            case AnimalBehaviour.Brute:
                break;
            default:
                if (d <= flee + (c.Drafted ? 3 : 0)) Flee(sim, a, c.Position, 120, alarm: true, why: c.Name);
                break;
        }
    }

    /// <summary>Whether a defender or brute stands its ground against a beast: a defender against its own size or smaller, a
    /// brute against one size bigger; never a ravager.</summary>
    internal static bool StandsUpTo(AnimalKind k, AnimalKind foe) =>
        !foe.IsRavager && k.Behaviour switch
        {
            AnimalBehaviour.Defender => foe.Size <= k.Size,
            AnimalBehaviour.Brute => (int)foe.Size <= (int)k.Size + 1,
            _ => false,
        };

    private void SensePredator(ColonySim sim, Animal a)
    {
        if (a.Mode is AnimalMode.Fight or AnimalMode.Hunt or AnimalMode.Feed or AnimalMode.Leave) return;
        if (a.Mode == AnimalMode.Rest && sim.Tick < a.ModeUntil)
        {
            // Lying up: it doesn't hunt; only someone coming right up stirs it.
            if (NearestColonist(a.Position, 4, Afoot) is { } waker) Flee(sim, a, waker.Position, 120, alarm: false, why: waker.Name);
            return;
        }
        long t = sim.Tick;
        var k = a.Kind;
        bool hungry = t - a.LastMeal >= Balance.PredatorHungry;
        bool starving = t - a.LastMeal >= Balance.PredatorStarving;
        bool hurt = a.Health * 100 < k.MaxHealth * 40;
        bool pack = Pack(a);
        // People: it keeps clear of them (of the armed further), unless starving and finding one alone.
        if (NearestColonist(a.Position, 10, Afoot) is { } near)
        {
            int d = Dist(near.Position, a.Position);
            if ((!starving || hurt || near.Drafted || k.Size == AnimalSize.Small) && d <= (near.Drafted ? 10 : 6))
            {
                Flee(sim, a, near.Position, 120, alarm: false, why: near.Name);
                return;
            }
        }
        if (starving && !hurt && (k.Size >= AnimalSize.Medium) && LoneColonist(sim, a, 14) is { } lone)
        {
            Engage(sim, a, lone, null, Balance.HuntTicks, herd: true);
            sim.Announce(Lore.Voice.Say(sim, "beasts_starving_attack", lone.Faction, a.Id, ("beasts", pack ? $"A pack of {k.Plural}" : Cap(k.A)), ("name", lone.Name)), lone, EventKind.Attack);
            return;
        }
        if (hungry && !hurt && NearestAnimal(a, 16, o => CanEat(a, o, pack) && CanReach(sim, k, o)) is { } prey)
        {
            Hunt(sim, a, prey);
            return;
        }
        // Tracking: hungry with no game in sight, the leader follows the scent of some farther off, and moves its range there
        // (the pack comes with it). Without it a pack whose range holds no prey starves and turns on people.
        if (hungry && !hurt && a.Leads && a.Mode is AnimalMode.Graze or AnimalMode.Wander && (t + a.Id) % 80 == 0
            && NearestAnimal(a, Balance.PredatorTrack, o => CanEat(a, o, pack) && CanReach(sim, k, o)) is { } far)
        {
            a.Home = far.Position;
            a.Goal = far.Position;
            a.Mode = AnimalMode.Wander;
            a.ModeUntil = t + 800;
            Log(sim, $"{Who(a)} picks up the scent of {Who(far)}");
            return;
        }
        // Too big to tangle with: a ravager, or a brute bigger than it (or as big, alone).
        if (NearestAnimal(a, 5, o => o.Kind.IsRavager || o.Kind.Behaviour == AnimalBehaviour.Brute && (o.Kind.Size > k.Size || o.Kind.Size == k.Size && !pack)) is { } big)
            Flee(sim, a, big.Position, 80, alarm: false, why: Who(big));
    }

    private void SenseRavager(ColonySim sim, Animal a)
    {
        long t = sim.Tick;
        if (a.Mode == AnimalMode.Leave) return;
        if (t >= a.ModeUntil || a.Health * 100 < a.Kind.MaxHealth * 20)
        {
            bool hurt = t < a.ModeUntil;
            Leave(sim, a, a.Home);
            if (a.Leads && (uint)a.RaidFaction < (uint)sim.Factions.Count)
            {
                bool pack = a.Kind.GroupMax > 1;
                string who = pack ? $"The {a.Kind.Plural}" : $"The {a.Kind.Name.ToLowerInvariant()}";
                sim.Announce(hurt ? Lore.Voice.Say(sim, "beasts_driven_off", a.RaidFaction, a.Id, ("beasts", who))
                    : Lore.Voice.Say(sim, "beasts_gave_up", a.RaidFaction, a.Id, ("beasts", who), ("colony", sim.Factions[a.RaidFaction].Name)), a.RaidFaction, EventKind.Good);
            }
            return;
        }
        if (a.Mode == AnimalMode.Fight && !a.TargetIsAnimal && ResolveColonist(sim, a) is { } held && Quarry(sim, held) && Dist(held.Position, a.Position) <= 20 && Reaches(sim, a, held)) return;
        if (a.Mode == AnimalMode.Fight && a.TargetIsAnimal && ResolveAnimal(a) is not null) return; // (whatever struck it)
        if (NearestColonist(a.Position, 20, c => Quarry(sim, c) && Reaches(sim, a, c)) is { } prey)
        {
            if (a.TargetId != prey.Id || a.Mode != AnimalMode.Fight) a.Path = null;
            a.Mode = AnimalMode.Fight;
            a.TargetId = prey.Id;
            a.TargetIsAnimal = false;
            a.TargetColonist = prey;
        }
        else
        {
            if (a.Mode == AnimalMode.Fight) { a.ClearTarget(); a.Mode = AnimalMode.Raid; }
            // It has the colony's scent: it makes for the nearest of its people, wherever they are (a pack follows its leader).
            if ((t + a.Id) % 40 < SenseEvery && (a.Leads || Leader(a) is null))
            {
                Colonist? best = null;
                int bestD = int.MaxValue;
                foreach (var c in sim.Colonists)
                {
                    if (c.Faction != a.RaidFaction || !Quarry(sim, c) || !Reaches(sim, a, c)) continue;
                    int d = Dist(c.Position, a.Position);
                    if (d < bestD) (best, bestD) = (c, d);
                }
                if (best is not null && Dist(best.Position, a.Home) > 6)
                {
                    a.Home = best.Position;
                    a.Goal = best.Position;
                    a.Path = null;
                }
            }
            else if (!a.Leads && Leader(a) is { } lead && lead.Mode == AnimalMode.Raid) a.Home = lead.Home;
        }
    }

    /// <summary>Its pack: three or more of its herd within 8 (itself counted). A pack takes bigger prey.</summary>
    private bool Pack(Animal a)
    {
        if (a.Kind.GroupMax < 3) return false;
        int n = 0;
        for (int bx = (a.Position.X - 8) >> Shift; bx <= (a.Position.X + 8) >> Shift; bx++)
        for (int by = (a.Position.Y - 8) >> Shift; by <= (a.Position.Y + 8) >> Shift; by++)
        {
            if (!_beasts.TryGetValue(((long)bx << 32) | (uint)by, out var list)) continue;
            foreach (var o in list)
                if (o.Herd == a.Herd && !o.Dead && Dist(o.Position, a.Position) <= 8) n++;
        }
        return n >= 3;
    }

    /// <summary>
    /// Whether a predator takes an animal: prey (no hunter or ravager), no bigger than itself (a pack: one size bigger), and not a
    /// big gentle giant unless it hunts as a pack. A fox takes only the small.
    /// </summary>
    internal static bool CanEat(Animal hunter, Animal prey, bool pack)
    {
        if (!prey.Kind.IsPrey || prey.Dead) return false;
        int reach = (int)hunter.Kind.Size + (pack ? 1 : 0);
        if (hunter.Kind.Size == AnimalSize.Small) reach = 0;
        if ((int)prey.Kind.Size > reach) return false;
        if (prey.Kind.Behaviour == AnimalBehaviour.Gentle && prey.Kind.Size == AnimalSize.Large && !pack) return false;
        return true;
    }

    /// <summary>Whether it can walk to a colonist: the same walkable component (people indoors behind walls, or up a ledge, are
    /// safe from it; it prowls round instead).</summary>
    private static bool Reaches(ColonySim sim, Animal a, Colonist c)
    {
        int mine = sim.Connectivity.ComponentOf(a.Position);
        return mine >= 0 && mine == sim.Connectivity.ComponentOf(c.Position);
    }

    /// <summary>A colonist it might take, alone: a quarry within the range with no other person within 8 of it.</summary>
    private Colonist? LoneColonist(ColonySim sim, Animal a, int range)
    {
        var c = NearestColonist(a.Position, range, x => Quarry(sim, x) && Reaches(sim, a, x) && CanReach(sim, a.Kind, x));
        if (c is null) return null;
        return CountColonists(c.Position, 8, Afoot) > 1 ? null : c;
    }

    // ---- Acting --------------------------------------------------------------------------------------------------------

    private void Act(ColonySim sim, Animal a)
    {
        long t = sim.Tick;
        switch (a.Mode)
        {
            case AnimalMode.Graze:
            case AnimalMode.Rest:
            case AnimalMode.Feed:
                if (!a.Leads && a.Mode != AnimalMode.Feed && Leader(a) is { } lead && Dist(lead.Position, a.Position) > 5)
                {
                    a.Mode = AnimalMode.Wander;
                    a.Goal = NearLeader(sim, a, lead);
                    return;
                }
                if (t >= a.ModeUntil) Idle(sim, a);
                else Alight(sim, a); // a flier comes down to rest
                break;
            case AnimalMode.Warn:
                if (t >= a.ModeUntil) Idle(sim, a);
                break;
            case AnimalMode.Wander:
                if (!a.Leads && Leader(a) is { } leader && Dist(leader.Position, a.Goal) > 4) a.Goal = NearLeader(sim, a, leader);
                if (Dist(a.Position, a.Goal) <= 1 || a.Stuck > 6) Rest(sim, a, AnimalMode.Graze, 40, 200);
                else StepToward(sim, a, a.Goal, 1.5f, path: false);
                break;
            case AnimalMode.Flee:
                if (t >= a.ModeUntil) { a.ToWater = false; Rest(sim, a, AnimalMode.Graze, 30, 90); break; }
                if (a.ToWater)
                {
                    // An otter, a hippo, a seal: into the water first, then away.
                    if (DepthOf(sim, a.Position) >= 1f || a.Position == a.Goal || a.Stuck > 4) a.ToWater = false;
                    else { StepToward(sim, a, a.Goal, 0.8f, path: false); break; }
                }
                if (!StepAway(sim, a, a.Threat, a.Kind.Behaviour == AnimalBehaviour.Gentle ? 1f : 0.8f) && a.Stuck > 8)
                    a.ModeUntil = Math.Min(a.ModeUntil, t + 20); // cornered: it calms down where it is
                break;
            case AnimalMode.Fight:
                ActFight(sim, a);
                break;
            case AnimalMode.Hunt:
                ActHunt(sim, a);
                break;
            case AnimalMode.Raid:
                if (Dist(a.Position, a.Goal) <= 3 || a.Stuck > 12) a.Goal = Around(sim, a.Home, 8, a.Id);
                StepToward(sim, a, a.Goal, 1f, path: true);
                break;
            case AnimalMode.Leave:
                // (one that can't get farther, an aquatic one shut in a lake or a beast in a dead end, slips away once nobody is
                // near to watch)
                if (Dist(a.Position, a.Threat) > 70 || (a.Stuck > 20 || t >= a.ModeUntil) && NearestColonist(a.Position, 30, Afoot) is null)
                {
                    a.Gone = true;
                    Log(sim, $"{Who(a)} is gone");
                    break;
                }
                StepAway(sim, a, a.Threat, 1.1f);
                break;
            case AnimalMode.Stranded:
                ActStranded(sim, a);
                break;
        }
    }

    private void ActFight(ColonySim sim, Animal a)
    {
        long t = sim.Tick;
        var k = a.Kind;
        TilePos where;
        Colonist? person = null;
        Animal? beast = null;
        if (a.TargetIsAnimal) beast = ResolveAnimal(a);
        else person = ResolveColonist(sim, a);
        bool valid = beast is not null || person is not null && !person.Downed && !person.Dead && !person.IsCaptive;
        if (valid) where = beast?.Position ?? person!.Position;
        else where = a.Position;
        if (!valid || (!k.IsRavager && t >= a.ModeUntil) || Dist(where, a.Position) > (k.IsRavager ? 24 : 16))
        {
            EndFight(sim, a);
            return;
        }
        var slot = MeleeSlot(sim, a, where, person is not null ? Melee.KeyOf(person) : Melee.KeyOf(beast!), k.Attack.Reach);
        if (Gear.InReach(a.Position, where, k.Attack.Reach) && (slot is null || slot == a.Position))
        {
            if (t >= a.StrikeAt) Strike(sim, a, person, beast);
            return;
        }
        if (slot is { } s)
        {
            if (s != a.Position && !StepToward(sim, a, s, 0.8f, path: false) && a.Stuck > 6) a.Slot = null; // (pick another)
            return;
        }
        if (!StepToward(sim, a, where, 0.8f, path: true) && a.Stuck > 40) EndFight(sim, a); // no way to it after all
    }

    /// <summary>
    /// The cell a beast takes round its foe or prey once near (<see cref="Melee"/>): a pack spreads round what it attacks
    /// rather than piling onto one tile, and waits a step behind with no room. Null: still far off, or a flier or a swimmer
    /// (they close in as they always have).
    /// </summary>
    private static TilePos? MeleeSlot(ColonySim sim, Animal a, TilePos foe, int foeKey, int reach)
    {
        if (a.Kind.Flies || a.Kind.Swims || Dist(a.Position, foe) > reach + Melee.Near) return a.Slot = null;
        long t = sim.Tick;
        bool look = a.Slot is not { } held || a.SlotFoe != foeKey || (t + a.Id) % 10 == 5 ||
                    (a.SlotQueued ? Math.Max(Math.Abs(held.X - foe.X), Math.Abs(held.Y - foe.Y)) > reach + 2 : !Gear.InReach(held, foe, reach));
        if (!look) return a.Slot;
        var w = sim.World;
        var self = a.Position;
        a.Slot = sim.Melee.Pick(sim, Melee.KeyOf(a), self, a.SlotFoe == foeKey ? a.Slot : null, foe, reach,
            c => Movement.IsStandable(w, c) && Math.Abs(c.Z - self.Z) <= 2 && CanEnter(sim, a, c), out a.SlotQueued);
        a.SlotFoe = foeKey;
        return a.Slot;
    }

    private void ActHunt(ColonySim sim, Animal a)
    {
        long t = sim.Tick;
        var prey = ResolveAnimal(a);
        if (prey is null || !prey.Kind.IsPrey || !CanReach(sim, a.Kind, prey)) // (escaped into the water, or out of it)
        {
            a.ClearTarget();
            Rest(sim, a, AnimalMode.Graze, 40, 120);
            return;
        }
        if (t >= a.ModeUntil)
        {
            a.ClearTarget();
            // (a failed chase: it lies up a while before it tries again)
            Log(sim, $"{Who(a)} gives up the chase of {Who(prey)}");
            Rest(sim, a, AnimalMode.Rest, 300, 600);
            return;
        }
        var slot = MeleeSlot(sim, a, prey.Position, Melee.KeyOf(prey), 1);
        if (Gear.InReach(a.Position, prey.Position, 1) && (slot is null || slot == a.Position))
        {
            if (t >= a.StrikeAt) Strike(sim, a, null, prey);
            return;
        }
        if (slot is { } s && s != a.Position)
        {
            if (!StepToward(sim, a, s, 0.55f, path: false) && a.Stuck > 6) a.Slot = null;
            return;
        }
        // It stalks (slow, low: prey only notices it close, see Alert), then rushes the last stretch.
        StepToward(sim, a, prey.Position, Dist(a.Position, prey.Position) > Rush ? 1.3f : 0.55f, path: false);
    }

    /// <summary>A fight is over: a ravager goes back to its rampage, a predator about its business, a beast that charged
    /// back to grazing (and won't charge again for a while).</summary>
    private void EndFight(ColonySim sim, Animal a)
    {
        long t = sim.Tick;
        a.ClearTarget();
        a.Path = null;
        if (a.Kind.IsRavager) { a.Mode = AnimalMode.Raid; return; } // (its rampage's end is still ModeUntil)
        a.ChargedAt = t;
        Rest(sim, a, AnimalMode.Graze, 40, 120);
    }

    /// <summary>What it does next when it has nothing on: a follower keeps near its leader; one on its own wanders a little
    /// way (back toward its range when it has strayed), grazes, or lies down.</summary>
    private void Idle(ColonySim sim, Animal a)
    {
        long t = sim.Tick;
        if (Spawning && a.Leads && t - a.Born > Stay(a))
        {
            // Its time here is up: it moves on with its herd, away from the colony, and others come in its place.
            var from = NearestColonist(a.Position, Balance.AnimalDespawn, c => IsPlayers(sim, c))?.Position ?? a.Home;
            foreach (var o in _animals)
                if (o.Herd == a.Herd && !o.Dead && !o.Gone && o.Mode is not (AnimalMode.Fight or AnimalMode.Hunt)) Leave(sim, o, from);
            return;
        }
        if (!a.Leads && Leader(a) is { } lead)
        {
            if (Dist(lead.Position, a.Position) > 3 || Roll(t, a.Id, 0, 0x81) < 0.3f)
            {
                a.Mode = AnimalMode.Wander;
                a.Goal = NearLeader(sim, a, lead);
                a.Stuck = 0;
            }
            else Rest(sim, a, lead.Mode == AnimalMode.Rest ? AnimalMode.Rest : AnimalMode.Graze, 60, 200);
            return;
        }
        float r = Roll(t, a.Id, 1, 0x81);
        float wander = a.Kind.IsPredator ? 0.65f : a.Kind.Behaviour == AnimalBehaviour.Gentle ? 0.35f : 0.5f;
        if (r < wander)
        {
            a.Mode = AnimalMode.Wander;
            a.Stuck = 0;
            var from = Dist(a.Position, a.Home) > Balance.AnimalRange ? a.Home : a.Position;
            if (Drift(sim, a)) from = a.Home; // a roaming group's range moves along its way
            a.Goal = Around(sim, from, 6, a.Id, a.Kind);
            // It keeps clear of buildings: a way that would take it in among them turns out the far side, and a range that has
            // buildings round it moves off with it.
            var clear = ShyGoal(sim, a, a.Goal);
            if (clear != a.Goal)
            {
                a.Goal = clear;
                if (NearBuilt(sim, a.Home.X, a.Home.Y)) a.Home = clear;
            }
        }
        else if (r < 0.88f) Rest(sim, a, AnimalMode.Graze, 60, 240);
        else Rest(sim, a, AnimalMode.Rest, 300, 900);
    }

    /// <summary>How long a group keeps to its range before it moves on (2 to 6 days; by its id).</summary>
    private static long Stay(Animal a) => (long)(Balance.Day * (Balance.AnimalStayMin + Roll(0, a.Id, 7, 0x85) * (Balance.AnimalStayMax - Balance.AnimalStayMin)));

    private static void Rest(ColonySim sim, Animal a, AnimalMode mode, int min, int max)
    {
        a.Mode = mode;
        a.ModeUntil = sim.Tick + min + (int)(Roll(sim.Tick, a.Id, 2, 0x82) * (max - min));
        a.Stuck = 0;
    }

    private Animal? Leader(Animal a) => a.Leads ? null : ById(a.Herd);

    private static TilePos NearLeader(ColonySim sim, Animal a, Animal lead) => Around(sim, lead.Position, 2, a.Id, a.Kind);

    /// <summary>A standable cell within <paramref name="r"/> of a spot (picked by the tick and an id) that suits the kind (an
    /// aquatic one: in its water), or the spot.</summary>
    private static TilePos Around(ColonySim sim, TilePos at, int r, int id, AnimalKind? kind = null)
    {
        var w = sim.World;
        int tries = kind is { IsAquatic: true } or { Realm: not AnimalRealm.Surface } ? 8 : 4;
        for (int k = 0; k < tries; k++)
        {
            int x = at.X + (int)MathF.Round((Roll(sim.Tick, id, k, 0x83) * 2 - 1) * r);
            int y = at.Y + (int)MathF.Round((Roll(sim.Tick, id, k, 0x84) * 2 - 1) * r);
            if (!w.InBounds(x, y, 0)) continue;
            foreach (int dz in (ReadOnlySpan<int>)[0, 1, -1, 2, -2, 3, -3])
            {
                var p = new TilePos(x, y, at.Z + dz);
                if (!Movement.IsStandable(w, p)) continue;
                if (kind is { IsAquatic: true } && !Suits(sim, kind, p)) break;
                if (kind is { Realm: not AnimalRealm.Surface } && !FitsRealm(sim, kind, p)) break;
                return p;
            }
        }
        return at;
    }

    // ---- Turning to fight, hunt, run --------------------------------------------------------------------------------

    /// <summary>Starts a fight with a colonist or an animal; with <paramref name="herd"/> the rest of its herd near (and not
    /// already fighting) join in.</summary>
    private void Engage(ColonySim sim, Animal a, Colonist? person, Animal? beast, int ticks, bool herd)
    {
        long t = sim.Tick;
        void Start(Animal x)
        {
            if (x.TargetId != (person?.Id ?? beast!.Id) || x.Mode != AnimalMode.Fight) x.Path = null;
            x.Mode = AnimalMode.Fight;
            x.TargetId = person?.Id ?? beast!.Id;
            x.TargetIsAnimal = beast is not null;
            x.TargetColonist = person;
            x.TargetAnimal = beast;
            if (!x.Kind.IsRavager) x.ModeUntil = t + ticks;
            x.Stuck = 0;
        }
        bool fresh = a.Mode != AnimalMode.Fight || a.TargetId != (person?.Id ?? beast!.Id);
        Start(a);
        int joined = 0;
        if (herd)
            foreach (var o in _animals)
                if (o != a && o.Herd == a.Herd && !o.Dead && !o.Gone && o.Mode != AnimalMode.Fight && o.Kind.FightsBack && Dist(o.Position, a.Position) <= 10) { Start(o); joined++; }
        if (fresh) Log(sim, $"{Who(a)}{(joined > 0 ? $" (and {joined} of its herd)" : "")} fights {(person is not null ? person.Name : Who(beast!))}");
    }

    /// <summary>Charges someone who came too near (a defender's or brute's warning made good).</summary>
    private void Charge(ColonySim sim, Animal a, Colonist c, int ticks)
    {
        a.ChargedAt = sim.Tick;
        if (ById(a.Herd) is { } lead) lead.ChargedAt = sim.Tick;
        Engage(sim, a, c, null, ticks, herd: false);
        sim.Announce(Lore.Voice.Say(sim, "beast_charges", c.Faction, a.Id, ("beast", Cap(a.Kind.A)), ("name", c.Name)), c, EventKind.Attack);
    }

    private void Hunt(ColonySim sim, Animal a, Animal prey)
    {
        long t = sim.Tick;
        void Start(Animal x)
        {
            x.Mode = AnimalMode.Hunt;
            x.TargetId = prey.Id;
            x.TargetIsAnimal = true;
            x.TargetAnimal = prey;
            x.ModeUntil = t + Balance.HuntTicks;
            x.Stuck = 0;
            x.Path = null;
        }
        Start(a);
        int joined = 0;
        foreach (var o in _animals)
            if (o != a && o.Herd == a.Herd && !o.Dead && !o.Gone && o.Mode is not (AnimalMode.Fight or AnimalMode.Hunt or AnimalMode.Feed) && Dist(o.Position, a.Position) <= 10) { Start(o); joined++; }
        Log(sim, $"{Who(a)}{(joined > 0 ? $" and {joined} of its pack" : "")} {(joined > 0 ? "hunt" : "hunts")} {Who(prey)}, {Dist(a.Position, prey.Position)} tiles off");
    }

    /// <summary>"red deer #12" (for the trace).</summary>
    internal static string Who(Animal a) => $"{a.Kind.Name.ToLowerInvariant()} #{a.Id}";

    /// <summary>Diagnostics only (the bench's wildlife report, tests): what the animals do, as it happens. Not sim state.</summary>
    public Action<string>? Trace { get; set; }

    private void Log(ColonySim sim, string what)
    {
        if (Trace is { } t) t($"day {sim.Tick / Balance.Day,3} {sim.Tick % Balance.Day,4}: {what}");
    }

    /// <summary>Runs from a spot for a while; with <paramref name="alarm"/> its herd near runs too.</summary>
    private void Flee(ColonySim sim, Animal a, TilePos from, int ticks, bool alarm, string why = "")
    {
        long t = sim.Tick;
        if (a.Mode != AnimalMode.Flee) Log(sim, $"{Who(a)}{(alarm && a.Kind.GroupMax > 1 ? " and its herd" : "")} {(a.Mode == AnimalMode.Rest ? "jumps up and " : "")}runs from {why}");
        void Start(Animal x)
        {
            bool fresh = x.Mode != AnimalMode.Flee;
            x.Mode = AnimalMode.Flee;
            x.Threat = from;
            x.ModeUntil = fresh ? t + ticks : Math.Max(x.ModeUntil, t + ticks);
            if (fresh) x.Stuck = 0;
            x.ClearTarget();
            x.Path = null;
            if (fresh) SeekWater(sim, x, from);
        }
        Start(a);
        if (!alarm) return;
        foreach (var o in _animals)
            if (o != a && o.Herd == a.Herd && !o.Dead && !o.Gone && o.Mode is not (AnimalMode.Fight or AnimalMode.Flee) && Dist(o.Position, a.Position) <= 12)
                Start(o);
    }

    private void Leave(ColonySim sim, Animal a, TilePos from)
    {
        if (a.Kept >= 0) { a.ClearTarget(); a.Mode = AnimalMode.Graze; a.ModeUntil = sim.Tick + 60; return; } // kept: it stays
        LeaveNow(sim, a, from);
    }

    private void LeaveNow(ColonySim sim, Animal a, TilePos from)
    {
        a.ClearTarget();
        if (a.Mode != AnimalMode.Leave) Log(sim, $"{Who(a)} leaves");
        a.Mode = AnimalMode.Leave;
        a.ModeUntil = sim.Tick + Balance.Day / 4; // (by then it slips away, wherever it has got to, once unwatched)
        a.Threat = from;
        a.Path = null;
        a.Stuck = 0;
    }

    /// <summary>A brute that starts to warn stops where it stands (it finishes the step it is on).</summary>
    private static void StopIfIdle(Animal a) => a.Path = null;

    private Colonist? ResolveColonist(ColonySim sim, Animal a)
    {
        if (a.TargetId < 0 || a.TargetIsAnimal) return null;
        if (a.TargetColonist is { } c && c.Id == a.TargetId && !c.Dead && !sim.Leaving(c)) return c;
        a.TargetColonist = null;
        foreach (var x in sim.Colonists)
            if (x.Id == a.TargetId) { a.TargetColonist = x; break; }
        return a.TargetColonist is { Dead: false } found ? found : null;
    }

    private Animal? ResolveAnimal(Animal a)
    {
        if (a.TargetId < 0 || !a.TargetIsAnimal) return null;
        if (a.TargetAnimal is { } t && t.Id == a.TargetId && !t.Dead && !t.Gone) return t;
        a.TargetAnimal = ById(a.TargetId);
        return a.TargetAnimal;
    }

    // ---- Blows ---------------------------------------------------------------------------------------------------------

    /// <summary>The wound a kind leaves (<c>docs/design/injuries.md</c>): brutes and gentle giants trample and crush, defenders
    /// gore with horns and tusks, the rest bite and claw.</summary>
    internal static Agents.DamageType WoundOf(AnimalKind k) => k.Behaviour switch
    {
        AnimalBehaviour.Brute or AnimalBehaviour.Gentle => Agents.DamageType.Blunt,
        AnimalBehaviour.Defender => Agents.DamageType.Stab,
        _ => Agents.DamageType.Bite,
    };

    private void Strike(ColonySim sim, Animal a, Colonist? person, Animal? beast)
    {
        long t = sim.Tick;
        var atk = a.Kind.Attack;
        a.StrikeAt = t + atk.Cooldown;
        a.LastStrike = t;
        if (atk.Damage <= 0) return;
        if (person is not null)
        {
            int seed = 1_000_000 + a.Id;
            int dmg = Gear.Resolve(atk.Damage, atk.Pierce, person.Protect, person.Block, Gear.Roll(t, seed, person.Id, 1), Gear.Roll(t, seed, person.Id, 2));
            if (!person.Wards(sim, a, seed)) person.TakeHit(sim, dmg, a.Kind.A, seed, WildFaction, type: WoundOf(a.Kind));
            Log(sim, $"{Who(a)} strikes {person.Name} for {dmg} ({person.Health} left{(person.Downed ? ", struck down" : "")})");
            if (!person.Downed) return;
            // Someone struck down: a predator (and its pack) has had enough of people, a defender or brute is satisfied, a
            // ravager looks for the next.
            if (a.Kind.IsPredator)
                foreach (var o in _animals)
                    if (o.Herd == a.Herd && !o.Dead && !o.Gone && o.Mode == AnimalMode.Fight && !o.TargetIsAnimal) Leave(sim, o, person.Position);
            if (a.Mode == AnimalMode.Fight) EndFight(sim, a);
            // A raiding pack that has struck down enough has had its fill: it drags off.
            if (a.Kind.IsRavager && a.RaidFaction >= 0 && (ById(a.Herd) ?? a) is { } lead && ++lead.Mauled >= Glut(lead.Strength))
            {
                bool pack = lead.Strength > 1;
                Retreat(sim, a, Lore.Voice.Say(sim, "beasts_glutted", a.RaidFaction, a.Id, ("beasts", pack ? $"The {a.Kind.Plural}" : $"The {a.Kind.Name.ToLowerInvariant()}")));
            }
            return;
        }
        if (beast is null) return;
        int hit = atk.Damage - beast.Kind.Armour;
        if (hit <= 0) hit = Roll(t, a.Id, beast.Id, 0x91) < 0.25f ? 1 : 0;
        Hurt(sim, beast, hit, null, a);
    }

    /// <summary>
    /// A blow lands on an animal, from a colonist or another animal. At no health it dies: slain by a colonist it leaves
    /// its meat (and its range is hunted that much more); killed by a predator, the predator feeds. Struck and alive, a beast
    /// that fights back turns on its striker (a defender's herd with it), a hurt predator runs, the rest flee (their herd too).
    /// </summary>
    internal void Hurt(ColonySim sim, Animal o, int damage, Colonist? byPerson, Animal? byBeast)
    {
        if (o.Dead || o.Gone) return;
        long t = sim.Tick;
        o.Health -= damage;
        o.LastHurt = t;
        if (o.Health <= 0)
        {
            Kill(sim, o, byPerson, byBeast);
            return;
        }
        var k = o.Kind;
        var from = byPerson?.Position ?? byBeast?.Position ?? o.Position;
        if (byPerson is null && byBeast is null) return;
        bool hurt = o.Health * 100 < k.MaxHealth * 40;
        bool fights = k.FightsBack && !(k.IsPredator && hurt) && !(k.Behaviour == AnimalBehaviour.Defender && o.Health * 100 < k.MaxHealth * 20);
        if (fights)
        {
            bool already = o.Mode == AnimalMode.Fight && (o.TargetIsAnimal ? o.TargetId == byBeast?.Id : o.TargetId == byPerson?.Id);
            // A ravager keeps to the one it is mauling if that one is in reach; any other turns on whoever struck it.
            bool keep = k.IsRavager && o.Mode == AnimalMode.Fight && !already &&
                        (o.TargetIsAnimal ? ResolveAnimal(o)?.Position : ResolveColonist(sim, o)?.Position) is { } cur && Gear.InReach(o.Position, cur, 1);
            if (already) { if (!k.IsRavager) o.ModeUntil = Math.Max(o.ModeUntil, t + Balance.AnimalFightTicks); }
            // Its herd joins in against a person, or a beast it stands up to (geese scatter from a wolf that seizes one).
            else if (!keep) Engage(sim, o, byPerson, byBeast, Balance.AnimalFightTicks, herd: byBeast is null ? k.Behaviour is AnimalBehaviour.Defender or AnimalBehaviour.Brute : StandsUpTo(k, byBeast.Kind));
            return;
        }
        Flee(sim, o, from, k.Behaviour == AnimalBehaviour.Gentle ? 200 : 160, alarm: !k.IsPredator, why: "a blow from " + (byPerson?.Name ?? Who(byBeast!)));
    }

    internal void KillForTest(ColonySim sim, Animal o, Colonist byPerson) => Kill(sim, o, byPerson, null);

    private void Kill(ColonySim sim, Animal o, Colonist? byPerson, Animal? byBeast)
    {
        long t = sim.Tick;
        o.Dead = true;
        Log(sim, $"{Who(o)} was killed by {(byPerson?.Name ?? (byBeast is null ? "something" : Who(byBeast)))}");
        o.Health = 0;
        o.NextStep = null;
        // A raiding pack that has lost a third of its number breaks and runs.
        if (o.Kind.IsRavager && o.RaidFaction >= 0)
        {
            var lead = o.Leads ? o : ById(o.Herd);
            int strength = lead?.Strength ?? 0, left = 0;
            foreach (var x in _animals)
                if (x != o && x.Herd == o.Herd && !x.Dead && !x.Gone && x.Mode != AnimalMode.Leave) left++;
            if (strength > 1 && left > 0 && left * 3 <= strength * 2)
                Retreat(sim, o, Lore.Voice.Say(sim, "beasts_bloodied", o.RaidFaction, o.Id, ("beasts", $"The {o.Kind.Plural}"), ("colony", sim.Factions[o.RaidFaction].Name)));
        }
        if (byPerson is not null)
        {
            Slain++;
            Blood(byPerson.Faction, o.Kind);
            if (o.Kind.Meat > 0) sim.Items.Drop(Grounded(sim, o.Position), Industry.Catalog.Item("meat"), o.Kind.Meat);
            int key = HuntedKey(o.Position);
            _hunted[key] = _hunted.GetValueOrDefault(key) + 1;
            if (o.Kind.Size == AnimalSize.Large || o.Kind.Exotic || o.Kind.IsRavager)
                sim.Announce(Lore.Voice.Say(sim, "beast_slain", byPerson.Faction, o.Id, ("name", byPerson.Name), ("beast", o.Kind.A)), byPerson, EventKind.Good);
            if (o.Kind.IsRavager && // a great beast: a deed for the history
                sim.Chronicle.Record(sim, byPerson, Lore.ChronicleKind.BeastSlain, $"The Slaying of the {Lore.Chronicle.TitleCase(o.Kind.Name)}",
                    $"{byPerson.Name} slew {o.Kind.A}{(o.RaidFaction == byPerson.Faction ? " that came for the colony" : "")}", 2) is { } slaying)
                slaying.Beast = o.Kind.Index; // (a statue of it carves the beast)
            if (o.Kind.IsRavager) sim.Epithets.SlewBeast(sim, byPerson, o.Kind);
            return;
        }
        if (byBeast is null)
        {
            // Died out of the water: it lies where it gave up, food for whoever finds it.
            if (o.Mode == AnimalMode.Stranded)
            {
                Log(sim, $"{Who(o)} died stranded");
                if (o.Kind.Meat > 0) sim.Items.Drop(Grounded(sim, o.Position), Industry.Catalog.Item("meat"), o.Kind.Meat);
            }
            return;
        }
        Kills++;
        if (!byBeast.Kind.IsPredator) return;
        // The predator (and its pack on the same quarry) feeds, and is fed for a while.
        foreach (var x in _animals)
            if (x == byBeast || x.Herd == byBeast.Herd && x.TargetIsAnimal && x.TargetId == o.Id && !x.Dead && !x.Gone)
            {
                x.ClearTarget();
                x.Mode = AnimalMode.Feed;
                x.ModeUntil = t + 300 + (int)(Roll(t, x.Id, 3, 0x92) * 200);
                x.LastMeal = t;
                x.Path = null;
            }
    }

    // ---- Moving --------------------------------------------------------------------------------------------------------

    /// <summary>Whether an animal goes into a cell: never up into the sky's layer; deep water only with a purpose (running, chasing,
    /// raiding, leaving: they swim, slowly) or if it is a water kind; grazing and wandering keep to the shallows.</summary>
    private static bool CanEnter(ColonySim sim, Animal a, TilePos to)
    {
        // Each keeps to its layer (a raider on its raid, or leaving, goes where it must; the land's keep out from under the islands).
        bool raiding = a.Mode is AnimalMode.Raid or AnimalMode.Leave;
        if (a.Kind.Realm == AnimalRealm.Surface || raiding)
        {
            if (sim.World.Sky is { } sky && sky.IslandAt(to.X, to.Y) >= 0 && to.Z >= sky.BottomAt(to.X, to.Y) - 2 && a.Kind.Realm != AnimalRealm.Sky) return false;
        }
        else if (!FitsRealm(sim, a.Kind, to)) return false;
        if (IntoBuilding(sim, a, to)) return false; // (only those besetting people go in)
        // At ease, it doesn't walk in among buildings (one already there may walk on: out, mostly).
        if (AtEase(a) && a.Kind.Realm == AnimalRealm.Surface && !a.Kind.IsAquatic && (to.X >> 3 != a.Position.X >> 3 || to.Y >> 3 != a.Position.Y >> 3)
            && sim.Wildlife.NearBuilt(sim, to.X, to.Y) && !sim.Wildlife.NearBuilt(sim, a.Position.X, a.Position.Y)) return false;
        switch (a.Kind.Habitat)
        {
            case AnimalHabitat.Aquatic: return a.Mode == AnimalMode.Stranded || DepthOf(sim, to) >= a.Kind.Depth; // never out of it of its own will
            case AnimalHabitat.Semiaquatic: return true;
        }
        if (!a.Kind.Water && a.Mode is not (AnimalMode.Flee or AnimalMode.Fight or AnimalMode.Hunt or AnimalMode.Raid or AnimalMode.Leave) && sim.Water.Level(to) >= 3) return false;
        return true;
    }

    private static void Begin(ColonySim sim, Animal a, TilePos to, float cost, float pace)
    {
        int level = sim.Water.Level(to);
        float wet = a.Kind.Habitat switch
        {
            // In the water at home; out of it, flopping (in the shallows, struggling).
            AnimalHabitat.Aquatic => DepthOf(sim, to) >= a.Kind.Depth ? 1f : level >= 1 ? Balance.FlopSlow * 0.5f : Balance.FlopSlow,
            AnimalHabitat.Semiaquatic => level >= 3 ? 1.1f : level >= 1 ? 1.2f : 1f,
            _ => level >= 3 ? (a.Kind.Water ? 1.4f : 2.5f) : level >= 1 ? 1.4f : 1f, // wading, swimming
        };
        a.NextStep = to;
        a.StepTotal = Math.Max(1, (int)MathF.Round(cost * a.Kind.Pace * pace * wet));
        a.StepDone = 0;
    }

    /// <summary>Nodes a stuck animal's path search may expand (a leg of about 32 tiles over rough ground).</summary>
    private const int PathNodes = 6000;

    private static int Closeness(TilePos p, TilePos goal) =>
        10 * Math.Max(Math.Abs(p.X - goal.X), Math.Abs(p.Y - goal.Y)) + 12 * Math.Abs(p.Z - goal.Z);

    /// <summary>
    /// One step toward a cell: along a path found when it got stuck (<paramref name="path"/>: a short search, budgeted with the
    /// colonists'), else the legal step that gets closest; blocked, a sidestep now and then gets round small things.
    /// </summary>
    private bool StepToward(ColonySim sim, Animal a, TilePos goal, float pace, bool path)
    {
        var w = sim.World;
        if (a.Path is { } p)
        {
            // After someone (who moves on) it follows 16 steps and looks again; to a place, the whole leg.
            bool fixedGoal = a.Mode is AnimalMode.Raid or AnimalMode.Leave or AnimalMode.Wander or AnimalMode.Stranded;
            if (a.PathAt < p.Count && (a.PathAt < 16 || fixedGoal) && MoveCost(sim, a, a.Position, p[a.PathAt]) is { } pc && CanEnter(sim, a, p[a.PathAt]))
            {
                Begin(sim, a, p[a.PathAt++], pc, pace);
                return true;
            }
            a.Path = null;
        }
        Moves(sim, a, a.Position, _moves);
        int here = Closeness(a.Position, goal), best = here;
        (TilePos To, float Cost)? pick = null;
        foreach (var m in _moves)
        {
            if (!CanEnter(sim, a, m.To)) continue;
            int d = Closeness(m.To, goal);
            if (d < best) (best, pick) = (d, m);
        }
        if (pick is { } go)
        {
            Begin(sim, a, go.To, go.Cost, pace);
            a.Stuck = 0;
            return true;
        }
        a.Stuck++;
        // Stuck (a ridge, a river bend, a pit between): a path, a leg at a time, each about 32 tiles nearer (as colonists
        // go far: a whole search over mountains would cost too much).
        if (path && a.Stuck >= 3 && here > 12 && !sim.PathBudgetExhausted)
        {
            sim.PathSearches++;
            int leg = Math.Max(60, here - 320);
            if (Pathfinder.FindPathToward(w, w.Width, w.Depth, a.Position, q => Closeness(q, goal) <= leg, goal, PathNodes) is { Count: > 0 } found)
            {
                a.Path = found;
                a.PathAt = 0;
                return StepToward(sim, a, goal, pace, path: false);
            }
        }
        if (a.Stuck % 3 == 0) return RandomStep(sim, a, pace);
        return false;
    }

    /// <summary>One step away from a spot: the legal step that gains the most distance (or, cornered, one that keeps it).</summary>
    private bool StepAway(ColonySim sim, Animal a, TilePos from, float pace)
    {
        Moves(sim, a, a.Position, _moves);
        long Far(TilePos p) => (long)(p.X - from.X) * (p.X - from.X) + (long)(p.Y - from.Y) * (p.Y - from.Y);
        long here = Far(a.Position), best = long.MinValue;
        (TilePos To, float Cost)? pick = null;
        foreach (var m in _moves)
        {
            long far = Far(m.To);
            if (far < here || !CanEnter(sim, a, m.To)) continue; // never toward it
            long score = far * 10 - (long)(m.Cost * 4); // (flat ground beats a climb when they gain alike)
            if (score > best) (best, pick) = (score, m);
        }
        if (pick is { } go)
        {
            Begin(sim, a, go.To, go.Cost, pace);
            a.Stuck = 0;
            return true;
        }
        a.Stuck++;
        return false;
    }

    private bool RandomStep(ColonySim sim, Animal a, float pace)
    {
        Moves(sim, a, a.Position, _moves);
        _moves.RemoveAll(m => !CanEnter(sim, a, m.To));
        if (_moves.Count == 0) return false;
        var m = _moves[(int)(Roll(sim.Tick, a.Id, a.Stuck, 0x93) * _moves.Count) % _moves.Count];
        Begin(sim, a, m.To, m.Cost, pace);
        return true;
    }

    // ---- What colonists see of them ---------------------------------------------------------------------------------

    /// <summary>
    /// The nearest animal within a range a colonist should run from: a ravager, or any beast attacking people (null: none).
    /// Only while <see cref="Dangerous"/>.
    /// </summary>
    internal Animal? ThreatTo(Colonist c, int range)
    {
        if (!Dangerous) return null;
        Animal? best = null;
        int bestD = int.MaxValue;
        var at = c.Position;
        for (int bx = (at.X - range) >> Shift; bx <= (at.X + range) >> Shift; bx++)
        for (int by = (at.Y - range) >> Shift; by <= (at.Y + range) >> Shift; by++)
        {
            if (!_beasts.TryGetValue(((long)bx << 32) | (uint)by, out var list)) continue;
            foreach (var a in list)
            {
                if (a.Dead || a.Gone || !(a.Kind.IsRavager && a.Mode != AnimalMode.Leave || a.Mode == AnimalMode.Fight && !a.TargetIsAnimal)) continue;
                int d = Dist(at, a.Position);
                if (d > range || d > bestD || (d == bestD && a.Id > best!.Id)) continue;
                (best, bestD) = (a, d);
            }
        }
        return best;
    }

    /// <summary>The nearest animal a drafted colonist takes on unbidden: a ravager, or a beast attacking people (null: none).</summary>
    internal Animal? FoeFor(Colonist c, int range) => ThreatTo(c, range);
}
