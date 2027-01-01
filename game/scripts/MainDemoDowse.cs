using Colony.Core.Commands;
using Colony.Core.Orders;
using Colony.Core.World;
using Godot;

namespace ColonyGame;

public partial class Main
{
    /// <summary>
    /// <c>--demo=dowse</c>: the dowsing rods (docs/design/world.md, Dowsing). A gallery is cut deep in the rock beside one of the
    /// world's caves nobody has seen, a lode of gold set in the rock near it, a dowser put in the gallery and a dowsing asked
    /// for: the reading opens when the dowser holds out the rods. <c>--dowse-read=SCORE</c> reads it at once (the hazes show,
    /// the view cut down to the gallery); <c>--dowse-part=N</c> jumps the reading to its Nth part (1..4) for a screenshot.
    /// </summary>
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

    private void DowseDemo()
    {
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
        // The gallery: seven by five, two high, its floor a little above the cave's, ten cells off it.
        int gx = at.X + 10, gy = at.Y - 2, floor = at.Z;
        if (!w.InBounds(gx + 8, gy + 6, floor + 3)) gx = at.X - 17;
        for (int y = gy; y < gy + 5; y++)
        for (int x = gx; x < gx + 7; x++)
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
        GD.Print($"[dowse-demo] cave {(cave is null ? "none found" : cave.ToString())}, spot {spot}: " + _sim.Commands.Execute(new Dowse(spot) { Player = Player }));
        _world.ViewLevel = floor + 1;
        _rig.Focus(SimSpace.TileCenter(spot), 26f, yaw: 205f, pitch: -48f);
        int.TryParse(Arg("--dowse-read") ?? "", out int read);
        int.TryParse(Arg("--dowse-part") ?? "", out int part);
        // Once the dowser holds out the rods: read them (or jump the reading to a part).
        var timer = new Timer { WaitTime = 0.25, Autostart = true };
        AddChild(timer);
        timer.Timeout += () =>
        {
            foreach (var d in _sim.Dowsings.All)
            {
                if (d.Stage != DowseStage.Waiting) continue;
                if (read > 0) GD.Print("[dowse-demo] " + _sim.Commands.Execute(new ReadDowse(d.Id, read) { Player = Player }));
                else if (part > 1 && _ui.Window("dowse") is UI.DowseWindow win) win.DevJump(part, float.TryParse(Arg("--dowse-freeze"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float f) ? f : -1);
                timer.Stop();
                return;
            }
        };
    }
}
