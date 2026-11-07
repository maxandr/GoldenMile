"""Exports a vehicle prepared by prepare_meshy_vehicle.py to Assets/Art/Vehicles/<Name>/<Name>.fbx.

    blender -b Art/Blender/<Name>.blend --python Art/Blender/export_vehicle_fbx.py -- <Name>

Hierarchy: empty <Name> > <Name>_Body, Wheel_FL, Wheel_FR, Wheel_RL, Wheel_RR (wheel origins at
the axles). Written Y-up with the axis conversion baked in, like the town (export_town_fbx.py),
so in Unity every node has identity rotation: the car faces +Z and the wheels spin around X.
The albedo lives next to the FBX as <Name>_Albedo.png (VehicleSetup sets up the material).
"""
import os
import sys

import bpy
from io_scene_fbx import fbx_utils

NAME = sys.argv[sys.argv.index("--") + 1]
out = os.path.join(os.path.dirname(os.path.abspath(bpy.data.filepath)), "..", "..",
                   "Assets", "Art", "Vehicles", NAME, NAME + ".fbx")

# Same fix as export_town_fbx.py: with "Apply Transform" the exporter gets child transforms
# wrong; write G @ M @ G^-1 for meshes and empties.
_original_matrix = fbx_utils.ObjectWrapper.fbx_object_matrix


def _baked_matrix(self, scene_data, rest=False, local_space=False, global_space=False):
    s = scene_data.settings
    if not (s.bake_space_transform and self._tag == "OB" and self.bdata.type in {"MESH", "EMPTY"}):
        return _original_matrix(self, scene_data, rest, local_space, global_space)
    in_parent = local_space or (not global_space and self.has_valid_parent(scene_data.objects))
    m = self.matrix_local if in_parent else self.matrix_global
    return s.global_matrix @ m @ s.global_matrix_inv


fbx_utils.ObjectWrapper.fbx_object_matrix = _baked_matrix

if bpy.context.mode != "OBJECT":
    bpy.ops.object.mode_set(mode="OBJECT")
root = bpy.data.objects[NAME]
bpy.ops.object.select_all(action="DESELECT")
root.select_set(True)
for c in root.children:
    c.select_set(True)
bpy.context.view_layer.objects.active = root
bpy.ops.export_scene.fbx(
    filepath=os.path.normpath(out),
    use_selection=True,
    object_types={"EMPTY", "MESH"},
    apply_scale_options="FBX_SCALE_UNITS",
    axis_forward="-Z",
    axis_up="Y",
    bake_space_transform=True,
    mesh_smooth_type="FACE",
    path_mode="STRIP",
)
print("Exported", os.path.normpath(out))
fbx_utils.ObjectWrapper.fbx_object_matrix = _original_matrix
