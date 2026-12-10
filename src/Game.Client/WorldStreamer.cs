using System.Diagnostics;
using Game.Core.Iso;
using Game.Render;
using Game.World;

namespace Game.Client;

/// <summary>
/// Keeps the chunks around the viewport loaded: generates missing ones and drops far, unmodified ones. Work happens
/// only when the covered chunk rectangle changes, so a still camera costs nothing.
/// </summary>
internal sealed class WorldStreamer(WorldMap world, ChunkMeshCache cache, WorldStats stats, bool evict = true)
{
    /// <summary>Chunks loaded beyond the visible rectangle. Tall content (M4) will need more: 8 levels shift up to 48 tiles.</summary>
    private const int LOAD_MARGIN = 1;

    private const int KEEP_MARGIN = 3;

    private readonly List<ChunkCoord> _removed = [];
    private ChunkRect _last;
    private bool _hasLast;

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
        if (_hasLast && rect == _last)
            return;

        var start = Stopwatch.GetTimestamp();
        var generated = 0;
        for (var y = rect.MinY; y <= rect.MaxY; y++)
        {
            for (var x = rect.MinX; x <= rect.MaxX; x++)
            {
                world.GetOrCreate(new ChunkCoord(x, y), out var created);
                if (created)
                    generated++;
            }
        }

        if (generated > 0)
        {
            stats.GeneratedChunks += generated;
            stats.GenerateMs.Add((float)Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }

        _removed.Clear();
        var evicted = !evict ? 0 : world.UnloadOutside(rect.Expand(KEEP_MARGIN - LOAD_MARGIN), _removed);
        if (evicted > 0)
        {
            stats.EvictedChunks += evicted;
            cache.Retain(world);
        }

        _last = rect;
        _hasLast = true;
    }
}
