// The sprite pipeline's push constants and the cell packing shared by sprite.vert and sprite.frag (Isopixel.Render.SceneView,
// Isopixel.Render.SpriteInstance.PackCell).

layout(push_constant) uniform Push {
    vec2 origin;       // art pixel position of the viewport top-left
    vec2 viewport;     // device pixels
    float zoom;        // device pixels per art pixel
    float depthScale;  // 1 / IsoProjection.DEPTH_RANGE
    float depthBias;   // subtracted from every depth key (IsoProjection.DepthBiasAround)
    float sunR, sunG, sunB;       // linear sun colour (DayCycle)
    float ambR, ambG, ambB;       // linear ambient floor
    float holeX, holeY;           // player chest, art pixels
    float holeDepth;              // player depth key
    float holeOn;                 // 1 when the occlusion hole is active
    float holeRadius;             // hole radius, art pixels
    float holeMinAlpha;           // opacity in the clear core of the hole
    float dimBelow;               // cells on a level below this are lit x0.85 (player upstairs); 0 dims nothing
    float holeCellX, holeCellY;   // the player's cell, wrapped to 12 bits like Sprite.cell
    float holeLevel;              // the player's level
    float cursorX, cursorY;       // aim cursor, art pixels
    float cursorOn;               // 1 while aiming: a second hole at the cursor
    float sightX, sightY;         // cell of the sight window's top-left, wrapped to 12 bits
    float sightLevel;             // level the sight window is for
    float sightOn;                // 1 when line of sight shading is on
} pc;

// Wall slots (Isopixel.World.WallSlot) in Sprite.cell bits 28..29 and Sprite.cut bits 8..9.
const uint SLOT_NONE = 0u;
const uint SLOT_NORTH = 1u;
const uint SLOT_WEST = 2u;
const uint SLOT_POST = 3u;
const uint CUT_UNCUT = 255u;   // SpriteInstance.UNCUT

bool cellValid(uint cell) { return (cell >> 31) != 0u; }
int cellX(uint cell) { return int(cell & 4095u); }
int cellY(uint cell) { return int((cell >> 12) & 4095u); }
int cellLevel(uint cell) { return int((cell >> 24) & 15u); }
uint cellSlot(uint cell) { return cellValid(cell) ? (cell >> 28) & 3u : SLOT_NONE; }

// Difference of two 12-bit wrapped cell coordinates, -2048..2047.
int wrapDelta(int a, int b) { return ((a - b + 2048) & 4095) - 2048; }

// Screen y of the base of a wall's front face at art x (Isopixel.Render.SpriteInstance.CutBase): a north wall runs down to the right,
// a west wall down to the left, a post is a V under its anchor.
float cutBase(uint slot, vec2 anchor, float x) {
    float dx = x - anchor.x;
    float slope = slot == SLOT_NORTH ? 0.5 * dx : (slot == SLOT_WEST ? -0.5 * dx : -0.5 * abs(dx));
    return anchor.y + CUT_BASE_OFFSET + slope;
}
