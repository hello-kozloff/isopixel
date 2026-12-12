namespace Isopixel.World;

/// <summary>
/// Turns the point lights around a chunk into a per-cell colour. Light spreads by flood fill from the source across
/// open edges (solid walls stop it, doorways let it through) up to the source's radius and falls off with the square
/// of the distance. Owns scratch buffers: one instance per thread. <see cref="Sample"/> is the cheap unoccluded version for entities.
/// </summary>
public sealed class LightField(TileRegistry tiles)
{
    public const int MAX_RADIUS = 12;

    private const int SIDE = 2 * MAX_RADIUS + 1;

    private readonly int[] _seen = new int[SIDE * SIDE];
    private readonly int[] _queue = new int[SIDE * SIDE];
    private int _generation;

    /// <summary>
    /// Fingerprint of the lights that can reach a chunk (its own and its 8 neighbours'); changes when any of them is
    /// added, removed or loaded. <paramref name="any"/> is false when no light is near at all.
    /// </summary>
    public static int Stamp(WorldMap world, ChunkCoord coord, out bool any)
    {
        var stamp = 17;
        any = false;
        for (var dy = -1; dy <= 1; dy++)
        {
            for (var dx = -1; dx <= 1; dx++)
            {
                var v = 0;
                if (world.TryGetChunk(new ChunkCoord(coord.X + dx, coord.Y + dy), out var n) && n.Lights is { Count: > 0 })
                {
                    v = n.LightVersion + 1;
                    any = true;
                }

                stamp = unchecked(stamp * 31 + v);
            }
        }

        return stamp;
    }

    /// <summary>
    /// Fills <paramref name="lamp"/> (length <see cref="Chunk.VOLUME"/>, chunk cell indices) with packed light:
    /// R in bits 8..15, G in 16..23, B in 24..31. Returns false when nothing reached the chunk.
    /// </summary>
    public bool Compute(WorldMap world, Chunk chunk, uint[] lamp)
    {
        Array.Clear(lamp);
        var any = false;
        for (var dy = -1; dy <= 1; dy++)
        {
            for (var dx = -1; dx <= 1; dx++)
            {
                if (!world.TryGetChunk(new ChunkCoord(chunk.Coord.X + dx, chunk.Coord.Y + dy), out var n) || n.Lights is null)
                    continue;
                foreach (var light in n.Lights)
                    any |= Flood(world, chunk, light, lamp);
            }
        }

        return any;
    }

    /// <summary>Light at a point from nearby sources ignoring walls (levels must match), plus whether the sky is open above it.</summary>
    public static void Sample(WorldMap world, float x, float y, int level, out float sky, out float r, out float g, out float b)
    {
        var tileX = (int)MathF.Floor(x);
        var tileY = (int)MathF.Floor(y);
        sky = world.HasCeiling(tileX, tileY, level) ? 0f : 1f;
        r = g = b = 0f;
        var home = ChunkCoord.OfTile(tileX, tileY);
        for (var dy = -1; dy <= 1; dy++)
        {
            for (var dx = -1; dx <= 1; dx++)
            {
                if (!world.TryGetChunk(new ChunkCoord(home.X + dx, home.Y + dy), out var n) || n.Lights is null)
                    continue;
                foreach (var light in n.Lights)
                {
                    if (light.Level != level)
                        continue;
                    var radius = Math.Min(light.Radius, MAX_RADIUS);
                    var ddx = x - (light.X + 0.5f);
                    var ddy = y - (light.Y + 0.5f);
                    var d = MathF.Sqrt(ddx * ddx + ddy * ddy);
                    if (d >= radius)
                        continue;
                    var t = 1f - d / radius;
                    t *= t / 255f;
                    r += light.R * t;
                    g += light.G * t;
                    b += light.B * t;
                }
            }
        }
    }

    private bool Flood(WorldMap world, Chunk chunk, in LightSource light, uint[] lamp)
    {
        var radius = Math.Min(light.Radius, MAX_RADIUS);
        var x0 = chunk.Coord.X * Chunk.SIZE;
        var y0 = chunk.Coord.Y * Chunk.SIZE;
        if (radius <= 0 || (uint)light.Level >= Chunk.LEVELS
            || light.X + radius < x0 || light.X - radius > x0 + Chunk.SIZE - 1
            || light.Y + radius < y0 || light.Y - radius > y0 + Chunk.SIZE - 1)
            return false;

        var level = light.Level;
        _generation++;
        var head = 0;
        var tail = 0;
        var start = MAX_RADIUS * SIDE + MAX_RADIUS;
        _seen[start] = _generation;
        _queue[tail++] = start;
        var wrote = false;
        while (head < tail)
        {
            var cell = _queue[head++];
            var ox = cell % SIDE - MAX_RADIUS;
            var oy = cell / SIDE - MAX_RADIUS;
            var d = MathF.Sqrt(ox * ox + oy * oy);
            if (d >= radius)
                continue;

            var x = light.X + ox;
            var y = light.Y + oy;
            var lx = x - x0;
            var ly = y - y0;
            if ((uint)lx < Chunk.SIZE && (uint)ly < Chunk.SIZE)
            {
                var t = 1f - d / radius;
                Add(ref lamp[Chunk.Index(lx, ly, level)], light, t * t);
                wrote = true;
            }

            if (ox != 0 || oy != 0)
            {
                var id = world.GetTile(x, y, level);
                if (id != TileRegistry.EMPTY && tiles[id].Solid)
                    continue; // a block is lit on its face but light does not pass through it
            }

            TryEnter(world, level, x, y, ox + 1, oy, WallEdge.West, x + 1, y);
            TryEnter(world, level, x, y, ox - 1, oy, WallEdge.West, x, y);
            TryEnter(world, level, x, y, ox, oy + 1, WallEdge.North, x, y + 1);
            TryEnter(world, level, x, y, ox, oy - 1, WallEdge.North, x, y);
        }

        return wrote;

        void TryEnter(WorldMap w, int lvl, int cx, int cy, int nox, int noy, WallEdge edge, int wallX, int wallY)
        {
            _ = cx;
            _ = cy;
            if ((uint)(nox + MAX_RADIUS) >= SIDE || (uint)(noy + MAX_RADIUS) >= SIDE)
                return;
            var index = (noy + MAX_RADIUS) * SIDE + nox + MAX_RADIUS;
            if (_seen[index] == _generation)
                return;
            var wall = w.GetWall(wallX, wallY, lvl, edge);
            if (wall != TileRegistry.EMPTY && tiles[wall].Solid)
                return;
            _seen[index] = _generation;
            _queue[tail++] = index;
        }
    }

    private static void Add(ref uint cell, in LightSource light, float strength)
    {
        var r = Math.Min(255u, (cell >> 8 & 255u) + (uint)(light.R * strength));
        var g = Math.Min(255u, (cell >> 16 & 255u) + (uint)(light.G * strength));
        var b = Math.Min(255u, (cell >> 24 & 255u) + (uint)(light.B * strength));
        cell = r << 8 | g << 16 | b << 24;
    }
}
