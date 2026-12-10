using Game.World;

namespace Game.Client;

/// <summary>A 3x3 block of houses of different heights (1 to 4 storeys) with streets between them, inside the spawn lot (tiles 2..38).</summary>
internal static class DemoTown
{
    /// <summary>Where to start: on the street south of the town.</summary>
    public const int START_X = 20;
    public const int START_Y = 39;

    private static readonly int[] _floors = [2, 4, 1, 3, 1, 4, 2, 3, 2];
    private static readonly int[] _widths = [9, 10, 8, 9, 10, 8, 10, 9, 8];
    private static readonly int[] _depths = [7, 8, 7, 8, 7, 8, 7, 7, 8];

    public static void Build(WorldMap world, TerrainGenerator generator)
    {
        for (var row = 0; row < 3; row++)
        {
            for (var column = 0; column < 3; column++)
            {
                var i = row * 3 + column;
                var x = 2 + column * 12;
                var y = 2 + row * 12;
                generator.PlaceHouse(world, x, y, _widths[i], _depths[i], _floors[i], x + 5);
            }
        }
    }
}
