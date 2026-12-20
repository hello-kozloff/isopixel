using System.Runtime.CompilerServices;
using Isopixel.World;

namespace Isopixel.Modules.BuildingInteriors;

/// <summary>
/// A building found by <see cref="StructureMap"/>: inclusive cell bounds, the highest level holding a tile, its column count, and its seed
/// (the first of its cells the row-major scan reaches, world cells), which <see cref="ViewCut"/> follows it by across relabels.
/// </summary>
public readonly record struct Building(int MinX, int MinY, int MaxX, int MaxY, int Top, int Cells, int SeedX = 0, int SeedY = 0);

/// <summary>
/// Buildings and rooms in a window of 5x5 chunks (160x160 cells) around the player, the data the cutaway, the level cut and
/// the collapse rules work on (M7.5). A building is a 4-connected set of columns that hold a tile above level 0 (a roof or
/// an upper floor) or stand in a space closed off by walls on the player's level: a house without a roof is cut like one with it
/// (see <see cref="RoofEnclosures"/>). Houses that touch merge into one. Rooms are the building cells of the player's level that have
/// something (or such a missing roof) above them, split by every wall edge (doors and posts too). Walls on the south and east sides of a house lie on
/// cells outside it, so ownership of an edge looks at both cells it separates (see <see cref="EdgeOwner"/>).
/// Everything is allocated up front; <see cref="Update"/> relabels only when the window, the level or a chunk changes.
/// Pure CPU, deterministic.
/// </summary>
public sealed class StructureMap
{
    public const int CHUNKS = 5;
    public const int SIDE = CHUNKS * Chunk.SIZE;
    public const int MAX_BUILDINGS = 255;
    public const int MAX_ROOMS = 4095;

    /// <summary>Frames between relabels caused only by chunk edits (window and level changes relabel at once).</summary>
    public const int EDIT_INTERVAL = 4;

    private readonly byte[] _building = new byte[SIDE * SIDE];
    private readonly byte[] _top = new byte[SIDE * SIDE];
    private readonly ushort[] _room = new ushort[SIDE * SIDE];
    private readonly int[] _queue = new int[SIDE * SIDE];
    private readonly Building[] _buildings = new Building[MAX_BUILDINGS + 1];
    private readonly int[] _roomCells = new int[MAX_ROOMS + 1];
    private readonly ushort[] _roomBuilding = new ushort[MAX_ROOMS + 1];
    private readonly int[] _roomBounds = new int[(MAX_ROOMS + 1) * 4];
    private readonly Chunk?[] _chunks = new Chunk?[CHUNKS * CHUNKS];
    private readonly int[] _versions = new int[CHUNKS * CHUNKS];
    private readonly bool[] _touched = new bool[MAX_BUILDINGS + 1];
    private readonly bool[]? _splitsRooms;
    private int _framesSinceLabel = int.MaxValue / 2;
    private bool _valid;

    /// <param name="tiles">Tile definitions: wall tiles that are corner posts then do not split rooms. Without one every wall tile splits.</param>
    public StructureMap(TileRegistry? tiles = null)
    {
        if (tiles is null)
            return;
        _splitsRooms = new bool[tiles.Count + 1];
        for (var id = 1; id <= tiles.Count; id++)
            _splitsRooms[id] = tiles.IsDefined(id) && !tiles[(ushort)id].Post;
    }

    /// <summary>World cell of the window's top-left corner.</summary>
    public int OriginX { get; private set; }

    public int OriginY { get; private set; }

    /// <summary>Level the rooms were found on.</summary>
    public int Level { get; private set; }

    public int BuildingCount { get; private set; }

    public int RoomCount { get; private set; }

    /// <summary>Relabels since creation; tests and the overlay read it.</summary>
    public long Relabels { get; private set; }

    /// <summary>Building <paramref name="id"/> (1..<see cref="BuildingCount"/>).</summary>
    public ref readonly Building this[int id] => ref _buildings[id];

    /// <summary>
    /// Refreshes the labels for a player at (<paramref name="x"/>, <paramref name="y"/>) on <paramref name="level"/>. Relabels when the
    /// player's chunk or level changed, or (at most every <see cref="EDIT_INTERVAL"/> calls) when a chunk of the window was edited,
    /// loaded or unloaded. Returns true when it relabelled.
    /// </summary>
    public bool Update(WorldMap world, int x, int y, int level)
    {
        var originX = (FloorDiv(x, Chunk.SIZE) - CHUNKS / 2) * Chunk.SIZE;
        var originY = (FloorDiv(y, Chunk.SIZE) - CHUNKS / 2) * Chunk.SIZE;
        _framesSinceLabel++;
        var moved = !_valid || originX != OriginX || originY != OriginY || level != Level;
        if (!moved && (_framesSinceLabel < EDIT_INTERVAL || !ChunksChanged(world)))
            return false;

        Label(world, originX, originY, level);
        return true;
    }

    /// <summary>Forgets the labels: the next <see cref="Update"/> relabels.</summary>
    public void Invalidate() => _valid = false;

    /// <summary>Whether the cell is inside the window.</summary>
    public bool InWindow(int x, int y) => (uint)(x - OriginX) < SIDE && (uint)(y - OriginY) < SIDE;

    /// <summary>Building id of a column (0: none, or outside the window).</summary>
    public int BuildingAt(int x, int y)
    {
        var gx = x - OriginX;
        var gy = y - OriginY;
        return (uint)gx < SIDE && (uint)gy < SIDE ? _building[gy * SIDE + gx] : 0;
    }

    /// <summary>
    /// Highest level holding a tile in a column (0 also for empty columns and outside the window). A column closed off by walls on
    /// <see cref="Level"/> with nothing above counts as roofed: <see cref="Level"/> + 1.
    /// </summary>
    public int TopAt(int x, int y)
    {
        var gx = x - OriginX;
        var gy = y - OriginY;
        return (uint)gx < SIDE && (uint)gy < SIDE ? _top[gy * SIDE + gx] : 0;
    }

    /// <summary>Room id of a cell on <see cref="Level"/> (0: not in a room).</summary>
    public int RoomAt(int x, int y)
    {
        var gx = x - OriginX;
        var gy = y - OriginY;
        return (uint)gx < SIDE && (uint)gy < SIDE ? _room[gy * SIDE + gx] : 0;
    }

    /// <summary>Cells of a room.</summary>
    public int RoomSize(int room) => (uint)room <= (uint)RoomCount ? _roomCells[room] : 0;

    /// <summary>Inclusive cell bounds of a room.</summary>
    public (int MinX, int MinY, int MaxX, int MaxY) RoomBounds(int room)
    {
        if ((uint)room > (uint)RoomCount || room == 0)
            return (0, 0, -1, -1);
        var b = room * 4;
        return (OriginX + _roomBounds[b], OriginY + _roomBounds[b + 1], OriginX + _roomBounds[b + 2], OriginY + _roomBounds[b + 3]);
    }

    /// <summary>Building a room belongs to.</summary>
    public int RoomBuilding(int room) => (uint)room <= (uint)RoomCount ? _roomBuilding[room] : 0;

    /// <summary>
    /// Building a wall edge belongs to: a north edge separates (x, y-1) and (x, y), a west edge (x-1, y) and (x, y). The corner
    /// post of a house stands on the north edge of the cell diagonal to its south-east corner, so an edge with no building on
    /// either side falls back to the cell (x-1, y-1). 0 when no building owns it.
    /// </summary>
    public int EdgeOwner(WallEdge edge, int x, int y)
    {
        var owner = BuildingAt(x, y);
        if (owner != 0)
            return owner;
        owner = edge == WallEdge.North ? BuildingAt(x, y - 1) : BuildingAt(x - 1, y);
        return owner != 0 ? owner : BuildingAt(x - 1, y - 1);
    }

    /// <summary>Building that owns what stands in a slot: a cell its column's building, a wall or a post the edge's (see <see cref="EdgeOwner"/>).</summary>
    public int OwnerOf(WallSlot slot, int x, int y) => slot == WallSlot.None ? BuildingAt(x, y) : EdgeOwner(slot.Edge(), x, y);

    private bool ChunksChanged(WorldMap world)
    {
        var cx0 = FloorDiv(OriginX, Chunk.SIZE);
        var cy0 = FloorDiv(OriginY, Chunk.SIZE);
        for (var i = 0; i < CHUNKS * CHUNKS; i++)
        {
            world.TryGetChunk(new ChunkCoord(cx0 + i % CHUNKS, cy0 + i / CHUNKS), out var chunk);
            if (!ReferenceEquals(chunk, _chunks[i]) || (chunk is not null && chunk.Version != _versions[i]))
                return true;
        }

        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Label(WorldMap world, int originX, int originY, int level)
    {
        (OriginX, OriginY, Level) = (originX, originY, level);
        _valid = true;
        _framesSinceLabel = 0;
        Relabels++;
        Array.Clear(_building);
        Array.Clear(_top);
        Array.Clear(_room);

        // Column tops, chunk by chunk.
        var cx0 = FloorDiv(originX, Chunk.SIZE);
        var cy0 = FloorDiv(originY, Chunk.SIZE);
        for (var i = 0; i < CHUNKS * CHUNKS; i++)
        {
            world.TryGetChunk(new ChunkCoord(cx0 + i % CHUNKS, cy0 + i / CHUNKS), out var chunk);
            _chunks[i] = chunk;
            _versions[i] = chunk?.Version ?? 0;
            if (chunk is null || chunk.HighestLevel < 1)
                continue;
            var tiles = chunk.Tiles;
            var baseX = (i % CHUNKS) * Chunk.SIZE;
            var baseY = (i / CHUNKS) * Chunk.SIZE;
            for (var ly = 0; ly < Chunk.SIZE; ly++)
            {
                for (var lx = 0; lx < Chunk.SIZE; lx++)
                {
                    for (var l = chunk.HighestLevel; l >= 1; l--)
                    {
                        if (tiles[Chunk.Index(lx, ly, l)] != TileRegistry.EMPTY)
                        {
                            _top[(baseY + ly) * SIDE + baseX + lx] = (byte)l;
                            break;
                        }
                    }
                }
            }
        }

        LabelBuildings();
        if (RoofEnclosures(level))
        {
            Array.Clear(_building);
            LabelBuildings();
        }

        LabelRooms(level);
    }

    /// <summary>
    /// Gives the open cells closed off by walls on <paramref name="level"/> a roof one level up, so a building without one is a building
    /// with rooms like any other. What a flood from the window's border reaches without crossing a wall (doors and windows are walls,
    /// a gap is not) is outdoors. A yard, an enclosure around a separate roofed building, stays outdoors too: as one building with it,
    /// the house would lose its roof whenever the player walks in the yard. Returns true when it roofed a cell. Needs the buildings
    /// labelled; uses the room labels as its visited marks and leaves them clear.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private bool RoofEnclosures(int level)
    {
        var tail = 0;
        for (var i = 0; i < SIDE; i++)
        {
            Reach(i, ref tail);
            Reach((SIDE - 1) * SIDE + i, ref tail);
            Reach(i * SIDE, ref tail);
            Reach(i * SIDE + SIDE - 1, ref tail);
        }

        FloodOpen(level, ref tail);

        var roofed = false;
        for (var start = 0; start < SIDE * SIDE; start++)
        {
            if (_room[start] != 0)
                continue;
            tail = 0;
            Reach(start, ref tail);
            FloodOpen(level, ref tail);
            if (SurroundsBuilding(tail))
                continue;
            for (var i = 0; i < tail; i++)
            {
                if (_top[_queue[i]] > level)
                    continue;
                _top[_queue[i]] = (byte)(level + 1);
                roofed = true;
            }
        }

        Array.Clear(_room);
        return roofed;
    }

    /// <summary>Extends the first <paramref name="tail"/> queued cells to every cell they reach without crossing a wall, roofed or not.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void FloodOpen(int level, ref int tail)
    {
        for (var head = 0; head < tail; head++)
        {
            var cell = _queue[head];
            var gx = cell % SIDE;
            var gy = cell / SIDE;
            if (gx < SIDE - 1 && _room[cell + 1] == 0 && !HasWall(gx + 1, gy, level, WallEdge.West)) Reach(cell + 1, ref tail);
            if (gx > 0 && _room[cell - 1] == 0 && !HasWall(gx, gy, level, WallEdge.West)) Reach(cell - 1, ref tail);
            if (gy < SIDE - 1 && _room[cell + SIDE] == 0 && !HasWall(gx, gy + 1, level, WallEdge.North)) Reach(cell + SIDE, ref tail);
            if (gy > 0 && _room[cell - SIDE] == 0 && !HasWall(gx, gy, level, WallEdge.North)) Reach(cell - SIDE, ref tail);
        }
    }

    private void Reach(int cell, ref int tail)
    {
        if (_room[cell] != 0)
            return;
        _room[cell] = 1;
        _queue[tail++] = cell;
    }

    /// <summary>Whether a roofed building with no cell among the first <paramref name="count"/> queued ones lies strictly inside their bounds.</summary>
    private bool SurroundsBuilding(int count)
    {
        Array.Clear(_touched);
        int minX = SIDE, minY = SIDE, maxX = -1, maxY = -1;
        for (var i = 0; i < count; i++)
        {
            var cell = _queue[i];
            _touched[_building[cell]] = true;
            minX = Math.Min(minX, cell % SIDE);
            maxX = Math.Max(maxX, cell % SIDE);
            minY = Math.Min(minY, cell / SIDE);
            maxY = Math.Max(maxY, cell / SIDE);
        }

        for (var id = 1; id <= BuildingCount; id++)
        {
            ref readonly var b = ref _buildings[id];
            if (!_touched[id] && b.MinX > OriginX + minX && b.MaxX < OriginX + maxX && b.MinY > OriginY + minY && b.MaxY < OriginY + maxY)
                return true;
        }

        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void LabelBuildings()
    {
        var count = 0;
        for (var start = 0; start < SIDE * SIDE; start++)
        {
            if (_top[start] == 0 || _building[start] != 0)
                continue;
            if (count == MAX_BUILDINGS)
                break; // more buildings than ids: the rest stay unlabelled
            var id = (byte)++count;
            var head = 0;
            var tail = 0;
            _queue[tail++] = start;
            _building[start] = id;
            int minX = SIDE, minY = SIDE, maxX = -1, maxY = -1, top = 0;
            while (head < tail)
            {
                var cell = _queue[head++];
                var gx = cell % SIDE;
                var gy = cell / SIDE;
                minX = Math.Min(minX, gx);
                maxX = Math.Max(maxX, gx);
                minY = Math.Min(minY, gy);
                maxY = Math.Max(maxY, gy);
                top = Math.Max(top, _top[cell]);
                if (gx > 0) Visit(cell - 1, id, ref tail);
                if (gx < SIDE - 1) Visit(cell + 1, id, ref tail);
                if (gy > 0) Visit(cell - SIDE, id, ref tail);
                if (gy < SIDE - 1) Visit(cell + SIDE, id, ref tail);
            }

            _buildings[id] = new Building(OriginX + minX, OriginY + minY, OriginX + maxX, OriginY + maxY, top, tail, OriginX + start % SIDE, OriginY + start / SIDE);
        }

        BuildingCount = count;
    }

    private void Visit(int cell, byte id, ref int tail)
    {
        if (_top[cell] == 0 || _building[cell] != 0)
            return;
        _building[cell] = id;
        _queue[tail++] = cell;
    }

    /// <summary>Rooms: building cells with something above <paramref name="level"/>, flooded across edges without a wall.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void LabelRooms(int level)
    {
        var count = 0;
        for (var start = 0; start < SIDE * SIDE; start++)
        {
            if (!IsRoomCell(start, level) || _room[start] != 0)
                continue;
            if (count == MAX_ROOMS)
                break;
            var id = (ushort)++count;
            var head = 0;
            var tail = 0;
            _queue[tail++] = start;
            _room[start] = id;
            int minX = SIDE, minY = SIDE, maxX = -1, maxY = -1;
            while (head < tail)
            {
                var cell = _queue[head++];
                var gx = cell % SIDE;
                var gy = cell / SIDE;
                minX = Math.Min(minX, gx);
                maxX = Math.Max(maxX, gx);
                minY = Math.Min(minY, gy);
                maxY = Math.Max(maxY, gy);
                // East: the west edge of the next cell; west: this cell's west edge; south: the next cell's north edge; north: this cell's.
                if (gx < SIDE - 1 && !HasWall(gx + 1, gy, level, WallEdge.West)) Spread(cell + 1, id, level, ref tail);
                if (gx > 0 && !HasWall(gx, gy, level, WallEdge.West)) Spread(cell - 1, id, level, ref tail);
                if (gy < SIDE - 1 && !HasWall(gx, gy + 1, level, WallEdge.North)) Spread(cell + SIDE, id, level, ref tail);
                if (gy > 0 && !HasWall(gx, gy, level, WallEdge.North)) Spread(cell - SIDE, id, level, ref tail);
            }

            _roomCells[id] = tail;
            (_roomBounds[id * 4], _roomBounds[id * 4 + 1], _roomBounds[id * 4 + 2], _roomBounds[id * 4 + 3]) = (minX, minY, maxX, maxY);
            _roomBuilding[id] = _building[start];
        }

        RoomCount = count;
    }

    /// <summary>
    /// Wall that splits rooms on an edge of a window cell (not a corner post when the tiles are known), read from the chunks cached by the
    /// last label (the window is chunk aligned).
    /// </summary>
    private bool HasWall(int gx, int gy, int level, WallEdge edge)
    {
        var chunk = _chunks[(gy >> Chunk.SHIFT) * CHUNKS + (gx >> Chunk.SHIFT)];
        if (chunk is null)
            return false;
        var wall = chunk.GetWall(edge, gx & Chunk.MASK, gy & Chunk.MASK, level);
        return wall != TileRegistry.EMPTY && (_splitsRooms is null || (wall < _splitsRooms.Length && _splitsRooms[wall]));
    }

    private bool IsRoomCell(int cell, int level) => _building[cell] != 0 && _top[cell] > level;

    private void Spread(int cell, ushort id, int level, ref int tail)
    {
        if (_room[cell] != 0 || !IsRoomCell(cell, level))
            return;
        _room[cell] = id;
        _queue[tail++] = cell;
    }

    private static int FloorDiv(int value, int divisor) => value >= 0 ? value / divisor : -((-value + divisor - 1) / divisor);
}
