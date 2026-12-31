using Colony.Core.Commands;
using Colony.Core.Orders;
using Colony.Core.World;
using Godot;

namespace ColonyGame;

public partial class Main
{
    /// <summary>
    /// <c>--demo=works</c>: the newer building pieces side by side by the colony (dev mode builds them at once): a trench with a
    /// drawbridge down across it and another drawn up, a wall with a three-door gate, a lone stair against a block (it faces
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
        _sim.Commands.Execute(new SetDevMode(true, true));
        var down = new TilePos(x0 + 6, y0 + 3, s);
        var up = new TilePos(x0 + 6, y0 + 8, s);
        GD.Print("[works-demo] " + _sim.Commands.Execute(new PlaceStructure(StructureKind.Drawbridge, down, 0)));
        GD.Print("[works-demo] " + _sim.Commands.Execute(new PlaceStructure(StructureKind.Drawbridge, up, 0)));
        // A wall across the far field with a gate of three doors in it.
        for (int i = -3; i <= 5; i++)
        {
            var piece = i is >= 0 and <= 2 ? StructureKind.Door : StructureKind.EdgeWall;
            _sim.Commands.Execute(new PlaceEdge(piece, new TilePos(x0 + 14 + i, y0 + 5, s), EdgeInfo.North, 3));
        }
        // A lone stair against a block: it rises toward the block.
        w.Set(x0 + 1, y0 + 1, s, TileType.Stone);
        w.Set(x0 + 2, y0 + 1, s, TileType.UpStair);
        // A coal boiler, and a pump whose water runs off along a pipe.
        _sim.Commands.Execute(new PlaceStructure(StructureKind.Boiler, new TilePos(x0 + 1, y0 + 5, s), 0));
        _sim.Commands.Execute(new PlaceStructure(StructureKind.Pump, new TilePos(x0 + 1, y0 + 9, s), 0));
        for (int x = x0 + 2; x <= x0 + 5; x++) _sim.Commands.Execute(new PlaceStructure(StructureKind.Pipe, new TilePos(x, y0 + 10, s), 0));
        _sim.Items.Drop(new TilePos(x0 + 3, y0 + 6, s), Colony.Core.Industry.Catalog.Item("charcoal"), 12);
        // Once built (dev mode: the next tick), the second bridge is drawn up.
        GetTree().CreateTimer(0.5).Timeout += () => GD.Print("[works-demo] " + _sim.Commands.Execute(new SetDrawbridge(up, true)));
        _rig.Focus(SimSpace.TileCenter(new TilePos(x0 + 9, y0 + 5, s)), 15f, yaw: 215f, pitch: -42f);
    }
}
