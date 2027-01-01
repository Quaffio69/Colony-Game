using System.Linq;
using Colony.Core.Commands;
using Colony.Core.Orders;
using Colony.Core.World;
using Godot;

namespace ColonyGame;

public partial class Main
{
    /// <summary>
    /// <c>--demo=works</c>: the newer building pieces side by side by the colony (dev mode builds them at once): a trench with a
    /// wide iron drawbridge down across it and a banded one drawn up, a stone wall with a great stone gate (shut) and a banded double door, a lone stair against a block (it faces
    /// the block), and a coal boiler beside a pump whose pipe runs off along the ground.
    /// </summary>
    private void WorksDemo()
    {
        var c = _sim.Colonists[0].Position;
        int x0 = c.X + 4, y0 = c.Y - 6;
        var w = _sim.World;
        int g = w.GroundLevel(x0, y0), s = g + 1;
        // A flat field of grass, cleared of trees, with a trench four wide and four deep across it.
        for (int y = y0 - 1; y <= y0 + 12; y++)
        for (int x = x0 - 1; x <= x0 + 19; x++)
        {
            for (int z = s; z <= g + 14 && z < w.Height; z++) w.Set(x, y, z, TileType.Air);
            for (int z = g - 5; z < g; z++) w.Set(x, y, z, TileType.Stone);
            w.Set(x, y, g, TileType.Grass);
            for (int z = s; z <= g + 14; z++) _sim.Flora.Remove(new TilePos(x, y, z), out _);
            if (x - x0 is >= 7 and <= 10)
                for (int z = g - 3; z <= g; z++) w.Set(x, y, z, TileType.Air);
        }
        // The woods round the field felled too, so nothing stands between the camera and the pieces.
        for (int y = y0 - 14; y <= y0 + 20; y++)
        for (int x = x0 - 14; x <= x0 + 26; x++)
        for (int z = g - 12; z <= g + 24 && z < w.Height; z++)
            if (w.InBounds(new TilePos(x, y, z))) _sim.Flora.Remove(new TilePos(x, y, z), out _);
        _sim.Commands.Execute(new SetDevMode(true, true));
        var down = new TilePos(x0 + 6, y0 + 3, s);
        var up = new TilePos(x0 + 6, y0 + 8, s);
        GD.Print("[works-demo] " + _sim.Commands.Execute(new PlaceDrawbridge(down, 0, 3, DoorMaterials.Iron)));
        GD.Print("[works-demo] " + _sim.Commands.Execute(new PlaceDrawbridge(up, 0, 2, DoorMaterials.Banded)));
        // A stone wall four high across the far field with a great stone gate in it (shut) and a banded double door (open).
        var gate = new TilePos(x0 + 12, y0 + 5, s);
        GD.Print("[works-demo] " + _sim.Commands.Execute(new PlaceGate(gate, EdgeInfo.North, 3, 3, DoorMaterials.Stone)));
        GD.Print("[works-demo] " + _sim.Commands.Execute(new PlaceGate(new TilePos(x0 + 16, y0 + 5, s), EdgeInfo.North, 2, 2, DoorMaterials.Banded)));
        for (int x = x0 + 11; x <= x0 + 19; x++)
        for (int z = s; z < s + 4; z++)
            if (_sim.Gates.At(new TilePos(x, y0 + 5, z), EdgeInfo.North) is null) w.SetEdge(new TilePos(x, y0 + 5, z), EdgeInfo.North, EdgeInfo.Make(EdgeKind.Wall, 3));
        // A lone stair against a block: it rises toward the block.
        w.Set(x0 + 1, y0 + 1, s, TileType.Stone);
        w.Set(x0 + 2, y0 + 1, s, TileType.UpStair);
        // A coal boiler, and a pump whose water runs off along a pipe.
        _sim.Commands.Execute(new PlaceStructure(StructureKind.Boiler, new TilePos(x0 + 1, y0 + 5, s), 0));
        // A pump stack three levels high: a spring in a pit ahead of it, lifted straight up onto a ledge behind its top.
        w.Set(x0 + 2, y0 + 9, s - 1, TileType.Air);
        _sim.Water.AddSpring(new TilePos(x0 + 2, y0 + 9, s - 1));
        for (int z = s; z < s + 2; z++) w.Set(x0, y0 + 9, z, TileType.Stone);
        GD.Print("[works-demo] " + _sim.Commands.Execute(new PlacePump(new TilePos(x0 + 1, y0 + 9, s), 0, 3)));
        // --works-chain: a pipe from its outlet along the ledge to a second stack, two bodies on a pillar, its intake elbow
        // dipped into the pipe's end: it lifts what the pipe brings two levels higher.
        if (Arg("--works-chain") != null)
        {
            for (int y = y0 + 10; y <= y0 + 11; y++) for (int z = s; z < s + 2; z++) w.Set(x0, y, z, TileType.Stone);
            for (int z = s; z < s + 3; z++) w.Set(x0, y0 + 12, z, TileType.Stone);
            for (int y = y0 + 9; y <= y0 + 11; y++) _sim.Waterworks.AddPipe(new TilePos(x0, y, s + 2));
            _sim.Waterworks.AddPump(new TilePos(x0, y0 + 12, s + 3), 3, stack: true);
            _sim.Waterworks.AddPump(new TilePos(x0, y0 + 12, s + 4), 3, stack: true);
        }
        // --works-pour: a spring in a pit, a one-body stack lifting it into a pipe laid as a run (PlacePipeRun) whose end juts
        // out over a pit two levels deep: the level under the pipe fills to the top, none on the pipe's own level.
        if (Arg("--works-pour") != null)
        {
            w.Set(x0 + 13, y0 + 1, s - 1, TileType.Air);
            _sim.Water.AddSpring(new TilePos(x0 + 13, y0 + 1, s - 1), head: 0);
            for (int x = x0 + 17; x <= x0 + 19; x++) for (int y = y0; y <= y0 + 2; y++) for (int z = s - 2; z <= s - 1; z++) w.Set(x, y, z, TileType.Air);
            GD.Print("[works-pour] " + _sim.Commands.Execute(new PlacePump(new TilePos(x0 + 14, y0 + 1, s), 2, 1)));
            GD.Print("[works-pour] " + _sim.Commands.Execute(new PlacePipeRun(new TilePos(x0 + 15, y0 + 1, s), new TilePos(x0 + 18, y0 + 1, s))));
            for (int i = 0; i < 3; i++) _sim.Step(); // (dev mode: built at once)
            var fire = new TilePos(x0 + 14, y0 + 3, s);
            _sim.Waterworks.AddBoiler(fire, 0, magma: true); // (power without stoking, for the demo)
            int steps = int.TryParse(Arg("--pour-ticks"), out int pt) ? pt : 9000;
            for (int i = 0; i < steps; i++) _sim.Step();
            var spot = new TilePos(x0 + 18, y0 + 1, s);
            GD.Print($"[works-pour] pipe end {_sim.Waterworks.IsPipe(spot)}, levels at the spout: {s - 2}={_sim.Water.Level(spot.Offset(0, 0, -2))}/7 {s - 1}={_sim.Water.Level(spot.Offset(0, 0, -1))}/7 {s}={_sim.Water.Level(spot)}/7 (pipe's level)");
        }
        // --works-feed: a spring lifted by a one-body stack into a run of pipe on the ground; at its far end a two-body stack
        // facing the pipe draws from it (the pipe ahead on its own level), and a one-body stack stands on a branch's end.
        if (Arg("--works-feed") != null)
        {
            w.Set(x0 + 13, y0 + 1, s - 1, TileType.Air);
            _sim.Water.AddSpring(new TilePos(x0 + 13, y0 + 1, s - 1), head: 0);
            GD.Print("[works-feed] " + _sim.Commands.Execute(new PlacePump(new TilePos(x0 + 14, y0 + 1, s), 2, 1)));
            GD.Print("[works-feed] " + _sim.Commands.Execute(new PlacePipeRun(new TilePos(x0 + 15, y0 + 1, s), new TilePos(x0 + 18, y0 + 1, s))));
            GD.Print("[works-feed] " + _sim.Commands.Execute(new PlacePump(new TilePos(x0 + 19, y0 + 1, s), 2, 2)));
            GD.Print("[works-feed] " + _sim.Commands.Execute(new PlacePipeRun(new TilePos(x0 + 16, y0 + 2, s), new TilePos(x0 + 16, y0 + 3, s))));
            GD.Print("[works-feed] " + _sim.Commands.Execute(new PlacePump(new TilePos(x0 + 16, y0 + 3, s + 1), 1, 1)));
            for (int i = 0; i < 3; i++) _sim.Step();
            _sim.Waterworks.AddBoiler(new TilePos(x0 + 14, y0 + 3, s), 0, magma: true);
            for (int i = 0; i < 600; i++) _sim.Step();
            foreach (var h in _sim.Waterworks.Heads())
                GD.Print($"[works-feed] stack at {h.Cell} x{h.Bodies}: feed {_sim.Waterworks.FeedOf(h)?.ToString() ?? "water"}, feeds {_sim.Waterworks.Feeds(h)?.Cell.ToString() ?? "-"}, pumped {h.Pumped}");
        }
        _sim.Items.Drop(new TilePos(x0 + 3, y0 + 6, s), Colony.Core.Industry.Catalog.Item("charcoal"), 12);
        // A sliding drawbridge (drawn back into its bank: only its housing shows), a console of gears, and two net traps
        // beyond the wall, a hare beside one to be caught.
        var slide = new TilePos(x0 + 6, y0 + 11, s);
        GD.Print("[works-demo] " + _sim.Commands.Execute(new PlaceDrawbridge(slide, 0, 1, DoorMaterials.Wood, true)));
        var console = new TilePos(x0 + 3, y0 + 2, s);
        if (Arg("--operator") != null) GD.Print($"[works-demo] hall of {_sim.Rooms.Paint(Colony.Core.Industry.Catalog.Hall, new TilePos(x0 + 2, y0 + 11, s), new TilePos(x0 + 4, y0 + 12, s))} cells");
        GD.Print("[works-demo] " + _sim.Commands.Execute(new PlaceStructure(StructureKind.Console, console, 0)));
        var trapA = new TilePos(x0 + 13, y0 + 9, s);
        var trapB = new TilePos(x0 + 16, y0 + 9, s);
        _sim.Commands.Execute(new PlaceStructure(StructureKind.Trap, trapA, 0));
        _sim.Commands.Execute(new PlaceStructure(StructureKind.Trap, trapB, 0));
        _sim.Items.Drop(new TilePos(x0 + 3, y0 + 3, s), Colony.Core.Industry.Catalog.Item("wooden_gears"), 12);
        _sim.Items.Drop(new TilePos(x0 + 4, y0 + 3, s), Colony.Core.Industry.Catalog.Item("rope"), 6);
        _sim.Items.Drop(new TilePos(x0 + 5, y0 + 3, s), Colony.Core.Industry.Catalog.Item("meat"), 4);
        // Once built (dev mode: the next tick), the second bridge is drawn up.
        GetTree().CreateTimer(0.5).Timeout += () =>
        {
            GD.Print("[works-demo] " + _sim.Commands.Execute(new SetDrawbridge(up, true)));
            GD.Print("[works-demo] " + _sim.Commands.Execute(new SetGate(gate, true)));
            GD.Print("[works-demo] " + _sim.Commands.Execute(new LabelMachine(LinkKind.Gate, gate, -1, "Great gate")));
            GD.Print("[works-demo] " + _sim.Commands.Execute(new SetDrawbridge(slide, true)));
            _sim.Wildlife.Spawn(_sim, Colony.Core.Nature.Animals.ById("hare"), trapA.Offset(1, 0, 0));
            // --operator: a hall of folk by the field, one posted at the console.
            if (Arg("--operator") != null && _sim.Rooms.RoomAt(new TilePos(x0 + 2, y0 + 11, s)) is { } hall)
            {
                _sim.Factions[0].Folk.DevFill(_sim, hall, 12);
                GD.Print("[works-demo] " + _sim.Commands.Execute(new SetOperator(console, true)));
            }
        };
        GetTree().CreateTimer(1.5).Timeout += () =>
        {
            // --inspect selects the console (=trap: the trap with the hare) in Inspect.
            if (Arg("--inspect") is { } which)
            {
                Selection.Select(Selection.PickFor((which == "trap" ? trapA : console).Offset(0, 0, -1), 0)); // as a click on it picks it
                _ui.OpenWindow("inspect");
            }
            GD.Print($"[works-demo] traps:{string.Join(", ", _sim.Machinery.Traps.Select(t => $"{t.Stage} caught {t.Caught}"))}; console reaches {(_sim.Machinery.Consoles.FirstOrDefault() is { } con ? Machinery.Within(_sim, con, true).Count : 0)}");
        };
        // The trench's near end engraved by one order, walls and floor laid out as a whole (Engravings.Plan), cut by engravers of
        // --engrave-skill (Artistry, default 12: a journeyman's third grade; 16 a master's, gilded; =mixed every hand).
        if (int.TryParse(Arg("--engrave-seed"), out int eseed)) for (int i = 0; i < eseed; i++) _sim.Step(); // another tick: another scheme
        var ea = new TilePos(x0 + 6, y0 - 1, g - 4);
        var eb = new TilePos(x0 + 11, y0 + 7, g - 1);
        GD.Print("[works-demo] " + _sim.Commands.Execute(new DesignateBox(ea, eb, Colony.Core.Orders.DesignationKind.Engrave)));
        string es = Arg("--engrave-skill") ?? "12";
        for (int z = ea.Z; z <= eb.Z; z++)
        for (int y = ea.Y; y <= eb.Y; y++)
        for (int x = ea.X; x <= eb.X; x++)
            _sim.CompleteDesignation(new TilePos(x, y, z), skill: es == "mixed" ? 4 * ((x + y + z) % 5) + 1 : int.TryParse(es, out int sk) ? sk : 12);
        GD.Print($"[works-demo] engraved {_sim.Engravings.Count}, quality {(_sim.Engravings.Count > 0 && _sim.Engravings.TryGet(_sim.Engravings.Cells[0], out var e0) ? e0.Quality : -1)}, look {RaceLooks.OfFaction(_sim, 0)}");
        // --works-look=gate frames the gates, =bridge the drawbridges, =engrave the engraved trench, close up.
        var look = Arg("--works-look");
        if (look == "engrave") { _world.ViewLevel = g - 1; _rig.Focus(SimSpace.TileCenter(new TilePos(x0 + 8, y0 + 3, g - 1)), float.TryParse(Arg("--engrave-dist"), out float ed) ? ed : 7f, yaw: float.TryParse(Arg("--engrave-yaw"), out float ey) ? ey : 90f, pitch: float.TryParse(Arg("--engrave-pitch"), out float ep) ? ep : -42f); } // cut at the grass: the hills round the field don't hide the trench
        else
        if (look == "gate") _rig.Focus(SimSpace.TileCenter(new TilePos(x0 + 15, y0 + 5, s + 1)), 8f, yaw: 215f, pitch: -32f);
        else if (look == "machines") _rig.Focus(SimSpace.TileCenter(new TilePos(x0 + 13, y0 + 9, s)), 2.5f, yaw: 30f, pitch: -35f);
        else if (look == "console") _rig.Focus(SimSpace.TileCenter(new TilePos(x0 + 3, y0 + 2, s)), 4f, yaw: 215f, pitch: -35f);
        else if (look == "slide") _rig.Focus(SimSpace.TileCenter(new TilePos(x0 + 6, y0 + 11, s)), 3f, yaw: 30f, pitch: -40f);
        else if (look == "chain") { _world.ViewLevel = s + 5; _rig.Focus(SimSpace.TileCenter(new TilePos(x0, y0 + 11, s + 3)), 5.5f, yaw: 235f, pitch: -30f); }
        else if (look == "feed") { _world.ViewLevel = s + 2; _rig.Focus(SimSpace.TileCenter(new TilePos(x0 + 17, y0 + 1, s)), 4.5f, yaw: 160f, pitch: -48f); }
        else if (look == "pour") { _world.ViewLevel = s; _rig.Focus(SimSpace.TileCenter(new TilePos(x0 + 17, y0 + 1, s - 1)), 4.5f, yaw: 200f, pitch: -38f); }
        else if (look == "pump") _rig.Focus(SimSpace.TileCenter(new TilePos(x0 + 1, y0 + 9, s + 1)), 4f, yaw: 200f, pitch: -30f);
        else if (look == "bridge") _rig.Focus(SimSpace.TileCenter(new TilePos(x0 + 8, y0 + 6, s)), 9f, yaw: 215f, pitch: -38f);
        else _rig.Focus(SimSpace.TileCenter(new TilePos(x0 + 9, y0 + 5, s)), 15f, yaw: 215f, pitch: -42f);
    }
}
