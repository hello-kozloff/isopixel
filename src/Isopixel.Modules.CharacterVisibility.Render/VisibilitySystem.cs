using System.Diagnostics;
using System.Runtime.CompilerServices;
using Isopixel.Core;
using Isopixel.Sim;
using Isopixel.World;
using Isopixel.Modules.FogOfWar;
using Isopixel.Modules.BuildingInteriors;

namespace Isopixel.Modules.CharacterVisibility;

/// <summary>
/// The visibility pipeline around the player (M5, M7.5, M7.6, refactored in M7.7): owns every stage and runs them in one fixed order
/// each frame:
/// 1. Structure: buildings and rooms around the player (<see cref="StructureMap"/>, relabels on chunk or level changes and edits).
/// 2. Vision: line of sight and cone (<see cref="VisionField"/>), marking <see cref="Seen"/>; recomputes on events only.
/// 3. Room: the player's room (<see cref="Room"/>) and the rooms the cutaway opens (<see cref="Cutaway.PickRooms"/>).
/// 4. View cut: levels hidden per building and the buildings that collapse (<see cref="ViewCut"/>), including those of the cut rooms.
/// 5. Cutaway: the edges in front of the cut rooms and of collapsed buildings go to stubs (<see cref="Cutaway.CutRooms"/>).
/// 6. Sight: the per-cell shade window for the sprite shader (<see cref="SightWindow"/>).
/// 7. Step: holds, fades and wall heights advance by the frame time.
/// 8. Fade: per-entity opacity (<see cref="EntityFade"/>).
/// Stages 3..5 run only when the player's cell, level or facing changed, the map relabelled, the vision recomputed, a switch was
/// toggled or a collapse started or ended. World stages stay pure CPU in Isopixel.World; this class only orchestrates. No allocation
/// after construction; the constructor runs every stage once on a scratch world so no first call compiles inside a frame.
/// </summary>
public sealed class VisibilitySystem
{
    private int _lastX = int.MinValue;
    private int _lastY;
    private int _lastLevel;
    private int _lastFacing = -1;
    private bool _lastCutaway;
    private bool _lastLevelCut;

    public VisibilitySystem(TileRegistry tiles, int entityCapacity)
    {
        Structure = new StructureMap(tiles);
        Cutaway = new Cutaway(tiles);
        Vision = new VisionField(tiles);
        Fade = new EntityFade(entityCapacity);
        Prewarm(tiles);
    }

    /// <summary>Buildings and rooms around the player.</summary>
    public StructureMap Structure { get; }

    /// <summary>Line of sight and cone around the player.</summary>
    public VisionField Vision { get; }

    /// <summary>The cells seen so far.</summary>
    public SeenMemory Seen { get; } = new();

    /// <summary>Levels hidden per building, and the buildings that collapse in front of the player.</summary>
    public ViewCut View { get; } = new();

    /// <summary>Walls cut down to stubs in front of the rooms the player looks into.</summary>
    public Cutaway Cutaway { get; }

    /// <summary>Line of sight per cell for the sprite shader.</summary>
    public SightWindow Sight { get; } = new();

    /// <summary>Per-entity opacity: out of sight fades out, into sight fades in.</summary>
    public EntityFade Fade { get; }

    /// <summary>False with no player to look through (free camera): nothing is hidden, cut or shaded.</summary>
    public bool Enabled { get; private set; }

    /// <summary>The room the player stands in (a <see cref="Structure"/> room id on <see cref="Level"/>; 0 outside).</summary>
    public int Room { get; private set; }

    /// <summary>The player's level.</summary>
    public int Level { get; private set; }

    /// <summary>Milliseconds the last update spent relabelling the structure map, recomputing the vision field and rebuilding the sight window (-1: did not run).</summary>
    public float RelabelMs { get; private set; } = -1f;

    public float VisionMs { get; private set; } = -1f;

    public float SightMs { get; private set; } = -1f;

    /// <summary>
    /// Runs the pipeline for <paramref name="player"/> (see the class summary) and returns the view cut to draw with (disabled with the
    /// level cut switched off: everything is drawn). Without a live player it switches everything off, as <see cref="Disable"/>. The
    /// view level is the whole level: on stairs the next floor appears on arrival.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public ViewCut Update(WorldMap world, EntityStore store, EntityId player, VisibilityTuning tuning, float deltaSeconds)
    {
        (RelabelMs, VisionMs, SightMs) = (-1f, -1f, -1f);
        if (!store.IsAlive(player))
        {
            Disable(store, player, tuning, deltaSeconds);
            return View;
        }

        Enabled = true;
        Apply(tuning);
        var i = player.Index;
        var x = (int)MathF.Floor(store.X[i]);
        var y = (int)MathF.Floor(store.Y[i]);
        var level = (int)store.Level[i];
        var facing = (int)store.Facing[i];
        var forwardX = Facing8.Dx(facing);
        var forwardY = Facing8.Dy(facing);

        // 1. Structure.
        var start = Stopwatch.GetTimestamp();
        var relabelled = Structure.Update(world, x, y, level);
        if (relabelled)
            RelabelMs = Milliseconds(start);

        // 2. Vision (+ seen memory), and the sight window when it changed.
        var sighted = false;
        if (tuning.LineOfSight)
        {
            start = Stopwatch.GetTimestamp();
            sighted = Vision.Update(world, store.X[i], store.Y[i], level, facing, forwardX, forwardY, Seen);
            if (sighted)
                VisionMs = Milliseconds(start);
            // 6. Sight (it needs only the vision field and the structure map).
            if (sighted || (relabelled && Vision.Enabled && level > 0))
            {
                start = Stopwatch.GetTimestamp();
                Sight.Update(Vision, Seen, Structure);
                SightMs = Milliseconds(start);
            }
        }
        else if (Vision.Enabled)
        {
            Vision.Disable();
            Sight.Disable();
            sighted = true;
        }

        // 3. Room and cut rooms, 4. view cut: only on events.
        var refresh = false;
        if (sighted || relabelled || x != _lastX || y != _lastY || level != _lastLevel || facing != _lastFacing || tuning.Cutaway != _lastCutaway || tuning.LevelCut != _lastLevelCut)
        {
            Level = level;
            Room = Structure.Level == level ? Structure.RoomAt(x, y) : 0;
            if (tuning.Cutaway)
                Cutaway.PickRooms(world, Structure, x, y, level, forwardX, forwardY, Vision);
            else
                Cutaway.Clear();
            if (tuning.LevelCut)
                View.Update(Structure, x, y, level, Vision, Cutaway.Rooms);
            else
                View.Disable();
            (_lastX, _lastY, _lastLevel, _lastFacing, _lastCutaway, _lastLevelCut) = (x, y, level, facing, tuning.Cutaway, tuning.LevelCut);
            refresh = true;
        }

        // 7. Holds and fades of the view cut: a collapse that starts or ends re-cuts the edges.
        refresh |= View.Step(deltaSeconds, tuning.LevelFadeSeconds);

        // 5. Cutaway: the cut rooms' edges and every wall of a collapsed building on the player's level.
        if (refresh && tuning.Cutaway)
        {
            Cutaway.CutRooms(world, Structure);
            for (var b = 1; b <= Structure.BuildingCount; b++)
            {
                if (b != View.Own && View.CutsWalls(b))
                    Cutaway.AddBuilding(world, Structure, b);
            }
        }

        // 7. Wall heights and cell shades, 8. entity fades.
        Cutaway.Step();
        Sight.Animate(deltaSeconds);
        Fade.Update(store, player, Vision, View, deltaSeconds, tuning.EntityFadeSeconds);
        return View;
    }

    /// <summary>Switches the pipeline off (free camera): nothing hidden or shaded, cut walls rise, every entity fades in.</summary>
    public void Disable(EntityStore store, EntityId player, VisibilityTuning tuning, float deltaSeconds)
    {
        Enabled = false;
        Room = 0;
        Apply(tuning);
        View.Disable();
        Vision.Disable();
        Sight.Disable();
        Cutaway.Clear();
        Cutaway.Step();
        Fade.Update(store, player, null, null, deltaSeconds, tuning.EntityFadeSeconds);
        _lastX = int.MinValue;
    }

    /// <summary>The live knobs the stages read on their own.</summary>
    private void Apply(VisibilityTuning tuning)
    {
        Cutaway.StubHeight = tuning.CutawayStub;
        Cutaway.CornerRadius = tuning.CutawayCornerRadius;
        View.HoldSeconds = tuning.CollapseHoldSeconds;
        Sight.FadeSeconds = tuning.SightFadeSeconds;
        Vision.RangeCells = tuning.SightRange;
        Vision.ConeDegrees = tuning.ConeDegrees;
        Vision.PerceptionCells = tuning.PerceptionCells;
    }

    private static float Milliseconds(long start) => (float)Stopwatch.GetElapsedTime(start).TotalMilliseconds;

    /// <summary>One pass of every stage on a scratch world with a house corner, so the AggressiveOptimization loops compile now.</summary>
    private static void Prewarm(TileRegistry tiles)
    {
        var world = new WorldMap(new NoTerrain());
        world.GetOrCreate(new ChunkCoord(0, 0), out _);
        var store = new EntityStore(1);
        var system = new VisibilitySystem(tiles, store);
        var player = store.Create(EntityDefRegistry.NONE, 4.5f, 4.5f, 0); // any definition: only its position is read
        var tuning = new VisibilityTuning();
        system.Update(world, store, player, tuning, 1f / 60f);
        store.X[player.Index] = 40.5f;
        system.Update(world, store, player, tuning, 1f / 60f);
    }

    /// <summary>The scratch instance of <see cref="Prewarm"/>: same stages, no prewarm of its own.</summary>
    private VisibilitySystem(TileRegistry tiles, EntityStore store)
    {
        Structure = new StructureMap(tiles);
        Cutaway = new Cutaway(tiles);
        Vision = new VisionField(tiles);
        Fade = new EntityFade(store.Capacity);
    }

    private sealed class NoTerrain : ITerrainGenerator
    {
        public void Generate(Chunk chunk)
        {
        }
    }
}
