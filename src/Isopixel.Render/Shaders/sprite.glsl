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
    float wallThickness;          // wall top face depth on screen, art px (SceneView.WallThickness; the art's is CUT_BASE_OFFSET)
} pc;

// Wall slots (Isopixel.World.WallSlot) in Sprite.cell bits 28..29 and Sprite.cut bits 8..9.
const uint SLOT_NONE = 0u;
const uint SLOT_NORTH = 1u;
const uint SLOT_WEST = 2u;
const uint SLOT_POST = 3u;
const uint CUT_UNCUT = 255u;   // SpriteInstance.UNCUT
// Light of a cut wall's faces (shader only, no CPU replica): the cap band, its back edge, the front edge under it.
const float CUT_CAP_LIGHT = 1.3;
const float CUT_CAP_EDGE = 0.7;
const float CUT_FRONT_EDGE = 0.75;
// Colour of an opening's outline in a cut wall (linear, lit by the wall's light): a pale frame.
const vec3 CUT_OPENING_COLOR = vec3(0.8, 0.8, 0.78);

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

// Signed distance from a wall point to the part the cutaway removes (Isopixel.Render.SpriteInstance.CutDistance): negative inside it,
// positive on what stays. The removed part is everything more than 'stub' above the wall's base inside the screen window span.x..span.y,
// its two bottom corners rounded by 'radius', so the cut line rises from the stub through a quarter circle to a vertical edge.
float cutDistance(float x, float height, float stub, float radius, vec2 span) {
    vec2 q = vec2(min(x - span.x, span.y - x), height - stub);
    vec2 w = vec2(radius) - q;
    return length(max(w, 0.0)) + min(max(w.x, w.y), 0.0) - radius;
}

// Whether a removed point is part of the cut's cap, the top of the wall slab the cut lays open (Isopixel.Render.SpriteInstance.CutCap):
// 'd' is cutDistance there (negative). A slab is 'thickness' deep on screen at every height (the art's is CUT_BASE_OFFSET; the scene
// can draw walls thicker or thinner, pc.wallThickness), so along the cut line its top shows as a band that deep above the line. Where the cut rises into a vertical edge the band is the end face of the standing part, which the
// camera sees only on one side: a north slab's left end (its +x face), a west slab's right end (its +y face); a post shows both.
bool cutCap(uint slot, float x, float height, float stub, float radius, vec2 span, float d, float thickness) {
    if (d <= -thickness) return false;
    if (height <= stub + radius || slot == SLOT_POST) return true;
    bool left = x - span.x < span.y - x;
    return slot == SLOT_NORTH ? left : !left;
}

// Whether an art pixel centre at x, 'height' above a wall's base, lies on the 1 px outline just outside the wall's packed opening
// (Isopixel.Render.SpriteInstance.OpeningOutline): a north face runs right from anchor x - CUT_BASE_OFFSET, a west face left from
// anchor x + CUT_BASE_OFFSET, TILE_HEIGHT art px of screen x per cell.
bool openingOutline(uint opening, uint slot, float anchorX, float x, float height) {
    if (opening == 0u || (slot != SLOT_NORTH && slot != SLOT_WEST)) return false;
    float along = slot == SLOT_NORTH ? x - anchorX + CUT_BASE_OFFSET : anchorX + CUT_BASE_OFFSET - x;
    float left = float(opening & 255u) / 255.0 * TILE_HEIGHT;
    float right = float((opening >> 8) & 255u) / 255.0 * TILE_HEIGHT;
    float bottom = float((opening >> 16) & 255u);
    float top = float(opening >> 24);
    float outside = max(max(left - along, along - right), max(bottom - height, height - top));
    return outside > 0.0 && outside <= 1.0;
}
