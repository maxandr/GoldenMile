# Art style and editor tools

[Project map](../ProjectMap.md) · [Architecture](../Architecture.md) · [Blender scripts](../Reference/Blender.md) ·
[Builders and verification](../Reference/EditorTools.md)

Check the code before relying on exact numbers.

## Art style

The target look is the concept art in the repo root ([Characters.png](../../Characters.png) and the three
bar/street images): chunky cartoon shapes, soft bevels, saturated warm colours.
[Art/Blender/restyle_town.py](../../Art/Blender/restyle_town.py) (`blender -b Art/Blender/GoldenMileTown.blend
--python Art/Blender/restyle_town.py [-- only=bottles,street,...]`, safe to rerun) rebuilds the town props in that
style from the primitives in [Art/Blender/toon.py](../../Art/Blender/toon.py) (lathe, rounded box, lumpy blob,
torus, curved label slab; metre UVs, [mesh_cleanup](../../Art/Blender/mesh_cleanup.py)): bottles (5 shapes,
glass/cap/label/emblem picked per object name), trees, street lamps, hydrant, bar stools, chairs, tables, mugs,
candles, hanging lamps, beer taps, pool tables (six real pockets: felt, cushions, rails and body are cut with
`toon.Part.carve`, a closed cup under each hole holds the balls, and the table's MeshCollider has the same holes;
the felt is at the height of the balls' underside), and (groups `bar`, `front`, `pool`) the counter, back shelf
(board tops kept: the bottles stand on them), back counter, register, jukebox, TV, pictures, coat rack, dartboard
body, back door, pillars, ceiling beams, wall shelf, plant, the GOOD BEER neon, the planter/bench/can in front, the
pool balls and cue (these keep their mesh names, which ItemPrefabBuilder looks up; the original is renamed
`<name>_orig`).

It only swaps the mesh data of the existing objects (each keeps its name, transform, pivot and size; the original
mesh stays in the .blend as a fake-user `orig_mesh` and every run builds from it) and adds its new materials to
`Town_palette.json`.

Then export and rebuild the town. **Buildings:**
[Art/Blender/restyle_buildings.py](../../Art/Blender/restyle_buildings.py) (`[-- only=houses,ends,bar]`, safe to
rerun, same `orig_mesh` scheme) rebuilds the houses, end blocks and the bar shell/facade procedurally in that style
(rusticated plinth, quoins, framed 2x2 windows with stone sills and lintels, curtains, flower boxes, AC units,
bracketed cornice, striped scalloped awnings, stoops, fire escapes, chimneys, water tanks); floors, brick,
shop/door, awning colour and fire escape come from the old mesh, the front wall stays on y = ±7.6 and the width on
the plot, a door house's `LIGHT_*_door` moves to its new lamp.
[add_civic_buildings.py](../../Art/Blender/add_civic_buildings.py) uses its pieces for the hospital and prison.

Every rebuilt building has a plain-box child `<name>_Collider`; `TownKitBuilder.UseCollisionMeshes` makes it the
module's only collider (no renderer) and removes the detailed mesh's MeshCollider, so walls are flat to walk along
and the runtime NavMesh bakes from boxes.

**Editor tools** ([Assets/Editor/Tools/](../../Assets/Editor/Tools/), copied from the ProjectX project): Alt-drag
duplicate, Drop To Ground (End), temporary pivot (Alt+middle-drag, Alt+Z clears), fullscreen Game view (GoldenMile
> Fullscreen Game View, F11), Space toggles the animation preview, click-to-scrub on Animator transition timelines.
[EditorInternals](../../Assets/Editor/Tools/EditorInternals.cs) holds the reflection helpers the last three use.
