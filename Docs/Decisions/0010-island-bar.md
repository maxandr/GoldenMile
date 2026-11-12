# 0010. The island bar is a sunken basin in a generated town, with a course designed by the planner

## Context
We want one bar that has to be earned: it stands on an island and players reach it by jumping across a
course of planks, posts and crates over water. A first try was a separate hand-tuned map
(`IslandBar.unity`, its own scene builder and a Gameplay `WaterRespawn`). It had no town around it (no map,
townsfolk, traffic, saucer), so it was a side level rather than part of the game. Towns are generated per game
(ADR [0006](0006-generated-towns.md), ADR [0009](0009-modular-town.md)), so the island has to come out of the
same seed as the rest of the town, fit whatever block the generator makes, and still be impossible to skip.

## Decision
- **The whole inner part of one block becomes a sunken basin.** [OrganicTownPlanner](../../Assets/Scripts/Town/OrganicTownPlanner.cs)
  (`OrganicTownSettings.islandBar`, on by default, needs `bars ≥ 2`; the island is one of the `bars`) picks a
  non-outer block whose inner circle is at least `IslandCourse.MinBlockRadius` (23.5 m) and gets no houses, park
  or other sites. The water is 4.2 m below the street (`IslandCourse.WaterBelowGround`) and 1.8 m deep, inside
  stone walls; the island (radius 15 m) rises back to street level, with the bar on a sidewalk apron.
- **The course cannot be skipped.** Every standable top is 0.5–2.4 m above the water, so at least 1.8 m below
  the bank (`Validate` demands ≥ `MinWallDrop`, 1.6 m) — out of reach of a jump from the street. A 1.7 m railing
  runs round the bank with one 2.4 m gap, the gate; stone stairs lead from there down to the pier, and the only way
  onto the island is a flight of stairs up its wall at the end of the course.
- **The course is planned as data in runtime code against the jump rules.** [IslandCourse](../../Assets/Scripts/Town/IslandCourse.cs)
  `.Design` (pure, `System.Random` only) lays a fixed sequence of pieces round the island along a path that blends
  from the bank to the middle of the water ring and on to the landing, solving each edge-to-edge gap; gaps ≤ 2.8 m
  (one 3 m sprint gap), rises ≤ 0.8 m, sweep ≤ 300° (otherwise the crates and the ramp are dropped and it retries,
  then the planner tries another start or block). `Validate` re-checks gaps, rises, wall drop, basin and island
  clearance and overlaps. The result is an [IslandPlan](../../Assets/Scripts/Town/IslandPlan.cs) in `TownPlan.island`
  (with `exists` as the flag, since Unity never keeps a serialized class field null);
  [IslandAssembler](../../Assets/Scripts/Town/IslandAssembler.cs) builds it, and the town ground gets a hole
  (`TownAssembler.BuildGroundWithHole`). With the setting off, the planner draws no random numbers for it, so
  old seeds give the same towns.
- **Respawn is an owner-only player component that reads the plan.** [PlayerWaterRespawn](../../Assets/Scripts/Player/PlayerWaterRespawn.cs)
  on `Player.prefab` (enabled for the owner by `PlayerNetwork.ownerOnly`) reads `TownLayout.Current.Plan.island`;
  a player who sinks into the basin teleports itself to the furthest checkpoint, the start or (after reaching
  the island) the exit outside the gate. This keeps owner-authoritative movement (ADR
  [0001](0001-owner-authoritative-player-movement.md)) and Town free of any Player reference.
- **The basin is Not Walkable for NPCs.** [TownNavMesh](../../Assets/Scripts/Npc/TownNavMesh.cs) marks the whole
  `Island` subtree Not Walkable, and [TownEntrances](../../Assets/Scripts/Npc/TownEntrances.cs) leaves the island
  bar out, so townsfolk, patrols and hooligans never path into the water or onto the course.
- **The island lot comes last among the bars.** It is appended after the street bars, so `lots` indices of the
  street bars and the generator's walk (which starts from the first bar) are unchanged; the spawn bar is never the
  island bar.

## Consequences
- The island bar needs a big block; seeds whose blocks are all too small fail an attempt and the planner moves on
  to the next sub-seed. The Town Generator's walk checks the gate is reachable on the NavMesh, runs `Validate` and
  raycasts every piece to confirm its collider top matches the plan.
- The water has no collider; falling in is the only failure, and the respawn depends on `TownLayout` being in the
  scene. The fixed-seed grid town (`Town.unity`, `TownPlanner`) has no island.
- The course uses Unity primitives and kit materials (`TownKit` "Island" materials, `M_Water`, `M_Sand`), and its
  lanterns are runtime lights registered with [DistantLights](../../Assets/Scripts/Town/DistantLights.cs).
- Changing jump tuning (`ThirdPersonPlayer` jump height or speed) means re-checking `IslandCourse`'s gap and rise
  limits.

## Rejected
- **A separate island scene** (the first version): no town systems around it, its own builder and respawn to keep
  in sync, and nothing to do with generated towns. Deleted.
- **A flat pond at street level with clearances**: players could hop from the bank onto the nearest pieces or
  the island; keeping every piece out of jump reach would leave a huge pond.
- **A pond hidden behind houses**: the block would still need entrances, and players could drop in from anywhere
  at its edge; a visible basin with a railing and one gate reads clearly and fits any block outline.
- **Designing the course in the editor only**: generated locations will be built at runtime from a seed on every
  client, so the design must live in runtime planning code.
- **Trigger colliders for the water and checkpoints**: the plan already knows the basin outline, water level and
  checkpoints, so the owner tests its own position against them; no extra physics objects to build, network or
  keep in sync.

Update 2026-11-12: the 4 tilted barrels between the crates and checkpoint deck 1 were removed from the course (and
`CoursePieceKind.Barrel` from the code); players found them too hard to land on.
