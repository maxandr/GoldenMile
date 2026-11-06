"""Exports the GoldenMileTown hierarchy to Assets/Art/Town/Town.fbx.

    blender -b Art/Blender/GoldenMileTown.blend --python Art/Blender/export_town_fbx.py

Then run GoldenMile > Build Town Scene in Unity. "Apply Transform" (bake_space_transform)
stays off: it rotates objects nested deeper than two levels. Unity's importer does the
axis conversion instead (bakeAxisConversion in TownSceneBuilder).
"""
import os
import bpy

out = os.path.join(os.path.dirname(bpy.data.filepath), "..", "..", "Assets", "Art", "Town", "Town.fbx")
root = bpy.data.objects["GoldenMileTown"]


def descendants(o):
    yield o
    for c in o.children:
        yield from descendants(c)


bpy.ops.object.select_all(action="DESELECT")
for o in descendants(root):
    o.select_set(True)
bpy.context.view_layer.objects.active = root
bpy.ops.export_scene.fbx(
    filepath=os.path.normpath(out),
    use_selection=True,
    object_types={"EMPTY", "MESH"},
    apply_scale_options="FBX_SCALE_UNITS",
    bake_space_transform=False,
    mesh_smooth_type="FACE",
)
print("Exported", os.path.normpath(out))
