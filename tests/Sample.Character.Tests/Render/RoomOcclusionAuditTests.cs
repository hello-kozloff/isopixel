using Isopixel.Core;
using Isopixel.Core.Iso;
using Isopixel.Render;
using Isopixel.Sim;
using Sample.Character.Tests.World;
using Isopixel.World;
using Isopixel.Modules.BuildingInteriors;
using Isopixel.Modules.CharacterVisibility;

namespace Sample.Character.Tests.Render;

/// <summary>
/// Regression net for the cutaway and collapse rules (M7.7 test G): for every room cell of every demo town house, on every storey and
/// for all 8 facings, the frame the mesh cache builds with the real view cut and cutaway must show the player (no occlusion hole: one
/// with an opaque core, which only tells the cut walls' opening outlines where the body is) and
/// must not cover any floor cell of the player's room with a wall drawn at full height.
/// </summary>
public sealed class RoomOcclusionAuditTests
{
    private const float MIN_VISIBLE = 0.98f;

    [Fact]
    public void EveryRoomCellShowsThePlayerAndItsRoom()
    {
        var (world, sim, tiles) = Town.Build();
        var atlas = new TestAtlas();
        var cache = atlas.MeshCache(tiles);
        var person = atlas.Masks.Get(atlas["person"])!;
        var visibility = new VisibilitySystem(tiles, 4);
        var store = new EntityStore(4);
        var player = TestDefs.Create(store, TestDefs.Person, 0.5f, 0.5f, 0, 1f);
        var tuning = new VisibilityTuning();
        var structure = visibility.Structure;
        var output = new SpriteInstance[65536];
        var near = new List<SpriteInstance>();
        var failures = new List<string>();
        var checkedViews = 0;
        for (var house = 0; house < DemoTown.HOUSE_COUNT; house++)
        {
            var h = DemoTown.House(house);
            for (var level = 0; level < h.Floors; level++)
            {
                for (var y = h.Y; y < h.Y + h.Depth; y++)
                {
                    for (var x = h.X; x < h.X + h.Width; x++)
                    {
                        if (!sim.Standable(x, y, level) || sim.IsBlocked(x + 0.5f, y + 0.5f, level))
                            continue;
                        for (var facing = 0; facing < 8; facing++)
                        {
                            var sprites = Frame(world, visibility, store, player, tuning, cache, output, x, y, level, facing);
                            var room = visibility.Room;
                            if (room == 0)
                                break;
                            checkedViews++;
                            var target = Silhouette.At(x + 0.5f, y + 0.5f, level, level, person);
                            // No x-ray (an opaque core), but the player's body is known, as in the game: opening outlines leave it out.
                            var body = new SeeThroughHole(target.X + target.Mask.Width / 2f, target.Y + target.Mask.Height - SeeThroughHole.CHEST_HEIGHT, target.Depth, CoreAlpha: 1f);
                            var visible = OcclusionAudit.VisibleFraction(Near(sprites, target, level, near), atlas.Masks, target, body);
                            if (visible < MIN_VISIBLE)
                                failures.Add($"house {house} ({x},{y}) level {level} facing {facing}: player {visible:F3}");
                            if (CoveredRoomCell(sprites, atlas.Masks, structure, room, level) is { } covered)
                                failures.Add($"house {house} ({x},{y}) level {level} facing {facing}: room cell {covered} under a full wall");
                        }
                    }
                }
            }
        }

        Assert.True(checkedViews > 1000, $"only {checkedViews} views");
        Assert.True(failures.Count == 0, $"{failures.Count} of {checkedViews} views fail:\n" + string.Join('\n', failures.Where(f => f.Contains("player")).Take(30)) + "\n" + string.Join('\n', failures.Where(f => !f.Contains("player")).DistinctBy(f => f[..f.IndexOf(" facing")]).Take(60)));
    }

    /// <summary>The game's visibility pipeline for a settled player (two 1 s frames: holds and fades run out), then the frame's world sprites.</summary>
    private static ReadOnlySpan<SpriteInstance> Frame(WorldMap world, VisibilitySystem visibility, EntityStore store, EntityId player, VisibilityTuning tuning, ChunkMeshCache cache, SpriteInstance[] output, int x, int y, int level, int facing)
    {
        var i = player.Index;
        (store.X[i], store.Y[i], store.Level[i], store.Facing[i]) = (x + 0.5f, y + 0.5f, (byte)level, (byte)facing);
        visibility.Update(world, store, player, tuning, 1f);
        var view = visibility.Update(world, store, player, tuning, 1f);
        var structure = visibility.Structure;
        var cut = visibility.Cutaway;
        if (visibility.Room == 0)
            return default;
        // The room and the player, with a margin: a wall three diagonals in front of the room reaches up to it.
        var (minX, minY, maxX, maxY) = structure.RoomBounds(structure.RoomAt(x, y));
        var (left, _) = IsoProjection.ToScreen(minX, maxY + 1, level);
        var (right, _) = IsoProjection.ToScreen(maxX + 1, minY, level);
        var (_, top) = IsoProjection.ToScreen(minX, minY, level);
        var (_, bottom) = IsoProjection.ToScreen(maxX + 1, maxY + 1, level);
        var count = cache.Collect(world, output, left - 64f, top - 160f, right - left + 128f, bottom - top + 224f, new ViewCutLevels(view), new CutawayWalls(cut), out _);
        return output.AsSpan(0, count);
    }

    /// <summary>
    /// The sprites nearer than the target whose quads meet its box (what VisibleFraction would test anyway, done once), without the
    /// tall cell sprites of the player's level (stairs, blocks): those are the occlusion hole's job, not the cutaway's.
    /// </summary>
    private static ReadOnlySpan<SpriteInstance> Near(ReadOnlySpan<SpriteInstance> sprites, in Silhouette target, int level, List<SpriteInstance> near)
    {
        near.Clear();
        var right = target.X + target.Mask.Width;
        var bottom = target.Y + target.Mask.Height;
        foreach (ref readonly var s in sprites)
        {
            if ((s.Cell >> 28 & 3) == 0 && (int)(s.Cell >> 24 & 15) == level)
                continue;
            if (s.Depth > target.Depth && s.X < right && s.X + s.Width > target.X && s.Y < bottom && s.Y + s.Height > target.Y)
                near.Add(s);
        }

        return System.Runtime.InteropServices.CollectionsMarshal.AsSpan(near);
    }

    /// <summary>The first cell of the room whose floor centre a wall of the player's level, drawn uncut and nearer, covers; null when none.</summary>
    private static (int X, int Y)? CoveredRoomCell(ReadOnlySpan<SpriteInstance> sprites, SpriteMasks masks, StructureMap structure, int room, int level)
    {
        var (minX, minY, maxX, maxY) = structure.RoomBounds(room);
        for (var cy = minY; cy <= maxY; cy++)
        {
            for (var cx = minX; cx <= maxX; cx++)
            {
                if (structure.RoomAt(cx, cy) != room)
                    continue;
                var (px, py) = IsoProjection.ToScreen(cx + 0.5f, cy + 0.5f, level);
                var depth = IsoProjection.EntityDepthKey(cx + 0.5f, cy + 0.5f, level);
                foreach (ref readonly var s in sprites)
                {
                    if (s.Cell >> 31 == 0 || (s.Cell >> 28 & 3) == 0 || (int)(s.Cell >> 24 & 15) != level || (s.Cut & 0xFF) != SpriteInstance.UNCUT)
                        continue;
                    if (s.Depth > depth && OcclusionAudit.Covers(s, masks, px, py, null))
                        return (cx, cy);
                }
            }
        }

        return null;
    }
}
