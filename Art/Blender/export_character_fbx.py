"""Exports a rigged townsfolk character to Assets/Art/Characters/<Name>/<Name>.fbx.

    blender -b Art/Blender/<Name>.blend --python Art/Blender/export_character_fbx.py -- <Name>

For the characters rigged with rig_meshy_character.py (Elder, Grandma, OfficerDonut,
PoliceOfficer, Skater): mesh <Name> + armature <Name>Rig, 21 bones named after Unity's humanoid
bones, T-pose, facing -Y. Same settings as export_mariner_fbx.py / export_bartender_fbx.py.
No animation: the Mixamo clips are retargeted in Unity through the Humanoid avatar.
The albedo texture lives next to the FBX as <Name>_Albedo.png (CharacterSetup sets up the material).
"""
import os
import sys

import bpy

NAME = sys.argv[sys.argv.index("--") + 1]
out = os.path.join(os.path.dirname(os.path.abspath(bpy.data.filepath)), "..", "..",
                   "Assets", "Art", "Characters", NAME, NAME + ".fbx")

if bpy.context.mode != "OBJECT":
    bpy.ops.object.mode_set(mode="OBJECT")
rig = bpy.data.objects[NAME + "Rig"]
for pb in rig.pose.bones:
    pb.location = (0, 0, 0)
    pb.rotation_quaternion = (1, 0, 0, 0)
    pb.rotation_euler = (0, 0, 0)
    pb.scale = (1, 1, 1)

bpy.ops.object.select_all(action="DESELECT")
rig.select_set(True)
bpy.data.objects[NAME].select_set(True)
# Extra skinned parts on the same rig (e.g. Grandma_Bag, which a prefab can hide).
for o in rig.children:
    if o.type == "MESH":
        o.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.fbx(
    filepath=os.path.normpath(out),
    use_selection=True,
    object_types={"ARMATURE", "MESH"},
    apply_scale_options="FBX_SCALE_UNITS",
    axis_forward="-Z",
    axis_up="Y",
    add_leaf_bones=False,
    use_armature_deform_only=True,
    bake_anim=False,
    mesh_smooth_type="FACE",
    path_mode="STRIP",
)
print("Exported", os.path.normpath(out))
