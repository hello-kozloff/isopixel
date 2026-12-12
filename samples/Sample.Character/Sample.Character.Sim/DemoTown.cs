using Isopixel.World;
namespace Sample.Character;

/// <summary>One house of the demo town: cells X..X+Width-1, Y..Y+Depth-1, <see cref="Floors"/> storeys, door in the south wall at <see cref="DoorX"/>.</summary>
public readonly record struct DemoHouse(int X, int Y, int Width, int Depth, int Floors, int DoorX);

/// <summary>A 3x3 block of houses of different heights (1 to 4 storeys) with streets between them, inside the spawn lot (tiles 2..38).</summary>
public static class DemoTown
{
    /// <summary>Where to start: on the street south of the town.</summary>
    public const int START_X = 20;
    public const int START_Y = 39;

    private static readonly int[] _floors = [2, 4, 1, 3, 1, 4, 2, 3, 2];
    private static readonly int[] _widths = [9, 10, 8, 9, 10, 8, 10, 9, 8];
    private static readonly int[] _depths = [7, 8, 7, 8, 7, 8, 7, 7, 8];

    public const int HOUSE_COUNT = 9;

    /// <summary>Start of the walk-through <see cref="Tour"/>: on the street south of house 7's front door.</summary>
    public const int TOUR_START_X = 19;
    public const int TOUR_START_Y = 36;

    /// <summary>
    /// The walk-through of the town in world cells (cell centres are x.5): through house 7 (front door, east room, partition door, west
    /// room, stairs up, upper floor, stairs down, out) and on to the street behind house 5 (4 storeys). Levels change by walking over
    /// the stairs (the flight over 15..17, 27 climbs +x and lands at 18, 27 on level 1).
    /// </summary>
    public static readonly (float X, float Y)[] Tour =
    [
        (19.5f, 34.5f), // in front of the door
        (19.5f, 31.5f), // through the door into the east room
        (20.5f, 29.5f),
        (19.5f, 29.5f), // partition door
        (17.5f, 29.5f), // west room
        (14.5f, 28.5f),
        (14.5f, 27.5f), // foot of the stairs (15..17, 27 climb +x)
        (18.5f, 27.5f), // up: the landing on level 1
        (18.5f, 29.5f),
        (19.5f, 29.5f), // upper floor, partition door
        (21.5f, 30.5f), // east room upstairs
        (19.5f, 29.5f),
        (18.5f, 29.5f),
        (18.5f, 27.5f), // back on the landing
        (14.5f, 27.5f), // down to level 0
        (14.5f, 29.5f),
        (19.5f, 29.5f),
        (19.5f, 32.5f),
        (19.5f, 35.5f), // out
        (25f, 35.5f),
        (25f, 12.5f), // the street between houses 4 and 5
        (30.5f, 12.5f), // behind house 5 (4 storeys)
    ];


    /// <summary>House <paramref name="index"/> (row-major, 0 is the north-west one).</summary>
    public static DemoHouse House(int index)
    {
        var row = index / 3;
        var column = index % 3;
        var x = 2 + column * 12;
        var y = 2 + row * 12;
        return new DemoHouse(x, y, _widths[index], _depths[index], _floors[index], x + 5);
    }

    public static void Build(WorldMap world, TerrainGenerator generator)
    {
        for (var i = 0; i < HOUSE_COUNT; i++)
        {
            var h = House(i);
            generator.PlaceHouse(world, h.X, h.Y, h.Width, h.Depth, h.Floors, h.DoorX);
        }
    }
}
