"""Separates the Grandma's shoulder bag into its own skinned object and weights it rigidly.

    blender -b Art/Blender/Grandma.blend --python Art/Blender/fix_grandma_bag.py

The Meshy model has a bag on her right hip with its strap over the right shoulder. Automatic
weights gave the bag to the right thigh and upper arm and the strap to the upper arm, so every step
tore it apart. Here the bag's loose parts become the object `Grandma_Bag` (same rig, same material),
the bag hangs from the hips and the strap blends from the hips up to the chest and the right
shoulder. The bag is also moved a little forward and out, where the hanging arm does not cut through
it. Being a separate object lets a prefab hide it (the anti-alcohol patrol carries a cane instead).
Safe to rerun: an existing Grandma_Bag is left as it is. Then export:
    blender -b Art/Blender/Grandma.blend --python Art/Blender/export_character_fbx.py -- Grandma
"""
import bmesh
import bpy
from mathutils import Vector

BODY, RIG, BAG = "Grandma", "GrandmaRig", "Grandma_Bag"

# The bag's loose parts lie in this box (world, metres; the character faces -Y, her right is -X).
BOX_MIN = Vector((-0.31, -0.20, 0.47))
BOX_MAX = Vector((-0.07, 0.21, 0.98))
BAG_TOP = 0.73          # above this a vertex belongs to the strap
STRAP_TOP = 0.93        # the strap's top, over the shoulder
SHIFT = Vector((-0.025, -0.07, 0.0))   # bag body: forward (-Y) and out (-X)


def islands(bm):
    seen, out = set(), []
    for v in bm.verts:
        if v.index in seen:
            continue
        stack, comp = [v], []
        seen.add(v.index)
        while stack:
            x = stack.pop()
            comp.append(x)
            for e in x.link_edges:
                y = e.other_vert(x)
                if y.index not in seen:
                    seen.add(y.index)
                    stack.append(y)
        out.append(comp)
    return out


def separate():
    body = bpy.data.objects[BODY]
    mw = body.matrix_world
    bm = bmesh.new()
    bm.from_mesh(body.data)
    picked = 0
    for v in bm.verts:
        v.select = False
    for comp in islands(bm):
        pts = [mw @ v.co for v in comp]
        inside = all(BOX_MIN.x <= p.x <= BOX_MAX.x and BOX_MIN.y <= p.y <= BOX_MAX.y
                     and BOX_MIN.z <= p.z <= BOX_MAX.z for p in pts)
        if inside and len(comp) < 1000:
            for v in comp:
                v.select = True
            picked += 1
            print(f"[bag] island of {len(comp)} verts")
    for f in bm.faces:
        f.select = all(v.select for v in f.verts)
    bm.to_mesh(body.data)
    bm.free()
    if picked == 0:
        raise RuntimeError("no bag islands found")

    bpy.ops.object.select_all(action="DESELECT")
    body.select_set(True)
    bpy.context.view_layer.objects.active = body
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.separate(type="SELECTED")
    bpy.ops.object.mode_set(mode="OBJECT")
    bag = next(o for o in bpy.context.selected_objects if o != body)
    bag.name = BAG
    bag.data.name = BAG
    return bag


def reweight(bag):
    groups = {g.name: g for g in bag.vertex_groups}
    for name in ("Hips", "Spine", "Chest", "RightShoulder"):
        if name not in groups:
            groups[name] = bag.vertex_groups.new(name=name)
    mw, mwi = bag.matrix_world, bag.matrix_world.inverted()
    for v in bag.data.vertices:
        for g in list(v.groups):
            bag.vertex_groups[g.group].remove([v.index])
        p = mw @ v.co
        t = min(1.0, max(0.0, (p.z - BAG_TOP) / (STRAP_TOP - BAG_TOP)))
        # Bag body hangs from the hips; the strap climbs to the chest and over the shoulder.
        w = {"Hips": 0.65 * (1 - t), "Spine": 0.35 * (1 - t) + 0.6 * t * (1 - t),
             "Chest": 0.7 * t, "RightShoulder": 0.3 * t * t}
        total = sum(w.values())
        for name, val in w.items():
            if val > 1e-4:
                groups[name].add([v.index], val / total, "REPLACE")
        # Move the bag (fully) and the lower strap (fading out) clear of the hanging arm.
        v.co = mwi @ (p + SHIFT * (1 - t))


if BAG in bpy.data.objects:
    print("[bag] Grandma_Bag already separated; nothing to do")
else:
    import sys, os
    sys.path.append(os.path.dirname(os.path.abspath(__file__)))
    import mesh_cleanup
    bag = separate()
    reweight(bag)
    mesh_cleanup.clean(bag)
    bpy.ops.wm.save_mainfile()
    print("[bag] separated and reweighted; saved", bpy.data.filepath)
