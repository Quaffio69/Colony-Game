using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Orders;
using Colony.Core.World;
using Godot;

namespace ColonyGame;

public partial class Main
{
    /// <summary>Unseen open cells in the 5x5x5 round a cell (a real cave, not a pocket).</summary>
    private static int Hollows(VoxelWorld w, int x, int y, int z)
    {
        int n = 0;
        for (int k = -2; k <= 2; k++)
        for (int j = -2; j <= 2; j++)
        for (int i = -2; i <= 2; i++)
            if (w.InBounds(x + i, y + j, z + k) && w.Get(x + i, y + j, z + k) == TileType.Air && w.IsUnseen(x + i, y + j, z + k)) n++;
        return n;
    }

    /// <summary>
    /// <c>--demo=dowse[:GRADE|:ladder]</c>: the dowsing rods (docs/design/world.md, Dowsing). A gallery is cut deep in the rock
    /// beside one of the world's caves nobody has seen, a lode of gold set in the rock near it, a dowser put in the gallery.
    /// <para>With a grade (0..3, default 3; or <c>--dowse-grade=N</c>) the colony's rods are set to it (0: none, the rods
    /// locked; 1: plain rods, caves only within 40; 2: attuned, 44 and ore; 3: chartered, 48 and sharper) and a dowsing
    /// asked for: the reading opens when the dowser holds out the rods. <c>--dowse-read=SCORE</c> reads it at once (the hazes
    /// show, the view cut down to the gallery); <c>--dowse-part=N</c> jumps the reading to its Nth part (1..4) for a
    /// screenshot.</para>
    /// <para><c>ladder</c>: the colony starts with no rods (the tool locked) and earns them for real: a Forge with an anvil
    /// set to dowsing rods and an alchemist's laboratory with an attunement circle set to attuned rods stand in a hall cut
    /// beside the gallery, their crates stocked, a scholar to work them. Each time the rods rise a grade a dowsing is asked
    /// for at the spot, so its reading opens with what the new rods can feel.</para>
    /// </summary>
    private void DowseDemo(string arg = "")
    {
        bool ladder = arg == "ladder";
        int grade = ladder ? 0 : int.TryParse(arg, out int ga) ? ga : int.TryParse(Arg("--dowse-grade") ?? "", out int gf) ? gf : DowseGrades;
        var w = _sim.World;
        var c = _sim.Colonists[0].Position;
        // A cave nobody has seen, under the land near the colony (else a spot well under the ground).
        TilePos? cave = null;
        for (int r = 8; r <= 200 && cave is null; r += 8)
        for (int dy = -r; dy <= r && cave is null; dy += 4)
        for (int dx = -r; dx <= r && cave is null; dx += 4)
        {
            if (System.Math.Max(System.Math.Abs(dx), System.Math.Abs(dy)) <= r - 8) continue; // (searched in the ring before)
            int x = c.X + dx, y = c.Y + dy;
            if (!w.InBounds(x, y, 0)) continue;
            int g = w.GroundLevel(x, y);
            for (int z = g - 8; z >= 4; z--)
                if (w.Get(x, y, z) == TileType.Air && w.IsUnseen(x, y, z) && Hollows(w, x, y, z) >= 40) { cave = new TilePos(x, y, z); break; }
        }
        var at = cave ?? new TilePos(c.X + 8, c.Y + 8, w.GroundLevel(c.X + 8, c.Y + 8) - 14);
        // The gallery: seven by five, two high, its floor at the cave's, in sealed rock near it (the ladder's: a hall of
        // workshops with it, twenty-two long).
        int floor = at.Z, len = ladder ? 22 : 7;
        // Seen, solid rock round the gallery (two cells of it): a gallery breaking into the cave, or beside any unseen cell
        // of it, reveals the whole cave and makes it ground the dowser can walk to, which no reading counts as a hollow.
        bool Solid(int x0, int y0)
        {
            for (int z = floor - 2; z <= floor + 5; z++)
            for (int y = y0 - 2; y < y0 + 7; y++)
            for (int x = x0 - 2; x < x0 + len + 2; x++)
                if (!w.InBounds(x, y, z) || !Colony.Core.World.TileInfo.IsSolid(w.Get(x, y, z)) || w.IsUnseen(x, y, z)) return false;
            return true;
        }
        // The nearest such place whose spot is 10 to 26 cells from the cave (inside the attuned rods' reach).
        int gx = at.X + 10, gy = at.Y - 2, best = int.MaxValue;
        for (int oy = -30; oy <= 30; oy += 2)
        for (int ox = -30 - len; ox <= 30; ox += 2)
        {
            int sx = ox + 3, sy = oy + 2, d2 = sx * sx + sy * sy;
            if (d2 < 100 || d2 > 26 * 26 || d2 >= best || !Solid(at.X + ox, at.Y + oy)) continue;
            best = d2;
            gx = at.X + ox;
            gy = at.Y + oy;
        }
        if (best == int.MaxValue) GD.Print("[dowse-demo] no sealed rock near the cave: the gallery may break into it");
        for (int y = gy; y < gy + 5; y++)
        for (int x = gx; x < gx + len; x++)
        {
            w.Set(x, y, floor, TileType.Stone);
            w.Set(x, y, floor + 1, TileType.Air);
            w.Set(x, y, floor + 2, TileType.Air);
            w.Set(x, y, floor + 3, TileType.Stone);
        }
        // A lode of gold up and away in the rock.
        for (int z = floor + 4; z <= floor + 6; z++)
        for (int y = gy + 6; y <= gy + 8; y++)
        for (int x = gx + 4; x <= gx + 6; x++)
            if (w.Get(x, y, z) != TileType.Air) w.Set(x, y, z, TileType.GoldOre);
        var spot = new TilePos(gx + 3, gy + 2, floor + 1);
        _sim.AddColonist(_sim.NameFor(Player, 0xd055, _sim.ColonistsEver), new TilePos(gx, gy, floor + 1), education: 1, faction: Player);

        bool dev = _sim.DevMode, instant = _sim.DevInstantOrders;
        _sim.Commands.Execute(new SetDevMode(true, false) { Player = Player });
        GD.Print("[dowse-demo] " + _sim.Commands.Execute(new DevRods(grade) { Player = Player }));
        if (ladder) { Workshops(gx + 8, gy, floor); SpeedIndex = Speeds.Length - 1; } // fastest: the grades come in under a minute
        _sim.Commands.Execute(new SetDevMode(dev, instant) { Player = Player });

        GD.Print($"[dowse-demo] cave {(cave is null ? "none found" : cave.ToString())}, spot {spot}: " + _sim.Commands.Execute(new Dowse(spot) { Player = Player }));
        _world.ViewLevel = floor + 1;
        _rig.Focus(SimSpace.TileCenter(ladder ? new TilePos(gx + 11, gy + 2, floor + 1) : spot), ladder ? 34f : 26f, yaw: 205f, pitch: -48f);
        int.TryParse(Arg("--dowse-read") ?? "", out int read);
        int.TryParse(Arg("--dowse-part") ?? "", out int part);
        // Once the dowser holds out the rods: read them (or jump the reading to a part). On the ladder, each grade the rods
        // rise asks for a dowsing again.
        int lastGrade = _sim.Dowsings.Grade(_sim, Player), handled = -1;
        var timer = new Timer { WaitTime = 0.25, Autostart = true };
        AddChild(timer);
        timer.Timeout += () =>
        {
            if (!IsInstanceValid(timer)) return;
            int now = _sim.Dowsings.Grade(_sim, Player);
            if (ladder && now != lastGrade)
            {
                lastGrade = now;
                bool pending = false;
                foreach (var d in _sim.Dowsings.All) pending |= d.Faction == Player && d.Stage != DowseStage.Read;
                if (!pending) GD.Print($"[dowse-demo] the rods rise to grade {now}: " + _sim.Commands.Execute(new Dowse(spot) { Player = Player }));
            }
            foreach (var d in _sim.Dowsings.All)
            {
                if (d.Stage != DowseStage.Waiting || d.Id == handled) continue;
                handled = d.Id;
                if (read > 0) GD.Print($"[dowse-demo] grade {d.Grade}, reach {d.Radius}: " + _sim.Commands.Execute(new ReadDowse(d.Id, read) { Player = Player }));
                else if (part > 1 && _ui.Window("dowse") is UI.DowseWindow win) win.DevJump(part, float.TryParse(Arg("--dowse-freeze"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float f) ? f : -1);
                if (!ladder) timer.Stop();
                return;
            }
        };
    }

    /// <summary>The demo's default grade of rods: the best (the reading at its fullest).</summary>
    private const int DowseGrades = Dowsings.MaxGrade;

    /// <summary>
    /// The ladder's workshops, in the hall from (x0, y0) on the floor at <paramref name="floor"/> (dev mode on: they stand at
    /// once): a Forge with an anvil making dowsing rods, its crates of copper and planks, and an alchemist's laboratory
    /// with an attunement circle making attuned rods from them, its crates of resonant crystal and silver; a scholar to
    /// work both (attuned rods want a Scholar).
    /// </summary>
    private void Workshops(int x0, int y0, int floor)
    {
        int z = floor + 1;
        Execute(new PaintRoom("forge", new TilePos(x0, y0, floor), new TilePos(x0 + 6, y0 + 4, floor)));
        Execute(new PaintRoom("alchemy", new TilePos(x0 + 7, y0, floor), new TilePos(x0 + 13, y0 + 4, floor)));
        _sim.Step();
        var anvil = new TilePos(x0 + 3, y0 + 2, z);
        var circle = new TilePos(x0 + 10, y0 + 2, z);
        Execute(new PlacePart("forge.anvil", anvil, false, 1));
        Execute(new PlacePart("alchemy.attunement_circle", circle, false, 1));
        Execute(new SetMachineRecipe(anvil, "dowsing_rods", false));
        Execute(new SetMachineRecipe(circle, "attuned_rods", false));
        // Crates stocked (and an output crate each: the rods made go there, a hauler takes a pair on to the circle).
        void Crate(TilePos cell, string item, int count)
        {
            _sim.Rooms.Place(PartType.InputCrate, cell, false);
            _sim.Items.Drop(cell, Catalog.Item(item), count);
        }
        Crate(new TilePos(x0 + 1, y0, z), "copper_ingot", 12);
        Crate(new TilePos(x0 + 2, y0, z), "planks", 6);
        _sim.Rooms.Place(PartType.OutputCrate, new TilePos(x0 + 5, y0 + 4, z), false);
        Crate(new TilePos(x0 + 8, y0, z), "resonant_crystal", 4);
        Crate(new TilePos(x0 + 9, y0, z), "silver_ingot", 4);
        _sim.Rooms.Place(PartType.OutputCrate, new TilePos(x0 + 12, y0 + 4, z), false);
        _sim.AddColonist(_sim.NameFor(Player, 0xa17e, _sim.ColonistsEver), new TilePos(x0 + 6, y0 + 2, z), education: 2, faction: Player);
        GD.Print($"[dowse-demo] ladder: {Dowsings.RodsItem.Name} at the anvil {anvil}, {Dowsings.AttunedItem.Name} at the circle {circle}; " +
                 $"next: {_sim.Dowsings.NextGrade(_sim, Player)}");
    }

    private void Execute(Command c)
    {
        string r = _sim.Commands.Execute(c with { Player = Player });
        if (r.Length > 0) GD.Print("[dowse-demo] " + r);
    }
}
