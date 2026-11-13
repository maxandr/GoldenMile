# Blender script catalog

[Project map](../ProjectMap.md) · [Art pipeline](../Systems/ArtPipeline.md) ·
[Characters](../Systems/Characters.md)

## Art pipeline (Art/Blender)
Details: [Docs/Systems/ArtPipeline.md](../Systems/ArtPipeline.md),
[Docs/Systems/Characters.md](../Systems/Characters.md) and the `character-pipeline` skill. Run as
`blender -b Art/Blender/<file>.blend --python Art/Blender/<script>.py [-- args]`.

**Mandatory rules:** export the town only with [export_town_fbx.py](../../Art/Blender/export_town_fbx.py) (plain
File > Export breaks it); every downloaded/generated model goes through
[mesh_cleanup.py](../../Art/Blender/mesh_cleanup.py) `clean(obj)` first (any new import script must call it).

| Script | Role |
|---|---|
| [mesh_cleanup](../../Art/Blender/mesh_cleanup.py) | `clean(obj)`: merge duplicate verts, drop loose verts/edges and degenerate faces, fill holes, recalc normals |
| [toon](../../Art/Blender/toon.py) | Primitive builders (lathe, rounded box, ...) for the chunky stylised props |
| [fbx_bake_fix](../../Art/Blender/fbx_bake_fix.py) | Patches Blender's FBX exporter axis-conversion bug for nested objects |
| [export_town_fbx](../../Art/Blender/export_town_fbx.py) | Exports GoldenMileTown to [Assets/Art/Town/Town.fbx](../../Assets/Art/Town/Town.fbx) |
| [split_town_props](../../Art/Blender/split_town_props.py) | Splits the town into self-contained kit modules (lamps, trees, hydrant, lights) |
| [restyle_town](../../Art/Blender/restyle_town.py) | Restyles town props to the GoldenMile look (swaps mesh data) |
| [restyle_buildings](../../Art/Blender/restyle_buildings.py) | Rebuilds houses, end blocks and the bar in the GoldenMile look |
| [add_civic_buildings](../../Art/Blender/add_civic_buildings.py) | Hospital and Prison modules (prison: yard, clerk booth with the bail window, markers for gate, window, clerk and cells; runs mesh_cleanup on the Prison mesh) |
| [irish_pub](../../Art/Blender/irish_pub.py) | The Irish pub's own furniture and dressing (`IrishPub_*`) |
| [move_bar_table](../../Art/Blender/move_bar_table.py) | Moves the table in front of the bar door between the pool tables |
| [add_football_tv](../../Art/Blender/add_football_tv.py) | Bar football TV and screen quad |
| [add_cans_recycler](../../Art/Blender/add_cans_recycler.py) | Beer can, crushed can, can recycler, street trash bin |
| [make_tree](../../Art/Blender/make_tree.py) | Standalone tree and lit preview |
| [make_wall_kit](../../Art/Blender/make_wall_kit.py) | Wall sections for [SplineWall](../../Assets/Scripts/Town/Walls/SplineWall.cs); writes [Assets/Art/Town/WallKit/WallKit.fbx](../../Assets/Art/Town/WallKit/WallKit.fbx) |
| [make_cane](../../Art/Blender/make_cane.py) | Patrol granny's cane → [Assets/Art/Characters/Grandma/Cane.fbx](../../Assets/Art/Characters/Grandma/Cane.fbx) |
| [make_stick](../../Art/Blender/make_stick.py) | Street hooligans' wooden club (held item and pickup) → [Assets/Art/Items/Stick.fbx](../../Assets/Art/Items/Stick.fbx) |
| [rig_meshy_character](../../Art/Blender/rig_meshy_character.py) | Cleans and rigs a Meshy character (21 humanoid bones, fingers, weights) |
| [add_fingers](../../Art/Blender/add_fingers.py) | Finger bones measured from the mesh, splits Hand weights |
| [align_feet](../../Art/Blender/align_feet.py) | Aligns Foot/Toes bones with the real feet, re-splits weights |
| [rigid_head](../../Art/Blender/rigid_head.py) | Gives eyes/glasses/brows/ears rigidly to the Head bone |
| [split_head](../../Art/Blender/split_head.py) | Separates the head (faces mostly weighted to Head) into `<Name>Head`, for the shadow-only first-person head; leaves the neck cut open |
| [fix_grandma_bag](../../Art/Blender/fix_grandma_bag.py) | Splits Grandma's bag into its own rigidly weighted object |
| [fix_officer_eyes](../../Art/Blender/fix_officer_eyes.py) | Repairs OfficerDonut's eyes |
| [export_mariner_fbx](../../Art/Blender/export_mariner_fbx.py) | Mariner → [Assets/Art/Characters/Mariner/Mariner.fbx](../../Assets/Art/Characters/Mariner/Mariner.fbx) |
| [export_bartender_fbx](../../Art/Blender/export_bartender_fbx.py) | Bartender → [Assets/Art/Characters/Bartender/Bartender.fbx](../../Assets/Art/Characters/Bartender/Bartender.fbx) |
| [export_character_fbx](../../Art/Blender/export_character_fbx.py) | Townsfolk → `Assets/Art/Characters/<Name>/<Name>.fbx` |
| [prepare_meshy_vehicle](../../Art/Blender/prepare_meshy_vehicle.py) | Cleans a Meshy car, splits wheels, exports |
| [export_vehicle_fbx](../../Art/Blender/export_vehicle_fbx.py) | Vehicle → `Assets/Art/Vehicles/<Name>/<Name>.fbx` |
| [prepare_meshy_saucer](../../Art/Blender/prepare_meshy_saucer.py) | Cleans, centres and sizes the saucer, exports to [Assets/Art/Ufo/](../../Assets/Art/Ufo/) |

Humanoid clips must copy the avatar of
[Assets/Art/Characters/XBot/XBot.fbx](../../Assets/Art/Characters/XBot/XBot.fbx); run Check Character Retargeting
after changes.
