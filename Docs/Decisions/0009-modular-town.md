# 0009. The town is a plan assembled from modules (ready for generated locations)

## Context
The first town was one Blender scene (one street, one bar) exported as a single FBX and dropped
into the scene. The game needs a bigger town with several bars now (8), and **later the
locations will be generated automatically: a new town every game**. A hand-modelled town cannot
be generated, and a town baked into one FBX cannot be rearranged.

## Decision
Split "what the town is" from "what it is made of":
- **Kit** ([TownKit](../../Assets/Scripts/Town/TownKit.cs), [Assets/Prefabs/Town/](../../Assets/Prefabs/Town/)): modules cut out of `Town.fbx` by [TownKitBuilder](../../Assets/Editor/TownKitBuilder.cs)
  — bar, 9 houses, 2 end blocks, street lamp, tree, hydrant. Every module faces +Z (its street),
  pivot in the middle of its front on the building line; its lights are part of the module
  ([Art/Blender/split_town_props.py](../../Art/Blender/split_town_props.py) puts each `LIGHT_*` empty under its module). New building
  types are added by modelling them in the .blend as their own object and listing them in
  [TownKitBuilder](../../Assets/Editor/TownKitBuilder.cs).
- **Plan** ([TownPlan](../../Assets/Scripts/Town/TownPlan.cs)): plain data — street segments, junctions, plots (kind, variant, position,
  facing), props, boundary walls, spawn point. `TownPlanner.Plan(settings, seed)`
  computes it: a grid of avenues and cross streets, rows of 12 m plots, bars placed far apart,
  house variants, hydrants and the start bar all picked from the seed. Same seed → same town.
- **Assembly** ([TownAssembler](../../Assets/Scripts/Town/TownAssembler.cs)): plan + kit → GameObjects, plus generated meshes for the
  streets, ground and walls. Plain runtime code (no editor API; the editor only passes its own
  instantiate function).

**Today** the seed is fixed (`TownSceneBuilder.Seed`) and the town is baked into
[Assets/Scenes/Town.unity](../../Assets/Scenes/Town.unity) in the editor, so the bartenders can stay in-scene
NetworkObjects and
nothing changes for networking.

## Path to generated locations (not done yet)
1. The server picks a random seed per game and replicates it (e.g. a `NetworkVariable<int>` on an
   in-scene object, or the session properties) before anything else spawns.
2. Every client runs `TownPlanner.Plan(settings, seed)` + `TownAssembler.Build` itself on
   connect: the plan is deterministic (`System.Random(seed)`, no `UnityEngine.Random`, no
   dictionary order, no float-sensitive branching on client data), so all clients build the
   same town. Only the seed travels over the network, never geometry.
3. Things that must be networked become prefabs spawned by the server at plan positions:
   the bartender (now in-scene, placed per bar by `TownSceneBuilder.AddBartender`) turns into a
   network prefab spawned at each bar's `NPC_Bartender`; spawn point, NPC NavMesh
   ([NpcSpawner](../../Assets/Scripts/Npc/NpcSpawner.cs) already bakes at runtime) come from the plan; traffic samples its own vehicle NavMesh (ADR 0003).
4. The scene keeps only the camera, lights/atmosphere and the NetworkManager.
5. Other location types (a harbour, a highway…) are other planners producing the same
   [TownPlan](../../Assets/Scripts/Town/TownPlan.cs) data, or new plot/prop kinds in it.

Rules that keep this path open: do not hand-edit the generated scene (rerun the builder);
do not reference a specific house or bar instance from code — find things through the plan or
through markers inside modules (`NPC_Bartender`, `BarCounter`, `LIGHT_*`); keep
[TownPlanner](../../Assets/Scripts/Town/TownPlanner.cs)
and [TownAssembler](../../Assets/Scripts/Town/TownAssembler.cs) free of `UnityEditor` and of `UnityEngine.Random`.

## Consequences
- The town is 274 × 237 m: 4 avenues, 2 cross streets, 148 plots (8 bars, a hospital and a prison,
  each of those two covering 3 plots), 20 end blocks.
- ~490 realtime point lights (each bar has 29). Fine with Forward+ on PC; mobile or a bigger
  town will need light culling by distance or baked lighting.
- Bars are identical inside; variety comes from position only until there are more bar modules.
- Houses are hollow shells (only the bar has an interior), as before.

## Rejected
- Modelling the big town by hand in Blender: no path to generation, and every change means
  re-exporting a huge FBX.
- Generating at runtime right away: needs the bartender to become a spawned prefab and a seed
  handshake before players spawn; not needed for "a bigger town now".
