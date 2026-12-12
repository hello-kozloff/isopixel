// Constants shared by the shaders and the C# replicas of their rules. Each one is named after its C# source and
// Isopixel.Tests.Render.ShaderConstantsTests checks that the values agree: change both together.

const float TILE_HEIGHT = 32.0;           // Isopixel.Core.Iso.IsoProjection.TILE_HEIGHT: a wall's anchor is its sprite's bottom minus this
const float LEVEL_HEIGHT = 96.0;          // IsoProjection.LEVEL_HEIGHT: a storey, and the height of a wall slab, art pixels
const float DEPTH_PER_DIAGONAL = 16.0;    // IsoProjection.DEPTH_PER_DIAGONAL
const float HALF_LEVEL_DEPTH = 131072.0;  // IsoProjection.DEPTH_PER_LEVEL / 2
const float CUT_BASE_OFFSET = 3.84;       // Isopixel.Render.SpriteInstance.CUT_BASE_OFFSET
const float TALL_SPRITE_PX = 48.0;        // Isopixel.Render.PlayerOccluder.TALL_SPRITE_PX: taller sprites can cover a person
const float CHEST_HEIGHT = 20.0;          // PlayerOccluder.CHEST_HEIGHT
const float BODY_HALF_WIDTH = 12.0;       // PlayerOccluder.BODY_HALF_WIDTH
const float BODY_HEIGHT = 74.0;           // PlayerOccluder.BODY_HEIGHT
const float HOLE_SOFT_START = 0.75;       // PlayerOccluder.HOLE_SOFT_START: share of the hole radius that is fully clear
const int HOLE_DIAGONALS = 3;             // PlayerOccluder.DIAGONALS
const int SIGHT_SIDE = 192;               // Isopixel.Render.SightWindow.SIDE
