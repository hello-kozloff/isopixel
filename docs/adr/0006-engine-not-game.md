# 0006: Isopixel is an engine; games are samples and clients

Status: accepted (2026-12-11)

## Context

The prototype phase (M0 to M7.7) was planned and documented as an isometric survival game modelled on Project Zomboid,
with a game roadmap (NPCs, persistence, multiplayer). The owner's intent was different: Isopixel is an isometric engine on
BRUTAL for games of any kind (character action and shooters, RTS, turn-based tactics, colony sims). The isometric world and
the character's line of sight were the first test of the engine, not the start of a game. The game framing leaked into the
code: a closed `EntityKind {Player, Wanderer, Item}`, a visibility pipeline and shaders built around one player, a
571-line client that is the demo.

## Decision

- The product is the engine. The bundled town is `Sample.Character`, a test sample.
- The engine core holds what every isometric game needs. Genre or play-style rules (character visibility, building
  interiors, fog of war, items, follow camera) are modules a game opts into. Game rules live in samples and games.
- A feature enters the core only when at least two genres need it.
- Engine milestones E0 onward ([roadmap](../roadmap.md)) replace the game milestones M8 to M10. A milestone is done only
  when a sample uses the feature and headless tests cover it.
- Prototype measurements and findings stay valid. The reports were kept with a banner at first; on 2026-12-20 their lasting
  content moved into the knowledge base and the reports were removed (git history keeps them).
- E0 renames `Game.*` to `Isopixel.*`, moves the demo to `samples/`, introduces an app host and modules. No new features
  until the split is done.
- Single-player assumptions in the engine (listed in [architecture](../overview/architecture.md)) are debts with a milestone each.
- Every new genre gets a sample, which keeps the engine honest about genre neutrality.
