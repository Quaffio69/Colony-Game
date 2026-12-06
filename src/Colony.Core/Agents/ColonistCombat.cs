using Colony.Core.Combat;
using Colony.Core.Items;
using Colony.Core.World;

namespace Colony.Core.Agents;

/// <summary>
/// Health and soldiering. A colonist has <see cref="MaxHealth"/> health, healing slowly (faster asleep). At 0 it is
/// struck down: it lies where it fell, recovering until it can stand (<see cref="StandUpHealth"/>), and rarely
/// (<see cref="DeathChance"/>) dies of its wounds. Drafted (by its player), it drops its work, fetches the best gear its
/// colony has lying about (one weapon, body armour, a shield if the weapon leaves a hand free) and marches where it is
/// sent. (Foes to fight come with war between peoples.)
/// </summary>
public sealed partial class Colonist
{
    public const int MaxHealth = 100;
    public const int StandUpHealth = 25;
    public const float DeathChance = 0.12f;

    public int Health { get; internal set; } = MaxHealth;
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
    private (TilePos Cell, ItemType Type) _equip;
    // Caches (cleared by Settle).
    private bool _chasing;
    private TilePos _chaseGoal;
    private long _chasePlanned, _chaseRetry;

    public Attack Attack => Gear.Of(Weapon);
    public int Protect => Armour is { } a ? a.Def.Protect : 0;
    public bool TwoHanded => Weapon is { } w && w.Def.TwoHanded;
    public int Block => Shield is { } s && !TwoHanded ? s.Def.Block : 0;

    /// <summary>Handles the tick when the colonist is down or drafted. False: it gets on with its life.</summary>
    private bool TickCombat(ColonySim sim)
    {
        long t = sim.Tick;
        if (Downed)
        {
            if (t % 30 == Id % 30) Health++;
            if (Health >= StandUpHealth)
            {
                Downed = false;
                sim.Announce($"{Name} is back on their feet", Faction);
            }
            return true;
        }
        int period = Task == ColonistTask.Sleep && State == ColonistState.Working ? 20 : 60;
        if (Health < MaxHealth && t % period == Id % period) Health++;
        if (Drafted) return DraftedTick(sim);
        if (Task is ColonistTask.Fight or ColonistTask.Flee) EndCombat();
        return false;
    }

    private bool DraftedTick(ColonySim sim)
    {
        long t = sim.Tick;
        if (Task is ColonistTask.Equip or ColonistTask.Eat) return false; // the normal round fetches gear (or a meal, when famished)
        if (Task != ColonistTask.Rally)
        {
            if (Task != ColonistTask.None || State != ColonistState.Idle || CarryingCount > 0) Abandon(sim);
            Task = ColonistTask.Rally;
        }
        if (Rally is { } spot && Position != spot)
        {
            Chase(sim, spot);
            return true;
        }
        if (NextStep is not null) AdvanceMove(sim); // finish the step it is on
        else if (_chasing) StopMoving();
        if (t >= _gearRetry && NextStep is null) TryEquip(sim);
        return true;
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

    /// <summary>A blow landed on it (<paramref name="by"/>: what struck it, for the notice).</summary>
    internal void TakeHit(ColonySim sim, int damage, string? by = null, int attacker = -1)
    {
        if (Downed || Dead) return;
        LastHurt = sim.Tick;
        Health -= damage;
        if (Health > 0) return;
        Health = 0;
        Downed = true;
        Abandon(sim);
        StopMoving();
        sim.Announce($"{Name} has been struck down{(by is not null ? $" by {by}" : "")}", Faction);
        if (Gear.Roll(sim.Tick, Id, attacker, 71) < DeathChance) sim.QueueDeath(this, $"{Name} has died of their wounds");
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
            if (Task is ColonistTask.Fight or ColonistTask.Flee or ColonistTask.Rally) EndCombat();
        }
    }

    internal void OrderMove(TilePos spot)
    {
        Rally = spot;
        _chasing = false;
        _chaseRetry = 0;
    }

    // ---- Gear ---------------------------------------------------------------------------------------------------------

    /// <summary>Would this piece be an upgrade for its slot?</summary>
    public bool Better(ItemType t) => t.Def.Gear switch
    {
        Gear.WeaponSlot => Weapon is not { } w || Gear.Score(t) > Gear.Score(w),
        Gear.BodySlot => Armour is not { } b || Gear.Score(t) > Gear.Score(b),
        Gear.ShieldSlot => !TwoHanded && (Shield is not { } s || Gear.Score(t) > Gear.Score(s)),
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
        if (best is not { } cell) return;
        var path = Route(sim, ReachableAround(sim, cell, component), cell);
        if (path is null || !sim.Items.Reserve(cell, 1)) return;
        _equip = (cell, bestType);
        Begin(ColonistTask.Equip, cell, path);
    }

    private void FinishEquip(ColonySim sim)
    {
        int taken = sim.Items.TakeReserved(_equip.Cell, 1);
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
    }

    private string DescribeCombat() => Task switch
    {
        ColonistTask.Equip => $"fetching a {ItemInfo.Name(_equip.Type).ToLowerInvariant()}",
        _ => Rally is { } r && Position != r ? "marching" : "standing guard",
    };

    // ---- Snapshot -----------------------------------------------------------------------------------------------------

    private void SettleCombat()
    {
        _chasing = false;
        _chaseGoal = default;
        _chasePlanned = _chaseRetry = 0;
        _equip = default;
    }

    private void SnapSaveCombat(BinaryWriter w)
    {
        w.Write(Health); w.Write(Downed); w.Write(Drafted); w.Write(Dead);
        w.Write(Rally.HasValue);
        if (Rally is { } r) Net.SnapIO.Write(w, r);
        foreach (var g in new[] { Weapon, Armour, Shield }) w.Write(g is { } item ? item.Index : ushort.MaxValue);
        w.Write(LastHurt); w.Write(_gearRetry);
    }

    private void SnapLoadCombat(BinaryReader r)
    {
        Health = r.ReadInt32(); Downed = r.ReadBoolean(); Drafted = r.ReadBoolean(); Dead = r.ReadBoolean();
        Rally = r.ReadBoolean() ? Net.SnapIO.ReadPos(r) : null;
        bool old = Net.SnapIO.Before(31); // before 31: a nest order, the last strike, attacker and cooldown
        if (old) r.ReadInt32();
        ItemType? Gear() => r.ReadUInt16() is var i && i != ushort.MaxValue ? new ItemType(i) : null;
        Weapon = Gear(); Armour = Gear(); Shield = Gear();
        LastHurt = r.ReadInt64();
        if (old) { r.ReadInt64(); r.ReadInt32(); r.ReadInt32(); }
        _gearRetry = r.ReadInt64();
    }
}
