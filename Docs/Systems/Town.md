# Town, generation and walls

[Project map](../ProjectMap.md) · [Architecture](../Architecture.md) · [Runtime catalog](../Reference/Runtime.md) ·
[Builders and verification](../Reference/EditorTools.md)

Check the code before relying on exact numbers.

## Town location

Town location (modular, ready for generation — ADR
[Docs/Decisions/0009-modular-town.md](../Decisions/0009-modular-town.md))

Town Generator already bakes seeded towns in the editor. Building a new town at runtime for each game remains a
future step; the planners and assembler stay runtime-compatible, and the town is assembled from modules.

The modules are modelled in Blender (source:
[Art/Blender/GoldenMileTown.blend](../../Art/Blender/GoldenMileTown.blend), still laid out as the original
one-street town) and exported to [Assets/Art/Town/](../../Assets/Art/Town/) as `Town.fbx`, `Town_palette.json`
(material colours, emission and textures, plus point lights keyed by the `LIGHT_*` empties) and `Textures/`.
[Assets/Editor/TownKitBuilder.cs](../../Assets/Editor/TownKitBuilder.cs) (GoldenMile > Build Town Kit) creates the
URP materials and cuts the FBX into module prefabs in [Assets/Prefabs/Town/](../../Assets/Prefabs/Town/) (Bar,
House_N0..S4, EndBlock_E/W, Hospital, Prison, StreetLamp, Tree, Hydrant; each faces +Z with the pivot in the middle
of its front on the building line, its lights included) listed in `TownKit.asset`.
[Assets/Scripts/Town/](../../Assets/Scripts/Town/): `TownPlanner.Plan(settings, seed)` computes a
[TownPlan](../../Assets/Scripts/Town/TownPlan.cs) (data: street grid, 12 m plots, bars, one hospital and one prison
(`LotKind.Hospital/Prison`, each replaces `TownPlanSettings.CivicLots` = 3 neighbouring plots of a row, placed
apart; bars keep away from them), props, walls, spawn) and
[TownAssembler](../../Assets/Scripts/Town/TownAssembler.cs) builds it from the kit, generating the
street/ground/wall meshes; both are runtime code (no `UnityEditor`, no `UnityEngine.Random`) so clients can later
build the same town from a shared seed.
[Assets/Editor/TownSceneBuilder.cs](../../Assets/Editor/TownSceneBuilder.cs) (GoldenMile > Build Town Scene) bakes
it into [Assets/Scenes/Town.unity](../../Assets/Scenes/Town.unity) with a fixed seed (`TownSceneBuilder.Seed`,
`Settings`: 6 avenues, 3 cross streets, 296 plots, 16 bars, a hospital and a prison, 370 × 355 m; meshes in
[Assets/Art/Town/Generated/](../../Assets/Art/Town/Generated/)), plus a bartender per bar, fog, post-processing,
the camera, spawn point and the NetworkManager (no player: players are spawned over the network, see below).

Rendering a town this size: the camera's far plane is 180 m (the fog hides what is beyond) and
`TownKit.InteriorLayer` (layer `Interior`: bar interiors, patrons, bartenders, loose items, most of the draw
calls) is drawn only within `PlayerCamera.interiorDrawDistance` (60 m; `layerCullDistances`, set at runtime);
[DistantLights](../../Assets/Scripts/Town/DistantLights.cs) (added by
[PlayerCamera](../../Assets/Scripts/Player/PlayerCamera.cs)) switches off point lights over 70 m from the camera,
fading from 50 m (about a thousand lights cost URP ~4 ms of main thread otherwise).

Never edit the generated scene by hand; rerun the menu item.

Export with [Art/Blender/export_town_fbx.py](../../Art/Blender/export_town_fbx.py) (it bakes the axis conversion
into the FBX and patches a Blender exporter bug that rotates objects nested deeper than two levels; a plain File >
Export breaks the scene).

In the .blend, the root `GoldenMileTown` is organised into folder empties (`Bar/Bar_Exterior{,/FrontProps}`,
`Bar/Bar_Interior/{Structure,Counter,BackBar,Seating,Tables,Billiards,Lighting,Decor}`, `Houses`,
`Street/Props_Street/{StreetLamps,Trees}`), every module and every bar furniture item is its own object with its
pivot at the bottom centre, and every `LIGHT_*` empty is a child of the module it lights
([Art/Blender/split_town_props.py](../../Art/Blender/split_town_props.py) did that split; a new module type is a
new object in the .blend plus an entry in [TownKitBuilder](../../Assets/Editor/TownKitBuilder.cs)).

The hospital and prison (exterior only, like the houses) are modelled procedurally by
[Art/Blender/add_civic_buildings.py](../../Art/Blender/add_civic_buildings.py) (folder `Civic`; rerun it, then
export), which also adds their materials and lights to `Town_palette.json`; markers `Hospital_Entrance`/
`Prison_Gate` on the sidewalk in front of their doors (the prison gate is where a prisoner walks out). The prison yard is open walkable floor inside 5 m walls; a closed clerk booth right of the gate has a barred bail window ("BAIL $100", open bars, a bright warm light `LIGHT_Prison_booth`; the clerk sits at its middle with her head and shoulders in the opening) with markers `Prison_Window` (sidewalk in front of it), `Prison_Clerk` (stool seat) and `Prison_Cell_0..3` (yard floor), used by [Prison](../../Assets/Scripts/Npc/Prison.cs) and the [police](Gameplay.md#fines-arrests-and-the-prisons).

Blender object names are unique, so folders have distinct names (`Lights_BarInterior`, `Props_Street`, ...).

## Generated towns

Generated towns (ADR [Docs/Decisions/0006-generated-towns.md](../Decisions/0006-generated-towns.md))

For now the game is played in five fixed generated towns: GoldenMile > Bake Town Scenes bakes the seeds in
`TownGeneratorWindow.TownSceneSeeds` (1-5, each checked clean by the walk below) into `Assets/Scenes/Towns/Town_<seed>.unity`.

GoldenMile > Town Generator ([TownGeneratorWindow](../../Assets/Editor/TownGeneratorWindow.cs): seed, settings,
live map preview, Generate Town) bakes `OrganicTownPlanner.Plan(OrganicTownSettings, seed)` into
[Assets/Scenes/GeneratedTown.unity](../../Assets/Scenes/GeneratedTown.unity) with `TownSceneBuilder.Bake` (same
contents as Town.unity) and then walks it on the game's NavMesh
([TownNavMesh](../../Assets/Scripts/Npc/TownNavMesh.cs), shared with
[NpcSpawner](../../Assets/Scripts/Npc/NpcSpawner.cs)) from the first bar to every street bar, the hospital and the
prison (the island bar is checked from its gate), and on the sidewalks alone (as the townsfolk walk) between the
street spots in front of all of them, with `TownNavMesh.CanWalk` (see
[Characters](Characters.md) for why a single `CalculatePath` is not enough).

The planner warps and turns a lattice, keeps an uneven blob of it, merges some blocks, curves some streets
(`StreetSegment.bends`; junction arms/setbacks are computed by `TownPlan.ArmsAt`/`SetbackAt`, so streets, zebras,
lanes, sidewalk NavMesh boxes (`PedestrianArea`, rotated) and the map work at any angle), places the 8
bars, the hospital and 3 prisons where their footprint fits on a straight stretch (the prisons first, each as far
from the others as it can, at least 0.3 of the town's long side apart when there is room: `PrisonSpacing`), and fills the rest of every block's building
line with `HousePlan` outlines that [TownHouse](../../Assets/Scripts/Town/TownHouse.cs) builds with
[WallMesher](../../Assets/Scripts/Town/Walls/WallMesher.cs) when enabled (meshes not saved; only the street side
has windows). One of the bars can be the [island bar](#island-bar-generated-towns) in a sunken basin.

Geometry helpers: [PolyLine](../../Assets/Scripts/Town/PolyLine.cs).

The boundary wall is traced on a grid.

Rejoin: clients send a `JoinTicket` (player id + town seed) as connection data;
[PlayerPersistence](../../Assets/Scripts/Player/PlayerPersistence.cs) keeps a leaving player's
position/vitals/money/inventory in [PlayerSpawner](../../Assets/Scripts/Networking/PlayerSpawner.cs) and gives them
back on return; `UnitySessionConnection.PlayAsync` reconnects/rejoins the last game before matchmaking.

## Spline walls

Spline walls (ADR [Docs/Decisions/0005-spline-walls.md](../Decisions/0005-spline-walls.md); hand-drawn in the
sandbox, generated towns use them through [TownHouse](../../Assets/Scripts/Town/TownHouse.cs))

[Assets/Scripts/Town/Walls/](../../Assets/Scripts/Town/Walls/).
[SplineWall](../../Assets/Scripts/Town/Walls/SplineWall.cs) (GoldenMile > Create Spline Wall) turns the splines of
a `SplineContainer` (`com.unity.splines`) into [WallPath](../../Assets/Scripts/Town/Walls/WallPath.cs)s and
rebuilds on every change: a closed spline is a house with a roof (any outline, triangles included; Linear knots are
sharp corners), an open one a wall with its windows on the right of travel (`flip`).

Inspector: floors, bay width, brick, seed, chance of a blank bay; doors are the yellow balls in the Scene view
(each replaces the window of the nearest bay on the ground floor; a bay on a bend tighter than about 7 m radius has
no window or door and stays plain brick, because their flat panels would have the wall come through them).
[WallMesher](../../Assets/Scripts/Town/Walls/WallMesher.cs) is plain runtime code (no editor API, no
`UnityEngine.Random`, no Splines) and is used by generated houses through TownHouse: it sweeps the body and
mouldings with mitres and places kit sections per bay, bent along curves.

Doors open (ADR [Docs/Decisions/0007-townsfolk-lifecycle.md](../Decisions/0007-townsfolk-lifecycle.md)):
[WallMesher](../../Assets/Scripts/Town/Walls/WallMesher.cs) cuts only the wall's visible face over a door bay
(`DoorHalfWidth`/`DoorBottom`/`DoorTop`, matching the kit's `DOOR_*`) and places a `Vestibule_*` kit section
(little hall with a ceiling lamp) behind it, chosen from the bay's own seed; the door's leaf is the kit child
`Door_*_Leaf` (pivot on the hinge), which [TownHouse](../../Assets/Scripts/Town/TownHouse.cs)/[SplineWall](../../Assets/Scripts/Town/Walls/SplineWall.cs) put on an unsaved child with
[HouseDoor](../../Assets/Scripts/Town/Walls/HouseDoor.cs) (static registry, `Open`/`Close`/`Snap`, swings inwards,
the hall light is an inactive object until it opens; not networked).

The collision face is not cut, so players cannot go in.

Sections are modelled by [Art/Blender/make_wall_kit.py](../../Art/Blender/make_wall_kit.py) (`blender -b --python
Art/Blender/make_wall_kit.py`, Blender is [D:/Distr/Blender/blender.exe](../../../../Distr/Blender/blender.exe);
saves [Art/Blender/WallKit.blend](../../Art/Blender/WallKit.blend), exports
[Assets/Art/Town/WallKit/WallKit.fbx](../../Assets/Art/Town/WallKit/WallKit.fbx)), then GoldenMile > Build Wall
Kit makes [Assets/Prefabs/Town/WallKit.asset](../../Assets/Prefabs/Town/WallKit.asset)
([TownKitBuilder](../../Assets/Editor/TownKitBuilder.cs) calls it too, since it recreates the materials).

Draw in [Assets/Scenes/WallSandbox.unity](../../Assets/Scenes/WallSandbox.unity) (GoldenMile > Build Wall Sandbox),
not in `Town.unity`, which is regenerated.

## Irish pub (the spawn bar, `Lot.IsIrishPub`)

[Art/Blender/irish_pub.py](../../Art/Blender/irish_pub.py) (safe to rerun, then export and rebuild the town) models
its own furniture and dressing as `IrishPub_*` objects in the bar module: chairs, stools, two tufted booths around
`Table_03`/`Table_06`, a stone fireplace in place of the jukebox (`LIGHT_IrishPub_fire`), shamrock carpets, green
panelling (the base `Wainscot` shares a mesh and material with the floor, so it cannot be recoloured), bulb and ivy
garlands. `TownKitBuilder.DressIrishBar` removes `ReplacedInIrishBar` from the `IrishBar` copy, drops the garlands'
colliders and dims the interior lights; `IrishPub_*` is removed from the base `Bar`.

Objects moved by hand in this pub only are offsets in `TownKitBuilder.IrishBarOffsets`; litter moved by hand is in
`TownSceneBuilder.PlaceLitterByHand` (local to the spawn bar).

## Lighting and visibility

[DistantLights](../../Assets/Scripts/Town/DistantLights.cs) is local camera-side light culling. Defaults are a 70 m
draw distance with a 20 m fade and at most 160 enabled point lights; dense areas shrink the effective distance
smoothly. Runtime-created lights register through DistantLights.Register, including house vestibule lights. Inspect
the current serialized values before changing the budget.

[LampLightPlacement](../../Assets/Editor/LampLightPlacement.cs) gives street lamps and door lanterns the
see-through `M_LampGlass` (made by `TownKitBuilder.LampGlass` from `M_LampGlow`, not in the palette) and puts
their point light in the middle of the glass. [TownKitBuilder](../../Assets/Editor/TownKitBuilder.cs) uses it for
`LIGHT_Street_*` / `LIGHT_*_door` in town modules and [WallKitBuilder](../../Assets/Editor/WallKitBuilder.cs) for
the wall kit's door sections; vestibule ceiling lamps keep `M_LampGlow` and their position. Change these builders
and run GoldenMile > Build Town Scene (it rebuilds both kits and reloads the prefabs) instead of moving generated
lights by hand. `TownSceneBuilder` also sets the town Bloom to high-quality filtering with clamp 20, so tiny
over-bright pixels do not flicker as the camera moves.

Palette light intensities are multiplied by `TownKitBuilder.LightIntensityScale` (4). The PC renderer is Forward+,
so every light in range adds up on each surface, and the town volume adds +0.6 EV post exposure and Bloom (threshold
0.9). The bar interior (`LIGHT_BarIn_*`, about fifteen lights in one room) is therefore kept low: pendant lamps 0.65–0.8
with range 4.5 make warm pools over the tables, fills 0.45, neon/jukebox/TV lights 0.45–0.5; the table candles'
`LIGHT_BarIn_candle_*` empties have no palette entry, so they get no light and only glow through `M_Candle`. The bar's
neon materials have emission strength 5. Raise them with care: a few more units turn the room white.

## Island bar (generated towns)

Island bar (ADR [Docs/Decisions/0010-island-bar.md](../Decisions/0010-island-bar.md)); generated towns only, the
grid town (`TownPlanner`, `Town.unity`) has none.

**Planning.** With `OrganicTownSettings.islandBar` on (default; Town Generator toggle "Island bar") and `bars ≥ 2`,
`OrganicTownPlanner.ChooseIsland` (after the boundary, before the parks) sorts the non-outer blocks by the radius of
their inner circle (times a random 0.8-1) and tries `IslandCourse.Design` up to 4 times on each block whose radius is
at least `IslandCourse.MinBlockRadius` (23.5 m = island 15 + water 6 + bank 2.5); if none fits, the attempt fails
("no block big enough for the island bar") and the next sub-seed is tried. With the setting off nothing is drawn
from the random stream, so old seeds reproduce. That block gets no houses, parks or sites. The island bar is one of
`bars`: it is appended to `TownPlan.lots` after the street bars (`TownPlan.island.bar` is its index) and never
becomes the spawn bar. `PlantIsland` puts up to 5 trees on the back half of the island and a street lamp at each
front corner of the apron; `TownPlanner.AddStreetFurniture` keeps street props away from the gate as from a bar.

**Basin and course** ([IslandCourse](../../Assets/Scripts/Town/IslandCourse.cs); data in
[IslandPlan](../../Assets/Scripts/Town/IslandPlan.cs) as `TownPlan.island`, `HasIsland`/`exists`). The basin edge is
star-shaped round the island centre (48 rays, kept a 2.5 m bank from the block front); the water is 4.2 m below the
street and 1.8 m deep, the island radius 15 m, the bar's front 3.5 m inside the island wall, facing the end of the
course. The course starts where the basin comes closest to the block front and runs either way round: 11 stone steps
(1.6 m wide, 0.4 m tread, about 0.29 m rise) from the gate down the bank wall to a pier, then a plank, 3 crates, checkpoint deck 1, a 15° ramp and platform, a 4-board broken bridge, checkpoint
deck 2, a sprint plank across the 3 m gap, a landing deck and 11 steps up the island wall. Tops are 0.5-2.4 m above
the water, so at least 1.8 m below the street. `Design` solves edge-to-edge gaps (≤ 2.8 m, one 3 m sprint gap; rises
≤ 0.8 m), drops the ramp and then the crates when the course would sweep over 300° or fail, and `Validate` (also run
by the Town Generator) checks gaps, rises, wall drop (≥ 1.6 m), basin/island clearance and overlaps. Lanterns stand on
deck corners and about every 12 m beside the course; the railing follows the basin edge 0.4 m outside it, open 1.2 m
either side of the gate.

**Assembly** ([IslandAssembler](../../Assets/Scripts/Town/IslandAssembler.cs), called by
[TownAssembler](../../Assets/Scripts/Town/TownAssembler.cs), runtime-compatible) builds under a child `Island` of the
town: `Pond` (stone walls, sand floor, MeshCollider), `Water` (no collider), `IslandGround` (stone wall, grass top),
`Apron` (sidewalk slab at `TownPlan.SidewalkHeight`), `Course` (primitives with the `TownKit` island materials; the thin
supports have no collider), `Lanterns` (point lights
registered with [DistantLights](../../Assets/Scripts/Town/DistantLights.cs)) and `Railing` (one mesh, a 1.7 m
BoxCollider per segment). `TownAssembler.BuildGroundWithHole` replaces the ground quad by four box strips round the
basin's bounding rectangle (plus 2 m) and a `GroundRing` mesh between that rectangle and the basin edge. The bar
itself is an ordinary bar lot, dressed by the scene builder like the others.

**Respawn.** [PlayerWaterRespawn](../../Assets/Scripts/Player/PlayerWaterRespawn.cs) (owner only, reads
`TownLayout.Current.Plan`) tracks the furthest checkpoint deck reached (within 2.5 m, at most 0.3 m below its top)
and whether the island was reached (inside its radius at street height). A player inside the basin outline who sinks
0.6 m below the water is teleported (1 s cooldown, not while knocked down) to the exit outside the gate if they had
reached the island, else to the last checkpoint, else to the pier; `ThirdPersonPlayer.ResetVelocity` clears their
motion.

**Water and splash.** `Water` uses [M_Water](../../Assets/Art/Town/Materials/M_Water.mat) on the transparent URP shader
[Water.shader](../../Assets/Art/Town/Water.shader) (`GoldenMile/Water`): world-space scrolling procedural noise ripples
give the normal, fresnel blends the deep/shallow colour into a lighter sky tint, glints of the main light and of the
lanterns (Forward and Forward+), faint foam on the crests, fog; no textures, flat mesh. `TownKitBuilder.EnsureWaterMaterial`
switches the existing material to it without changing its GUID. [PlayerWaterSplash](../../Assets/Scripts/Player/PlayerWaterSplash.cs)
runs on every client (not owner only; the replicated transform is enough): when the player's position goes from above
`waterLevel` to below it inside `InPond`, at a downward speed of at least 1 m/s, it plays droplets, an expanding foam ring,
foam patches that drift out and settle for a few seconds, and the quiet placeholder `waterSplash` clip of the [sound bank](Gameplay.md#sounds) at the surface point (louder and bigger with the fall
speed; steps over 3 m in one frame, i.e. teleports, and a 0.5 s cooldown are ignored).

**NPCs and map.** [TownNavMesh](../../Assets/Scripts/Npc/TownNavMesh.cs) marks the `Island` subtree Not Walkable,
[TownEntrances](../../Assets/Scripts/Npc/TownEntrances.cs) skips the island bar, and
[TownMapTexture](../../Assets/Scripts/Town/TownMapTexture.cs) draws the basin as water, the island as park and each
course piece as wood.
