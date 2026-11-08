"""Gives every loose part of the head (eyes, glasses, brows, nose, ears) rigidly to the Head bone.

    blender -b Art/Blender/<Name>.blend --python Art/Blender/rigid_head.py -- <Name>
    (then export: export_character_fbx.py -- <Name>)

Bone heat weights the separate eye/glasses/brow pieces of a Meshy model partly or wholly to the Neck
(they lie closer to it than to the Head bone's axis), so when the animation turns the head the eyes
stay behind with the neck and "pop out". Every loose part lying wholly above the Head bone's root
belongs to the head and moves with it alone. rig_meshy_character.py calls fix(); run standalone on
an already rigged character, then export.
"""
import sys

import bmesh
import bpy


def islands(bm):
    seen, out = set(), []
    for v in bm.verts:
        if v.index in seen:
            continue
        stack, comp = [v], []
        seen.add(v.index)
        while stack:
            x = stack.pop()
            comp.append(x.index)
            for e in x.link_edges:
                y = e.other_vert(x)
                if y.index not in seen:
                    seen.add(y.index)
                    stack.append(y)
        out.append(comp)
    return out


def fix(rig, mesh):
    head_z = (rig.matrix_world @ rig.data.bones["Head"].head_local).z
    head = mesh.vertex_groups.get("Head") or mesh.vertex_groups.new(name="Head")
    mw = mesh.matrix_world
    bm = bmesh.new()
    bm.from_mesh(mesh.data)
    parts = islands(bm)
    bm.free()
    biggest = max(len(p) for p in parts)
    moved = 0
    for comp in parts:
        if len(comp) == biggest:
            continue  # the body itself
        if min((mw @ mesh.data.vertices[i].co).z for i in comp) <= head_z:
            continue
        for i in comp:
            v = mesh.data.vertices[i]
            for g in list(v.groups):
                if g.group != head.index:
                    mesh.vertex_groups[g.group].remove([i])
            head.add([i], 1.0, "REPLACE")
        moved += 1
    # The face skin (part of the body) around the now rigid eyes must not lag behind either: above
    # the head's root, the neck and shoulder weights fade into Head, wholly Head from 30% of the way
    # to the top of the head (the eyes and up). The chin and jaw keep a soft blend into the neck.
    top = max((mw @ v.co).z for v in mesh.data.vertices)
    face_z = head_z + 0.3 * (top - head_z)
    body = max(parts, key=len)
    blended = 0
    for i in body:
        v = mesh.data.vertices[i]
        z = (mw @ v.co).z
        if z <= head_z:
            continue
        t = min(1.0, (z - head_z) / (face_z - head_z))
        keep = 1.0 - t * t * (3 - 2 * t)  # smoothstep: 1 at the root .. 0 at the eyes
        moved_w = 0.0
        for g in list(v.groups):
            if g.group == head.index or g.weight <= 0:
                continue
            lost = g.weight * (1.0 - keep)
            moved_w += lost
            mesh.vertex_groups[g.group].add([i], g.weight - lost, "REPLACE")
        if moved_w > 0:
            current = next((g.weight for g in v.groups if g.group == head.index), 0.0)
            head.add([i], current + moved_w, "REPLACE")
            blended += 1
    print(f"[rigid_head] {mesh.name}: {moved} loose head parts given wholly to Head, "
          f"{blended} face verts faded into Head")
    return moved


if __name__ == "__main__" and "--" in sys.argv:
    name = sys.argv[sys.argv.index("--") + 1]
    fix(bpy.data.objects[name + "Rig"], bpy.data.objects[name])
    bpy.ops.wm.save_mainfile()
