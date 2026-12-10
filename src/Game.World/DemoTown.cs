namespace Game.World;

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
