"""Importing this patches Blender's FBX exporter for bake_space_transform=True.

The FBX is written Y-up with the axis conversion baked in ("Apply Transform"), so every node
in Unity has identity rotation. Blender's exporter gets that wrong for objects nested deeper
than two levels (it builds the parent's FBX matrix without the parent's own compensation), so
for meshes and empties the transform is replaced here with the correct one: G @ M @ G^-1.
"""
from io_scene_fbx import fbx_utils

_original_matrix = fbx_utils.ObjectWrapper.fbx_object_matrix


def _baked_matrix(self, scene_data, rest=False, local_space=False, global_space=False):
    s = scene_data.settings
    if not (s.bake_space_transform and self._tag == "OB" and self.bdata.type in {"MESH", "EMPTY"}):
        return _original_matrix(self, scene_data, rest, local_space, global_space)
    in_parent = local_space or (not global_space and self.has_valid_parent(scene_data.objects))
    m = self.matrix_local if in_parent else self.matrix_global
    return s.global_matrix @ m @ s.global_matrix_inv


fbx_utils.ObjectWrapper.fbx_object_matrix = _baked_matrix
