"""Exports the rigged Mariner character to Assets/Art/Characters/Mariner/Mariner.fbx.

    blender -b Art/Blender/Mariner.blend --python Art/Blender/export_mariner_fbx.py

Mariner + MarinerHead meshes (split_head.py) + MarinerRig, no animation: the clips come from Mixamo (Assets/Art/Characters/Animations)
and are retargeted in Unity through the Humanoid avatar. Bone names follow Unity's humanoid
names (Hips, Spine, Chest, LeftUpperArm, ...), so the avatar maps itself. The model is in
T-pose, facing -Y (+X is its left). The albedo texture lives next to the FBX as
Mariner_Albedo.png; the Unity material is set up by MarinerImporter.
"""
import os
import sys

import bpy

out = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else os.path.join(
    os.path.dirname(bpy.data.filepath), "..", "..", "Assets", "Art", "Characters", "Mariner", "Mariner.fbx")

if bpy.context.mode != "OBJECT":
    bpy.ops.object.mode_set(mode="OBJECT")
rig = bpy.data.objects["MarinerRig"]
for pb in rig.pose.bones:
    pb.location = (0, 0, 0)
    pb.rotation_quaternion = (1, 0, 0, 0)
    pb.rotation_euler = (0, 0, 0)
    pb.scale = (1, 1, 1)

bpy.ops.object.select_all(action="DESELECT")
rig.select_set(True)
bpy.data.objects["Mariner"].select_set(True)
# The head as its own mesh (split_head.py), so the player's own head can be drawn as shadow only.
bpy.data.objects["MarinerHead"].select_set(True)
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
