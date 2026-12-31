using Colony.Core.World;

namespace Colony.Core.Commands;

// ---- The chronicle (docs/design/culture.md) ----------------------------------------------------------------------------

/// <summary>Names the issuing colony's era: the one it is in now, or (<paramref name="Begin"/>) a new one beginning now.
/// At most <see cref="Lore.Chronicle.EraNameMax"/> characters.</summary>
public sealed record NameEra(string Name, bool Begin) : Command
{
    public override string Apply(ColonySim sim) => sim.Chronicle.NameEra(sim, Player, Name ?? "", Begin);
}

/// <summary>
/// The issuing colony flies a new banner (<see cref="Lore.Heraldry"/>): a field, a division, a second tincture, a charge
/// from its race's set and the charge's ink, all by index.
/// </summary>
public sealed record SetBanner(Lore.Banner Banner) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (!Lore.Heraldry.Valid(Banner)) return "No such banner";
        if ((uint)Player >= (uint)sim.Factions.Count) return "No such colony";
        var f = sim.Factions[Player];
        if (f.IsCiv) return "A people's banner is its own";
        if (f.Banner == Banner) return $"{f.Name} already flies that banner";
        f.Banner = Banner;
        return $"{f.Name} flies a new banner: {Lore.Heraldry.Blazon(Banner, f.Race)}";
    }
}

/// <summary>
/// The issuing colony takes up a way of a custom (<see cref="Lore.Ways"/>): <paramref name="Side"/> 1 or 2 for the custom's
/// first or second way (spending one of the colony's voices), or 0 to forsake the way it keeps (its people are sore for a
/// few days; a voice spent on it comes back).
/// </summary>
public sealed record AdoptWay(byte Axis, byte Side) : Command
{
    public override string Apply(ColonySim sim)
    {
        if ((uint)Player >= (uint)sim.Factions.Count) return "No such colony";
        if (Axis >= Lore.Ways.AxisCount || Side > 2) return "No such custom";
        return sim.Ways.Choose(sim, Player, Axis, Lore.Ways.SideOf(Axis, Side));
    }
}

/// <summary>
/// The issuing colony seats a champion on its council (<see cref="Lore.Council"/>): <paramref name="Seat"/> by number, and
/// <paramref name="Colonist"/> by id (they leave any seat they held; the seat's holder steps down), or -1 to empty the seat.
/// </summary>
public sealed record Appoint(byte Seat, int Colonist) : Command
{
    public override string Apply(ColonySim sim)
    {
        if ((uint)Player >= (uint)sim.Factions.Count) return "No such colony";
        if (Seat >= Lore.Council.SeatCount) return "No such seat";
        return sim.Council.Appoint(sim, Player, (Lore.Seat)Seat, Colonist) ?? (Colonist < 0 ? "The seat stands empty" : "Seated on the council");
    }
}

/// <summary>
/// The issuing colony dedicates the temple at <paramref name="Cell"/> to a god it knows (<see cref="Lore.Faith"/>):
/// <paramref name="God"/> by its index in the world's pantheon, or -1 to dedicate it to none. Turning a temple to another
/// god casts out the offerings in its store.
/// </summary>
public sealed record Dedicate(TilePos Cell, int God) : Command
{
    public override string Apply(ColonySim sim)
    {
        if ((uint)Player >= (uint)sim.Factions.Count) return "No such colony";
        if (sim.Rooms.RoomAt(Cell) is not { } room || !room.Type.IsTemple) return "No temple there";
        if (room.Faction != Player) return "That belongs to another colony";
        return sim.Faith.Dedicate(sim, Player, room, God) ?? (God < 0 ? "Dedicated to no god" : $"Dedicated to {sim.Faith.NameOf(God, sim.Factions[Player].Race)}");
    }
}

/// <summary>
/// The issuing colony answers a god that asked it for folk (<see cref="Lore.Faith"/>), at the temple at <paramref name="Cell"/>:
/// <paramref name="Give"/> the folk asked for (taken from the halls nearest the temple), or refuse.
/// </summary>
public sealed record AnswerGod(TilePos Cell, bool Give) : Command
{
    public override string Apply(ColonySim sim)
    {
        if ((uint)Player >= (uint)sim.Factions.Count) return "No such colony";
        if (sim.Rooms.RoomAt(Cell) is not { } room || !room.Type.IsTemple) return "No temple there";
        if (room.Faction != Player) return "That belongs to another colony";
        return sim.Faith.Answer(sim, Player, room, Give) ?? (Give ? "The folk are given" : "The god is refused");
    }
}

/// <summary>
/// The issuing colony opens the mead hall at <paramref name="Cell"/> to travellers (<see cref="Lore.Inn"/>), or closes it
/// (those staying are seen out). Its performers and revelry need no outsiders: the doors only decide whether the world comes in.
/// </summary>
public sealed record SetInnOpen(TilePos Cell, bool Open) : Command
{
    public override string Apply(ColonySim sim)
    {
        if ((uint)Player >= (uint)sim.Factions.Count) return "No such colony";
        if (sim.Rooms.RoomAt(Cell) is not { } room || !room.Type.IsMeadHall) return "No mead hall there";
        if (room.Faction != Player) return "That belongs to another colony";
        return sim.Inn.SetOpen(sim, Player, room, Open) ?? (Open ? $"{room.Name} is open to travellers" : $"{room.Name} is closed to travellers");
    }
}

/// <summary>
/// The issuing colony names a champion to its Warden's militia (<see cref="Lore.Council"/>), or takes them off it: the
/// militia is drafted when a war band nears and stood down once it is gone. Needs a Warden.
/// </summary>
public sealed record SetMilitia(int Colonist, bool On) : Command
{
    public override string Apply(ColonySim sim)
    {
        if ((uint)Player >= (uint)sim.Factions.Count) return "No such colony";
        return sim.Council.SetMilitia(sim, Player, Colonist, On) ?? (On ? "Named to the militia" : "Taken off the militia");
    }
}

/// <summary>
/// The issuing colony's Loremaster commissions its next work of a moment of its chronicle (<paramref name="Entry"/> by id;
/// -1 withdraws the commission). Needs a Loremaster.
/// </summary>
public sealed record CommissionWork(int Entry) : Command
{
    public override string Apply(ColonySim sim)
    {
        if ((uint)Player >= (uint)sim.Factions.Count) return "No such colony";
        return sim.Council.Commission(sim, Player, Entry) ?? (Entry < 0 ? "The commission is withdrawn" : "A work is commissioned");
    }
}

/// <summary>The issuing colony's Envoy haggles over the tribute a waiting envoy (by id) demands, once an envoy. Needs an Envoy.</summary>
public sealed record HaggleTribute(int Envoy) : Command
{
    public override string Apply(ColonySim sim)
    {
        if ((uint)Player >= (uint)sim.Factions.Count) return "No such colony";
        return sim.Civs.Diplomacy.Haggle(sim, Player, Envoy);
    }
}

/// <summary>The issuing colony's Hearthkeeper sets how many folk its halls take in (0: no limit). Needs a Hearthkeeper.</summary>
public sealed record SetFolkLimit(int Limit) : Command
{
    public override string Apply(ColonySim sim)
    {
        if ((uint)Player >= (uint)sim.Factions.Count) return "No such colony";
        return sim.Council.SetFolkLimit(sim, Player, Limit) ?? (Limit <= 0 ? "The halls take in all who come" : $"The halls take in folk up to {Limit}");
    }
}

/// <summary>The issuing colony's Marshal calls it to arms (the militia drafted, the levy called) or stands it down. Needs a Marshal.</summary>
public sealed record CallToArms(bool On) : Command
{
    public override string Apply(ColonySim sim)
    {
        if ((uint)Player >= (uint)sim.Factions.Count) return "No such colony";
        return sim.Council.CallToArms(sim, Player, On) ?? (On ? "Called to arms" : "Stood down");
    }
}

// ---- Courts and nobility (docs/design/culture.md, Courts; Nobility) ----------------------------------------------------

/// <summary>Gives the court at <paramref name="Cell"/> to a role: <paramref name="Kind"/> 1 a council seat (<paramref name="Index"/>
/// the seat), 2 a noble title (<paramref name="Index"/> the title's id), 0 to no one. The court belongs to the role, not its holder.</summary>
public sealed record AssignCourt(TilePos Cell, byte Kind, int Index) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Rooms.RoomAt(Cell) is not { Type.IsCourt: true } room || sim.Courts.Of(room.Id) is not { } court) return "No court there";
        if (room.Faction != Player) return "That court belongs to another colony";
        var role = (Lore.RoleKind)Kind switch
        {
            Lore.RoleKind.Seat when Index >= 0 && Index < Lore.Council.SeatCount => Lore.Role.Of((Lore.Seat)Index),
            Lore.RoleKind.Title when sim.Nobility.Title(Index) is { } t && t.Faction == Player => Lore.Role.OfTitle(Index),
            Lore.RoleKind.None => Lore.Role.None,
            _ => (Lore.Role?)null,
        };
        if (role is not { } r) return "No such seat or title";
        if (court.Role == r) return r.IsNone ? $"{room.Name} is given to no one already" : $"{room.Name} is the {Lore.Courts.RoleName(sim, Player, r)}'s already";
        return sim.Courts.Assign(sim, court, r);
    }
}

/// <summary>Sets what the court at <paramref name="Cell"/> asks its crates for: furnishing of a tier (0 none) and treasure for show.</summary>
public sealed record SetCourt(TilePos Cell, int Tier, int Treasure) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Rooms.RoomAt(Cell) is not { Type.IsCourt: true } room || sim.Courts.Of(room.Id) is not { } court) return "No court there";
        if (room.Faction != Player) return "That court belongs to another colony";
        sim.Courts.Set(sim, court, Tier, Treasure);
        return court.FurnishTier == 0 ? $"{room.Name} asks for no furnishing" : $"{room.Name} asks for furnishing of tier {court.FurnishTier}, treasure {court.Treasure}";
    }
}

/// <summary>Gives a noble title (by id) to a colonist, who leaves any seat or other title they held; -1 leaves it vacant.</summary>
public sealed record Ennoble(int Title, int Colonist) : Command
{
    public override string Apply(ColonySim sim)
    {
        if ((uint)Player >= (uint)sim.Factions.Count) return "No such colony";
        if (sim.Nobility.EnnobleBlock(sim, Player, Title, Colonist) is { } why) return why;
        return sim.Nobility.Ennoble(sim, Player, Title, Colonist);
    }
}

/// <summary>Raises a noble title (by id) a tier, its holder and court with it, when the tier beneath holds enough to stand on.</summary>
public sealed record PromoteTitle(int Title) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Nobility.Title(Title) is not { } t || t.Faction != Player) return "No such title";
        if (sim.Nobility.PromoteBlock(sim, Title) is { } why) return why;
        return sim.Nobility.Promote(sim, Title);
    }
}

// ---- Statues (docs/design/culture.md, Statues) -------------------------------------------------------------------------

/// <summary>
/// A statue blueprint in a cell, facing 0..3: of a stuff (<see cref="Lore.Statues.Materials"/>, by index) and a size, showing
/// what <paramref name="Order"/> asks (a subject kind and which one, -1 the carver's choice; or anything, rolled when it is
/// carved). Haulers bring the stuff and a builder carves it, training Artistry.
/// </summary>
public sealed record PlaceStatue(TilePos Cell, int Material, Lore.StatueSize Size, int Facing, Lore.StatueOrder Order, int Gem = -1, int GemSetting = 0) : Command
{
    public override string Apply(ColonySim sim)
    {
        if ((uint)Material >= (uint)Lore.Statues.Materials.Count) return "No such stuff for a statue";
        if (Gem >= 0 && !Lore.Statues.IsGem(Gem)) return "That is no gem to set in a statue";
        if (sim.Statues.Occupied(Cell)) return "A statue already stands there";
        var bp = sim.Constructions.PlaceStatue(Cell, Lore.Statues.Code(Material, Size, Gem, GemSetting), Facing, Player);
        if (bp is null) return $"Can't place a statue: {sim.Constructions.CanPlace(Orders.StructureKind.Statue, Cell)}";
        sim.Statues.Plan(Cell, Order);
        var m = Lore.Statues.Material(Material);
        string gem = Gem >= 0 ? $", then {Lore.Statues.GemCount(Size)} {Lore.Statues.Material(Gem).Item.Name.ToLowerInvariant()} set {(GemSetting == 0 ? "as its eyes" : "in its base")}" : "";
        return $"Placed a {(Size == Lore.StatueSize.Grand ? "grand " : "")}{m.Word} statue: needs {bp.Cost.Count} {bp.Cost.Material.Name.ToLowerInvariant()} and a carver{gem}";
    }
}

/// <summary>Turns a statue (standing or planned) in a cell a quarter: <paramref name="By"/> 1 one way, -1 the other.</summary>
public sealed record TurnStatue(TilePos Cell, int By) : Command
{
    public override string Apply(ColonySim sim)
    {
        bool mine(int faction) => sim.Factions.Count <= 1 || faction == Player;
        if (sim.Statues.At(Cell) is { } s)
        {
            if (!mine(s.Faction)) return "That statue isn't yours";
            sim.Statues.Turn(Cell, By);
        }
        if (sim.Constructions.At(Cell) is { Kind: Orders.StructureKind.Statue } bp && mine(bp.Faction))
        {
            bp.Facing = (bp.Facing + By % 4 + 4) & 3;
            sim.Constructions.Touch();
        }
        else if (sim.Statues.At(Cell) is null) return "No statue there";
        return "Turned the statue";
    }
}
