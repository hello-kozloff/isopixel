using System.Runtime.CompilerServices;
using Isopixel.Modules.FogOfWar;
using Isopixel.World;

namespace Isopixel.Modules.CharacterVisibility;

/// <summary>
/// Line of sight around the player (M7.5, Project Zomboid style): integer rays from the player's half cell to the centre of every
/// cell on the border of the square of half side <see cref="RADIUS"/> on the player's level; every cell a ray enters (within
/// <see cref="RangeCells"/>) is in line of sight. A ray stops at an edge with a sight-blocking wall (solid and not transparent: doors, posts and
/// windows let sight through) and at a solid block cell (which itself is seen); a ray through a cell corner is blocked only when
/// both ways around the corner are. Cells a ray reaches are <see cref="CouldSee"/> (360 degrees); those
/// also within the view cone around the facing (<see cref="ConeDegrees"/>), or within the perception circle (<see cref="PerceptionCells"/>),
/// are <see cref="CanSee"/> and become seen in
/// <see cref="SeenMemory"/>. Recomputes only when the half cell, the level, the 8-way facing, the cone or perception settings or a chunk
/// of the window changes.
/// Pure CPU, deterministic, no allocation after construction.
/// </summary>
public sealed class VisionField : IVisibilityQuery
{
    /// <summary>Largest sight range in cells: the size of the window, fixed at construction.</summary>
    public const int RADIUS = 20;

    /// <summary>Default sight range in cells.</summary>
    public const float RANGE = 12f;
    public const int SIDE = 2 * RADIUS + 1;
    /// <summary>Default full angle of the view cone.</summary>
    public const float CONE_DEGREES = 110f;

    /// <summary>Default radius in cells of the perception circle, seen whatever the facing (behind and at the sides).</summary>
    public const float PERCEPTION = 1.5f;

    public const byte COULD_SEE = 1;
    public const byte CAN_SEE = 2;

    // Sight blockers are cached for the 3x3 chunks around the player's chunk (the window plus margin always fits) and refilled
    // only when the player's chunk or level changes or one of those chunks is edited, loaded or unloaded.
    private const int GRID = 3 * Chunk.SIZE;
    private const byte BLOCK_WEST = 1;
    private const byte BLOCK_NORTH = 2;
    private const byte BLOCK_CELL = 4;
    private const int GRID_CHUNKS = 3;

    private readonly bool[] _wallBlocks;
    private readonly bool[] _cellBlocks;
    private readonly byte[] _bits = new byte[SIDE * SIDE];
    private readonly byte[] _block = new byte[GRID * GRID];
    private readonly Chunk?[] _chunks = new Chunk?[GRID_CHUNKS * GRID_CHUNKS];
    private readonly int[] _versions = new int[GRID_CHUNKS * GRID_CHUNKS];
    private int _gridX = int.MinValue;
    private int _gridY;
    private int _gridLevel;
    private int _halfX = int.MinValue;
    private int _halfY;
    private int _facing = -1;
    private float _coneDegrees = CONE_DEGREES;
    private float _perception = PERCEPTION;
    private float _range = RANGE;
    private float _cosHalfCone = MathF.Cos(CONE_DEGREES * 0.5f * MathF.PI / 180f);

    public VisionField(TileRegistry tiles)
    {
        _wallBlocks = new bool[tiles.Count + 1];
        _cellBlocks = new bool[tiles.Count + 1];
        for (var id = 1; id <= tiles.Count; id++)
        {
            if (!tiles.IsDefined(id))
                continue;
            var def = tiles[(ushort)id];
            _wallBlocks[id] = def is { Shape: TileShape.Wall, Solid: true, Transparent: false };
            _cellBlocks[id] = def is { Shape: TileShape.Floor, Solid: true };
        }
    }

    /// <summary>Full angle of the view cone in degrees (clamped to 0..360); a change recomputes on the next update.</summary>
    public float ConeDegrees
    {
        get => _coneDegrees;
        set
        {
            var v = Math.Clamp(value, 0f, 360f);
            if (v == _coneDegrees)
                return;
            _coneDegrees = v;
            _cosHalfCone = MathF.Cos(v * 0.5f * MathF.PI / 180f);
            _facing = -1;
        }
    }

    /// <summary>How far the player sees in cells (clamped to 1..RADIUS); a change recomputes on the next update.</summary>
    public float RangeCells
    {
        get => _range;
        set
        {
            var v = Math.Clamp(value, 1f, RADIUS);
            if (v == _range)
                return;
            _range = v;
            _facing = -1;
        }
    }

    /// <summary>Radius in cells of the perception circle (clamped to 0..RADIUS); a change recomputes on the next update.</summary>
    public float PerceptionCells
    {
        get => _perception;
        set
        {
            var v = Math.Clamp(value, 0f, RADIUS);
            if (v == _perception)
                return;
            _perception = v;
            _facing = -1;
        }
    }

    /// <summary>Cell at the top-left of the window (the player's cell minus <see cref="RADIUS"/>).</summary>
    public int OriginX { get; private set; }

    public int OriginY { get; private set; }

    public int Level { get; private set; }

    /// <summary>The player's cell.</summary>
    public int CenterX => OriginX + RADIUS;

    public int CenterY => OriginY + RADIUS;

    /// <summary>Recomputations since creation (tests and the overlay check it only runs on events).</summary>
    public long Recomputes { get; private set; }

    /// <summary>False until the first update and after <see cref="Disable"/>: then everything counts as seen.</summary>
    public bool Enabled { get; private set; }

    public void Disable()
    {
        Enabled = false;
        _halfX = int.MinValue;
        _gridX = int.MinValue;
    }

    /// <summary>
    /// Recomputes for a player at world position (<paramref name="x"/>, <paramref name="y"/>) on <paramref name="level"/> facing
    /// <paramref name="facing"/> (a Isopixel.Sim.Facing8 index along world (<paramref name="forwardX"/>, <paramref name="forwardY"/>)) when
    /// anything it depends on changed. Marks the visible cells in <paramref name="seen"/>. Returns true when it recomputed.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public bool Update(WorldMap world, float x, float y, int level, int facing, int forwardX, int forwardY, SeenMemory? seen)
    {
        var halfX = (int)MathF.Floor(x * 2f);
        var halfY = (int)MathF.Floor(y * 2f);
        var gridX = ((halfX >> 1) >> Chunk.SHIFT) - 1 << Chunk.SHIFT;
        var gridY = ((halfY >> 1) >> Chunk.SHIFT) - 1 << Chunk.SHIFT;
        var gridStale = gridX != _gridX || gridY != _gridY || level != _gridLevel || ChunksChanged(world);
        if (Enabled && halfX == _halfX && halfY == _halfY && level == Level && facing == _facing && !gridStale)
            return false;

        Enabled = true;
        (_halfX, _halfY, _facing, Level) = (halfX, halfY, facing, level);
        OriginX = (halfX >> 1) - RADIUS;
        OriginY = (halfY >> 1) - RADIUS;
        Recomputes++;
        if (gridStale)
        {
            (_gridX, _gridY, _gridLevel) = (gridX, gridY, level);
            FillBlocks(world, level);
        }

        Cast(x, y, forwardX, forwardY);
        if (seen is not null)
        {
            for (var gy = 0; gy < SIDE; gy++)
            {
                for (var gx = 0; gx < SIDE; gx++)
                {
                    if ((_bits[gy * SIDE + gx] & CAN_SEE) != 0)
                        seen.Mark(OriginX + gx, OriginY + gy, level);
                }
            }
        }

        return true;
    }

    /// <summary>Whether the cell is in sight now (line of sight and cone or perception circle). True everywhere when disabled.</summary>
    public bool CanSee(int x, int y) => !Enabled || (Bits(x, y) & CAN_SEE) != 0;

    /// <summary>Whether a line of sight reaches the cell, whatever the facing.</summary>
    public bool CouldSee(int x, int y) => !Enabled || (Bits(x, y) & COULD_SEE) != 0;

    private byte Bits(int x, int y)
    {
        var gx = x - OriginX;
        var gy = y - OriginY;
        return (uint)gx < SIDE && (uint)gy < SIDE ? _bits[gy * SIDE + gx] : (byte)0;
    }

    /// <summary>
    /// Whether any of the 3x3 chunk slots of the grid holds another chunk than when the blockers were filled (loaded, unloaded or
    /// replaced) or was edited since. Empty slots count too: a chunk that streams in later must be noticed.
    /// </summary>
    private bool ChunksChanged(WorldMap world)
    {
        var cx0 = _gridX >> Chunk.SHIFT;
        var cy0 = _gridY >> Chunk.SHIFT;
        for (var i = 0; i < GRID_CHUNKS * GRID_CHUNKS; i++)
        {
            world.TryGetChunk(new ChunkCoord(cx0 + i % GRID_CHUNKS, cy0 + i / GRID_CHUNKS), out var chunk);
            if (!ReferenceEquals(chunk, _chunks[i]) || (chunk is not null && chunk.Version != _versions[i]))
                return true;
        }

        return false;
    }

    /// <summary>Sight blockers of the 3x3 chunks around the player's chunk, read straight from the chunks.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void FillBlocks(WorldMap world, int level)
    {
        Array.Clear(_block);
        var cx0 = _gridX >> Chunk.SHIFT;
        var cy0 = _gridY >> Chunk.SHIFT;
        for (var i = 0; i < GRID_CHUNKS * GRID_CHUNKS; i++)
        {
            world.TryGetChunk(new ChunkCoord(cx0 + i % GRID_CHUNKS, cy0 + i / GRID_CHUNKS), out var chunk);
            _chunks[i] = chunk;
            _versions[i] = chunk?.Version ?? 0;
            if (chunk is null)
                continue;
            var baseX = (i % GRID_CHUNKS) * Chunk.SIZE;
            var baseY = (i / GRID_CHUNKS) * Chunk.SIZE;
            for (var ly = 0; ly < Chunk.SIZE; ly++)
            {
                for (var lx = 0; lx < Chunk.SIZE; lx++)
                {
                    var block = (byte)0;
                    if (_wallBlocks[chunk.GetWall(WallEdge.West, lx, ly, level)])
                        block |= BLOCK_WEST;
                    if (_wallBlocks[chunk.GetWall(WallEdge.North, lx, ly, level)])
                        block |= BLOCK_NORTH;
                    if (_cellBlocks[chunk.Get(lx, ly, level)])
                        block |= BLOCK_CELL;
                    _block[(baseY + ly) * GRID + baseX + lx] = block;
                }
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Cast(float x, float y, int forwardX, int forwardY)
    {
        Array.Clear(_bits);
        // Quarter-cell units: the ray starts at the centre of the player's half cell, which never lies on a cell boundary.
        var ox = 2 * _halfX + 1;
        var oy = 2 * _halfY + 1;
        var px = _halfX >> 1;
        var py = _halfY >> 1;
        _bits[RADIUS * SIDE + RADIUS] = COULD_SEE;
        for (var i = -RADIUS; i < RADIUS; i++)
        {
            // The border of the square, each cell once: top, right, bottom, left.
            Ray(ox, oy, px, py, px + i, py - RADIUS);
            Ray(ox, oy, px, py, px + RADIUS, py + i);
            Ray(ox, oy, px, py, px - i, py + RADIUS);
            Ray(ox, oy, px, py, px - RADIUS, py - i);
        }

        var fl = MathF.Sqrt(forwardX * forwardX + forwardY * forwardY);
        var fx = fl > 0f ? forwardX / fl : 0f;
        var fy = fl > 0f ? forwardY / fl : 0f;
        var cos2 = _cosHalfCone * _cosHalfCone;
        var wide = _coneDegrees >= 360f;
        // Past 180 degrees the cone takes in cells behind: a cell is in when its angle to the facing is within half the cone.
        var reflex = _coneDegrees > 180f;
        for (var gy = 0; gy < SIDE; gy++)
        {
            for (var gx = 0; gx < SIDE; gx++)
            {
                var index = gy * SIDE + gx;
                if (_bits[index] == 0)
                    continue;
                var vx = OriginX + gx + 0.5f - x;
                var vy = OriginY + gy + 0.5f - y;
                var length2 = vx * vx + vy * vy;
                var dot = vx * fx + vy * fy;
                var inCone = reflex ? dot >= 0f || dot * dot <= cos2 * length2 : dot >= 0f && dot * dot >= cos2 * length2;
                if (length2 <= _perception * _perception || fl == 0f || wide || inCone)
                    _bits[index] |= CAN_SEE;
            }
        }
    }

    /// <summary>
    /// Walks the grid from (ox, oy) in quarter cells toward the centre of cell (tx, ty), marking every cell it enters within the
    /// radius, until a blocker stops it or it leaves the radius.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Ray(int ox, int oy, int cx, int cy, int tx, int ty)
    {
        var dx = 4 * tx + 2 - ox;
        var dy = 4 * ty + 2 - oy;
        var sx = Math.Sign(dx);
        var sy = Math.Sign(dy);
        long adx = Math.Abs(dx);
        long ady = Math.Abs(dy);
        // Distance (quarter units) along each axis to the next cell boundary.
        long distX = sx > 0 ? 4 * (cx + 1) - ox : ox - 4 * cx;
        long distY = sy > 0 ? 4 * (cy + 1) - oy : oy - 4 * cy;
        var centerX = cx;
        var centerY = cy;
        while (cx != tx || cy != ty)
        {
            // Compare distX / adx with distY / ady without dividing (an axis that does not move never comes first).
            var crossX = sx == 0 ? long.MaxValue : distX * ady;
            var crossY = sy == 0 ? long.MaxValue : distY * adx;
            if (sx != 0 && sy != 0 && crossX == crossY)
            {
                var viaX = !EdgeBlocks(cx, cy, sx, 0) && !CellBlocks(cx + sx, cy) && !EdgeBlocks(cx + sx, cy, 0, sy);
                var viaY = !EdgeBlocks(cx, cy, 0, sy) && !CellBlocks(cx, cy + sy) && !EdgeBlocks(cx, cy + sy, sx, 0);
                if (!viaX && !viaY)
                    return;
                cx += sx;
                cy += sy;
                distX += 4;
                distY += 4;
            }
            else if (crossX < crossY)
            {
                if (EdgeBlocks(cx, cy, sx, 0))
                    return;
                cx += sx;
                distX += 4;
            }
            else
            {
                if (EdgeBlocks(cx, cy, 0, sy))
                    return;
                cy += sy;
                distY += 4;
            }

            var ex = cx - centerX;
            var ey = cy - centerY;
            if (ex * ex + ey * ey > _range * _range)
                return;
            _bits[(ey + RADIUS) * SIDE + ex + RADIUS] = COULD_SEE;
            if (CellBlocks(cx, cy))
                return;
        }
    }

    /// <summary>Whether the edge between cell (x, y) and its neighbour (x+dx, y+dy) blocks sight.</summary>
    private bool EdgeBlocks(int x, int y, int dx, int dy)
    {
        if (dx != 0)
            return (Block(dx > 0 ? x + 1 : x, y) & BLOCK_WEST) != 0;
        return (Block(x, dy > 0 ? y + 1 : y) & BLOCK_NORTH) != 0;
    }

    private bool CellBlocks(int x, int y) => (Block(x, y) & BLOCK_CELL) != 0;

    private byte Block(int x, int y)
    {
        var gx = x - _gridX;
        var gy = y - _gridY;
        return (uint)gx < GRID && (uint)gy < GRID ? _block[gy * GRID + gx] : (byte)0;
    }
}
