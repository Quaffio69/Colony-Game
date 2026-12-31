using Colony.Core.Combat;
using Colony.Core.Items;
using Colony.Core.World;

namespace Colony.Core.Agents;

/// <summary>
/// Health and soldiering. A colonist's health is what its wounds leave it (<see cref="Injuries"/>, ColonistBody.cs), out
/// of <see cref="MaxHealth"/>. At 0 it is struck down: it lies where it fell, recovering until it can stand
/// (<see cref="StandUpHealth"/>), and may die of it, bleed out or fester. Drafted (by its player), it drops its work,
/// fetches the best gear its colony has lying about (one weapon, body armour, a shield if the weapon leaves a hand free)
/// and marches where it is sent; it fights foes of factions at war with its own on sight, and one not drafted runs from
/// them (Fighting, below).
/// </summary>
public sealed partial class Colonist
{
    public const int MaxHealth = 100;
    public const int StandUpHealth = 25;

    public bool Downed { get; private set; }
    public bool Dead { get; internal set; }
    public bool Drafted { get; private set; }
    /// <summary>Where a drafted colonist was sent (null: holds where it stands).</summary>
    public TilePos? Rally { get; private set; }
    public ItemType? Weapon { get; private set; }
    public ItemType? Armour { get; private set; }
    public ItemType? Shield { get; private set; }
    public long LastHurt { get; private set; } = long.MinValue / 2;
    private long _gearRetry;
    /// <summary>What it is fetching: a piece of gear (one unit), or food for its pack.</summary>
    private (TilePos Cell, ItemType Type, int Units) _equip;
    // Caches (cleared by Settle).
    private bool _chasing;
    private TilePos _chaseGoal;
    private long _chasePlanned, _chaseRetry;

    public Attack Attack => Powers is null ? Gear.Of(Weapon) : RelicAttack();
    public int Protect => Powers is null ? Armour is { } a ? a.Def.Protect : 0 : RelicProtect();
    public bool TwoHanded => Powers?.Weapon?.Def.Gear is { } rw ? rw.Def.TwoHanded : Weapon is { } w && w.Def.TwoHanded;
    /// <summary>Its shield's block (none with a two-handed weapon, or with one arm and a weapon in it).</summary>
    public int Block => TwoHanded || !BothArms && (Weapon is not null || Powers?.Weapon is not null) ? 0 : Powers is null ? Shield is { } s ? s.Def.Block : 0 : RelicBlock();
    /// <summary>The wound its weapon leaves (a relic fights as its base weapon; bare hands bruise).</summary>
    public DamageType WoundType => (Powers?.Weapon?.Def.Gear ?? Weapon) is { } wt ? wt.Def.Wound : DamageType.Blunt;

    /// <summary>Handles the tick when the colonist is down or drafted. False: it gets on with its life.</summary>
    private bool TickCombat(ColonySim sim)
    {
        long t = sim.Tick;
        if (Downed)
        {
            HealBy(RelicHealing(sim, t, asleep: false));
            if (Powers?[Relics.Trait.SecondDawn] is > 0 and var dawn && t - LastHurt >= 400 - 60 * dawn) HealFully(); // it rises whole
            if (Health >= StandUpHealth)
            {
                Downed = false;
                sim.DownedVersion++; // (a captive on its feet can be escorted: idle workers look again)
                if (!IsCaptive) sim.Announce(Lore.Voice.Say(sim, "back_up", Faction, Id, ("name", Name)), this, EventKind.Good); // (a captive's isn't news)
                sim.Epithets.Rose(sim, this);
            }
            return true;
        }
        bool asleep = Task == ColonistTask.Sleep && State == ColonistState.Working;
        if (Health < HealthCap && (Powers is not null || asleep)) HealBy(RelicHealing(sim, t, asleep));
        if (IsCaptive) return CaptiveTick(sim);
        if (Drafted) return DraftedTick(sim);
        if (Task == ColonistTask.Fight) EndCombat();
        if ((sim.Civs.Wars.Any || sim.Wildlife.Dangerous) && !IsMachine) return Fleeing(sim);
        if (Task == ColonistTask.Flee) EndCombat();
        return false;
    }

    private bool DraftedTick(ColonySim sim)
    {
        long t = sim.Tick;
        if (sim.Civs.Wars.Any)
        {
            // The struck-down within its sight are bound before it goes after runners (not while it is being struck).
            bool runner = _foe < 0 || ById(sim, _foe) is not { Drafted: true };
            if (runner && t - LastHurt > 30 && BindingNear(sim)) return true;
            if (Fighting(sim)) return true;
        }
        if ((sim.Wildlife.All.Count > 0 || _hunt >= 0 || _beast >= 0) && FightingAnimal(sim)) return true; // a beast it was sent after, or one attacking people
        if (Task is ColonistTask.Equip or ColonistTask.Eat or ColonistTask.Tend) return false; // the normal round fetches gear (or a meal, when famished; or binds a wound)
        if (_injuries.BleedingUntended && NextStep is null && CarryingCount == 0) // no foe at hand: it binds its bleeding
        {
            if (Task == ColonistTask.Rally) { StopMoving(); Task = ColonistTask.None; }
            if (TrySelfTend()) return false;
        }
        if (Task != ColonistTask.Rally)
        {
            if (Task != ColonistTask.None || State != ColonistState.Idle || CarryingCount > 0) Abandon(sim);
            Task = ColonistTask.Rally;
        }
        if (Rally is { } spot && Position != spot)
        {
            // Sent far from the stores: it packs food at hand before it marches (a siege lasts).
            if (t >= _gearRetry && NextStep is null && !NoNeeds && PackedMeals < Balance.PackMealsDrafted &&
                Math.Abs(spot.X - Position.X) + Math.Abs(spot.Y - Position.Y) > Balance.PackEatReach)
            {
                _gearRetry = t + 300;
                if (!sim.PathBudgetExhausted && sim.Connectivity.ComponentOf(Position) is var component and >= 0 && TryPackFood(sim, component)) return true;
            }
            if (WaitsForSquad(sim, spot))
            {
                if (NextStep is not null) AdvanceMove(sim); // finish the step it is on, then wait
                return true;
            }
            Chase(sim, spot);
            return true;
        }
        if (NextStep is not null) AdvanceMove(sim); // finish the step it is on
        else if (_chasing) StopMoving();
        // At its duty (a people's champion at a station or in a field): it works there, tool going, until its time is up.
        if (_duty is { } duty && t < _dutyUntil && NextStep is null && Rally == Position)
        {
            if (State != ColonistState.Working || JobTarget != duty) { State = ColonistState.Working; JobTarget = duty; }
            return true;
        }
        if (_duty is not null && t >= _dutyUntil) _duty = null;
        if (State == ColonistState.Working && Task == ColonistTask.Rally) { State = ColonistState.Idle; JobTarget = null; }
        if (t >= _gearRetry && NextStep is null) TryEquip(sim);
        return true;
    }

    private bool _squadWaits; // (for the description only: worked out afresh each tick, never carried across a save)

    /// <summary>
    /// Whether a colonist marching to a spot waits for its squad: the colony's drafted sent within a formation's spread of
    /// the same spot, of whom the rearmost still on the way is more than <see cref="Balance.SquadSpread"/> tiles further
    /// from it (worked out each tick: no cache to carry across a save). One stuck (no way there) isn't waited for. A
    /// people's fighters don't (their bands march as one already).
    /// </summary>
    private bool WaitsForSquad(ColonySim sim, TilePos spot)
    {
        if (sim.Factions[Faction].IsCiv || IsCaptive || AtEase) return false;
        long t = sim.Tick;
        int mine = Math.Max(Math.Abs(spot.X - Position.X), Math.Abs(spot.Y - Position.Y));
        int rear = mine;
        foreach (var c in sim.Colonists)
        {
            if (c == this || c.Faction != Faction || !c.Drafted || c.AtEase || c.Rally is not { } theirs || c.Downed || c.Dead || c.IsCaptive) continue;
            if (Math.Max(Math.Abs(theirs.X - spot.X), Math.Abs(theirs.Y - spot.Y)) > 8) continue; // another squad (a formation spreads 4 round its spot)
            if (!c._chasing && c.NextStep is null && c._chaseRetry > t && c.Task == ColonistTask.Rally) continue; // stuck (no way there): not waited for
            rear = Math.Max(rear, Math.Max(Math.Abs(theirs.X - c.Position.X), Math.Abs(theirs.Y - c.Position.Y)));
        }
        _squadWaits = rear - mine > Balance.SquadSpread;
        return _squadWaits;
    }

    /// <summary>A foe a squadmate within <see cref="Balance.SquadAssist"/> is fighting, that it can get at (null: none).</summary>
    private Colonist? SquadmatesFoe(ColonySim sim)
    {
        if (sim.Factions[Faction].IsCiv) return null;
        int component = sim.Connectivity.ComponentOf(Position);
        Colonist? best = null;
        int bestD = int.MaxValue;
        foreach (var c in sim.Colonists)
        {
            if (c == this || c.Faction != Faction || !c.Drafted || c._foe < 0 || c.Downed || c.Dead) continue;
            int d = Math.Max(Math.Abs(c.Position.X - Position.X), Math.Abs(c.Position.Y - Position.Y));
            if (d > Balance.SquadAssist || d >= bestD || ById(sim, c._foe) is not { } foe || !IsFoe(sim, foe, Balance.SquadAssist + Balance.WarSight)) continue;
            if (component < 0 || sim.Connectivity.ComponentOf(foe.Position) != component) continue;
            (best, bestD) = (foe, d);
        }
        return best;
    }

    private void EndCombat()
    {
        StopMoving();
        Finish();
    }

    private void StopMoving()
    {
        _path.Clear();
        _trip = null;
        NextStep = null;
        _chasing = false;
        State = ColonistState.Idle;
    }

    /// <summary>Walks to a cell, replanning if the goal moves.</summary>
    private void Chase(ColonySim sim, TilePos target)
    {
        long t = sim.Tick;
        bool stale = !_chasing || Math.Max(Math.Abs(target.X - _chaseGoal.X), Math.Abs(target.Y - _chaseGoal.Y)) + Math.Abs(target.Z - _chaseGoal.Z) > 1;
        if (stale && NextStep is null && t >= _chaseRetry)
        {
            _chasing = false;
            _chaseRetry = t + 20;
            if (sim.PathBudgetExhausted) _chaseRetry = t + 1;
            else
            {
                int component = sim.Connectivity.ComponentOf(Position);
                var goals = sim.Connectivity.ComponentOf(target) == component && component >= 0
                    ? new HashSet<TilePos> { target }
                    : component >= 0 ? ReachableAround(sim, target, component) : new HashSet<TilePos>();
                if (Route(sim, goals, target) is { } path)
                {
                    _path.Clear();
                    foreach (var p in path) _path.Enqueue(p);
                    _trip = _plannedTrip;
                    _chasing = true;
                    _chaseGoal = target;
                    _chasePlanned = t;
                    _chaseRetry = 0; // only a failed plan waits before trying again
                    State = ColonistState.Moving;
                }
            }
        }
        if (!_chasing && NextStep is null) return;
        if (AdvanceMove(sim) != MoveResult.Moving)
        {
            _chasing = false;
            State = ColonistState.Idle;
            if (Position != target && Rally == target) _chaseRetry = t + 40;
        }
    }

    // ---- Fighting (war: docs/design/combat.md) --------------------------------------------------------------------------

    /// <summary>The colonist it is fighting (by id), or -1.</summary>
    public int FoeId => _foe;
    /// <summary>The tick of its last blow (for the view's swing).</summary>
    public long LastStrike { get; private set; } = long.MinValue / 2;
    private int _foe = -1;
    private long _strikeAt;
    private TilePos? _fleeTo;
    // When it took on its foe; until when it leaves runners be (after giving up on one).
    private long _foeSince;
    private long _shunUntil;

    private static Colonist? ById(ColonySim sim, int id)
    {
        foreach (var c in sim.Colonists)
            if (c.Id == id) return c;
        return null;
    }

    /// <summary>Whether another colonist is a foe to fight within a range: standing, a person, of a faction at war with its own.</summary>
    private bool IsFoe(ColonySim sim, Colonist c, int range) =>
        c != this && !c.Dead && !c.Downed && !c.IsMachine && !c.IsCaptive && !IsCaptive && !c.IsChild && // nobody strikes a child
        Math.Max(Math.Abs(c.Position.X - Position.X), Math.Abs(c.Position.Y - Position.Y)) <= range && Math.Abs(c.Position.Z - Position.Z) <= 4 &&
        sim.Civs.Wars.AtWar(sim, Faction, c.Faction);

    private int Reach(Colonist c) => Math.Max(Math.Abs(c.Position.X - Position.X), Math.Abs(c.Position.Y - Position.Y)) + 2 * Math.Abs(c.Position.Z - Position.Z);

    /// <summary>A foe worth fighting: one who fights (drafted), or one who doesn't but is near (a runner is chased only a
    /// little way: no fighter crosses the map after someone fleeing it at the same pace).</summary>
    private bool Worth(ColonySim sim, Colonist c, int range) =>
        IsFoe(sim, c, c.Drafted ? range : Math.Min(range, sim.Tick < _shunUntil ? 2 : Balance.WarFleeRange + 2)) &&
        (c.Drafted || HeldHeart(sim) is not { } held || sim.Rooms.RoomAt(c.Position) == held);

    private long _heldTick = -1;
    private Industry.Room? _held;

    /// <summary>The colony's heart this champion holds for its people (an outpost), or null. Its holders guard it: they take
    /// on fighters, and whoever walks into it, not every worker of the colony round it (a playtest's colony was hunted down
    /// a worker a day by the five holding its heart). Worked out once a tick.</summary>
    private Industry.Room? HeldHeart(ColonySim sim)
    {
        if (_heldTick == sim.Tick) return _held;
        _heldTick = sim.Tick;
        _held = sim.Factions[Faction].IsCiv && sim.Civs.SiteOfChampion(Id) is { Outpost: true } site ? site.Heart(sim) : null;
        return _held;
    }

    /// <summary>The nearest foe within a range that it could get at: one it can walk to, or (ranged) one in its line of fire.
    /// To fight (<paramref name="fight"/>): any worth it (<see cref="Worth"/>); to run from: only those who fight.</summary>
    private Colonist? Spot(ColonySim sim, int range, bool fight)
    {
        int component = sim.Connectivity.ComponentOf(Position);
        Colonist? best = null;
        int bestD = int.MaxValue;
        var attack = Attack;
        foreach (var c in sim.Colonists)
        {
            if (fight ? !Worth(sim, c, range) : !c.Drafted || !IsFoe(sim, c, range)) continue;
            int d = Math.Max(Math.Abs(c.Position.X - Position.X), Math.Abs(c.Position.Y - Position.Y)) + 2 * Math.Abs(c.Position.Z - Position.Z);
            if (d > bestD || (d == bestD && c.Id > best!.Id)) continue;
            bool reach = component >= 0 && sim.Connectivity.ComponentOf(c.Position) == component ||
                         attack.Ranged && Gear.InReach(Position, c.Position, attack.Reach) && Gear.LineOfSight(sim.World, Position, c.Position);
            if (reach) (best, bestD) = (c, d);
        }
        return best;
    }

    /// <summary>
    /// A drafted colonist's fight: it keeps to the foe it has while that one stands and stays near, else looks about every
    /// few ticks for the nearest it can get at (<see cref="Balance.WarSight"/>); closes in and strikes when within reach of
    /// its weapon (with a clear line), as often as the weapon allows. False: no foe, it gets on with its orders.
    /// </summary>
    private bool Fighting(ColonySim sim)
    {
        long t = sim.Tick;
        var foe = _foe >= 0 ? ById(sim, _foe) : null;
        int keep = Drafted && !sim.Factions[Faction].IsCiv ? Balance.SquadAssist + Balance.WarSight : Balance.WarSight + 6; // (one gone to a squadmate's side keeps to it)
        if (foe is not null && !Worth(sim, foe, keep)) foe = null;
        if ((t + Id) % 10 == 0 && Spot(sim, Sight, fight: true) is { } nearest && nearest != foe &&
            (foe is null || Reach(nearest) + 1 < Reach(foe))) foe = nearest; // turns on whoever is clearly nearer (not chasing a runner past a fighter)
        if (foe is null && (t + Id) % 10 == 0 && Drafted && SquadmatesFoe(sim) is { } helped) foe = helped; // to a squadmate's side
        if (foe is not null && foe.Id != _foe) _foeSince = t;
        if (foe is { Drafted: false } && t - Math.Max(_foeSince, LastStrike) > Balance.WarChaseTicks)
        {
            _shunUntil = t + 3 * Balance.WarChaseTicks; // a runner it can't catch: let runners go unless one comes right up
            foe = null;
        }
        _foe = foe?.Id ?? -1;
        if (foe is null)
        {
            if (_beast < 0) _slot = null;
            if (Task == ColonistTask.Fight) Task = ColonistTask.Rally;
            return false;
        }
        if (Task != ColonistTask.Fight)
        {
            if (Task is not (ColonistTask.Rally or ColonistTask.None) || CarryingCount > 0) Abandon(sim);
            Task = ColonistTask.Fight;
        }
        var attack = Attack;
        if (CloseIn(sim, foe.Position, Melee.KeyOf(foe), attack)) return true;
        if (t >= _strikeAt) Strike(sim, foe, attack);
        return true;
    }

    // ---- Spreading out round a foe (Combat.Melee) -------------------------------------------------------------------

    /// <summary>The cell it has claimed round its foe (null: none), whose key, and whether it is waiting there for room.
    /// Caches cleared by Settle (claims are picked again).</summary>
    private TilePos? _slot;
    private int _slotFoe;
    private bool _slotQueued;

    /// <summary>The cell it holds or is headed for round its foe in close combat (other fighters keep off it).</summary>
    public TilePos? MeleeSpot => _slot;
    /// <summary>Whether it is waiting a step behind for room round its foe.</summary>
    public bool WaitingForRoom => _slot is not null && _slotQueued;

    /// <summary>
    /// Moves to strike a foe standing at <paramref name="foe"/>: true while it is still moving (or waiting for room), false
    /// when it stands where it can strike. A ranged weapon strikes from wherever it reaches with a clear line; in close
    /// combat it takes a cell of its own round the foe (<see cref="Combat.Melee"/>): fighters spread round a foe and flank
    /// it, and with no room left they wait a step behind, instead of all striking from one tile.
    /// </summary>
    private bool CloseIn(ColonySim sim, TilePos foe, int foeKey, Attack attack)
    {
        TilePos? slot = attack.Ranged ? null : MeleeSlot(sim, foe, foeKey, attack.Reach);
        if (slot is null) _slot = null;
        bool inReach = Gear.InReach(Position, foe, attack.Reach) && Gear.LineOfSight(sim.World, Position, foe);
        if (inReach && (slot is null || slot == Position))
        {
            if (NextStep is not null) { AdvanceMove(sim); return true; } // finish the step it is on
            if (_chasing) StopMoving();
            return false;
        }
        if (slot is { } s)
        {
            if (Position != s) Chase(sim, s);
            else if (NextStep is not null) AdvanceMove(sim);
            else if (_chasing) StopMoving(); // waiting behind for room
            return true;
        }
        Chase(sim, foe);
        return true;
    }

    /// <summary>The cell it takes round its foe (picked again when the foe changes or moves off it, and every ten ticks), or
    /// null while still far off.</summary>
    private TilePos? MeleeSlot(ColonySim sim, TilePos foe, int foeKey, int reach)
    {
        if (Math.Max(Math.Abs(foe.X - Position.X), Math.Abs(foe.Y - Position.Y)) > reach + Melee.Near || Math.Abs(foe.Z - Position.Z) > 3) return null;
        long t = sim.Tick;
        bool look = _slot is not { } held || _slotFoe != foeKey || (t + Id) % 10 == 5 ||
                    (_slotQueued ? Math.Max(Math.Abs(held.X - foe.X), Math.Abs(held.Y - foe.Y)) > reach + 2 : !Gear.InReach(held, foe, reach));
        if (!look) return _slot;
        int component = sim.Connectivity.ComponentOf(Position);
        if (component < 0) return null;
        var world = sim.World;
        _slot = sim.Melee.Pick(sim, Id, Position, _slotFoe == foeKey ? _slot : null, foe, reach,
            c => Navigation.Movement.IsStandable(world, c) && sim.Connectivity.ComponentOf(c) == component, out _slotQueued);
        _slotFoe = foeKey;
        return _slot;
    }

    /// <summary>
    /// One blow: at its foe and, for a cleaving weapon, at other foes within its reach (nearest first). Its colony's war
    /// halls make it strike harder where it stands (valour); the foe's dull the blow where the foe stands (ward). Then
    /// armour and shields (<see cref="Gear.Resolve"/>).
    /// </summary>
    private void Strike(ColonySim sim, Colonist foe, Attack attack)
    {
        long t = sim.Tick;
        _strikeAt = t + attack.Cooldown;
        LastStrike = t;
        float valor = (1f + sim.Factions[Faction].Folk.GroundGift(Position, Industry.Gift.Valor) / 100f) * (IsLevy ? Balance.LevyBlow * sim.Council.LevyRate(sim, Faction) : 1f);
        var targets = new List<Colonist> { foe };
        if (attack.Cleave > 1)
            foreach (var c in sim.Colonists.Where(c => c != foe && IsFoe(sim, c, attack.Reach) && Gear.InReach(Position, c.Position, attack.Reach)).OrderBy(c => c.Id).Take(attack.Cleave - 1))
                targets.Add(c);
        var relics = Powers;
        if (relics is not null || sim.Relics.All.Count > 0)
        {
            valor *= 1f + sim.Relics.CommandFor(this) / 100f; // a horn or crown borne near
            // Storm: the blow leaps to another foe near the first.
            if (relics?[Relics.Trait.Storm] is > 0 and var storm && Gear.Roll(t, Id, foe.Id, 81) < 0.08f * storm &&
                sim.Colonists.Where(c => !targets.Contains(c) && IsFoe(sim, c, WarSightFar) && Math.Max(Math.Abs(c.Position.X - foe.Position.X), Math.Abs(c.Position.Y - foe.Position.Y)) <= 4)
                    .OrderBy(c => c.Id).FirstOrDefault() is { } leap)
                targets.Add(leap);
        }
        if (!IsFolk && !IsMachine) valor *= sim.Ways.StrikeRate(Faction) * sim.Council.StrikeRate(sim, Faction) * sim.Faith.StrikeRate(Faction); // its colony's oaths, its Warden, its god of war
        // Its skill (harder blows, more of them land), its arms (a maimed hand strikes softer), and a leader's word near it.
        int skill = FightSkill(attack), level = SkillLevel(skill);
        valor *= (1f + Balance.DamagePerLevel * level) * (0.4f + 0.6f * _injuries.Manipulation);
        if (LeaderNear(sim) is { } leader)
        {
            valor *= 1f + Balance.LeadPerLevel * leader.SkillLevel(SkillBook.Leadership);
            if (leader != this) leader.Learn(sim, SkillBook.Leadership, Balance.XpLead);
        }
        Learn(sim, skill, Balance.XpBlow * Danger(foe, skill)); // a real fight teaches, more against a dangerous foe
        var wound = WoundType;
        int hunger = relics?.Weapon is { } hw && hw.Strength(Relics.Trait.Hunger) is var hs and > 0 ? Math.Min(2 * hs, hw.Felled / 2) : 0;
        foreach (var target in targets)
        {
            if (target.Phased(sim, Id)) continue; // a phantom's relic: the blow passes through
            int theirs = target.SkillLevel(SkillBook.Melee) / (attack.Ranged ? 2 : 1); // (an arrow is harder to turn aside)
            if (!Lands(sim, level, theirs, _injuries.Sight, target.Id, 3)) continue; // turned aside, or missed
            target.Learn(sim, SkillBook.Melee, Balance.XpBlowTaken * target.Danger(this, SkillBook.Melee));
            int walls = sim.Rooms.RoomAt(target.Position) is { Type.IsCulture: true } r && r.Faction == target.Faction ? Balance.WallWard : 0; // defending its own monument
            float ward = 1f - Math.Min(90, sim.Factions[target.Faction].Folk.GroundGift(target.Position, Industry.Gift.Ward) + walls) / 100f;
            if (sim.Relics.All.Count > 0 && sim.Rooms.RoomAt(target.Position) is { } held && held.Faction == target.Faction && sim.Relics.RoomPowers(held.Id) is { } hallow)
                ward *= 1f - Math.Min(0.9f, 0.1f * hallow[Relics.Trait.Hallowed]); // an idol's hallowed room
            int damage = (int)MathF.Round((attack.Damage + hunger) * valor * ward);
            float blockRoll = Gear.Roll(t, Id, target.Id, 1);
            bool wasDown = target.Downed;
            int dealt = Gear.Resolve(damage, attack.Pierce, target.Protect, target.Block, blockRoll, Gear.Roll(t, Id, target.Id, 2));
            target.TakeHit(sim, dealt, Name, Id, Faction, Doom(), wound);
            if (relics is not null || target.Powers is not null)
            {
                RelicBlow(sim, target, dealt, blockRoll * 100f < target.Block, wasDown);
                if (relics?[Relics.Trait.Echo] is > 0 and var echo && !target.Downed && Gear.Roll(t, Id, target.Id, 83) < 0.06f * echo)
                    target.TakeHit(sim, dealt, Name, Id, Faction, Doom(), wound); // it lands twice
            }
        }
    }

    /// <summary>How far a storm's leap may look for foes.</summary>
    private const int WarSightFar = 24;

    /// <summary>
    /// A colonist who isn't drafted runs from foes: every few ticks it looks for one within <see cref="Balance.WarFleeRange"/>,
    /// drops what it is doing and runs to the spot round it furthest from the foe, again whenever it gets there while a
    /// foe is still near; it goes back to its life once none is (a little further out than it ran from).
    /// </summary>
    private bool Fleeing(ColonySim sim)
    {
        long t = sim.Tick;
        bool look = (t + Id) % 10 == 0;
        if (Task != ColonistTask.Flee)
        {
            if (!look || Danger(sim, Balance.WarFleeRange) is not { } foe) return false;
            if (Task != ColonistTask.None || State != ColonistState.Idle || CarryingCount > 0) Abandon(sim);
            Task = ColonistTask.Flee;
            _fleeTo = FleeSpot(sim, foe);
        }
        else if (look)
        {
            var near = Danger(sim, Balance.WarFleeRange + 4);
            if (near is null)
            {
                _fleeTo = null;
                EndCombat();
                return false;
            }
            if (_fleeTo is not { } to || Position == to || !_chasing && NextStep is null) _fleeTo = FleeSpot(sim, near.Value);
        }
        if (_fleeTo is { } spot && Position != spot) Chase(sim, spot);
        else if (NextStep is not null) AdvanceMove(sim);
        return true;
    }

    /// <summary>Where to run from a foe: of the spots 14 (or 8) tiles off in eight directions it can walk to, the furthest from the foe.</summary>
    /// <summary>Where the nearest danger within a range stands: a fighter of a people at war with its colony, or (a colony's
    /// people only) an animal attacking people or a ravager. Null: none.</summary>
    private TilePos? Danger(ColonySim sim, int range)
    {
        TilePos? best = null;
        int bestD = int.MaxValue;
        if (sim.Civs.Wars.Any && Spot(sim, range, fight: false) is { } foe) (best, bestD) = (foe.Position, Reach(foe));
        if (sim.Wildlife.Dangerous && !sim.Factions[Faction].IsCiv && sim.Wildlife.ThreatTo(this, range) is { } beast && ReachOf(beast.Position) < bestD)
            best = beast.Position;
        return best;
    }

    private int ReachOf(TilePos p) => Math.Max(Math.Abs(p.X - Position.X), Math.Abs(p.Y - Position.Y)) + 2 * Math.Abs(p.Z - Position.Z);

    private TilePos? FleeSpot(ColonySim sim, TilePos foe)
    {
        int component = sim.Connectivity.ComponentOf(Position);
        if (component < 0) return null;
        TilePos? best = null;
        long bestD = -1;
        for (int k = 0; k < 8; k++)
        {
            float a = k * MathF.Tau / 8;
            foreach (int reach in (ReadOnlySpan<int>)[14, 8])
            {
                int x = Position.X + (int)MathF.Round(MathF.Cos(a) * reach), y = Position.Y + (int)MathF.Round(MathF.Sin(a) * reach);
                TilePos? found = null;
                foreach (int dz in (ReadOnlySpan<int>)[0, 1, -1, 2, -2, 3, -3])
                {
                    var p = new TilePos(x, y, Position.Z + dz);
                    if (sim.World.InBounds(p) && Navigation.Movement.IsStandable(sim.World, p) && sim.Connectivity.ComponentOf(p) == component) { found = p; break; }
                }
                if (found is not { } f) continue;
                long d = (long)(f.X - foe.X) * (f.X - foe.X) + (long)(f.Y - foe.Y) * (f.Y - foe.Y);
                if (d > bestD) (best, bestD) = (f, d);
                break;
            }
        }
        return best;
    }

    // ---- Orders (commands) ------------------------------------------------------------------------------------------

    internal void SetDrafted(ColonySim sim, bool on)
    {
        if (on == Drafted) return;
        Drafted = on;
        if (on)
        {
            if (!Downed && (Task != ColonistTask.None || State != ColonistState.Idle || CarryingCount > 0)) Abandon(sim);
            _gearRetry = 0;
        }
        else
        {
            Rally = null;
            _hunt = _beast = -1;
            if (Task is ColonistTask.Fight or ColonistTask.Flee or ColonistTask.Rally) EndCombat();
        }
    }

    /// <summary>
    /// A colony's levy stood down (by its player, or home from scouting): still under arms (it fights foes that come within
    /// its sight) but waiting at its hall rather than moving with the squad. Drafting it (<see cref="Commands.SetDrafted"/>)
    /// puts it back in the squad. A civilization's levies are never at ease.
    /// </summary>
    public bool AtEase { get; internal set; }

    /// <summary>Whether squad orders (<see cref="Commands.SquadMove"/>, <see cref="Commands.HuntAnimal"/>) move it: drafted, and
    /// not a levy at ease (scouts are left out by the commands).</summary>
    public bool InSquad => Drafted && !AtEase;

    /// <summary>A levy stands at ease: it goes back to its hall and waits there (under arms).</summary>
    internal void StandAtEase(ColonySim sim)
    {
        if (!IsLevy) return;
        AtEase = true;
        _hunt = -1;
        var muster = sim.Factions[Faction].Folk.Muster(sim, LevyOf, Id);
        Rally = muster;
        _chaseRetry = 0;
    }

    /// <summary>A levy joins the squad (it holds where it stands until sent).</summary>
    internal void JoinSquad()
    {
        if (!IsLevy) return;
        AtEase = false;
    }

    /// <summary>A people's champion at its duty (<see cref="Civs.CivRules.Round"/>): once at its spot it works at this cell (faces it,
    /// tool going) until <see cref="_dutyUntil"/>. Any other order ends it.</summary>
    private TilePos? _duty;
    private long _dutyUntil;
    /// <summary>The cell it works at once at its spot (a people's champion at a station, in a field), or null.</summary>
    public TilePos? Duty => _duty;

    /// <summary>A people's champion goes to a spot and works there at <paramref name="at"/> until <paramref name="until"/>.</summary>
    internal void OrderDuty(TilePos spot, TilePos at, long until)
    {
        OrderMove(spot);
        _duty = at;
        _dutyUntil = until;
    }

    internal void OrderMove(TilePos spot)
    {
        _hunt = -1; // sent somewhere: the hunt is called off
        _duty = null;
        if (Rally == spot) return; // already on its way (a path in hand is kept)
        Rally = spot;
        _chaseRetry = 0; // a path to somewhere else is replanned by Chase (its goal moved)
    }

    /// <summary>Gear its people give it (a civilization's champions): worn as given, nothing dropped.</summary>
    internal void Kit(ItemType? weapon, ItemType? armour, ItemType? shield)
    {
        Weapon = weapon;
        Armour = armour;
        Shield = weapon is { } w && w.Def.TwoHanded ? null : shield;
    }

    // ---- Gear ---------------------------------------------------------------------------------------------------------

    /// <summary>Would this piece be an upgrade for its slot?</summary>
    public bool Better(ItemType t) => t.Def.Gear switch
    {
        Gear.WeaponSlot => (BothArms || !t.Def.TwoHanded) && (Weapon is not { } w || Gear.Score(t) > Gear.Score(w)),
        Gear.BodySlot => Armour is not { } b || Gear.Score(t) > Gear.Score(b),
        Gear.ShieldSlot => !TwoHanded && BothArms && (Shield is not { } s || Gear.Score(t) > Gear.Score(s)),
        _ => false,
    };

    /// <summary>Heads for the nearest gear lying about (its colony's or loose) that beats what it has.</summary>
    private void TryEquip(ColonySim sim)
    {
        long t = sim.Tick;
        _gearRetry = t + 300;
        if (IsChild) return;
        if (sim.PathBudgetExhausted)
        {
            _gearRetry = t + 5;
            return;
        }
        int component = sim.Connectivity.ComponentOf(Position);
        if (component < 0) return;
        TilePos? best = null;
        ItemType bestType = default;
        int bestCost = int.MaxValue;
        foreach (var (p, pile) in sim.Items.All)
        {
            if (!Gear.IsGear(pile.Type) || pile.Available <= 0 || !Better(pile.Type)) continue;
            if (!Needs.Usable(sim, p, Faction) || sim.Connectivity.ComponentOf(p) != component) continue;
            int cost = Math.Abs(p.X - Position.X) + Math.Abs(p.Y - Position.Y) + 2 * Math.Abs(p.Z - Position.Z);
            if (cost < bestCost || (cost == bestCost && CompareCells(p, best!.Value) < 0)) (best, bestType, bestCost) = (p, pile.Type, cost);
        }
        if (best is not { } cell)
        {
            TryPackFood(sim, component); // geared up: food for its pack
            return;
        }
        var path = Route(sim, ReachableAround(sim, cell, component), cell);
        if (path is null || !sim.Items.Reserve(cell, 1)) return;
        _equip = (cell, bestType, 1);
        Begin(ColonistTask.Equip, cell, path);
    }

    private void FinishEquip(ColonySim sim)
    {
        int taken = sim.Items.TakeReserved(_equip.Cell, _equip.Units);
        if (!Gear.IsGear(_equip.Type))
        {
            int packed = AddToPack(_equip.Type, taken);
            if (packed < taken) sim.Items.Drop(Position, _equip.Type, taken - packed);
            Finish();
            _gearRetry = 0;
            return;
        }
        if (taken > 0) PutOn(sim, _equip.Type);
        Finish();
        _gearRetry = 0; // the next slot straight away
    }

    /// <summary>Wears or wields a piece; what it replaces is dropped where it stands. (Sandbox and demos; in play colonists fetch gear.)</summary>
    public void PutOn(ColonySim sim, ItemType t)
    {
        ItemType? old;
        switch (t.Def.Gear)
        {
            case Gear.WeaponSlot:
                old = Weapon;
                Weapon = t;
                if (t.Def.TwoHanded && Shield is { } shield)
                {
                    sim.Items.Drop(Position, shield, 1); // no hand free for it
                    Shield = null;
                }
                break;
            case Gear.BodySlot: old = Armour; Armour = t; break;
            case Gear.ShieldSlot: old = Shield; Shield = t; break;
            default: return;
        }
        if (old is { } o) sim.Items.Drop(Position, o, 1);
    }

    /// <summary>Drops all its gear (on death).</summary>
    internal void DropGear(ColonySim sim)
    {
        foreach (var g in new[] { Weapon, Armour, Shield })
            if (g is { } item) sim.Items.Drop(Position, item, 1);
        Weapon = Armour = Shield = null;
        if (Powers is not null || sim.Relics.All.Count > 0) sim.Relics.DropAll(sim, this, Dead || Downed ? "fell from" : "left behind by");
    }

    private string DescribeCombat() => Task switch
    {
        ColonistTask.Equip => Gear.IsGear(_equip.Type) ? $"fetching a {ItemInfo.Name(_equip.Type).ToLowerInvariant()}" : $"packing {ItemInfo.Name(_equip.Type).ToLowerInvariant()}",
        ColonistTask.Fight => WaitingForRoom ? "waiting for room to strike" : "fighting",
        _ when ScoutLeg == 1 => _squadWaits ? "scouting (waiting for the party)" : "scouting",
        _ when ScoutLeg == 2 => "heading home from scouting",
        _ when IsLevy && AtEase => Rally is { } h && Position != h ? "going back to its hall" : "at ease at its hall",
        _ when IsLevy && Rally is null => "under arms",
        ColonistTask.Flee => "running from raiders",
        _ => Rally is { } r && Position != r ? (_squadWaits ? "waiting for the squad" : "marching") : "standing guard",
    };

    /// <summary>For its description only: 1 scouting, 2 coming home from it, 0 neither (set by <see cref="Scouting"/> each
    /// check; never read by the rules, never saved).</summary>
    internal byte ScoutLeg;

    // ---- Snapshot -----------------------------------------------------------------------------------------------------

    private void SettleCombat()
    {
        _chasing = false;
        _chaseGoal = default;
        _chasePlanned = _chaseRetry = 0;
        _equip = default;
        _beast = -1;
        _slot = null;
        _slotQueued = false;
        SettleCaptive();
    }

    private void SnapSaveCombat(BinaryWriter w)
    {
        w.Write(_health); w.Write(Downed); w.Write(Drafted); w.Write(Dead);
        w.Write(Rally.HasValue);
        if (Rally is { } r) Net.SnapIO.Write(w, r);
        foreach (var g in new[] { Weapon, Armour, Shield }) w.Write(g is { } item ? item.Index : ushort.MaxValue);
        w.Write(LastHurt); w.Write(_gearRetry);
        w.Write(_foe); w.Write(_strikeAt); w.Write(LastStrike); w.Write(_foeSince); w.Write(_shunUntil);
        w.Write(_fleeTo.HasValue);
        if (_fleeTo is { } f) Net.SnapIO.Write(w, f);
        w.Write(_hunt); // version 49
        w.Write(AtEase); // version 53
        w.Write(_duty.HasValue); // version 80
        if (_duty is { } duty) Net.SnapIO.Write(w, duty);
        w.Write(_dutyUntil);
    }

    private void SnapLoadCombat(BinaryReader r)
    {
        _health = r.ReadInt32(); Downed = r.ReadBoolean(); Drafted = r.ReadBoolean(); Dead = r.ReadBoolean();
        Rally = r.ReadBoolean() ? Net.SnapIO.ReadPos(r) : null;
        bool old = Net.SnapIO.Before(31); // before 31: a nest order, the last strike, attacker and cooldown
        if (old) r.ReadInt32();
        ItemType? Gear() => r.ReadUInt16() is var i && i != ushort.MaxValue ? new ItemType(i) : null;
        Weapon = Gear(); Armour = Gear(); Shield = Gear();
        LastHurt = r.ReadInt64();
        if (old) { r.ReadInt64(); r.ReadInt32(); r.ReadInt32(); }
        _gearRetry = r.ReadInt64();
        if (Net.SnapIO.Before(32)) return; // before 32: no fighting state
        _foe = r.ReadInt32(); _strikeAt = r.ReadInt64(); LastStrike = r.ReadInt64(); _foeSince = r.ReadInt64(); _shunUntil = r.ReadInt64();
        _fleeTo = r.ReadBoolean() ? Net.SnapIO.ReadPos(r) : null;
        if (!Net.SnapIO.Before(49)) _hunt = r.ReadInt32();
        if (!Net.SnapIO.Before(55)) AtEase = r.ReadBoolean();
        if (!Net.SnapIO.Before(80)) { _duty = r.ReadBoolean() ? Net.SnapIO.ReadPos(r) : null; _dutyUntil = r.ReadInt64(); }
    }
}
