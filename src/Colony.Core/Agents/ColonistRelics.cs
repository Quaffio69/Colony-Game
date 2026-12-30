using Colony.Core.Combat;
using Colony.Core.Navigation;
using Colony.Core.Relics;
using Colony.Core.World;

namespace Colony.Core.Agents;

/// <summary>
/// What the relics a colonist bears do for it (docs/design/relics.md): a relic weapon fights as its kind of weapon and
/// more (swifter, keener, further, every foe in reach), relic armour and shields guard as plate and an iron shield do and
/// more, and the traits of all it bears work on its blows, its wounds, its steps and its needs. <see cref="Powers"/> is
/// derived (<see cref="Relics.Relics.Prepare"/>), never saved.
/// </summary>
public sealed partial class Colonist
{
    /// <summary>What the relics it bears give it (null: none).</summary>
    internal RelicPowers? Powers;

    /// <summary>The relic powers it has, for views (null: it bears none that work).</summary>
    public RelicPowers? RelicPowers => Powers;

    private int PowerOf(Trait t) => Powers is { } p ? p[t] : 0;

    /// <summary>Its weapon as a relic makes it: the relic's kind of weapon, swifter, keener, further reaching, every foe in reach.</summary>
    private Attack RelicAttack()
    {
        var p = Powers!;
        if (p.Weapon is not { } w) return Gear.Of(Weapon);
        var a = Gear.Of(w.Def.Gear);
        int swift = w.Strength(Relics.Trait.Swift);
        return a with
        {
            Cooldown = swift > 0 ? Math.Max(6, (int)MathF.Round(a.Cooldown * (1 - 0.07f * swift))) : a.Cooldown,
            Reach = a.Reach + w.Strength(Relics.Trait.Far),
            Pierce = a.Pierce + w.Strength(Relics.Trait.Keen),
            Cleave = w.Strength(Relics.Trait.ThousandCuts) > 0 ? 99 : a.Cleave,
        };
    }

    private int RelicProtect()
    {
        var b = Powers!.Body;
        int baseProtect = b?.Def.Gear is { } g ? g.Def.Protect : Armour is { } a ? a.Def.Protect : 0;
        return baseProtect + (b?.Strength(Relics.Trait.Ward) ?? 0);
    }

    private int RelicBlock()
    {
        var s = Powers!.Shield;
        int baseBlock = s?.Def.Gear is { } g ? g.Def.Block : Shield is { } sh ? sh.Def.Block : 0;
        return baseBlock + 5 * (s?.Strength(Relics.Trait.Ward) ?? 0);
    }

    /// <summary>How far it spots foes (farsight lengthens it).</summary>
    private int Sight => Balance.WarSight + 2 * PowerOf(Relics.Trait.Farsight);

    /// <summary>How much longer (or shorter) its steps take: fleet relics quicken them, frost slows them.</summary>
    private float StepFactor(ColonySim sim)
    {
        float f = 1f;
        if (Powers is { } p && p[Relics.Trait.Fleet] > 0) f /= 1 + 0.1f * p[Relics.Trait.Fleet];
        return f * sim.Relics.Slowness(Id, sim.Tick);
    }

    /// <summary>Whether a tick of hunger or tiredness passes it by (sated, wakeful: 15% a level).</summary>
    private bool Spared(ColonySim sim, Trait t, int salt) =>
        Powers is { } p && p[t] > 0 && Procedural.Noise.Hash(unchecked((int)sim.Tick), Id, salt, 0x5a7) < 0.15f * p[t];

    /// <summary>What the relics laid in its home give it (a bed: restful, dreams, sanctuary, mending, second dawn).</summary>
    private RelicPowers? HomePowers(ColonySim sim) => Home is { } h ? sim.Relics.RoomPowers(h.Room.Id) : null;

    /// <summary>Its mood from what it bears and the bed it sleeps in (joy, dreams): 0.03 a level.</summary>
    internal float RelicMood(ColonySim sim) => 0.03f * (PowerOf(Relics.Trait.Joy) + (HomePowers(sim)?[Relics.Trait.Dreams] ?? 0));

    /// <summary>Whether it cannot die of its wounds now: second dawn borne or slept in, a sanctuary bed at home, or an idol's
    /// sanctuary in the room it fell in (its own colony's).</summary>
    private bool Sheltered(ColonySim sim)
    {
        if (PowerOf(Relics.Trait.SecondDawn) > 0) return true;
        if (HomePowers(sim) is { } h && (h[Relics.Trait.Sanctuary] > 0 || h[Relics.Trait.SecondDawn] > 0)) return true;
        return sim.Rooms.RoomAt(Position) is { } room && room.Faction == Faction && sim.Relics.RoomPowers(room.Id) is { } rp && rp[Relics.Trait.Sanctuary] > 0;
    }

    /// <summary>Health it heals beyond the usual this tick (mending borne, mending or restful bed asleep).</summary>
    private int RelicHealing(ColonySim sim, long t, bool asleep)
    {
        int heal = 0;
        if (t % 60 == Id % 60)
        {
            heal += PowerOf(Relics.Trait.Mending);
            if (asleep && HomePowers(sim) is { } h) heal += h[Relics.Trait.Mending] + h[Relics.Trait.Restful];
        }
        return heal;
    }

    /// <summary>Steps through stone to stand beside a cell (hollow step): the nearest standing cell round it.</summary>
    internal bool StepBeside(ColonySim sim, TilePos target)
    {
        TilePos? best = null;
        int bestD = int.MaxValue;
        for (int dz = -1; dz <= 1; dz++)
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
        {
            if (dx == 0 && dy == 0) continue;
            var p = target.Offset(dx, dy, dz);
            if (!sim.World.InBounds(p) || !Movement.IsStandable(sim.World, p)) continue;
            int d = Math.Abs(p.X - Position.X) + Math.Abs(p.Y - Position.Y) + Math.Abs(p.Z - Position.Z);
            if (d < bestD) (best, bestD) = (p, d);
        }
        if (best is not { } to) return false;
        StopMoving();
        _stepTicksTotal = _stepTicksDone = 0;
        Position = to;
        return true;
    }

    /// <summary>
    /// What its relics add to a blow it lands on a foe (after armour): flame burns through, frost bites and slows, the
    /// struck is staggered, a thirsting blade heals it, the foe's thorns bite back, an unmaking blow shatters a piece of the
    /// foe's gear, and a blow that fells remembers.
    /// </summary>
    private void RelicBlow(ColonySim sim, Colonist target, int dealt, bool blocked, bool wasDown)
    {
        long t = sim.Tick;
        var p = Powers;
        if (p is not null && !blocked)
        {
            int extra = 2 * p[Relics.Trait.Flame] + p[Relics.Trait.Frost];
            if (p[Relics.Trait.Frost] > 0) sim.Relics.Chill(target.Id, t + 150, 1 + 0.1f * p[Relics.Trait.Frost]);
            if (p[Relics.Trait.Stagger] > 0) target._strikeAt = Math.Max(target._strikeAt, t + 8 * p[Relics.Trait.Stagger]);
            if (p[Relics.Trait.Flame] > 0 && !target.Downed) target.TakeHit(sim, 2 * p[Relics.Trait.Flame], Name, Id, Faction, Doom(), DamageType.Burn);
            if (p[Relics.Trait.Frost] > 0 && !target.Downed) target.TakeHit(sim, p[Relics.Trait.Frost], Name, Id, Faction, Doom(), DamageType.Frost);
            int total = dealt + extra;
            if (p[Relics.Trait.Thirst] > 0 && total > 0) HealBy(Math.Max(1, total * 8 * p[Relics.Trait.Thirst] / 100));
            if (p[Relics.Trait.Unmaking] > 0 && Gear.Roll(t, Id, target.Id, 91) < 0.04f * p[Relics.Trait.Unmaking])
            {
                string? broke = target.Weapon is { } w ? w.Name : target.Armour is { } a ? a.Name : target.Shield is { } s ? s.Name : null;
                if (broke is not null)
                {
                    if (target.Weapon is not null) target.Weapon = null;
                    else if (target.Armour is not null) target.Armour = null;
                    else target.Shield = null;
                    sim.Announce($"{target.Name}'s {broke.ToLowerInvariant()} comes apart at a touch of {Name}'s relic", target, EventKind.Bad);
                }
            }
        }
        if (dealt > 0 && target.Powers is { } tp && tp[Relics.Trait.Thorns] > 0 && !Downed)
            TakeHit(sim, tp[Relics.Trait.Thorns], $"the thorns of {target.Name}'s relic", target.Id, target.Faction, type: DamageType.Stab);
        if (!wasDown && target.Downed && p is not null) sim.Relics.Felled(sim, this, target);
    }

    /// <summary>What its weapon does to the foes it fells: 0, more deaths (doom, +15% a level) or none (mercy, -1).</summary>
    private int Doom() => Powers?.Weapon is { } w ? (w.Strength(Relics.Trait.Mercy) > 0 ? -1 : 15 * w.Strength(Relics.Trait.Doom)) : 0;

    /// <summary>A blow aimed at it passes through (phantom: 4% a level).</summary>
    private bool Phased(ColonySim sim, int attacker) =>
        PowerOf(Relics.Trait.Phantom) is var ph and > 0 && Gear.Roll(sim.Tick, attacker, Id, 93) < 0.04f * ph;

    /// <summary>A felling blow that its undying relic turns: it stands at 1, once in so many days.</summary>
    private bool Undying(ColonySim sim)
    {
        if (Powers is not { } p || p[Relics.Trait.Undying] <= 0) return false;
        int day = (int)(sim.Tick / Balance.Day);
        foreach (var r in new[] { p.Body, p.Shield })
        {
            if (r is null || r.Strength(Relics.Trait.Undying) is not (var s and > 0) || day - r.UndyingDay < 6 - s) continue;
            r.UndyingDay = day;
            r.Tell(sim.Tick, $"turned a death blow from {Name}");
            sim.Announce($"Death passes over {Name}: «{r.Name}» turns the blow", this, EventKind.Good);
            return true;
        }
        return false;
    }
}
