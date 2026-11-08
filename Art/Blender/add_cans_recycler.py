"""Adds the beer can, the crushed empty can, the can recycling machine and the street trash bin to GoldenMileTown.blend (safe to rerun).

    blender -b Art/Blender/GoldenMileTown.blend --python Art/Blender/add_cans_recycler.py

Objects (folder empty Props_Items under GoldenMileTown, out of the way of the town; each object
has its pivot at the bottom centre):
  BeerCan          the can the bartender serves and the player drinks from (DrinkPrefabBuilder)
  BeerCan_Crushed  the empty can left after drinking, an inventory item (ItemPrefabBuilder)
  CanRecycler      the machine that takes empty cans for $1 each (RecyclerBuilder); its front,
                   with the slot, faces -Y like the bar props
  TrashBin         a street bin that can be searched for empty cans (TrashBinBuilder); its
                   opening faces -Y
Built from toon.py primitives in the GoldenMile look (chunky, soft bevels, warm colours); new
materials are added to Assets/Art/Town/Town_palette.json. Then export with export_town_fbx.py
and run GoldenMile > Build Town Scene.
"""
import json
import math
import os
import sys

import bpy
from mathutils import Matrix, Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import toon  # noqa: E402

PALETTE = os.path.join(os.path.dirname(bpy.data.filepath), "..", "..", "Assets", "Art", "Town", "Town_palette.json")

# name: (sRGB colour, smoothness, emission strength). Emission colour = the colour.
NEW_MATERIALS = {
    "M_CanGold": ((0.96, 0.66, 0.12), 0.8, 0.25),
    "M_CanTop": ((0.78, 0.8, 0.84), 0.85, 0.1),
    "M_RecyclerGreen": ((0.16, 0.55, 0.36), 0.55, 0.0),
    "M_RecyclerSign": ((1.0, 0.84, 0.3), 0.4, 1.2),
    "M_RecyclerLight": ((0.35, 1.0, 0.45), 0.6, 2.0),
    "M_BinGreen": ((0.2, 0.46, 0.34), 0.45, 0.0),
    "M_Paper": ((0.92, 0.88, 0.78), 0.1, 0.0),
}

FOLDER = "Props_Items"
FOLDER_AT = Vector((0.0, 140.0, 0.0))  # away from the original street
FRONT = -math.pi / 2  # the front faces -Y

CAN_H, CAN_R = 0.15, 0.04


# ---------------------------------------------------------------- can
def can_profile(H, R):
    """(r, z) of a can: a domed bottom, a straight body, a neck taper and a rolled lip."""
    return toon.smooth_profile([
        (0, H * 0.04), (R * 0.7, H * 0.02), (R * 0.86, 0), (R * 0.97, H * 0.03), (R, H * 0.08),
        (R, H * 0.82), (R * 0.97, H * 0.88), (R * 0.84, H * 0.95), (R * 0.86, H * 0.985), (R * 0.8, H),
        (0, H * 0.97)], steps=2)


def can_part(H, R):
    """A full can of radius R and height H standing on the origin, label to the front (-Y)."""
    p = toon.Part()
    # Aluminium shell (top and bottom show), gold sleeve over the body, a red band and a cream emblem
    # with a gold dot.
    p.lathe(can_profile(H, R), "M_CanTop", seg=18)
    p.lathe([(0, H * 0.09), (R * 1.012, H * 0.09), (R * 1.012, H * 0.81), (0, H * 0.81)], "M_CanGold", seg=18)
    p.lathe([(0, H * 0.4), (R * 1.03, H * 0.4), (R * 1.03, H * 0.56), (0, H * 0.56)], "M_LabelRed", seg=18)
    p.curved_slab(lambda z: R * 1.03, H * 0.34, H * 0.62, FRONT, math.radians(70), 0.003 * R / 0.04, "M_Label",
                  cols=6, rows=3)
    p.blob((math.cos(FRONT) * R * 1.07, math.sin(FRONT) * R * 1.07, H * 0.48), R * 0.16, "M_CanGold",
           subdiv=1, wobble=0.0, scale=(1, 0.5, 1))
    # The ring pull on top.
    p.torus((R * 0.32, 0, H * 0.985), R * 0.16, R * 0.035, "M_CanTop", seg=10, rseg=4)
    return p


def merge(p, q, matrix):
    """Copies part q into part p, transformed by matrix (q is used up)."""
    q.transform(matrix)
    remap = [p._mi(m) for m in q.mats]
    vmap = {v: p.bm.verts.new(v.co) for v in q.bm.verts}
    for f in q.bm.faces:
        try:
            nf = p.bm.faces.new([vmap[v] for v in f.verts])
            nf.material_index = remap[f.material_index]
            nf.smooth = f.smooth
        except ValueError:
            pass
    q.bm.free()


def beer_can():
    return can_part(CAN_H, CAN_R)


def crushed_can():
    """The empty can, stamped flat: an accordion of rings, a little skewed, label still showing."""
    H = CAN_H * 0.62
    R = CAN_R * 1.06
    p = toon.Part()
    prof = [(0, 0.004), (R * 0.85, 0), (R, H * 0.08)]
    folds = 3
    for i in range(1, folds + 1):
        z = H * (0.08 + 0.84 * i / folds)
        prof.append((R * (1.08 if i % 2 else 0.9), z - H * 0.84 / folds / 2))
        prof.append((R * (0.95 if i % 2 else 1.04), z))
    prof += [(R * 0.86, H * 0.97), (R * 0.8, H), (0, H * 0.96)]
    p.lathe(toon.smooth_profile(prof, steps=1), "M_CanGold", seg=14, sx=1.15, sy=0.85)
    p.lathe([(0, H * 0.38), (R * 1.05, H * 0.38), (R * 1.05, H * 0.6), (0, H * 0.6)], "M_LabelRed", seg=14, sx=1.15, sy=0.85)
    p.lathe([(0, H * 0.955), (R * 0.82, H * 0.955), (R * 0.82, H * 1.01), (0, H * 1.01)], "M_CanTop", seg=14, sx=1.15, sy=0.85)
    p.torus((R * 0.3, 0, H * 1.0), R * 0.15, R * 0.035, "M_CanTop", seg=10, rseg=4)
    # Squashed off-axis, like it was stepped on.
    p.transform(Matrix(((1, 0, 0.18, 0), (0, 1, 0.1, 0), (0, 0, 1, 0), (0, 0, 0, 1))))
    return p


# ---------------------------------------------------------------- recycler
def recycler():
    W, D, H = 0.9, 0.62, 1.55
    fy = -D / 2  # the front face
    p = toon.Part()
    # Dark plinth, the green cabinet and a lighter top cap.
    p.rbox((-W / 2 - 0.03, -D / 2 - 0.03, 0), (W / 2 + 0.03, D / 2 + 0.03, 0.1), "M_LabelDark", bevel=0.03)
    p.rbox((-W / 2, -D / 2, 0.08), (W / 2, D / 2, H), "M_RecyclerGreen", bevel=0.07, segs=3)
    p.rbox((-W / 2 - 0.04, -D / 2 - 0.04, H - 0.03), (W / 2 + 0.04, D / 2 + 0.04, H + 0.07), "M_EnamelGreen", bevel=0.035)
    # Front: a dark recessed panel with the round slot in a chrome ring.
    p.rbox((-W / 2 + 0.1, fy - 0.015, 0.75), (W / 2 - 0.1, fy + 0.05, 1.42), "M_LabelDark", bevel=0.03)
    slot = Vector((0, fy - 0.02, 1.1))
    rot = Matrix.Translation(slot) @ Matrix.Rotation(math.pi / 2, 4, "X")
    p.torus((0, 0, 0), 0.115, 0.03, "M_Metal", seg=20, rseg=6, matrix=rot)
    p.lathe([(0, -0.01), (0.12, -0.01), (0.12, 0.0), (0, 0.0)], "M_LabelDark", seg=20,
            matrix=Matrix.Translation(slot + Vector((0, 0.03, 0))) @ Matrix.Rotation(math.pi / 2, 4, "X"))
    # A glowing arrow ring above the slot and a green "ready" light.
    p.torus((0, 0, 0), 0.07, 0.014, "M_RecyclerLight", seg=16, rseg=4,
            matrix=Matrix.Translation((W / 2 - 0.2, fy - 0.02, 1.33)) @ Matrix.Rotation(math.pi / 2, 4, "X"))
    p.blob((W / 2 - 0.2, fy - 0.03, 1.33), 0.03, "M_RecyclerLight", subdiv=2, wobble=0.0)
    # Payout: a chrome coin tray with a dark mouth, and a sign board with a can on it above the panel.
    p.rbox((-0.16, fy - 0.08, 0.42), (0.16, fy + 0.02, 0.56), "M_Metal", bevel=0.03)
    p.rbox((-0.12, fy - 0.085, 0.46), (0.12, fy - 0.04, 0.53), "M_LabelDark", bevel=0.015)
    p.rbox((-W / 2 + 0.06, fy - 0.03, 1.46), (W / 2 - 0.06, fy + 0.04, H - 0.06), "M_RecyclerSign", bevel=0.02)
    # A big can sits on the roof: the machine reads as "cans" from across the street.
    merge(p, can_part(0.55, 0.15), Matrix.Translation((0, 0.02, H + 0.07)) @ Matrix.Rotation(math.radians(-12), 4, "Z"))
    # Side stripes.
    for x in (-W / 2 - 0.004, W / 2 + 0.004):
        p.rbox((x - 0.006, -D / 2 + 0.08, 0.3), (x + 0.006, D / 2 - 0.08, 0.38), "M_RecyclerSign", bevel=0.004, segs=1)
    return p


# ---------------------------------------------------------------- trash bin
def trash_bin():
    """A round street bin: a ribbed green tub on a foot, a domed lid with a dark mouth in front,
    a crumpled paper and a can poking out of the mouth."""
    R, H = 0.3, 0.95
    p = toon.Part()
    # Tub: slightly wider at the top, on a dark foot ring.
    p.lathe(toon.smooth_profile([(0, 0.0), (R * 0.82, 0.0), (R * 0.86, 0.05), (R * 0.92, 0.08),
                                 (R, H * 0.78), (R * 1.03, H * 0.8), (0, H * 0.8)], steps=2), "M_BinGreen", seg=20)
    p.lathe([(0, 0), (R * 0.88, 0), (R * 0.9, 0.06), (0, 0.06)], "M_LabelDark", seg=20)
    for z in (0.25, 0.5):  # metal hoops
        p.torus((0, 0, H * z), R * (0.94 + 0.06 * z), 0.014, "M_Metal", seg=20, rseg=5)
    p.torus((0, 0, H * 0.8), R * 1.04, 0.022, "M_Metal", seg=20, rseg=6)
    # Domed lid with a knob.
    p.lathe(toon.smooth_profile([(R * 1.02, H * 0.8), (R * 0.98, H * 0.86), (R * 0.75, H * 0.95),
                                 (R * 0.4, H * 0.99), (0, H)], steps=2), "M_BinGreen", seg=20)
    p.blob((0, 0, H + 0.02), 0.045, "M_Metal", subdiv=2, wobble=0.0, scale=(1, 1, 0.7))
    # The mouth: a dark oval on the front of the dome, with a chrome rim.
    mouth = Vector((0, -R * 0.78, H * 0.88))
    tilt = Matrix.Translation(mouth) @ Matrix.Rotation(math.radians(70), 4, "X")
    p.lathe([(0, 0), (R * 0.42, 0), (R * 0.42, 0.03), (0, 0.03)], "M_LabelDark", seg=16, sx=1.0, sy=0.55, matrix=tilt)
    p.torus((0, 0, 0.03), R * 0.42, 0.016, "M_Metal", seg=16, rseg=4,
            matrix=tilt @ Matrix.Scale(0.55, 4, Vector((0, 1, 0))))
    # Rubbish sticking out of the mouth.
    p.blob((-R * 0.12, -R * 0.82, H * 0.93), 0.07, "M_Paper", subdiv=1, wobble=0.35, seed=3)
    merge(p, can_part(CAN_H, CAN_R), Matrix.Translation((R * 0.14, -R * 0.8, H * 0.86))
          @ Matrix.Rotation(math.radians(-55), 4, "X") @ Matrix.Rotation(math.radians(20), 4, "Y"))
    return p


# ---------------------------------------------------------------- scene
def put(name, part, at):
    me = part.mesh(name)
    o = bpy.data.objects.get(name)
    if o is None:
        o = bpy.data.objects.new(name, me)
    else:
        o.data = me
    folder = bpy.data.objects[FOLDER]
    for c in o.users_collection:
        c.objects.unlink(o)
    for c in folder.users_collection:
        c.objects.link(o)
    o.parent = folder
    o.matrix_parent_inverse = Matrix()
    o.location = at
    o.rotation_euler = (0, 0, 0)
    o.scale = (1, 1, 1)
    print(f"[cans] {name}: {len(me.polygons)} faces, {len(me.materials)} materials")


def update_palette():
    path = os.path.normpath(PALETTE)
    with open(path, encoding="utf-8") as f:
        pal = json.load(f)
    mats = {m["name"]: m for m in pal["materials"]}
    for name, (col, smooth, emit) in NEW_MATERIALS.items():
        mats[name] = {"name": name, "color": list(col), "smoothness": smooth,
                      "emission": list(col) if emit > 0 else [1.0, 1.0, 1.0],
                      "emissionStrength": emit, "texture": "", "tile": 1.0}
    pal["materials"] = sorted(mats.values(), key=lambda m: m["name"])
    with open(path, "w", encoding="utf-8") as f:
        json.dump(pal, f, indent=1)
    for name, (col, smooth, emit) in NEW_MATERIALS.items():
        mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
        mat.use_nodes = True
        b = next((n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
        lin = [c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4 for c in col] + [1.0]
        mat.diffuse_color = lin
        if b is None:
            continue
        b.inputs["Base Color"].default_value = lin
        b.inputs["Roughness"].default_value = 1 - smooth
        if "Emission Color" in b.inputs:
            b.inputs["Emission Color"].default_value = lin
        b.inputs["Emission Strength"].default_value = emit
    print("[cans] palette updated:", path)


def main():
    update_palette()
    root = bpy.data.objects["GoldenMileTown"]
    folder = bpy.data.objects.get(FOLDER)
    if folder is None:
        folder = bpy.data.objects.new(FOLDER, None)
        for c in root.users_collection:
            c.objects.link(folder)
    folder.parent = root
    folder.matrix_parent_inverse = Matrix()
    folder.location = FOLDER_AT
    put("BeerCan", beer_can(), (0, 0, 0))
    put("BeerCan_Crushed", crushed_can(), (0.5, 0, 0))
    put("CanRecycler", recycler(), (2.0, 0, 0))
    put("TrashBin", trash_bin(), (4.0, 0, 0))
    bpy.ops.wm.save_mainfile()
    print("[cans] saved", bpy.data.filepath)


main()
