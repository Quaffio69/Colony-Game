using Colony.Core.Industry;
using Colony.Core.Items;

namespace Colony.Core.Agents;

/// <summary>
/// Guilds: a colony's chartered workshops, run by folk instead of colonists. A workshop colonists have proven
/// (<see cref="Balance.GuildProofBatches"/> batches of goods made by hand) can be chartered (command
/// <see cref="Commands.CharterGuild"/>); from then on its goods machines are worked by crews of folk from the halls and
/// colonists leave them be, free for the next problem. Haulers and belts still fill its input crates and empty its
/// output crates; nobody walks to the machines.
/// <para>
/// <b>Crews.</b> A machine needs <see cref="Balance.GuildCrewPerSize"/> folk per size step, from halls whose tier has
/// learned what its recipe asks (<see cref="FolkTier.Education"/>: Commoners work unskilled recipes, Artisans Literate
/// ones...). Crews are assigned every tick from the folk housed (<see cref="FolkDistrict.Employed"/>), the most learned
/// recipes first, each from the least learned halls that qualify. A machine without a crew starts no batch, so a guild
/// stands or falls with its halls: hungry folk who leave take the work with them.
/// </para>
/// <para>
/// <b>Batches.</b> A crewed machine takes a full batch from its crates (or what is left when nothing more is coming), as
/// a colonist would, and works it for the same time (<see cref="Balance.GuildWorkFactor"/>) right at the machine; the
/// products appear in the output crate. A batch under way finishes even if the charter ends or the crew goes.
/// </para>
/// <para>
/// <b>Farm hands.</b> After the crews, the folk left in the halls farm the colony's folk fields, one per
/// <see cref="Balance.FolkFarmPlots"/> plots (<see cref="FarmHands"/>; the work itself is <see cref="Nature.Farms"/>'s).
/// </para>
/// Deterministic: the run state is on the parts (saved with the rooms); the machine list and crews are derived.
/// </summary>
public sealed class Guilds
{
    public int Faction { get; init; }

    private readonly List<Part> _machines = new();
    private int _seenRooms = -1;
    private int[] _free = [];

    /// <summary>Guild machines with a crew, and folk at work in guilds (as of the last tick).</summary>
    public int Staffed { get; private set; }
    public int Employed { get; private set; }
    /// <summary>Folk farming the colony's folk fields, and how many its fields want (as of the last tick; see
    /// <see cref="Nature.Farms.SetFolkField"/>): each keeps <see cref="Balance.FolkFarmPlots"/> plots.</summary>
    public int FarmHands { get; private set; }
    public int FarmHandsWanted { get; private set; }
    /// <summary>Bumps when crews change or a batch starts or ends (for views).</summary>
    public int Version { get; private set; }

    internal void Tick(ColonySim sim)
    {
        if (sim.Rooms.Version != _seenRooms) Gather(sim);
        if (_machines.Count == 0 && FarmHands == 0 && FarmHandsWanted == 0 && sim.Farms.FolkPlotsOf(Faction) == 0) return;
        Crew(sim);
        foreach (var m in _machines) Run(sim, m);
    }

    /// <summary>
    /// The farm hands the folk fields have right now, for the farm round (which comes before this tick's guild work, so
    /// it counts afresh: what it gets never hangs on derived state a loaded game wouldn't have).
    /// </summary>
    internal int Hands(ColonySim sim)
    {
        if (sim.Rooms.Version != _seenRooms) Gather(sim);
        Crew(sim);
        return FarmHands;
    }

    /// <summary>The machines guilds work (or are finishing a batch at): the most learned recipes first, then in room and part order.</summary>
    private void Gather(ColonySim sim)
    {
        _seenRooms = sim.Rooms.Version;
        foreach (var m in _machines) m.GuildStaffed = false;
        _machines.Clear();
        Version++;
        foreach (var room in sim.Rooms.All)
        {
            if (room.Faction != Faction) continue;
            foreach (var p in room.Parts)
                if (p.Built && p.Role == PartRole.Machine && (p.GuildRun || p.GuildLeft > 0)) _machines.Add(p);
        }
        // Stable: the room-and-part order breaks ties.
        var order = _machines.Select((m, i) => (m, i)).OrderByDescending(e => e.m.Education).ThenBy(e => e.i).Select(e => e.m).ToList();
        _machines.Clear();
        _machines.AddRange(order);
    }

    /// <summary>Folk a machine's crew needs.</summary>
    public static int CrewOf(Part machine) => Balance.GuildCrewPerSize * machine.Size;

    /// <summary>Assigns crews from the halls: each machine (most learned first) from the least learned halls that qualify.</summary>
    private void Crew(ColonySim sim)
    {
        var districts = sim.Factions[Faction].Folk.Districts;
        if (_free.Length < districts.Count) _free = new int[districts.Count];
        for (int i = 0; i < districts.Count; i++)
        {
            _free[i] = districts[i].Count - districts[i].Porters; // porters are out hauling
            districts[i].Employed = 0;
        }
        int staffed = 0, employed = 0;
        foreach (var m in _machines)
        {
            m.GuildStaffed = false;
            if (!m.GuildRun || m.ClaimedBy >= 0) continue; // a colonist is finishing a batch here
            int need = CrewOf(m), education = m.Education, have = 0;
            for (int i = 0; i < districts.Count; i++)
                if (districts[i].TierInfo.Education >= education) have += _free[i];
            if (have < need) continue;
            for (int tier = 0; tier < Catalog.FolkTiers.Count && need > 0; tier++)
            {
                if (Catalog.FolkTiers[tier].Education < education) continue;
                for (int i = 0; i < districts.Count && need > 0; i++)
                {
                    if (districts[i].Tier != tier) continue;
                    int take = Math.Min(need, _free[i]);
                    _free[i] -= take;
                    districts[i].Employed += take;
                    need -= take;
                }
            }
            m.GuildStaffed = true;
            staffed++;
            employed += CrewOf(m);
        }
        // Farm hands for the folk fields: any tier can farm, from the folk the guilds left, the least learned halls first
        // (a guild's learned crews are the scarce ones; fields take whoever is free).
        int wanted = sim.Farms.FolkHandsWanted(Faction), hands = 0;
        for (int i = 0; i < districts.Count; i++) districts[i].Farmers = 0;
        for (int tier = 0; tier < Catalog.FolkTiers.Count && hands < wanted; tier++)
            for (int i = 0; i < districts.Count && hands < wanted; i++)
            {
                if (districts[i].Tier != tier) continue;
                int take = Math.Min(wanted - hands, _free[i]);
                if (take <= 0) continue;
                _free[i] -= take;
                districts[i].Farmers = take;
                hands += take;
            }
        if (staffed != Staffed || employed != Employed || hands != FarmHands || wanted != FarmHandsWanted) Version++;
        Staffed = staffed;
        Employed = employed;
        FarmHands = hands;
        FarmHandsWanted = wanted;
    }

    private void Run(ColonySim sim, Part m)
    {
        if (m.Removed) return;
        if (m.GuildLeft > 0)
        {
            m.Working = true;
            if (--m.GuildLeft == 0) { Finish(sim, m); Version++; }
            return;
        }
        if (!m.GuildStaffed || (sim.Tick + m.Id) % Balance.GuildStartTicks != 0) return;
        Start(sim, m);
        if (m.GuildLeft > 0) Version++;
    }

    /// <summary>A crewed machine takes its next batch from the crates, as a colonist would (see <c>Colonist.TryCraft</c>):
    /// of its goods orders, the first by turn that can start.</summary>
    private static void Start(ColonySim sim, Part m)
    {
        foreach (var order in Rooms.Rotation(sim, m))
            if (order.Recipe.Kind == Items.ItemKind.Good && TryStart(sim, m, order)) return;
    }

    private static bool TryStart(ColonySim sim, Part m, RecipeOrder order)
    {
        var recipe = order.Recipe;
        var room = m.Room;
        var full = PartInfo.MachineBatchOf(m.Type, m.Size, recipe);
        int units = full.Units;
        bool refilling = false;
        foreach (var ing in recipe.Inputs)
        {
            int available = 0;
            foreach (var c in room.Parts)
                if (c.Built && c.Role == PartRole.Input && sim.Items.TryGet(c.Cells[0], out var pile) && pile.Type == ing.Item)
                {
                    available += pile.Available;
                    refilling |= pile.Incoming > 0;
                }
            units = Math.Min(units, available / ing.Count);
        }
        if (units == 0 || units < full.Units && refilling) return false;
        var batch = units == full.Units ? full : PartInfo.PartialBatch(full, units);
        if (Rooms.OutputCrateFor(room, recipe.Output, batch.OutCount, sim.Items, _ => true, m.Origin) is not { } output) return false;
        if (!sim.Items.ReserveIncoming(output, recipe.Output, batch.OutCount)) return false;
        for (int i = 0; i < recipe.Inputs.Count; i++)
        {
            int need = batch.InCount(i);
            foreach (var c in room.Parts)
            {
                if (need == 0) break;
                if (c.Built && c.Role == PartRole.Input && sim.Items.TryGet(c.Cells[0], out var pile) && pile.Type == recipe.Inputs[i].Item)
                    need -= sim.Items.Consume(c.Cells[0], Math.Min(need, pile.Available));
            }
        }
        m.GuildRecipe = recipe;
        m.GuildUnits = units;
        m.GuildOut = output;
        m.GuildLeft = Math.Max(1, (int)MathF.Round(batch.WorkTicks * Balance.GuildWorkFactor / room.WorkRate(batch.Recipe)));
        m.Working = true;
        Rooms.Started(sim, m, order);
        return true;
    }

    private static Batch BatchOf(Part m)
    {
        var full = PartInfo.MachineBatchOf(m.Type, m.Size, m.GuildRecipe!);
        return m.GuildUnits == full.Units ? full : PartInfo.PartialBatch(full, m.GuildUnits);
    }

    /// <summary>The batch is done: its products go into the output crate (what doesn't fit is left by the machine).</summary>
    private static void Finish(ColonySim sim, Part m)
    {
        var batch = BatchOf(m);
        var product = batch.Recipe.Output;
        int put = sim.Items.Deliver(m.GuildOut, product, batch.OutCount);
        if (put < batch.OutCount) sim.Items.Drop(m.Origin, product, batch.OutCount - put);
        sim.ItemsProduced += batch.OutCount;
        m.Room.GuildBatches++;
        m.GuildRecipe = null;
        m.GuildUnits = 0;
        m.Working = false;
    }

    /// <summary>A machine is removed mid-batch: the space promised in the crate is freed and the inputs are left where it stood.</summary>
    internal static void Removing(ColonySim sim, Part m)
    {
        if (m.GuildLeft <= 0 || m.GuildRecipe is null) return;
        var batch = BatchOf(m);
        sim.Items.ReleaseIncoming(m.GuildOut, batch.OutCount);
        for (int i = 0; i < batch.Recipe.Inputs.Count; i++) sim.Items.Drop(m.Origin, batch.Recipe.Inputs[i].Item, batch.InCount(i));
        m.GuildLeft = 0;
        m.GuildRecipe = null;
        m.GuildUnits = 0;
    }


    /// <summary>
    /// A need of the tier a chartered room's crews must be that the room's own goods meet: if the halls fall below that
    /// tier the guild stops, and with it what would lift them back (a playtest chartered alchemy, the only source of the
    /// Artisans' remedies, and lost both). Null when there is no such loop.
    /// </summary>
    public static (FolkTier Tier, FolkNeed Need, Items.ItemType Item)? SelfNeed(Room room)
    {
        foreach (var m in room.PartsWithRole(PartRole.Machine))
        foreach (var o in m.Orders)
        {
            var r = o.Recipe;
            if (r.Kind != Items.ItemKind.Good) continue;
            var tier = Catalog.FolkTiers.FirstOrDefault(t => t.Education >= m.Education); // its crew's tier
            if (tier is null || tier.Index == 0) continue;
            foreach (var need in Folk.Needs)
                if (need.Tier <= tier.Index && need.Tier > 0 && need.Items.Contains(r.Output)) return (tier, need, r.Output);
        }
        return null;
    }
    /// <summary>A chartered room's line for <see cref="Rooms.Status"/> (null: let the usual status speak).</summary>
    public static string? Status(Room room, ColonySim sim)
    {
        var machines = room.PartsWithRole(PartRole.Machine).Where(m => m.GuildRun).ToList();
        if (machines.Count == 0) return null;
        int working = machines.Count(m => m.GuildLeft > 0), staffed = machines.Count(m => m.GuildStaffed);
        if (working > 0) return $"guild at work ({staffed}/{machines.Count} machines crewed)";
        if (staffed == 0)
        {
            var m = machines[0];
            var tier = Catalog.FolkTiers.FirstOrDefault(t => t.Education >= m.Education);
            return tier is null
                ? $"no folk tier can work everything the {m.Name.ToLowerInvariant()} makes"
                : $"guild needs {CrewOf(m)} {tier.Name} (or better) in the halls for the {m.Name.ToLowerInvariant()}" +
                  (SelfNeed(room) is { } loop && loop.Tier == tier ? $". {tier.Name} need {loop.Need.Name.ToLowerInvariant()}, which this guild makes: end the charter so colonists make it until the halls rise again" : "");
        }
        return null; // crewed but idle: the usual reasons (stocked up, waiting for inputs, crates full)
    }
}
