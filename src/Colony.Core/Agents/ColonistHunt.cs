using Colony.Core.Combat;
using Colony.Core.Nature;

namespace Colony.Core.Agents;

/// <summary>
/// Drafted colonists and animals (docs/design/wildlife.md). A drafted colonist takes on, unbidden, a beast within its sight
/// that is attacking people or a ravager; sent after an animal (<see cref="Commands.HuntAnimal"/>) it chases that one until
/// it is slain, gone, or the squad is sent elsewhere. Quick prey outruns the spear: a bow brings it down. A beast it strikes
/// fights back or runs as its kind does (<see cref="Wildlife.Hurt"/>); one slain leaves its meat.
/// </summary>
public sealed partial class Colonist
{
    /// <summary>The animal it was sent after (-1: none); saved.</summary>
    private int _hunt = -1;
    /// <summary>The animal it is fighting now (-1: none); cleared by Settle and found again.</summary>
    private int _beast = -1;

    /// <summary>The animal it was sent to hunt (-1: none).</summary>
    public int HuntId => _hunt;
    /// <summary>The animal it is fighting (-1: none).</summary>
    public int BeastId => _beast;

    internal void OrderHunt(int animal)
    {
        _duty = null;
        _hunt = animal;
        _beast = animal;
    }

    /// <summary>Whether a beast is a menace a drafted colonist takes on unbidden: a ravager on the rampage, or one attacking people.</summary>
    private static bool Menacing(Animal a) => a.Kind.IsRavager && a.Mode != AnimalMode.Leave || a.Mode == AnimalMode.Fight && !a.TargetIsAnimal;

    private bool FightingAnimal(ColonySim sim)
    {
        long t = sim.Tick;
        var wild = sim.Wildlife;
        Animal? beast = null;
        if (_hunt >= 0)
        {
            beast = wild.ById(_hunt);
            if (beast is null) _hunt = -1; // slain or gone: the hunt is over
        }
        if (beast is null && _beast >= 0 && wild.ById(_beast) is { } held && Menacing(held) && Wildlife.Dist(held.Position, Position) <= Sight + 8) beast = held;
        if (beast is null && (t + Id) % 10 == 0) beast = wild.FoeFor(this, Sight);
        _beast = beast?.Id ?? -1;
        if (beast is null)
        {
            if (Task == ColonistTask.Fight && (_foe < 0)) Task = ColonistTask.Rally;
            return false;
        }
        if (Task != ColonistTask.Fight)
        {
            if (Task is not (ColonistTask.Rally or ColonistTask.None) || CarryingCount > 0) Abandon(sim);
            Task = ColonistTask.Fight;
        }
        var attack = Attack;
        if (CloseIn(sim, beast.Position, Melee.KeyOf(beast), attack)) return true;
        if (t >= _strikeAt) StrikeBeast(sim, beast, attack);
        return true;
    }

    /// <summary>One blow at a beast (and, cleaving, at other menacing beasts in reach): its colony's war halls make it harder,
    /// the beast's hide takes off what the weapon doesn't pierce.</summary>
    private void StrikeBeast(ColonySim sim, Animal beast, Attack attack)
    {
        long t = sim.Tick;
        _strikeAt = t + attack.Cooldown;
        LastStrike = t;
        float valor = 1f + sim.Factions[Faction].Folk.GroundGift(Position, Industry.Gift.Valor) / 100f;
        int skill = FightSkill(attack), level = SkillLevel(skill);
        valor *= (1f + Balance.DamagePerLevel * level) * (0.4f + 0.6f * _injuries.Manipulation);
        Learn(sim, skill, Balance.XpBlow * Danger(beast)); // a hare teaches nothing; a cave bear a great deal
        var targets = new List<Animal> { beast };
        if (attack.Cleave > 1)
            foreach (var o in sim.Wildlife.All)
                if (o != beast && targets.Count < attack.Cleave && !o.Dead && Menacing(o) && Gear.InReach(Position, o.Position, attack.Reach)) targets.Add(o);
        foreach (var target in targets)
        {
            int damage = (int)MathF.Round(attack.Damage * valor);
            int seed = 1_000_000 + target.Id;
            if (!Lands(sim, level, 0, _injuries.Sight, seed, 3)) continue; // missed
            int dealt = Gear.Resolve(damage, attack.Pierce, target.Kind.Armour, 0, Gear.Roll(t, Id, seed, 1), Gear.Roll(t, Id, seed, 2));
            sim.Wildlife.Hurt(sim, target, dealt, this, null);
        }
    }
}
