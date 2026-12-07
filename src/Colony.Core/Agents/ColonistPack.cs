using Colony.Core.Combat;
using Colony.Core.Items;
using Colony.Core.World;

namespace Colony.Core.Agents;

/// <summary>
/// A colonist's inventory: what it wears and wields (<see cref="Weapon"/>, <see cref="Armour"/>, <see cref="Shield"/>),
/// what it hauls in hand (<see cref="CarryingType"/>), and its pack: a few kilograms of anything (<see cref="Balance.PackKg"/>),
/// in practice food for later. It keeps a meal or two packed (topped up at the stores as it eats), a drafted colonist
/// packs two days' worth before it marches (the drafted round, after its gear), and a hungry colonist eats from its
/// pack rather than walk far to the stores; drafted, it always does, so a squad holds where it was sent.
/// </summary>
public sealed partial class Colonist
{
    private readonly List<(ItemType Type, int Count)> _pack = new();

    /// <summary>Its pack: goods by kind, in the order packed.</summary>
    public IReadOnlyList<(ItemType Type, int Count)> Pack => _pack;

    /// <summary>Kg in its pack.</summary>
    public float PackWeight
    {
        get
        {
            float kg = 0;
            foreach (var (t, n) in _pack) kg += t.Def.Weight * n;
            return kg;
        }
    }

    /// <summary>Meals of nutrition packed.</summary>
    public int PackedMeals
    {
        get
        {
            int meals = 0;
            foreach (var (t, n) in _pack) meals += Needs.Nutrition(t) * n;
            return meals;
        }
    }

    /// <summary>Units of a kind that still fit in its pack.</summary>
    public int PackRoom(ItemType t) => Math.Max(0, (int)((Balance.PackKg - PackWeight) / Math.Max(0.01f, t.Def.Weight) + 0.001f));

    /// <summary>Puts goods in its pack (as many as fit). Returns how many went in.</summary>
    public int AddToPack(ItemType t, int count) // (public for sandbox and demos; in play colonists pack for themselves)
    {
        count = Math.Min(count, PackRoom(t));
        if (count <= 0) return 0;
        int at = _pack.FindIndex(p => p.Type == t);
        if (at >= 0) _pack[at] = (t, _pack[at].Count + count);
        else _pack.Add((t, count));
        return count;
    }

    /// <summary>Takes goods out of its pack. Returns how many it had.</summary>
    internal int TakeFromPack(ItemType t, int count)
    {
        int at = _pack.FindIndex(p => p.Type == t);
        if (at < 0) return 0;
        int n = Math.Min(count, _pack[at].Count);
        if (n == _pack[at].Count) _pack.RemoveAt(at);
        else _pack[at] = (t, _pack[at].Count - n);
        return n;
    }

    /// <summary>Drops everything in its pack where it stands (on death or leaving).</summary>
    internal void DropPack(ColonySim sim)
    {
        foreach (var (t, n) in _pack) sim.Items.Drop(Position, t, n);
        _pack.Clear();
    }

    /// <summary>Eats from its pack, its favourite first, filling up (never more than fits). False: no food packed.</summary>
    private bool EatFromPack(ColonySim sim)
    {
        int pick = -1;
        for (int i = 0; i < _pack.Count; i++)
            if (Needs.IsFood(_pack[i].Type) && (pick < 0 || _pack[i].Type == FavoriteFood)) pick = i;
        if (pick < 0) return false;
        var type = _pack[pick].Type;
        int perUnit = Needs.MealTicks * Needs.Nutrition(type);
        int units = Math.Clamp((Needs.FullSatiety - Satiety) / perUnit, 1, _pack[pick].Count);
        TakeFromPack(type, units);
        Satiety += units * perUnit;
        if (type == FavoriteFood) LastTreat = sim.Tick;
        StarvingTicks = 0;
        _foodRetry = 0;
        return true;
    }

    /// <summary>After a meal at the stores: a little more from the same pile into its pack, up to what it keeps at work.</summary>
    private void TopUpPack(ColonySim sim, TilePos cell, ItemType type)
    {
        int want = Drafted ? Balance.PackMealsDrafted : Balance.PackMealsWork;
        int missing = want - PackedMeals;
        if (missing <= 0 || NoNeeds) return;
        int units = Math.Min(PackRoom(type), (missing + Needs.Nutrition(type) - 1) / Needs.Nutrition(type));
        if (units <= 0) return;
        AddToPack(type, sim.Items.Consume(cell, units));
    }

    /// <summary>The drafted round's food: when it has fewer than <see cref="Balance.PackMealsDrafted"/> meals packed, it
    /// fetches food from the nearest pile it may eat from within <see cref="Balance.PackEatReach"/> (the task that fetches
    /// gear). False: nothing to fetch.</summary>
    internal bool TryPackFood(ColonySim sim, int component)
    {
        if (NoNeeds || !sim.NeedsEnabled || PackedMeals >= Balance.PackMealsDrafted) return false;
        TilePos? best = null;
        ItemType bestType = default;
        int bestCost = int.MaxValue;
        foreach (var (p, pile) in sim.Items.All)
        {
            if (!Needs.IsFood(pile.Type) || pile.Available <= 0 || PackRoom(pile.Type) <= 0) continue;
            if (!Needs.Usable(sim, p, Faction) || sim.Connectivity.ComponentOf(p) != component) continue;
            int cost = Math.Abs(p.X - Position.X) + Math.Abs(p.Y - Position.Y) + 2 * Math.Abs(p.Z - Position.Z);
            if (cost > Balance.PackEatReach) continue; // only food at hand: a squad at the front doesn't walk home to pack
            if (cost < bestCost || (cost == bestCost && CompareCells(p, best!.Value) < 0)) (best, bestType, bestCost) = (p, pile.Type, cost);
        }
        if (best is not { } cell) return false;
        int missing = Balance.PackMealsDrafted - PackedMeals;
        int units = Math.Min(Math.Min(PackRoom(bestType), sim.Items.All[cell].Available), (missing + Needs.Nutrition(bestType) - 1) / Needs.Nutrition(bestType));
        if (units <= 0) return false;
        var path = Route(sim, ReachableAround(sim, cell, component), cell);
        if (path is null || !sim.Items.Reserve(cell, units)) return false;
        _equip = (cell, bestType, units);
        Begin(ColonistTask.Equip, cell, path);
        return true;
    }

    private void SnapSavePack(BinaryWriter w)
    {
        w.Write(_pack.Count);
        foreach (var (t, n) in _pack) { w.Write(t.Index); w.Write(n); }
    }

    private void SnapLoadPack(BinaryReader r)
    {
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++) _pack.Add((new ItemType(r.ReadUInt16()), r.ReadInt32()));
    }
}
