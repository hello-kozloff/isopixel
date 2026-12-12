namespace Isopixel.Runtime;

/// <summary>What the host needs from the game before it creates the GPU objects.</summary>
/// <param name="SpriteCapacity">Sprite instances per frame.</param>
/// <param name="AtlasPageSize">Width and height of an atlas page in pixels.</param>
/// <param name="AtlasPages">Atlas pages (texture array layers); the host's splash logo takes the first slot.</param>
public sealed record HostSetup(int SpriteCapacity, int AtlasPageSize = 2048, int AtlasPages = 4);
