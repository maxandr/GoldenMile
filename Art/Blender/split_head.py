"""Separates a rigged character's head into its own mesh object, <Name>Head.

    blender -b Art/Blender/<Name>.blend --python Art/Blender/split_head.py -- <Name>
    (then export, e.g. export_mariner_fbx.py)

In first person the player's own head is drawn as shadow only (PlayerCamera), which Unity can do only
per renderer, so the head needs a renderer of its own. Every face whose vertices average at least half
their weight on the Head bone goes to <Name>Head; it keeps the same armature modifier, weights,
material and custom normals, so both halves skin identically and the neck shows no seam. The cut is
left open on purpose: do not run mesh_cleanup's hole filling on either half afterwards.
Re-running joins an existing <Name>Head back first, so the split is repeatable.
"""
import sys

import bmesh
import bpy

HEAD_BONE = "Head"
THRESHOLD = 0.5


def split(name):
    body = bpy.data.objects[name]
    head_name = name + "Head"
    if bpy.context.mode != "OBJECT":
        bpy.ops.object.mode_set(mode="OBJECT")

    old = bpy.data.objects.get(head_name)
    if old is not None:
        bpy.ops.object.select_all(action="DESELECT")
        old.select_set(True)
        body.select_set(True)
        bpy.context.view_layer.objects.active = body
        bpy.ops.object.join()
        print("[split_head] joined the old", head_name, "back")

    group = body.vertex_groups[HEAD_BONE].index
    weight = [0.0] * len(body.data.vertices)
    for v in body.data.vertices:
        for g in v.groups:
            if g.group == group:
                weight[v.index] = g.weight

    bpy.ops.object.select_all(action="DESELECT")
    body.select_set(True)
    bpy.context.view_layer.objects.active = body
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_mode(type="FACE")
    bpy.ops.mesh.select_all(action="DESELECT")
    bm = bmesh.from_edit_mesh(body.data)
    count = 0
    for f in bm.faces:
        if sum(weight[v.index] for v in f.verts) / len(f.verts) >= THRESHOLD:
            f.select_set(True)
            count += 1
    bmesh.update_edit_mesh(body.data)
    bpy.ops.mesh.separate(type="SELECTED")
    bpy.ops.object.mode_set(mode="OBJECT")

    head = next(o for o in bpy.context.selected_objects if o is not body)
    head.name = head_name
    head.data.name = head_name
    print(f"[split_head] {head_name}: {count} faces, {len(head.data.vertices)} verts; "
          f"{name}: {len(body.data.polygons)} faces left")
    return head


if __name__ == "__main__":
    split(sys.argv[sys.argv.index("--") + 1])
    bpy.ops.wm.save_mainfile()
