# Project Zomboid camera and visibility references

The reference research behind the [character visibility](README.md), [building interiors](../building-interiors.md)
and [character camera](../character-camera.md) modules: 35 reference images and notes on how Project Zomboid does it.

Isopixel is an engine, not a Project Zomboid clone: these images document a genre convention, the art and rules of the
engine stay original.

**The "Isopixel then" column and every remark about Isopixel on this page describe the state before M7.5 (before the
2026-12-10 visibility rewrite), not the current engine.** For current behaviour read the module articles.

## Downloading the images

The images belong to their authors (The Indie Stone, mod authors, players) and are NOT kept in git:
`eng/fetch-pz-refs.sh` downloads them into `docs/modules/character-visibility/img/` (ignored by git). Only this
manifest is versioned.

Usage: `eng/fetch-pz-refs.sh`. It skips files that already exist; i.redd.it may answer 429 when hit too often, so
rerun later. Files are named `NN.<ext>` after the row number below.

Download notes: old `/blog/wp-content/uploads/` links redirect to `/blog/content/uploads/`; imgur serves the picture
only to curl or wget; the pzfans `.webp` arrives as an octet stream; i.redd.it may answer 429 to frequent requests.

## Shared geometry

Project Zomboid and Isopixel use the same proportions: a 64x32 tile and a 96 px level, so one level up is (x+3, y+3)
on screen. The PZ rules therefore carry over one to one.

## Situation mapping (PZ vs Isopixel before M7.5)

| Situation | PZ | Isopixel then | Gap |
| --- | --- | --- | --- |
| Inside, one storey | S/E walls between the camera and the player's room (plus visible rooms within 1.5 cells ahead) are cut to the ankles, ends rounded. A wall is cut if a cell up to 3 diagonals behind it belongs to such a room | One closed room (radius 24), front walls dithered to 31% | Noise instead of a cut; open and large rooms switch the feature off |
| Behind a building | A building whose storeys cover the player's projection (+3,+3 per level) collapses: walls to stubs, upper part hidden | 160 px circle at the chest | Only the player is visible |
| Street | Neighbouring roofs stay, only the building in the way is cut | Everything solid plus the circle | Southern houses block the street |
| Upper floor | The upper part is hidden only for the player's own building, the level below is darkened x0.85 | Global cut: no building has floors above the player | Neighbours are sliced off, no depth |
| Stairs | The upper floor appears on arrival | Whole Level, fine | Keep |
| NPCs | LOS: canSee (144 degree cone, 3.5 cell circle), seen memory, alpha fade | Outside, everything under a roof is hidden, popping without a fade | Cannot see through a door, no cone and no fog |
| Windows | Transparent to LOS; peeking at a window cuts the wall | No windows | No information from outside |
| Small occluders | Small stencil at the player (plus the cursor while aiming), alpha 0.25..0.66 | One large circle for everything | Wrong radius and rule |
| Camera | Hard follow with a Y offset, aim pan toward the cursor (dead zone min(w,h)/3) | Exponential follow, integer zoom | No look ahead and toward the cursor |

## Images (35 URLs, all answered HTTP 200 during research)

Situations: 1 inside, one storey; 2 behind a building (stencil); 3 upper floor; 4 street, in front of a house; 5 large
building; 6 trees; 7 LOS, cone, night; 8 windows and doors; 9 B42 changes. V = the image was viewed, C = described
from its caption.

| # | URL | Sit. | What it shows | Source |
| --- | --- | --- | --- | --- |
| 1 | https://projectzomboid.com/blog/content/uploads/2017/07/cutaway.jpg | 1 | V. 2017 concept: a wall bends down to a stub at ankle height | store.steampowered.com/news/app/108600/view/2564086801875117035 |
| 2 | https://projectzomboid.com/blog/content/uploads/2017/06/Wall-Tile-Transitions.jpg | 1 | V. Diagram of W and N walls: whole, transitions t1/t2, cut | .../view/2564086801851574979 |
| 3 | https://i.imgur.com/1y7g3qh.jpg | 1 | C. First shader cut in the engine (2018), walls down to the ankles | .../view/2416641943173574462 |
| 4 | https://i.imgur.com/qxPRTU0.gif | 1 | C. WIP: front walls down to the skirting board, rounded corners rise to full height | .../view/2417771014049114514 |
| 5 | https://i.ytimg.com/vi/QevqmPi_Jv8/maxresdefault.jpg | 1 | V. B40, rain: roof removed, no front walls, dithered stencil edge on the outer wall | Nightzedding (video) |
| 6 | https://i.ytimg.com/vi/2RLZrfTJ0bg/maxresdefault.jpg | 1,7,9 | V. B42: roof hidden, S/E walls cut to the floor, translucent door, black LOS shadows from walls | .../view/5124582150157099395 |
| 7 | https://raw.githubusercontent.com/armakupub/PeekAView/main/screenshots/3_stairs_collage.jpg | 1,3 | V. 42.21, the OFF halves = vanilla: wall stubs with rounded ends, the upper floor is not drawn while climbing | github.com/armakupub/PeekAView |
| 8 | https://pzfans.com/static/uploads/walls-fade/wall-fade-rule.webp | 1,4 | V. Outside: roof and all walls; in the living room its S/E walls are stubs; in the bedroom its walls drop and the living room walls come back | pzfans.com/project-zomboid-walls-not-disappearing/ |
| 9 | https://clan.akamai.steamstatic.com/images/4460946/c32100af5936a5236c5c7d00c682c88471d3ac4d.png | 1,9 | V. One living room with the cut: B41, B42 with a lamp, B42 with lamps and light | .../view/5742731639330713339 |
| 10 | https://i.imgur.com/bXt79Qq.png | 2 | C. 2018 Sims-style cut WITH a dithered circle around the player | .../view/3244179105160441376 |
| 11 | https://i.imgur.com/NBZ4x0m.png | 2 | C. The same scene WITHOUT the circle | same source |
| 12 | https://i.ytimg.com/vi/0Jds8yeTvxs/maxresdefault.jpg | 2,5 | V. B40, warehouse by the stairs: transparent stencil area around the player | Nightzedding (video) |
| 13 | https://i.redd.it/gj0p0n8ls7gh1.png | 2,4 | V. 42.20: a building between the camera and the play area keeps its roof, a zombie is half covered | reddit.com/r/projectzomboid/comments/1va5ft0 |
| 14 | https://projectzomboid.com/blog/content/uploads/2017/06/deffothisone.png | 4 | V. B38 street: shops and neighbouring roofs stay, dark patches of unseen areas | .../view/1904307386969986121 |
| 15 | https://i.ytimg.com/vi/jvlOiAdgPE0/maxresdefault.jpg | 4 | V. B38.4 West Point street: near roofs visible, out of sight darkened | House of Fuels (video) |
| 16 | https://raw.githubusercontent.com/armakupub/PeekAView/main/screenshots/1_wall_comparison.jpg | 4,6 | V. 42.21 vanilla on the left: player in the street, buildings whole with roofs, the tree by the player has a dithered crown | github PeekAView |
| 17 | https://projectzomboid.com/blog/content/uploads/2017/11/a.jpg | 4,8 | V. 2017 culling test from the pavement: dark flat roof, windows with empty interiors | .../view/2140760316591170030 |
| 18 | https://projectzomboid.com/blog/content/uploads/2017/11/ChrisWafter.jpg | 3 | V. Player on an upper floor; the level below is drawn and darkened | .../view/2163281492520527858 |
| 19 | https://images.steamusercontent.com/ugc/1840279622917893457/997A31A881135339C83D55675B5BC859A38513BD/ | 3,7 | V. B41 night, 2nd floor of a warehouse: front walls cut, the rest dark blue | steamcommunity.com/app/108600/discussions/6/3198114775611781426/ |
| 20 | https://i.redd.it/m368hepw4fih1.png | 3,6 | V. 42.20, 2nd floor of a shop: front walls cut, the street below visible, crowns as dithered outlines | reddit .../comments/1vk246n |
| 21 | https://i.ytimg.com/vi/sagb4sDQzJU/maxresdefault.jpg | 5,7,9 | V. B42 restaurant: building opened completely, all rooms visible, LOS rays from the doors | .../view/5124582150157099395 |
| 22 | https://i.ytimg.com/vi/9_0TiPQ-JQA/maxresdefault.jpg | 5,7,9 | V. B42 school corridor: side rooms and unseen areas black | .../view/4235074931848019501 |
| 23 | https://i.imgur.com/Zvcen1x.jpeg | 5,7 | C. B41 police station: only the current field of view is visible | steamcommunity.com/app/108600/discussions/0/588433527532514874/ |
| 24 | https://i.imgur.com/vkQcQRU.jpeg | 5,9 | C. B42 the same station: all visited rooms stay lit | same source |
| 25 | https://i.redd.it/30fi2s0elh8e1.png | 5,9 | V. B42 night: all explored rooms of the house visible ("x-ray"), front walls cut | reddit .../comments/1hkayre |
| 26 | https://i.redd.it/5ps9btyflh8e1.png | 5,7 | V. Comparison: only the bathroom with the player is visible, the rest of the house is black | same source |
| 27 | https://raw.githubusercontent.com/armakupub/PeekAView/main/screenshots/2_tree_comparison.jpg | 6 | V. 42.21 driving: vanilla cuts all large tree crowns on screen | github PeekAView |
| 28 | https://images.steamusercontent.com/ugc/13607881997666976382/89BFC0176385B43E7149EDA20977807A0C3AF7CF/ | 6 | V. TreeZ ViZibility mod: trees removed around the road and the player, LOS shadow beyond | steamcommunity.com/sharedfiles/filedetails/?id=3455053839 |
| 29 | https://i.imgur.com/du8chff.jpeg | 6,7 | V. B41 in the forest: visible cone, darkened outside it | Steam thread above |
| 30 | https://i.ytimg.com/vi/hdklsRfi8zc/maxresdefault.jpg | 7,9 | V. New B42 cone: solid black outside the cone | .../view/5519792046249003364 |
| 31 | https://i.imgur.com/lpUPnhk.jpeg | 7,8 | C. B41 view from a window: outside darkened beyond LOS | Steam thread above |
| 32 | https://i.imgur.com/YsNzbjE.jpeg | 8,9 | C. B42 the same view: outside is light, explored rooms lit | Steam thread above |
| 33 | https://images.steamusercontent.com/ugc/9816421351837722609/9B4F17BC88484648E0D65C8088C9E400CC191894/ | 7 | V. Fog of War Restored mod: unseen is black, unexplored houses are only dark roofs | .../filedetails/?id=3778210254 |
| 34 | https://projectzomboid.com/blog/content/uploads/2026/07/blog-01-lighting.jpg | 7,9 | V. 42.20 night: patio in neon light, dark surroundings | projectzomboid.com/blog/features-overview-build-42-20/ |
| 35 | https://clan.akamai.steamstatic.com/images/4460946/3b14a77a54d6b7023d8116f54a2c20d82c3de889.png | 7,9 | V. B42 park at night: pools of street lamp light | .../view/5742731639330713339 |
## How PZ does it

Sources: decompiled 41.78 and 42.20.2, pz-rs, PeekAView, Steam news. The exact values below come from code; "unclear"
means the source did not confirm it.

### Wall cut

- Walls are cut to the ankles, not dissolved. The `CircleStencil` shader takes masks from `media/wallcutaways.png`; the
  mask cell is chosen by the cut flags of the square and its 4 neighbours (shapes of corners and ends). Flags are per
  square and per player: 1 = N cut, 2 = W cut. A south wall is stored as the N of cell y+1, an east wall as the W of cell
  x+1 (the same in Isopixel).
- Inside (`SetCutawayRoomsForPlayer`): squares within radius 1.5 of the player on their level, seen and ahead
  (forward . offset > 0), give the cut rooms. A wall is cut if a square up to 3 diagonals behind it is in such a room
  (B41: and it has been seen; B42: a mask of visible squares behind each wall segment).
- Outside, collapse: the player's square is projected up the levels (+3,+3 per level, about 14 cells SE). A building
  whose floors cover the projection collapses: walls within its bounds+1 are cut, upper levels hidden. B42 adds points
  of interest: a 10x10 raster around the player, band |dy-dx| < 4.5, without the NW quadrant; squares in LOS, outside or
  in the player's building, also collapse buildings in front of them. B41 also collapses a building covering the nearest
  visible zombie.
- Fences: cut if a visible point of interest is behind them (6 cells for the player, 3 for others).
- Window peek: outside, facing an adjacent window or door with a clear line, the room behind becomes a cut room and 2
  wall cells in front of the player are cut.
- Alphas (B42): cut door or window 0.4; window by distance from 0.75 near down to 0.1 at 5 cells; object on a cut wall
  0.25 (0 if unseen); open door 0.6.
- Recompute (B41): on a change of square, half square, 8-way facing, or a forward turn of more than 11 degrees.
- B42 42.3: the interior of a cut building is black if the player is farther than 10 cells. 42.13: walls are not cut when
  aiming at buildings.

### Circle (stencil)

- B41: `mask_circledithernew.png`, a dithered circle at the screen centre affecting walls and doors of the player's level
  and trees. Size unclear. B42: `mask_transparency_player.png` at the player plus `mask_transparency_cursor.png` at the
  aim cursor while aim is held.
- Furniture in front of the player (B42): up to 3 diagonals SE, intersecting a 64x128 player box: alpha 0.66, hanging
  objects 0.25, smooth return.

### Storeys

- B38+: levels above the player are hidden ONLY for the current building. The old global mode stayed only as a low-spec
  option with a 60 frame delay.
- B42: basements, z < 0 means nothing above; at the top of stairs the level above is shown; a roof at the player's level
  that covers them has alpha 0.05.
- Levels below the player are darker: light x0.85.

### Trees

SE of the player (x >= px and y >= py), player outdoors, box intersecting the stencil: alpha down to 0.25 inside the
stencil (B42: 0.15 outdoors, 0.05 indoors), step 0.045 per frame at 30 fps.

### LOS and vision

- A native library on its own thread, 15 Hz, double buffered. Per square and player 3 bits: seen = 1, canSee = 2,
  couldSee = 4. couldSee is a 360 degree line; canSee adds the cone.
- The line steps along the major axis from the square centre, with a 3x3x3 neighbour blocking matrix from walls. Closed
  windows are transparent; closed doors block (except glass ones); curtains block; a diagonal needs both orthogonal
  passes.
- Cone: B42 nominally 144 degrees, clamped to 18..180, minus 126 x darkness; Eagle Eyed +36 x daylight; smoothing lerp
  0.033 per frame. 360 degree perception radius: B41 2 cells, B42 3.5. Up to 10 squares within 2 cells ahead are forced
  visible.
- Drawing: B41 darkens tile light; B42 draws a visibility polygon (shadow triangles outside the cone and shadows of 70
  squares behind walls, half resolution, blurred) so that the chunk cache is not invalidated. Never seen is black; seen is
  stored.
- A character is hidden (target alpha 0) if farther than the view range or the square is not canSee (couldSee within the
  perception radius counts). Otherwise a threshold on light, angle and distance. Alpha moves smoothly to the target.

### Camera

- Hard follow with a Y offset of -56 px at scale 2 (Isopixel: 20 art px to the chest). Aim pan (the
  PanCameraWhileAiming option): offset = mouse minus centre, dead zone min(w,h)/3, working band up to min(w,h)/2,
  smoothing about 1.4 s, return about 0.15 s.
- Zoom: 250, 225, 200, 175, 150, 125, 100, 75, 50 percent, smooth 0.006 per frame. Auto zoom indoors and under threat.
  Isopixel keeps integer steps (pixel perfect).

### Performance

- B41: stacks and cutaway are recomputed only on a dirty counter; `CullFullyOccludedSquares` with 500+ squares on upper
  levels.
- B42: 8x8 chunk textures per level with baked depth, rewritten only when light, cutaway or objects change; an occlusion
  grid of the highest covering level per square.
