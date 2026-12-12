using System.Diagnostics;
using Isopixel.Core.Iso;
using Isopixel.Render;
using Isopixel.World;

namespace Sample.Character;

/// <summary>
/// Keeps the chunks around the viewport loaded: drops far, unmodified ones into the chunk pool first, then generates missing ones,
/// nearest to the view centre first and at most <see cref="GENERATE_BUDGET_MS"/> of work per frame (always at least one chunk), so a
/// fast camera spreads generation over frames instead of stalling one. A still camera with everything loaded costs nothing.
/// With <paramref name="unbounded"/> (automation runs) every missing chunk is generated in the frame that needs it, so the
/// result does not depend on the machine's speed.
/// </summary>
internal sealed class WorldStreamer(WorldMap world, ChunkMeshCache cache, WorldStats stats, bool evict = true, bool unbounded = false)
{
    /// <summary>Chunks loaded beyond the visible rectangle. Tall content (M4) will need more: 8 levels shift up to 48 tiles.</summary>
    private const int LOAD_MARGIN = 1;

    private const int KEEP_MARGIN = 3;

    /// <summary>Milliseconds of chunk generation per frame before the rest waits for the next frame.</summary>
    public const double GENERATE_BUDGET_MS = 1.0;

    private readonly List<ChunkCoord> _removed = new(64);
    private readonly List<ChunkCoord> _missing = new(256);
    private ChunkRect _last;
    private bool _hasLast;
    private bool _pending;

    /// <summary>Chunks of the wanted rectangle not generated yet (waiting for a later frame).</summary>
    public int Pending => _missing.Count;

    public void Update(float originX, float originY, float visibleWidth, float visibleHeight)
    {
        var (ax, ay) = IsoProjection.ToWorld(originX, originY, 0);
        var (bx, by) = IsoProjection.ToWorld(originX + visibleWidth, originY, 0);
        var (cx, cy) = IsoProjection.ToWorld(originX, originY + visibleHeight, 0);
        var (dx, dy) = IsoProjection.ToWorld(originX + visibleWidth, originY + visibleHeight, 0);
        var minX = (int)MathF.Floor(MathF.Min(MathF.Min(ax, bx), MathF.Min(cx, dx)));
        var maxX = (int)MathF.Floor(MathF.Max(MathF.Max(ax, bx), MathF.Max(cx, dx)));
        var minY = (int)MathF.Floor(MathF.Min(MathF.Min(ay, by), MathF.Min(cy, dy)));
        var maxY = (int)MathF.Floor(MathF.Max(MathF.Max(ay, by), MathF.Max(cy, dy)));
        var rect = ChunkRect.FromTiles(minX, minY, maxX, maxY).Expand(LOAD_MARGIN);
        if (!_hasLast || rect != _last)
        {
            // Evict first, so the chunks dropped here are in the pool for the ones generated below.
            _removed.Clear();
            var evicted = !evict ? 0 : world.UnloadOutside(rect.Expand(KEEP_MARGIN - LOAD_MARGIN), _removed);
            if (evicted > 0)
            {
                stats.EvictedChunks += evicted;
                cache.Retain(world);
            }

            _last = rect;
            _hasLast = true;
            _pending = true;
        }

        if (!_pending)
            return;
        Generate(rect);
    }

    private void Generate(in ChunkRect rect)
    {
        _missing.Clear();
        var centreX = (rect.MinX + rect.MaxX) * 0.5f;
        var centreY = (rect.MinY + rect.MaxY) * 0.5f;
        for (var y = rect.MinY; y <= rect.MaxY; y++)
        {
            for (var x = rect.MinX; x <= rect.MaxX; x++)
            {
                var coord = new ChunkCoord(x, y);
                if (world.TryGetChunk(coord, out _))
                    continue;
                // Insertion by distance to the centre: the list is short.
                var d = Distance(coord, centreX, centreY);
                var at = _missing.Count;
                while (at > 0 && Distance(_missing[at - 1], centreX, centreY) > d)
                    at--;
                _missing.Insert(at, coord);
            }
        }

        var start = Stopwatch.GetTimestamp();
        var generated = 0;
        while (generated < _missing.Count && (generated == 0 || unbounded || Stopwatch.GetElapsedTime(start).TotalMilliseconds < GENERATE_BUDGET_MS))
        {
            world.GetOrCreate(_missing[generated], out _);
            generated++;
        }

        _missing.RemoveRange(0, generated);
        _pending = _missing.Count > 0;
        if (generated > 0)
        {
            stats.GeneratedChunks += generated;
            stats.GenerateMs.Add((float)Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
    }

    private static float Distance(ChunkCoord coord, float x, float y) => MathF.Abs(coord.X - x) + MathF.Abs(coord.Y - y);
}
