namespace Game.World;

/// <summary>
/// A tile kind as the content file defines it. <see cref="Id"/> is its index in the registry (1-based, 0 is empty).
/// <see cref="OffsetY"/> moves the sprite from the tile diamond's top corner (negative is up), <see cref="Layer"/>
/// breaks depth ties inside one tile (0..15, higher is nearer).
/// </summary>
public sealed record TileDef(ushort Id, string Name, string Sprite, int OffsetY, int Layer, bool Solid);
