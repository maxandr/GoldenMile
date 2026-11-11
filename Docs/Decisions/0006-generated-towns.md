# 0006. Generated towns: a warped street graph, kit buildings where they fit, line houses everywhere else

## Context
Towns are to be generated per game (ADR 0009). The first generator test: 8 bars, a hospital and a
prison like the ones we have, the rest of the houses built along a line (ADR 0005), a town that is
neither rectangular nor square, every bar reachable from every other on foot, a button in the
editor, and the M map following the generated town. Players must be able to leave and come back.

## Decision
- **`OrganicTownPlanner.Plan(settings, seed)`** (runtime code, `System.Random`, no editor API)
  produces the same [TownPlan](../../Assets/Scripts/Town/TownPlan.cs) data as [TownPlanner](../../Assets/Scripts/Town/TownPlanner.cs). A 12 × 12 lattice is warped by sine waves and
  noise and turned; an uneven blob of its cells is kept (grown from the middle with a lumpy radius,
  no cells touching only at a corner, holes filled, rejected if it fills more than 80 % of its
  bounding box); random inner edges are removed so neighbouring blocks merge; nodes where a street
  only bends slightly are dissolved into curves; some streets swing gently between straight stubs.
  A layout with a dead end, a junction angle under 52° (65° for a bend), a street too short or a
  block too narrow is thrown away and the next attempt (same seed, next sub-seed) is made.
- **Connectivity by construction:** a block is a face of the street graph, and merging two blocks
  removes an edge between two faces, which never disconnects a planar graph. `TownPlan.AllStreetsConnected`
  checks it again, and the generator walks the baked town on the game's NavMesh from the first bar
  to every bar and to the doors of the hospital and prison.
- **Streets of any angle:** `StreetSegment.bends` holds a polyline; junction arms and their setbacks
  are computed from the streets (`TownPlan.ArmsAt`/`SetbackAt`), so sidewalk corners, zebras, lanes
  ([TrafficNetwork](../../Assets/Scripts/Vehicles/TrafficNetwork.cs)), sidewalk NavMesh areas (rotated `PedestrianArea` boxes) and the map follow
  any junction. The old grid planner uses the same code.
- **Buildings:** the blocks are walked round (always the next street on the left); the bars,
  hospital and prison go where their straight footprint fits on a straight stretch of a block's
  building line, kept away from other streets; the bars are spread apart (farthest point, ≥ 40 m).
  Everything else on the building line is cut into 14-26 m `HousePlan`s (cuts never fall near a
  corner, so corner houses wrap round it), each an outline from its front back into the block,
  shrunk until it does not overlap anything. One inner block can become a park.
- **Line houses at runtime:** [TownHouse](../../Assets/Scripts/Town/TownHouse.cs) builds its house with [WallMesher](../../Assets/Scripts/Town/Walls/WallMesher.cs) when enabled (only
  the street side gets windows and doors, `WallPath.Run.blind`); the scene stores only the
  outlines. Baking 160 houses would be ~3.4 M vertices of mesh assets.
- **The boundary wall** is traced on a 2 m grid: everything within 26 m behind the building line of
  any street, with notches narrower than 16 m closed (a distance transform), then simplified.
  Offsetting the streets' outline grew loops at every curve.
- **Editor:** GoldenMile > Town Generator: seed, settings, a live preview of the M map, and
  Generate Town, which bakes [Assets/Scenes/GeneratedTown.unity](../../Assets/Scenes/GeneratedTown.unity) with `TownSceneBuilder.Bake`
  (the same scene contents as Town.unity, people in the bars included) and walks it.
- **Coming back:** the client sends a `JoinTicket` (player id + town seed) as connection data.
  The server refuses a client with another town; [PlayerPersistence](../../Assets/Scripts/Player/PlayerPersistence.cs) keeps a leaving player's
  position, vitals, money and inventory in [PlayerSpawner](../../Assets/Scripts/Networking/PlayerSpawner.cs) by player id and gives them back when
  the same player connects again (also if the old connection is still being timed out). `PlayAsync`
  first reconnects to a session the backend still counts the player in, then rejoins the last
  game they left, if it still exists, and only then matchmakes.

## Consequences
- Clients still load the baked scene: generating per game at runtime needs the in-scene
  NetworkObjects (bartenders, patrons, boards, bins, recyclers) to become spawned prefabs
  (ADR 0009's path). The seed check in the ticket already keeps clients on the same town.
- Line houses have no shop fronts, fire escapes or roof furniture yet (WallKit), and the bars,
  hospital and prison only stand on straight stretches.
- What a player left with is kept only while the host's game runs.
