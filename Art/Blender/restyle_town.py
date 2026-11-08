"""Restyles the town's props in GoldenMileTown.blend to the GoldenMile look (safe to rerun).

    blender -b Art/Blender/GoldenMileTown.blend --python Art/Blender/restyle_town.py [-- only=bottles,trees,...]

The look is the concept art in the repo root (chunky cartoon shapes, soft bevels, saturated warm
colours): every prop gets a new, rounder and denser mesh built from toon.py primitives. Only the
mesh data of the existing objects is swapped, so names, parents, transforms, LIGHT_* empties and
markers stay where TownKitBuilder, ItemPrefabBuilder and DrinkPrefabBuilder expect them; each new
mesh keeps the old one's pivot (bottom centre) and its size. Objects that shared a mesh share the
new one. New materials are added to Assets/Art/Town/Town_palette.json (their colour in Unity).

Groups (all by default): bottles (5 shapes, glass/cap/label variants by name), street (Tree_*,
StreetLamp_*, Hydrant), furniture (BarStool_*, Chair_*, Table_*), tableware (BeerMug_*, Candle_*),
lamps (PendantLamp_*, BarLamp_*, PoolLamp_*), counter (BeerTaps), billiards (PoolTable_*).
Then export with export_town_fbx.py and run GoldenMile > Build Town Scene.
"""
import json
import math
import os
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import toon  # noqa: E402

PALETTE = os.path.join(os.path.dirname(bpy.data.filepath), "..", "..", "Assets", "Art", "Town", "Town_palette.json")
ARGS = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
ONLY = next((a[5:].split(",") for a in ARGS if a.startswith("only=")), None)

# name: (sRGB colour, smoothness, emission strength). Emission colour = the colour.
NEW_MATERIALS = {
    "M_BottleBrown": ((0.45, 0.2, 0.07), 0.8, 0.35),
    "M_BottleClear": ((0.72, 0.86, 0.8), 0.85, 0.3),
    "M_BottleBlue": ((0.22, 0.4, 0.66), 0.8, 0.35),
    "M_Label": ((0.94, 0.83, 0.62), 0.1, 0.25),
    "M_LabelRed": ((0.66, 0.13, 0.1), 0.2, 0.25),
    "M_LabelDark": ((0.2, 0.13, 0.12), 0.2, 0.15),
    "M_Copper": ((0.86, 0.43, 0.15), 0.7, 0.2),
    "M_TreeDark": ((0.24, 0.47, 0.22), 0.1, 0.0),
    "M_TreeLight": ((0.5, 0.7, 0.3), 0.1, 0.0),
    "M_Soil": ((0.24, 0.16, 0.11), 0.05, 0.0),
    "M_EnamelGreen": ((0.2, 0.44, 0.3), 0.6, 0.0),
    "M_MugGlass": ((0.86, 0.9, 0.84), 0.9, 0.15),
    "M_FeltCushion": ((0.07, 0.33, 0.2), 0.1, 0.0),
    "M_PocketDark": ((0.02, 0.016, 0.014), 0.0, 0.0),
    "M_PocketLeather": ((0.2, 0.11, 0.06), 0.35, 0.0),
}

FRONT = -math.pi / 2  # bar props face -Y (the room side of the back shelf and the counter)


# ---------------------------------------------------------------- helpers
def local_bounds(me):
    xs = [v.co.x for v in me.vertices]
    ys = [v.co.y for v in me.vertices]
    zs = [v.co.z for v in me.vertices]
    return Vector((min(xs), min(ys), min(zs))), Vector((max(xs), max(ys), max(zs)))


def material_verts(me, mat_name):
    idx = [i for i, m in enumerate(me.materials) if m and m.name == mat_name]
    pts = []
    for p in me.polygons:
        if p.material_index in idx:
            pts.extend(me.vertices[i].co.copy() for i in p.vertices)
    return pts


def objects(prefix):
    return sorted((o for o in bpy.data.objects if o.type == "MESH" and
                   (o.name == prefix or o.name.startswith(prefix + "_"))), key=lambda o: o.name)


def swap(objs, build, label, keep_name=False):
    """Builds one new mesh per distinct old mesh (build(old_mesh, key_object) -> toon.Part).
    keep_name: the new mesh takes the old mesh's name (Unity code finds it by mesh name, e.g. the
    pool items) and the original is renamed <name>_orig."""
    done, tris = {}, 0
    for o in objs:
        # The original mesh is kept (fake user, not exported) and every run builds from it.
        if "orig_mesh" not in o or o["orig_mesh"] not in bpy.data.meshes:
            if keep_name and not o.data.name.endswith("_orig"):
                o.data.name = o.data.name + "_orig"
            o["orig_mesh"] = o.data.name
            o.data.use_fake_user = True
        old = bpy.data.meshes[o["orig_mesh"]]
        if old.name not in done:
            part = build(old, o)
            tris = part.tris()
            name = old.name[:-5] if keep_name and old.name.endswith("_orig") else f"{o.name}_toon"
            done[old.name] = part.mesh(name)
        o.data = done[old.name]
    for me in list(bpy.data.meshes):
        if me.users == 0:
            bpy.data.meshes.remove(me)
    print(f"[restyle] {label}: {len(objs)} objects, {len(done)} meshes, ~{tris} tris each")


def at_base(part, lo, hi):
    """Moves a part built around (0, 0, 0) to the old mesh's bottom centre."""
    c = (lo + hi) / 2
    return part.transform(Matrix.Translation((c.x, c.y, lo.z)))


# ---------------------------------------------------------------- bottles
GLASS_BY_OLD = {"M_BottleAmber": ["M_BottleAmber", "M_BottleBrown"],
                "M_BottleGreen": ["M_BottleGreen", "M_BottleGreen", "M_BottleBlue"],
                "M_Foam": ["M_BottleClear"]}
CAPS = ["M_Copper", "M_LabelRed", "M_Brass", "M_LabelDark"]
LABELS = [("M_Label", "M_LabelRed"), ("M_Label", "M_LabelDark"), ("M_LabelRed", "M_Brass"),
          ("M_LabelDark", "M_Brass"), ("M_Label", "M_Copper")]
EMBLEMS = ["M_BottleGreen", "M_LabelRed", "M_Copper", "M_LabelDark"]

# (r, z) of the glass for a bottle of radius 1 and height 1; (sq, neck_top_z, neck_r)
SHAPES = {
    "wine": ([(0, 0.0), (0.82, 0.0), (1.0, 0.03), (1.0, 0.55), (0.92, 0.64), (0.55, 0.73),
              (0.36, 0.78), (0.33, 0.9), (0.38, 0.92), (0.38, 0.95), (0, 0.955)], 0.0),
    "longneck": ([(0, 0.0), (0.85, 0.0), (1.0, 0.03), (0.98, 0.45), (0.86, 0.55), (0.5, 0.66),
                  (0.34, 0.74), (0.31, 0.9), (0.37, 0.92), (0.37, 0.95), (0, 0.955)], 0.0),
    "square": ([(0, 0.0), (0.88, 0.0), (1.0, 0.03), (1.0, 0.66), (0.86, 0.73), (0.4, 0.78),
                (0.32, 0.8), (0.32, 0.9), (0.37, 0.92), (0.37, 0.95), (0, 0.955)], 0.75),
    "flask": ([(0, 0.0), (0.7, 0.0), (0.95, 0.06), (1.05, 0.25), (0.98, 0.45), (0.7, 0.6),
               (0.4, 0.68), (0.3, 0.74), (0.3, 0.9), (0.36, 0.92), (0.36, 0.95), (0, 0.955)], 0.0),
    "gin": ([(0, 0.0), (0.9, 0.0), (1.0, 0.03), (1.0, 0.7), (0.92, 0.76), (0.45, 0.8),
             (0.34, 0.82), (0.34, 0.9), (0.38, 0.92), (0.38, 0.95), (0, 0.955)], 0.35),
}
SHAPE_NAMES = list(SHAPES)


def bottle(old, o):
    lo, hi = local_bounds(old)
    H = hi.z - lo.z
    R = min(hi.x - lo.x, hi.y - lo.y) / 2 * 0.95
    rnd = toon.rng(o.name)
    old_mat = old.materials[0].name if old.materials else "M_BottleAmber"
    shape = SHAPE_NAMES[rnd.randrange(len(SHAPE_NAMES))]
    keys, sq = SHAPES[shape]
    glass = rnd.choice(GLASS_BY_OLD.get(old_mat, ["M_BottleAmber"]))
    cap_m = rnd.choice(CAPS)
    paper, trim = rnd.choice(LABELS)
    emblem = rnd.choice([e for e in EMBLEMS if e != paper])

    prof = [(r * R, z * H) for r, z in toon.smooth_profile(keys, steps=2)]

    def radius_at(z):
        for (r0, z0), (r1, z1) in zip(prof, prof[1:]):
            if z0 <= z <= z1 and z1 > z0:
                return r0 + (r1 - r0) * (z - z0) / (z1 - z0)
        return R

    p = toon.Part()
    p.lathe(prof, glass, seg=10 if sq == 0 else 12, sq=sq)
    # Cap over the top of the neck with a rolled rim.
    nr = keys[-2][0] * R
    p.lathe(toon.smooth_profile([(nr * 1.08, 0.86 * H), (nr * 1.2, 0.875 * H), (nr * 1.12, 0.89 * H),
                                 (nr * 1.1, 0.965 * H), (nr * 0.8, 0.985 * H), (0, 0.99 * H)], steps=1),
            cap_m, seg=12)
    # Label: trim slab with the paper on it, on the front of the body.
    if sq > 0:
        rad = lambda z: radius_at(z) * 1.0  # noqa: E731  (squared body: flat front, close enough)
    else:
        rad = radius_at
    z0, z1 = H * rnd.uniform(0.12, 0.18), H * rnd.uniform(0.42, 0.5)
    if shape == "flask":
        z0, z1 = H * 0.1, H * 0.4
    arc = math.radians(rnd.uniform(110, 140))
    p.curved_slab(rad, z0, z1, FRONT, arc, 0.003 * R / 0.05, trim, cols=6, rows=2)
    m = 0.07 * (z1 - z0)
    p.curved_slab(rad, z0 + m, z1 - m, FRONT, arc * 0.88, 0.0055 * R / 0.05, paper, cols=6, rows=2)
    # Emblem: a round medallion, sometimes a clover of three.
    ez = (z0 + z1) / 2
    er = rad(ez) + 0.0065 * R / 0.05
    face = Matrix.Rotation(math.pi / 2, 4, "X")  # lathe axis Z -> -Y
    disc = [(0, 0), (1, 0), (1, 0.4), (0.8, 1), (0, 1.1)]
    if rnd.random() < 0.5:
        s = R * 0.32
        p.lathe([(r * s, z * s * 0.25) for r, z in disc], emblem, seg=10,
                matrix=Matrix.Translation((0, -er, ez)) @ face)
    else:
        s = R * 0.17
        for a in (90, 210, 330):
            d = Vector((math.cos(math.radians(a)), 0, math.sin(math.radians(a)))) * s * 0.95
            p.lathe([(r * s, z * s * 0.4) for r, z in disc], emblem, seg=8,
                    matrix=Matrix.Translation(Vector((0, -er, ez)) + d) @ face)
    # Neck label on some.
    if rnd.random() < 0.6:
        nz = 0.75 * H if shape != "flask" else 0.78 * H
        p.curved_slab(lambda z: nr if z > 0.8 * H else radius_at(z), nz - 0.025 * H, nz + 0.025 * H,
                      FRONT, math.radians(100), 0.004 * R / 0.05, trim, cols=5, rows=1)
    return at_base(p, lo, hi)


# ---------------------------------------------------------------- street props
def tree(old, o):
    lo, hi = local_bounds(old)
    H = hi.z - lo.z
    W = max(hi.x - lo.x, hi.y - lo.y)
    rnd = toon.rng(o.name)
    p = toon.Part()
    # Tree pit: soil square in a stone curb.
    pit = 0.6
    p.rbox((-pit, -pit, 0), (pit, pit, 0.06), "M_Soil", bevel=0.01, segs=1)
    for sx, sy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
        if sx:
            p.rbox((sx * pit - 0.08, -pit - 0.08, 0), (sx * pit + 0.08, pit + 0.08, 0.12), "M_Curb", bevel=0.025)
        else:
            p.rbox((-pit, sy * pit - 0.08, 0), (pit, sy * pit + 0.08, 0.12), "M_Curb", bevel=0.025)
    # Trunk: a slightly leaning, tapering column with a flared root, then two or three branches.
    crown_z = H * 0.55
    lean = Vector((rnd.uniform(-0.15, 0.15), rnd.uniform(-0.15, 0.15), 0))
    pts = [Vector((0, 0, 0.0)), Vector((0, 0, 0.35)), Vector((0, 0, crown_z * 0.6)) + lean * 0.5,
           Vector((0, 0, crown_z)) + lean]
    radii = [0.26, 0.17, 0.14, 0.12]
    for a, b, ra, rb in zip(pts, pts[1:], radii, radii[1:]):
        p.cyl(a, b + (b - a).normalized() * 0.03, ra, "M_Trunk", seg=8, r2=rb)
    top = pts[-1]
    tips = []
    for i in range(3):
        ang = math.radians(i * 120 + rnd.uniform(-30, 30))
        tip = top + Vector((math.cos(ang) * W * 0.22, math.sin(ang) * W * 0.22, H * rnd.uniform(0.12, 0.2)))
        p.cyl(top - Vector((0, 0, 0.1)), tip, 0.07, "M_Trunk", seg=6, r2=0.035)
        tips.append(tip)
    # Crown: lumpy clumps in three greens, the light ones on top.
    cz = H * 0.72
    rw = W * 0.5
    clumps = [((0, 0, cz), rw * 0.62, "M_Tree")]
    for i in range(6):
        ang = math.radians(i * 60 + rnd.uniform(-20, 20))
        d = rw * rnd.uniform(0.45, 0.6)
        z = cz + rnd.uniform(-0.35, 0.15) * H * 0.25
        clumps.append(((math.cos(ang) * d, math.sin(ang) * d, z), rw * rnd.uniform(0.38, 0.48),
                       "M_TreeDark" if z < cz else "M_Tree"))
    for i in range(3):
        ang = math.radians(i * 120 + 40 + rnd.uniform(-20, 20))
        d = rw * 0.28
        clumps.append(((math.cos(ang) * d, math.sin(ang) * d, cz + H * 0.17), rw * rnd.uniform(0.32, 0.4),
                       "M_TreeLight"))
    for k, (c, r, m) in enumerate(clumps):
        top_r = min(r, H - 0.02 - c[2])
        p.blob(c, r, m, subdiv=2, wobble=0.22, seed=k + rnd.random() * 10,
               scale=(1, 1, max(0.55, min(0.85, top_r / r))))
    return at_base(p, lo, hi)


def street_lamp(old, o):
    lo, hi = local_bounds(old)
    H = hi.z - lo.z
    glow = material_verts(old, "M_LampGlow")
    gz = (sum(v.z for v in glow) / len(glow) - lo.z) if glow else H - 0.5
    p = toon.Part()
    # Plinth: stepped octagonal base, fluted-looking post, collar rings.
    p.lathe(toon.smooth_profile([(0, 0), (0.26, 0), (0.26, 0.08), (0.2, 0.12), (0.2, 0.42), (0.16, 0.5),
                                 (0.12, 0.56), (0.12, 0.62), (0.085, 0.7)], steps=2), "M_Metal", seg=8)
    head_bottom = gz - 0.32
    p.cyl((0, 0, 0.66), (0, 0, head_bottom - 0.35), 0.07, "M_Metal", seg=10, r2=0.055)
    for z in (0.7, head_bottom - 0.6):
        p.torus((0, 0, z), 0.08, 0.025, "M_Metal", seg=12, rseg=6)
    # Ornament under the lantern: a collar, a cup and little scroll arms.
    p.lathe(toon.smooth_profile([(0.05, head_bottom - 0.42), (0.09, head_bottom - 0.3), (0.06, head_bottom - 0.18),
                                 (0.16, head_bottom - 0.05), (0.2, head_bottom), (0, head_bottom + 0.001)], steps=2),
            "M_Metal", seg=10)
    for a in range(4):
        ang = math.radians(45 + a * 90)
        d = Vector((math.cos(ang), math.sin(ang), 0))
        p.torus((0, 0, 0), 0.08, 0.018, "M_Metal", seg=10, rseg=5,
                matrix=Matrix.Translation(d * 0.12 + Vector((0, 0, head_bottom - 0.2))) @
                Matrix.Rotation(ang, 4, "Z") @ Matrix.Rotation(math.pi / 2, 4, "X"))
    # Lantern: four-sided, wider at the top, glowing panes between corner posts, a hat and a finial.
    hb, ht = head_bottom, gz + 0.32
    p.lathe([(0, hb), (0.16, hb), (0.21, ht), (0, ht)], "M_LampGlow", seg=4, sq=0.0)
    for a in range(4):
        ang = math.radians(45 + a * 90)
        d0 = Vector((math.cos(ang), math.sin(ang), 0)) * 0.16 * math.sqrt(2) * 0.72
        d1 = Vector((math.cos(ang), math.sin(ang), 0)) * 0.21 * math.sqrt(2) * 0.72
        p.cyl(d0 + Vector((0, 0, hb)), d1 + Vector((0, 0, ht)), 0.022, "M_Metal", seg=6)
    p.lathe([(0, hb - 0.03), (0.2, hb - 0.03), (0.2, hb + 0.02), (0, hb + 0.02)], "M_Metal", seg=4)
    p.lathe(toon.smooth_profile([(0.27, ht), (0.29, ht + 0.03), (0.2, ht + 0.14), (0.08, ht + 0.24),
                                 (0.05, ht + 0.3), (0.07, ht + 0.34), (0, ht + 0.4)], steps=2), "M_Metal", seg=8)
    p.transform(Matrix.Rotation(math.radians(45), 4, "Z"))
    return at_base(p, lo, hi)


def hydrant(old, o):
    lo, hi = local_bounds(old)
    H = hi.z - lo.z
    s = H / 0.91
    p = toon.Part()
    prof = [(0, 0), (0.17, 0), (0.18, 0.04), (0.15, 0.07), (0.13, 0.1), (0.125, 0.55), (0.15, 0.57),
            (0.155, 0.62), (0.13, 0.64), (0.125, 0.66), (0.12, 0.74), (0.08, 0.81), (0.03, 0.84), (0, 0.845)]
    p.lathe(toon.smooth_profile([(r * s, z * s) for r, z in prof], steps=2), "M_Hydrant", seg=16)
    p.cyl((0, 0, 0.82 * s), (0, 0, 0.9 * s), 0.04 * s, "M_Hydrant", seg=6, bevel=0.01)  # top nut
    for d, r in ((Vector((1, 0, 0)), 0.055), (Vector((-1, 0, 0)), 0.055), (Vector((0, -1, 0)), 0.075)):
        z = 0.42 * s
        base = d * 0.11 * s + Vector((0, 0, z))
        p.cyl(base, base + d * 0.09 * s, r * s, "M_Hydrant", seg=12, bevel=0.01)
        p.cyl(base + d * 0.085 * s, base + d * 0.12 * s, r * 1.2 * s, "M_Hydrant", seg=6, bevel=0.008)
    # Bolts round the flange.
    for i in range(8):
        a = 2 * math.pi * i / 8
        p.cyl((math.cos(a) * 0.15 * s, math.sin(a) * 0.15 * s, 0.58 * s),
              (math.cos(a) * 0.15 * s, math.sin(a) * 0.15 * s, 0.645 * s), 0.014 * s, "M_Brass", seg=6)
    return at_base(p, lo, hi)


# ---------------------------------------------------------------- bar furniture
def stool(old, o):
    lo, hi = local_bounds(old)
    H = hi.z - lo.z
    r = (hi.x - lo.x) / 2
    p = toon.Part()
    seat = H - 0.09
    for i in range(4):
        a = math.radians(45 + i * 90)
        d = Vector((math.cos(a), math.sin(a), 0))
        p.cyl(d * r * 0.85, d * r * 0.5 + Vector((0, 0, seat)), 0.03, "M_Wood", seg=8, bevel=0.01)
    p.torus((0, 0, H * 0.33), r * 0.72, 0.016, "M_WoodDark", seg=16, rseg=5)
    p.lathe(toon.smooth_profile([(0, seat - 0.04), (r * 0.82, seat - 0.04), (r * 0.86, seat - 0.01),
                                 (r * 0.82, seat), (0, seat)], steps=1), "M_WoodDark", seg=16)
    p.lathe(toon.smooth_profile([(0, seat - 0.005), (r * 0.9, seat - 0.005), (r * 0.98, seat + 0.03),
                                 (r * 0.9, H - 0.01), (r * 0.5, H), (0, H)], steps=2), "M_RedFabric", seg=16)
    return at_base(p, lo, hi)


def chair(old, o):
    lo, hi = local_bounds(old)
    H = hi.z - lo.z
    c = (lo + hi) / 2
    # The backrest is the top of the old chair: its side tells where the chair faces.
    top = [v.co for v in old.vertices if v.co.z > lo.z + 0.8 * H]
    back = (sum(top, Vector()) / len(top) - c) if top else Vector((0, 1, 0))
    back.z = 0
    yaw = math.atan2(back.y, back.x) - math.pi / 2 if back.length > 0.05 else 0.0
    w, d = 0.46, 0.46
    seat = 0.45
    p = toon.Part()
    for sx in (-1, 1):
        for sy in (-1, 1):
            top_z = H if sy > 0 else seat
            p.cyl((sx * (w / 2 - 0.04), sy * (d / 2 - 0.04), 0), (sx * (w / 2 - 0.045), sy * (d / 2 - 0.045), top_z),
                  0.026, "M_Wood", seg=8, bevel=0.012)
    p.rbox((-w / 2 + 0.03, -d / 2 + 0.03, 0.14), (w / 2 - 0.03, -d / 2 + 0.06, 0.17), "M_WoodDark", bevel=0.01)
    p.rbox((-w / 2 + 0.03, d / 2 - 0.06, 0.14), (w / 2 - 0.03, d / 2 - 0.03, 0.17), "M_WoodDark", bevel=0.01)
    p.rbox((-w / 2, -d / 2, seat - 0.05), (w / 2, d / 2, seat), "M_Wood", bevel=0.018)
    p.blob((0, -0.01, seat + 0.012), 0.2, "M_RedFabric", subdiv=2, wobble=0.04, seed=1,
           scale=(1.05, 1.0, 0.16), flat_bottom=seat - 0.005)
    # Back: a curved top rail and three slats.
    p.rbox((-w / 2 + 0.01, d / 2 - 0.07, H - 0.13), (w / 2 - 0.01, d / 2 - 0.02, H - 0.01), "M_WoodDark", bevel=0.02)
    for x in (-0.11, 0, 0.11):
        p.rbox((x - 0.025, d / 2 - 0.06, seat + 0.03), (x + 0.025, d / 2 - 0.03, H - 0.12), "M_Wood", bevel=0.01)
    p.transform(Matrix.Rotation(yaw, 4, "Z"))
    return p.transform(Matrix.Translation((c.x, c.y, lo.z)))


def table(old, o):
    lo, hi = local_bounds(old)
    H = hi.z - lo.z
    R = (hi.x - lo.x) / 2
    p = toon.Part()
    p.lathe(toon.smooth_profile([(0, H - 0.075), (R * 0.97, H - 0.075), (R, H - 0.05), (R, H - 0.02),
                                 (R * 0.98, H), (0, H)], steps=2), "M_Wood", seg=24)
    p.lathe(toon.smooth_profile([(0, H - 0.09), (R * 0.85, H - 0.09), (R * 0.85, H - 0.07), (0, H - 0.07)],
                                steps=1), "M_WoodDark", seg=16)
    p.lathe(toon.smooth_profile([(0, 0), (R * 0.45, 0), (R * 0.46, 0.03), (R * 0.3, 0.07), (0.09, 0.12),
                                 (0.07, 0.2), (0.075, 0.24), (0.06, 0.28), (0.06, H - 0.2), (0.08, H - 0.16),
                                 (0.07, H - 0.12), (0.16, H - 0.09), (0, H - 0.085)], steps=2), "M_WoodDark", seg=12)
    return at_base(p, lo, hi)


def candle(old, o):
    lo, hi = local_bounds(old)
    p = toon.Part()
    p.lathe(toon.smooth_profile([(0, 0), (0.035, 0), (0.042, 0.008), (0.036, 0.014), (0.02, 0.012),
                                 (0.02, 0.02), (0, 0.02)], steps=2), "M_Brass", seg=12)
    p.lathe(toon.smooth_profile([(0, 0.012), (0.017, 0.012), (0.018, 0.05), (0.014, 0.056), (0, 0.055)],
                                steps=2), "M_Candle", seg=10)
    p.blob((0, 0, 0.068), 0.008, "M_NeonOrange", subdiv=1, wobble=0.0, scale=(1, 1, 1.7))
    return at_base(p, lo, hi)


def mug(old, o):
    lo, hi = local_bounds(old)
    H = hi.z - lo.z
    r = (hi.x - lo.x) / 2 * 0.8
    p = toon.Part()
    p.lathe(toon.smooth_profile([(0, 0), (r * 1.02, 0), (r * 1.06, 0.015), (r * 0.98, 0.03), (0, 0.03)],
                                steps=2), "M_MugGlass", seg=14)
    p.lathe(toon.smooth_profile([(0, 0.028), (r * 0.94, 0.028), (r * 1.0, H * 0.4), (r * 1.02, H * 0.8),
                                 (0, H * 0.8)], steps=2), "M_Beer", seg=14)
    for z in (0.3, 0.55):  # glass rings that make it read as a dimpled mug
        p.torus((0, 0, H * z), r * 1.0, 0.004, "M_MugGlass", seg=14, rseg=4)
    for k, (dx, dy, dz, rr) in enumerate(((0, 0, 0.82, 1.0), (0.35, 0.2, 0.86, 0.6), (-0.3, -0.25, 0.85, 0.6),
                                          (0.1, -0.35, 0.83, 0.55))):
        p.blob((dx * r, dy * r, H * dz), r * 0.55 * rr, "M_Foam", subdiv=2, wobble=0.15, seed=k,
               scale=(1.6 if k == 0 else 1, 1.6 if k == 0 else 1, 0.7), flat_bottom=H * 0.76)
    # Handle on +X (old mugs were round, so any side is fine).
    p.torus((0, 0, 0), H * 0.22, r * 0.18, "M_MugGlass", seg=12, rseg=6,
            matrix=Matrix.Translation((r * 1.0, 0, H * 0.45)) @ Matrix.Rotation(math.pi / 2, 4, "X"))
    return at_base(p, lo, hi)


def hanging_lamp(old, o):
    lo, hi = local_bounds(old)
    H = hi.z - lo.z
    R = min(hi.x - lo.x, hi.y - lo.y) / 2 * 0.95
    kind = o.name.split("_")[0]
    shade = {"PoolLamp": "M_EnamelGreen", "BarLamp": "M_Copper"}.get(kind, "M_Metal")
    p = toon.Part()
    # Ceiling canopy and cord.
    p.lathe([(0, H - 0.05), (0.07, H - 0.05), (0.08, H - 0.02), (0.06, H), (0, H)], "M_Metal", seg=10)
    p.cyl((0, 0, 0.3), (0, 0, H - 0.04), 0.008, "M_Metal", seg=5)
    # Shade: a wide dome with a rolled lip, a socket on top, a glowing bulb inside.
    sh = 0.3
    p.lathe(toon.smooth_profile([(0, sh), (0.04, sh), (0.06, sh - 0.01), (0.14, sh - 0.06), (R * 0.75, 0.1),
                                 (R * 0.98, 0.02), (R, 0.0), (R * 0.97, -0.005), (R * 0.9, 0.02), (R * 0.68, 0.1),
                                 (0.12, sh - 0.08), (0, sh - 0.06)], steps=2), shade, seg=20)
    p.cyl((0, 0, sh - 0.02), (0, 0, sh + 0.06), 0.035, "M_Brass", seg=10, bevel=0.01)
    p.torus((0, 0, 0.0), R * 0.985, 0.012, "M_Brass", seg=20, rseg=5)
    p.blob((0, 0, 0.1), 0.075, "M_LampGlow", subdiv=2, wobble=0.0, scale=(1, 1, 1.15))
    return at_base(p, lo, hi)


def beer_taps(old, o):
    lo, hi = local_bounds(old)
    W, D, H = hi.x - lo.x, hi.y - lo.y, hi.z - lo.z
    p = toon.Part()
    # Drip tray, two brass columns, a horizontal manifold with taps facing the room (-Y).
    p.rbox((-W / 2, -D / 2, 0), (W / 2, D / 2, 0.04), "M_Metal", bevel=0.012)
    p.rbox((-W / 2 + 0.02, -D / 2 + 0.02, 0.035), (W / 2 - 0.02, D / 2 - 0.02, 0.045), "M_Brass", bevel=0.005)
    bar_z = H * 0.52
    for x in (-W * 0.36, W * 0.36):
        p.lathe(toon.smooth_profile([(0, 0.04), (0.07, 0.04), (0.06, 0.08), (0.04, 0.12), (0.035, bar_z - 0.04),
                                     (0.05, bar_z), (0, bar_z + 0.01)], steps=2), "M_Brass", seg=10,
                matrix=Matrix.Translation((x, D * 0.1, 0)))
    p.cyl((-W * 0.42, D * 0.1, bar_z), (W * 0.42, D * 0.1, bar_z), 0.045, "M_Brass", seg=12, bevel=0.02)
    handles = ["M_LabelRed", "M_WoodDark", "M_AwningGreen", "M_Copper", "M_LabelDark"]
    n = 4
    for i in range(n):
        x = -W * 0.3 + W * 0.6 * i / (n - 1)
        base = Vector((x, D * 0.1, bar_z))
        p.cyl(base, base + Vector((0, -0.09, 0)), 0.03, "M_Brass", seg=10, bevel=0.01)
        p.cyl(base + Vector((0, -0.08, 0)), base + Vector((0, -0.09, -0.1)), 0.016, "M_Brass", seg=8, r2=0.012)
        # Handle: a tapered stick with a round badge facing the room.
        hb = base + Vector((0, -0.07, 0.03))
        p.cyl(hb, hb + Vector((0, 0, H * 0.42)), 0.022, handles[i % len(handles)], seg=8, r2=0.03, bevel=0.012)
        bz = hb + Vector((0, -0.03, H * 0.3))
        p.lathe([(0, 0), (0.05, 0), (0.05, 0.012), (0.04, 0.02), (0, 0.02)], "M_Brass", seg=14,
                matrix=Matrix.Translation(bz) @ Matrix.Rotation(math.pi / 2, 4, "X"))
        p.lathe([(0, 0), (0.035, 0), (0.035, 0.01), (0, 0.01)], handles[(i + 2) % len(handles)], seg=12,
                matrix=Matrix.Translation(bz + Vector((0, -0.015, 0))) @ Matrix.Rotation(math.pi / 2, 4, "X"))
    return at_base(p, lo, hi)


def pool_table(old, o):
    lo, hi = local_bounds(old)
    W, L = hi.x - lo.x, hi.y - lo.y
    # The felt is where the balls lie: the old felt's top edge would bury them (their spawn points
    # come from these objects).
    ball = bpy.data.objects["PoolBall_01"]
    top = min((ball.matrix_world @ v.co).z for v in ball.data.vertices) - (o.matrix_world @ lo).z
    H = hi.z - lo.z
    rail = 0.13
    In, Li = W / 2 - rail, L / 2 - rail  # half sizes of the playing field
    R = 0.085  # pocket radius; a ball is 0.057 across
    floor = top - 0.27  # bottom of the cups, inside the body
    pockets = [(x * (In + 0.005), y * (Li + 0.005)) for x in (-1, 1) for y in (-1, 1)] + \
              [(x * (In + 0.01), 0.0) for x in (-1, 1)]

    def holes(corner, side):
        bm = bmesh.new()
        for x, y in pockets:
            radius = side if y == 0 else corner
            bmesh.ops.create_cone(bm, cap_ends=True, segments=24, radius1=radius, radius2=radius,
                                  depth=H + 0.2 - floor,
                                  matrix=Matrix.Translation((x, y, (floor + H + 0.2) / 2)))
        return bm

    # The cushions end in curved jaws behind the hole. Two cushions meet at a corner, so their jaws
    # are cut wider there: this leaves a mouth of ~0.11 m between their noses, about two balls.
    hole, jaw = holes(R, R), holes(0.135, R + 0.015)

    def carved(p, x0, y0, z0, x1, y1, z1, mat, cutter, bevel):
        q = toon.Part()
        q.rbox((x0, y0, z0), (x1, y1, z1), mat, bevel=bevel, segs=1 if bevel < 0.02 else 2)
        p.add(q.carve(cutter).bm, mat)

    p = toon.Part()
    # Real pockets: felt, cushions, rails and body are cut through (toon.Part.carve), so a ball drops
    # into a closed cup under the hole; the table's MeshCollider gets the same holes.
    carved(p, -In - 0.02, -Li - 0.02, top - 0.08, In + 0.02, Li + 0.02, top, "M_Felt", hole, 0.01)
    carved(p, -W / 2 + 0.04, -L / 2 + 0.04, top - 0.3, W / 2 - 0.04, L / 2 - 0.04, top - 0.12, "M_Wood", hole, 0.03)
    # Rails: dark wood with a rounded top.
    carved(p, -W / 2, -L / 2, top - 0.17, -In, L / 2, H, "M_WoodDark", hole, 0.04)
    carved(p, In, -L / 2, top - 0.17, W / 2, L / 2, H, "M_WoodDark", hole, 0.04)
    carved(p, -W / 2, -L / 2, top - 0.17, W / 2, -Li, H, "M_WoodDark", hole, 0.04)
    carved(p, -W / 2, Li, top - 0.17, W / 2, L / 2, H, "M_WoodDark", hole, 0.04)
    # Cushions along the rails, broken by the pockets.
    nose, cush = 0.04, 0.055
    for x in (-1, 1):
        carved(p, min(x * (In - nose), x * (In + 0.005)), -Li, top - 0.002,
               max(x * (In - nose), x * (In + 0.005)), Li, top + cush, "M_FeltCushion", jaw, 0.012)
    for y in (-1, 1):
        carved(p, -In, min(y * (Li - nose), y * (Li + 0.005)), top - 0.002,
               In, max(y * (Li - nose), y * (Li + 0.005)), top + cush, "M_FeltCushion", jaw, 0.012)
    # A black cup from the felt down, and a leather liner with a lip on the rail. The liner is cut
    # away over the playing field, where there is no rail to line.
    field = bmesh.new()
    bmesh.ops.create_cube(field, size=1.0, matrix=Matrix.LocRotScale(
        Vector((0, 0, H / 2 + top / 2)), None, Vector((In * 2, Li * 2, H - top + 0.2))))
    cup = [(0, floor), (R, floor), (R, top - 0.002), (R - 0.008, top - 0.002), (R - 0.008, floor + 0.012), (0, floor + 0.012)]
    liner = [(R - 0.008, top - 0.001), (R + 0.002, top - 0.001), (R + 0.002, H - 0.006), (R + 0.022, H - 0.006),
             (R + 0.022, H + 0.002), (R + 0.012, H + 0.008), (R - 0.008, H + 0.008)]
    for x, y in pockets:
        at = Matrix.Translation((x, y, 0))
        p.lathe(cup, "M_PocketDark", seg=24, matrix=at)
        q = toon.Part()
        q.ring(liner, "M_PocketLeather", seg=24, matrix=at)
        p.add(q.carve(field).bm, "M_PocketLeather")
    for bm in (hole, jaw, field):
        bm.free()
    # Chunky turned legs.
    leg = toon.smooth_profile([(0, 0), (0.1, 0), (0.11, 0.04), (0.08, 0.08), (0.09, 0.2), (0.07, 0.32),
                               (0.08, top - 0.36), (0.1, top - 0.3), (0, top - 0.29)], steps=2)
    for x, y in ((-1, -1), (1, -1), (-1, 1), (1, 1)):
        p.lathe(leg, "M_WoodDark", seg=10, matrix=Matrix.Translation((x * (W / 2 - 0.2), y * (L / 2 - 0.25), 0)))
    # Brass diamonds on the rails, between the pockets.
    for y in (-0.33, -0.17, 0.17, 0.33):
        for x in (-1, 1):
            p.lathe([(0, 0), (0.015, 0), (0, 0.006)], "M_Brass", seg=4,
                    matrix=Matrix.Translation((x * (W / 2 - rail / 2), y * L, H)))
    return at_base(p, lo, hi)


# ---------------------------------------------------------------- bar room
def rbx(p, x0, x1, y0, y1, z0, z1, mat, bevel=0.02, segs=1, m=None):
    p.rbox((min(x0, x1), min(y0, y1), min(z0, z1)), (max(x0, x1), max(y0, y1), max(z0, z1)), mat,
           bevel=bevel, segs=segs, matrix=m)


def on_wall(p, o, lo, hi):
    """A wall item built facing -Y around (0, 0) with its base at z 0, turned to face the room
    (it hangs on the +X or -X wall) and moved to the old mesh's footprint."""
    world_x = (o.matrix_world @ ((lo + hi) / 2)).x
    rot = Matrix.Rotation(-math.pi / 2 if world_x > 0 else math.pi / 2, 4, "Z")
    p.transform(rot)
    c = (lo + hi) / 2
    return p.transform(Matrix.Translation((c.x, c.y, lo.z)))


def wall_dims(lo, hi):
    """(width along the wall, depth out of it, height) of a wall item."""
    return hi.y - lo.y, hi.x - lo.x, hi.z - lo.z


def bar_counter(old, o):
    lo, hi = local_bounds(old)
    W, H = hi.x - lo.x, hi.z - lo.z
    y0, y1 = lo.y, hi.y  # y0 faces the room
    p = toon.Part()
    rbx(p, -W / 2 + 0.15, W / 2 - 0.15, y0 + 0.17, y1 - 0.08, 0.0, H - 0.1, "M_WoodDark", bevel=0.03)
    rbx(p, -W / 2 + 0.12, W / 2 - 0.12, y0 + 0.08, y0 + 0.2, 0.0, 0.14, "M_WoodDark", bevel=0.03)
    n = int((W - 0.3) / 0.3)
    pw = (W - 0.3) / n
    rnd = toon.rng(o.name)
    for i in range(n):
        x = -W / 2 + 0.15 + i * pw
        rbx(p, x + 0.008, x + pw - 0.008, y0 + 0.11, y0 + 0.19, 0.14, H - 0.16,
            "M_Wood" if rnd.random() < 0.7 else "M_WoodDark", bevel=0.025)
    rbx(p, -W / 2 + 0.12, W / 2 - 0.12, y0 + 0.06, y0 + 0.2, H - 0.2, H - 0.1, "M_WoodDark", bevel=0.03)
    for x in (-W / 2 + 0.15, W / 2 - 0.15):
        rbx(p, x - 0.1, x + 0.1, y0 + 0.06, y1 - 0.05, 0.0, H - 0.1, "M_WoodDark", bevel=0.04)
    rbx(p, -W / 2, W / 2, y0, y1, H - 0.1, H, "M_Wood", bevel=0.04, segs=2)
    # Brass foot rail on brackets.
    ry, rz_ = y0 + 0.0, 0.2
    p.cyl((-W / 2 + 0.25, ry, rz_), (W / 2 - 0.25, ry, rz_), 0.028, "M_Brass", seg=10, bevel=0.012)
    for k in range(5):
        x = -W / 2 + 0.4 + (W - 0.8) * k / 4
        p.cyl((x, y0 + 0.15, rz_ + 0.05), (x, ry, rz_), 0.02, "M_Brass", seg=6)
    return p.transform(Matrix.Translation(((lo.x + hi.x) / 2, 0, lo.z)))


def back_shelf(old, o):
    lo, hi = local_bounds(old)
    W = hi.x - lo.x
    # Board heights from the old mesh (the bottles stand on their tops): the big upward faces.
    tops = sorted({round(poly.center.z, 3) for poly in old.polygons if poly.normal.z > 0.9 and poly.area > 1.0})
    p = toon.Part()
    y0, y1 = lo.y, hi.y
    # Back of vertical planks, side posts, the boards with a rounded lip, a crown on top.
    n = int(W / 0.35)
    for i in range(n):
        x = lo.x + 0.1 + (W - 0.2) * i / n
        rbx(p, x + 0.005, x + (W - 0.2) / n - 0.005, y1 - 0.07, y1, lo.z, hi.z, "M_Wood" if i % 3 else "M_WoodDark",
            bevel=0.015)
    for x in (lo.x, hi.x - 0.1):
        rbx(p, x, x + 0.1, y0, y1, lo.z - 0.02, hi.z + 0.12, "M_WoodDark", bevel=0.03)
    for zt in tops:
        rbx(p, lo.x + 0.05, hi.x - 0.05, y0, y1 - 0.05, zt - 0.08, zt, "M_WoodDark", bevel=0.02)
        rbx(p, lo.x + 0.05, hi.x - 0.05, y0 - 0.02, y0 + 0.04, zt - 0.1, zt + 0.02, "M_Wood", bevel=0.015)
    rbx(p, lo.x - 0.06, hi.x + 0.06, y0 - 0.08, y1, hi.z + 0.12, hi.z + 0.22, "M_WoodDark", bevel=0.04, segs=2)
    return p


def back_counter(old, o):
    lo, hi = local_bounds(old)
    W, D, H = hi.x - lo.x, hi.y - lo.y, hi.z - lo.z
    p = toon.Part()
    rbx(p, lo.x + 0.04, hi.x - 0.04, lo.y + 0.05, hi.y, lo.z, hi.z - 0.06, "M_WoodDark", bevel=0.03)
    rbx(p, lo.x, hi.x, lo.y, hi.y, hi.z - 0.07, hi.z, "M_Wood", bevel=0.03, segs=2)
    n = max(2, round(W / 0.75))
    dw = (W - 0.2) / n
    for i in range(n):
        x = lo.x + 0.1 + i * dw
        rbx(p, x + 0.03, x + dw - 0.03, lo.y + 0.01, lo.y + 0.07, lo.z + 0.12, hi.z - 0.14, "M_Wood", bevel=0.02)
        rbx(p, x + 0.12, x + dw - 0.12, lo.y - 0.01, lo.y + 0.02, lo.z + 0.24, hi.z - 0.26, "M_WoodDark", bevel=0.015)
        kx = x + (dw - 0.12 if i % 2 == 0 else 0.12)
        p.cyl((kx, lo.y + 0.02, lo.z + H * 0.6), (kx, lo.y - 0.04, lo.z + H * 0.6), 0.02, "M_Brass", seg=6)
    return p


def cash_register(old, o):
    lo, hi = local_bounds(old)
    W, D, H = hi.x - lo.x, hi.y - lo.y, hi.z - lo.z
    c = (lo + hi) / 2
    p = toon.Part()
    rbx(p, -W / 2, W / 2, -D / 2, D / 2, 0.0, H * 0.3, "M_Brass", bevel=0.02)
    rbx(p, -W / 2 + 0.03, W / 2 - 0.03, -D / 2 - 0.01, -D / 2 + 0.02, 0.03, H * 0.25, "M_Copper", bevel=0.01)
    # Sloped key bed (towards -Y) and the display box on top.
    sl = Matrix.Translation((0, -D / 2 + 0.02, H * 0.3)) @ Matrix.Rotation(math.radians(30), 4, "X")
    rbx(p, -W / 2 + 0.01, W / 2 - 0.01, 0.0, D * 0.55, 0.0, 0.04, "M_Brass", bevel=0.015, m=sl)
    for i in range(4):
        for j in range(3):
            kx = -W / 2 + 0.06 + (W - 0.12) * i / 3
            ky = 0.04 + (D * 0.45) * j / 2
            rbx(p, kx - 0.018, kx + 0.018, ky - 0.018, ky + 0.018, 0.035, 0.06, "M_Label", bevel=0.008, m=sl)
    rbx(p, -W / 2 + 0.03, W / 2 - 0.03, 0.0, D / 2, H * 0.3, H * 0.62, "M_Brass", bevel=0.02)
    rbx(p, -W * 0.3, W * 0.3, -D * 0.1, D * 0.3, H * 0.62, H, "M_Brass", bevel=0.02)
    rbx(p, -W * 0.24, W * 0.24, -D * 0.12, -D * 0.08, H * 0.7, H * 0.93, "M_TV", bevel=0.008)
    return p.transform(Matrix.Translation((c.x, c.y, lo.z)))


def jukebox(old, o):
    lo, hi = local_bounds(old)
    w, d, H = wall_dims(lo, hi)
    r = w / 2
    body = H - r
    p = toon.Part()
    rbx(p, -w / 2, w / 2, -d / 2, d / 2, 0.0, body, "M_WoodDark", bevel=0.04, segs=2)
    rbx(p, -w / 2 - 0.02, w / 2 + 0.02, -d / 2 - 0.02, d / 2 + 0.02, 0.0, 0.1, "M_Metal", bevel=0.03)
    # Dome top: a fat cylinder across, with glowing arches on its face.
    p.cyl((0, -d / 2, body), (0, d / 2, body), r, "M_WoodDark", seg=20, bevel=0.03)
    face = Matrix.Rotation(math.pi / 2, 4, "X")
    p.torus((0, 0, 0), r - 0.05, 0.035, "M_NeonOrange", seg=20, rseg=5, matrix=Matrix.Translation((0, -d / 2 - 0.01, body)) @ face)
    p.torus((0, 0, 0), r - 0.16, 0.03, "M_NeonPink", seg=18, rseg=5, matrix=Matrix.Translation((0, -d / 2 - 0.01, body)) @ face)
    rbx(p, -r + 0.22, r - 0.22, -d / 2 - 0.03, -d / 2 + 0.02, body - 0.05, body + 0.25, "M_Label", bevel=0.02)
    # Side glow tubes, the record window, the selection buttons, the speaker grille.
    for sx in (-1, 1):
        p.cyl((sx * (w / 2 - 0.06), -d / 2 - 0.02, 0.15), (sx * (w / 2 - 0.06), -d / 2 - 0.02, body), 0.045,
              "M_NeonWhite", seg=8, bevel=0.02)
    rbx(p, -w / 2 + 0.16, w / 2 - 0.16, -d / 2 - 0.03, -d / 2 + 0.02, body - 0.55, body - 0.12, "M_NeonPink", bevel=0.03)
    rbx(p, -w / 2 + 0.16, w / 2 - 0.16, -d / 2 - 0.06, -d / 2 + 0.02, body - 0.66, body - 0.58, "M_Chalk", bevel=0.02)
    for i in range(6):
        bx = -w / 2 + 0.22 + (w - 0.44) * i / 5
        rbx(p, bx - 0.02, bx + 0.02, -d / 2 - 0.08, -d / 2 - 0.04, body - 0.64, body - 0.6, "M_NeonOrange", bevel=0.008)
    rbx(p, -w / 2 + 0.14, w / 2 - 0.14, -d / 2 - 0.03, -d / 2 + 0.02, 0.15, body - 0.75, "M_Metal", bevel=0.03)
    for k in range(6):
        z = 0.22 + (body - 1.0) * k / 5
        rbx(p, -w / 2 + 0.18, w / 2 - 0.18, -d / 2 - 0.05, -d / 2 - 0.02, z, z + 0.04, "M_Brass", bevel=0.01)
    return on_wall(p, o, lo, hi)


def tv(old, o):
    lo, hi = local_bounds(old)
    w, d, H = wall_dims(lo, hi)
    p = toon.Part()
    # Bracket shelf, a fat CRT box, the curved screen (lit) in a bezel, knobs, rabbit ears.
    rbx(p, -w * 0.35, w * 0.35, -d / 2 + 0.1, d / 2, 0.0, 0.05, "M_Metal", bevel=0.015)
    rbx(p, -w / 2, w / 2, -d / 2, d / 2 - 0.05, 0.05, H - 0.12, "M_LabelDark", bevel=0.08, segs=2)
    rbx(p, -w / 2 + 0.06, w * 0.18, -d / 2 - 0.03, -d / 2 + 0.05, 0.12, H - 0.19, "M_Metal", bevel=0.05, segs=2)
    p.blob((-w * 0.16, -d / 2 - 0.02, (H - 0.07) / 2), 0.29, "M_TV", subdiv=2, wobble=0.0,
           scale=(1.15, 0.12, 0.85))
    for k in range(3):
        z = 0.2 + k * 0.14
        p.cyl((w * 0.33, -d / 2, z), (w * 0.33, -d / 2 - 0.05, z), 0.04, "M_Brass", seg=8, bevel=0.01)
    rbx(p, w * 0.24, w * 0.42, -d / 2 - 0.02, -d / 2 + 0.01, H * 0.62, H * 0.66, "M_Chalk", bevel=0.005)
    for sx in (-1, 1):
        p.cyl((0, 0, H - 0.12), (sx * 0.28, 0.05, H + 0.05), 0.012, "M_Metal", seg=5)
    p.blob((0, 0, H - 0.1), 0.07, "M_Metal", subdiv=1, wobble=0.0, scale=(1, 1, 0.6))
    return on_wall(p, o, lo, hi)


PICTURE_CANVAS = ["M_Label", "M_LabelRed", "M_AwningGreen", "M_AwningBlue", "M_Purple"]
PICTURE_FRAME = ["M_WoodDark", "M_Brass", "M_Wood"]


def picture(old, o):
    lo, hi = local_bounds(old)
    w, d, H = wall_dims(lo, hi)
    rnd = toon.rng(o.name)
    canvas = rnd.choice(PICTURE_CANVAS)
    frame = rnd.choice(PICTURE_FRAME)
    p = toon.Part()
    f = 0.06
    rbx(p, -w / 2, w / 2, -d / 2, d / 2, 0.0, f, frame, bevel=0.02)
    rbx(p, -w / 2, w / 2, -d / 2, d / 2, H - f, H, frame, bevel=0.02)
    rbx(p, -w / 2, -w / 2 + f, -d / 2, d / 2, 0.0, H, frame, bevel=0.02)
    rbx(p, w / 2 - f, w / 2, -d / 2, d / 2, 0.0, H, frame, bevel=0.02)
    rbx(p, -w / 2 + f, w / 2 - f, -d / 2 + 0.02, d / 2, f, H - f, canvas, bevel=0.0)
    # A simple chunky motif: clover, mountain or mug, like the concept's bottle labels.
    motif = rnd.choice(["clover", "mountain", "mug", "dot"])
    ink = rnd.choice([m for m in ("M_LabelDark", "M_AwningWhite", "M_Beer", "M_Felt") if m != canvas])
    cz = H / 2
    face = Matrix.Rotation(math.pi / 2, 4, "X")
    s = min(w, H) * 0.22
    yf = -d / 2 + 0.015
    if motif == "clover":
        for a in (90, 210, 330):
            v = Vector((math.cos(math.radians(a)), 0, math.sin(math.radians(a)))) * s * 0.55
            p.lathe([(0, 0), (s * 0.55, 0), (s * 0.55, 0.012), (0, 0.012)], ink, seg=12,
                    matrix=Matrix.Translation(Vector((0, yf, cz)) + v) @ face)
        rbx(p, -0.012, 0.012, yf - 0.012, yf, cz - s * 1.4, cz, ink, bevel=0)
    elif motif == "mountain":
        bm_pts = [(-s * 1.4, cz - s * 0.8), (0, cz + s), (s * 1.4, cz - s * 0.8)]
        for x0, x1 in ((-s * 1.4, s * 1.4),):
            p.lathe([(0, 0), (s * 0.3, 0), (s * 0.3, 0.012), (0, 0.012)], "M_Beer", seg=10,
                    matrix=Matrix.Translation((s * 0.9, yf, cz + s * 0.8)) @ face)
        import bmesh
        bm = bmesh.new()
        a = [bm.verts.new((x, yf, z)) for x, z in bm_pts]
        b = [bm.verts.new((x, yf - 0.012, z)) for x, z in bm_pts]
        bm.faces.new(a)
        bm.faces.new(list(reversed(b)))
        for i in range(3):
            j = (i + 1) % 3
            bm.faces.new((a[i], b[i], b[j], a[j]))
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        p.add(bm, ink)
    elif motif == "mug":
        rbx(p, -s * 0.6, s * 0.6, yf - 0.012, yf, cz - s, cz + s * 0.6, ink, bevel=0.01)
        p.lathe([(0, 0), (s * 0.4, 0), (s * 0.4, 0.012), (0, 0.012)], "M_AwningWhite", seg=10,
                matrix=Matrix.Translation((0, yf - 0.004, cz + s * 0.7)) @ face)
        p.torus((s * 0.75, yf - 0.006, cz - s * 0.2), s * 0.3, 0.012, ink, seg=10, rseg=4, matrix=None)
    else:
        p.lathe([(0, 0), (s, 0), (s, 0.012), (0, 0.012)], ink, seg=16, matrix=Matrix.Translation((0, yf, cz)) @ face)
    return on_wall(p, o, lo, hi)


def coat_rack(old, o):
    lo, hi = local_bounds(old)
    H = hi.z - lo.z
    c = (lo + hi) / 2
    p = toon.Part()
    for i in range(4):
        a = math.radians(45 + 90 * i)
        p.cyl((0, 0, 0.12), (math.cos(a) * 0.19, math.sin(a) * 0.19, 0.0), 0.025, "M_WoodDark", seg=6, bevel=0.01)
    p.lathe(toon.smooth_profile([(0, 0.05), (0.06, 0.05), (0.035, 0.2), (0.03, H - 0.15), (0.045, H - 0.08),
                                 (0.03, H - 0.02), (0, H)], steps=1), "M_WoodDark", seg=8)
    for i in range(4):
        a = math.radians(90 * i)
        d = Vector((math.cos(a), math.sin(a), 0))
        p.cyl(Vector((0, 0, H - 0.25)), Vector((0, 0, H - 0.12)) + d * 0.16, 0.014, "M_Brass", seg=5)
    # A long coat on one hook and a hat on another, like the concept's.
    p.blob((0.07, 0.12, H - 0.62), 0.2, "M_AwningGreen", subdiv=2, wobble=0.12, seed=3, scale=(0.9, 0.55, 2.0))
    p.lathe(toon.smooth_profile([(0, H - 0.06), (0.14, H - 0.06), (0.15, H - 0.04), (0.09, H - 0.03),
                                 (0.085, H + 0.05), (0, H + 0.06)], steps=1), "M_LabelDark", seg=12,
            matrix=Matrix.Translation((-0.1, -0.05, 0)))
    return p.transform(Matrix.Translation((c.x, c.y, lo.z)))


def dartboard_model(old, o):
    lo, hi = local_bounds(old)
    w, d, H = wall_dims(lo, hi)
    R = min(w, H) / 2
    p = toon.Part()
    face = Matrix.Translation((0, d / 2, H / 2)) @ Matrix.Rotation(math.pi / 2, 4, "X")
    # A dark round cabinet with a rim (DartsBuilder paints the scoring face just in front).
    p.lathe(toon.smooth_profile([(0, 0), (R * 0.97, 0), (R, d * 0.15), (R, d * 0.85), (R * 0.95, d),
                                 (0, d)], steps=1), "M_LabelDark", seg=28, matrix=face)
    p.torus((0, 0, 0), R * 0.94, 0.018, "M_Metal", seg=28, rseg=5,
            matrix=Matrix.Translation((0, -d / 2 + 0.01, H / 2)) @ Matrix.Rotation(math.pi / 2, 4, "X"))
    return on_wall(p, o, lo, hi)


def back_door(old, o):
    lo, hi = local_bounds(old)
    w, d, H = wall_dims(lo, hi)
    p = toon.Part()
    rbx(p, -w / 2, w / 2, -d / 2, d / 2, 0.0, H, "M_WoodDark", bevel=0.03)
    n = 5
    for i in range(n):
        x = -w / 2 + 0.08 + (w - 0.16) * i / n
        rbx(p, x + 0.006, x + (w - 0.16) / n - 0.006, -d / 2 - 0.03, -d / 2 + 0.01, 0.05, H - 0.08, "M_Wood", bevel=0.015)
    for z in (0.35, H - 0.45):
        rbx(p, -w / 2 + 0.06, w / 2 - 0.06, -d / 2 - 0.06, -d / 2 - 0.02, z, z + 0.14, "M_WoodDark", bevel=0.02)
    face = Matrix.Rotation(math.pi / 2, 4, "X")
    pz = H * 0.7
    p.torus((0, 0, 0), 0.2, 0.045, "M_Brass", seg=20, rseg=6, matrix=Matrix.Translation((0, -d / 2 - 0.05, pz)) @ face)
    p.lathe([(0, 0), (0.2, 0), (0.2, 0.02), (0, 0.02)], "M_Purple", seg=20,
            matrix=Matrix.Translation((0, -d / 2 - 0.02, pz)) @ face)
    p.cyl((w / 2 - 0.15, -d / 2 - 0.02, H * 0.45), (w / 2 - 0.15, -d / 2 - 0.1, H * 0.45), 0.035, "M_Brass", seg=8, bevel=0.015)
    return on_wall(p, o, lo, hi)


def pillar(old, o):
    lo, hi = local_bounds(old)
    c = (lo + hi) / 2
    hx, hy = (hi.x - lo.x) / 2, (hi.y - lo.y) / 2
    H = hi.z - lo.z
    rnd = toon.rng(o.name)
    p = toon.Part()
    rbx(p, -hx + 0.04, hx - 0.04, -hy + 0.04, hy - 0.04, 0.0, H, "M_BrickDark", bevel=0.05)
    rbx(p, -hx - 0.03, hx + 0.03, -hy - 0.03, hy + 0.03, 0.0, 0.5, "M_Trim", bevel=0.05, segs=2)
    rbx(p, -hx - 0.05, hx + 0.05, -hy - 0.05, hy + 0.05, H - 0.25, H - 0.05, "M_WoodDark", bevel=0.04)
    # Chunky bricks standing out here and there.
    z = 0.7
    while z < H - 0.5:
        for _ in range(2):
            side = rnd.randrange(4)
            bw, bh = rnd.uniform(0.22, 0.34), 0.13
            t = rnd.uniform(-0.15, 0.15)
            if side == 0:
                rbx(p, t - bw / 2, t + bw / 2, -hy, -hy + 0.06, z, z + bh, "M_BrickDark", bevel=0.025)
            elif side == 1:
                rbx(p, t - bw / 2, t + bw / 2, hy - 0.06, hy, z, z + bh, "M_BrickDark", bevel=0.025)
            elif side == 2:
                rbx(p, -hx, -hx + 0.06, t - bw / 2, t + bw / 2, z, z + bh, "M_BrickDark", bevel=0.025)
            else:
                rbx(p, hx - 0.06, hx, t - bw / 2, t + bw / 2, z, z + bh, "M_BrickDark", bevel=0.025)
        z += rnd.uniform(0.35, 0.6)
    return p.transform(Matrix.Translation((c.x, c.y, lo.z)))


def ceiling(old, o):
    lo, hi = local_bounds(old)
    p = toon.Part()
    # Boards along the room under the slab, the old cross beams (positions from the old mesh)
    # fattened, a ridge beam, corbels where the beams meet the walls.
    rbx(p, lo.x, hi.x, lo.y, hi.y, hi.z - 0.12, hi.z, "M_WoodDark", bevel=0.0)
    n = int((hi.x - lo.x) / 0.32)
    rnd = toon.rng(o.name)
    for i in range(n):
        x = lo.x + (hi.x - lo.x) * i / n
        rbx(p, x + 0.008, x + (hi.x - lo.x) / n - 0.008, lo.y, hi.y, hi.z - 0.2, hi.z - 0.12,
            "M_Wood" if rnd.random() < 0.6 else "M_WoodFloor", bevel=0.015)
    beams = []
    for poly in old.polygons:
        if poly.normal.z < -0.9 and poly.center.z < lo.z + 0.05:
            xs = [old.vertices[v].co for v in poly.vertices]
            y0, y1 = min(v.y for v in xs), max(v.y for v in xs)
            if y1 - y0 < 1.0:
                beams.append(((y0 + y1) / 2))
    for yc in sorted(set(round(b, 3) for b in beams)):
        rbx(p, lo.x, hi.x, yc - 0.17, yc + 0.17, lo.z - 0.02, hi.z - 0.19, "M_WoodDark", bevel=0.04, segs=2)
        for x in (lo.x, hi.x):
            sx = 1 if x == lo.x else -1
            rbx(p, x, x + sx * 0.25, yc - 0.15, yc + 0.15, lo.z - 0.32, lo.z + 0.05, "M_WoodDark", bevel=0.04)
    rbx(p, -0.17, 0.17, lo.y, hi.y, lo.z + 0.03, hi.z - 0.19, "M_WoodDark", bevel=0.04, segs=2)
    return p


def wall_shelf(old, o):
    lo, hi = local_bounds(old)
    w, d, H = wall_dims(lo, hi)
    p = toon.Part()
    rbx(p, -w / 2, w / 2, -d / 2, d / 2, 0.0, H, "M_Wood", bevel=0.015)
    rbx(p, -w / 2, w / 2, -d / 2 - 0.01, -d / 2 + 0.03, -0.04, H, "M_WoodDark", bevel=0.012)
    for x in (-w / 2 + 0.3, w / 2 - 0.3):
        import bmesh
        bm = bmesh.new()
        pts = [(d / 2, 0.0), (d / 2, -0.28), (-d / 2 + 0.05, 0.0)]
        a = [bm.verts.new((x - 0.03, y, z)) for y, z in pts]
        b = [bm.verts.new((x + 0.03, y, z)) for y, z in pts]
        bm.faces.new(a)
        bm.faces.new(list(reversed(b)))
        for i in range(3):
            j = (i + 1) % 3
            bm.faces.new((a[i], b[i], b[j], a[j]))
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        p.add(bm, "M_WoodDark")
    return on_wall(p, o, lo, hi)


def potted_plant(old, o):
    lo, hi = local_bounds(old)
    W = min(hi.x - lo.x, hi.y - lo.y)
    H = hi.z - lo.z
    c = (lo + hi) / 2
    rnd = toon.rng(o.name)
    p = toon.Part()
    r = W * 0.36
    ph = H * 0.42
    p.lathe(toon.smooth_profile([(0, 0), (r * 0.75, 0), (r, ph * 0.85), (r * 1.12, ph * 0.88), (r * 1.12, ph),
                                 (r * 0.95, ph), (0, ph - 0.02)], steps=2), "M_BrickOrange", seg=14)
    p.lathe([(0, ph - 0.05), (r * 0.97, ph - 0.05), (r * 0.97, ph - 0.03), (0, ph - 0.03)], "M_Soil", seg=12)
    # Leaves: a few lumpy clumps, light on top.
    for k in range(5):
        a = rnd.uniform(0, 2 * math.pi)
        d = rnd.uniform(0, W * 0.22)
        z = ph + (H - ph) * rnd.uniform(0.25, 0.55)
        p.blob((math.cos(a) * d, math.sin(a) * d, z), W * rnd.uniform(0.2, 0.28),
               "M_TreeLight" if z > ph + (H - ph) * 0.45 else "M_Plant", subdiv=2, wobble=0.25, seed=k + 7,
               scale=(1, 1, 0.85))
    return p.transform(Matrix.Translation((c.x, c.y, lo.z)))


def bench_planters(old, o):
    lo, hi = local_bounds(old)
    p = toon.Part()
    # Old layout: a planter at the low-x end (0.7 m), the bench over the rest, its back on +Y.
    px1 = lo.x + 0.7
    pc = Vector(((lo.x + px1) / 2, (lo.y + hi.y) / 2, lo.z))
    pot = potted_plant_part(0.7, hi.z - lo.z, o.name)
    pot.transform(Matrix.Translation(pc))
    merge_part(p, pot)
    bx0, bx1 = px1 - 0.1, hi.x
    y0, y1 = lo.y + 0.05, hi.y - 0.12
    seat = 0.47
    for x in (bx0 + 0.15, bx1 - 0.15):
        rbx(p, x - 0.07, x + 0.07, y0 + 0.03, y1 - 0.03, 0.0, seat - 0.05, "M_WoodDark", bevel=0.025)
        rbx(p, x - 0.07, x + 0.07, y1 - 0.1, y1 + 0.02, 0.0, hi.z - lo.z - 0.02, "M_WoodDark", bevel=0.025)
    rbx(p, bx0 + 0.15, bx1 - 0.15, y0 + 0.15, y1 - 0.15, 0.12, 0.2, "M_WoodDark", bevel=0.02)
    for i in range(3):
        ya = y0 + (y1 - y0) * i / 3
        rbx(p, bx0, bx1, ya + 0.01, ya + (y1 - y0) / 3 - 0.01, seat - 0.06, seat, "M_Wood", bevel=0.02)
    H = hi.z - lo.z
    for zb in (seat + 0.15, seat + 0.38):
        rbx(p, bx0, bx1, y1 - 0.02, y1 + 0.05, zb, zb + 0.16, "M_Wood", bevel=0.02)
    return p.transform(Matrix.Translation((0, 0, lo.z)))


def potted_plant_part(W, H, name):
    rnd = toon.rng(name, "pot")
    p = toon.Part()
    r = W * 0.36
    ph = H * 0.45
    p.lathe(toon.smooth_profile([(0, 0), (r * 0.75, 0), (r, ph * 0.85), (r * 1.12, ph * 0.88), (r * 1.12, ph),
                                 (r * 0.95, ph), (0, ph - 0.02)], steps=2), "M_BrickOrange", seg=14)
    for k in range(5):
        a = rnd.uniform(0, 2 * math.pi)
        d = rnd.uniform(0, W * 0.2)
        z = ph + (H - ph) * rnd.uniform(0.25, 0.5)
        p.blob((math.cos(a) * d, math.sin(a) * d, z), W * rnd.uniform(0.2, 0.27),
               "M_TreeLight" if z > ph + (H - ph) * 0.42 else "M_Plant", subdiv=2, wobble=0.25, seed=k + 3,
               scale=(1, 1, 0.85))
    return p


def merge_part(dst, src):
    vmap = {v: dst.bm.verts.new(v.co) for v in src.bm.verts}
    for f in src.bm.faces:
        try:
            nf = dst.bm.faces.new([vmap[v] for v in f.verts])
        except ValueError:
            continue
        nf.material_index = dst._mi(src.mats[f.material_index])
        nf.smooth = f.smooth
    src.bm.free()


def planter(old, o):
    lo, hi = local_bounds(old)
    p = potted_plant_part(min(hi.x - lo.x, hi.y - lo.y), hi.z - lo.z, o.name)
    c = (lo + hi) / 2
    return p.transform(Matrix.Translation((c.x, c.y, lo.z)))


def street_can(old, o):
    lo, hi = local_bounds(old)
    H = hi.z - lo.z
    R = min(hi.x - lo.x, hi.y - lo.y) / 2 * 0.92
    c = (lo + hi) / 2
    p = toon.Part()
    p.lathe(toon.smooth_profile([(0, 0.0), (R * 0.88, 0.0), (R * 0.9, 0.04), (R, H * 0.85), (R * 1.04, H * 0.86),
                                 (R * 1.04, H * 0.9), (R * 0.97, H * 0.9), (0, H * 0.9)], steps=1), "M_MetalLight", seg=16)
    for z in (0.2, 0.45, 0.7):
        p.torus((0, 0, H * z), R * (0.9 + 0.1 * z) + 0.005, 0.018, "M_MetalLight", seg=16, rseg=4)
    p.lathe(toon.smooth_profile([(0, H * 0.89), (R * 1.08, H * 0.89), (R * 1.1, H * 0.92), (R * 0.9, H * 0.97),
                                 (0.05, H * 0.98), (0, H * 0.98)], steps=1), "M_MetalLight", seg=16)
    p.torus((0, 0, H * 0.985), 0.06, 0.018, "M_Metal", seg=10, rseg=4,
            matrix=Matrix.Rotation(math.pi / 2, 4, "X"))
    return p.transform(Matrix.Translation((c.x, c.y, lo.z)))


def pool_ball(old, o):
    lo, hi = local_bounds(old)
    c = (lo + hi) / 2
    r = (hi.x - lo.x + hi.y - lo.y + hi.z - lo.z) / 6
    mat = old.materials[0].name if old.materials else "M_Foam"
    prof = [(math.sin(math.pi * i / 10) * r, -math.cos(math.pi * i / 10) * r) for i in range(11)]
    prof[0] = (0, -r)
    prof[-1] = (0, r)
    p = toon.Part()
    p.lathe(prof, mat, seg=16)
    return p.transform(Matrix.Translation(c))


def pool_cue(old, o):
    vs = [v.co.copy() for v in old.vertices]
    c = sum(vs, Vector()) / len(vs)
    a = max(vs, key=lambda v: (v - c).length_squared)
    b = max(vs, key=lambda v: (v - a).length_squared)

    def thick(end, axis):
        return max(((v - end) - axis * (v - end).dot(axis)).length for v in vs if (v - end).length < 0.15)
    axis = (b - a).normalized()
    if thick(a, axis) < thick(b, axis):
        a, b = b, a
        axis = -axis
    L = (b - a).length
    rb_, rt = 0.016, 0.0075

    def r_at(t):
        return rb_ + (rt - rb_) * t
    p = toon.Part()
    p.lathe(toon.smooth_profile([(0, 0), (rb_ * 0.85, 0), (rb_, 0.012), (r_at(0.06), L * 0.06), (0, L * 0.06)],
                                steps=1), "M_LabelDark", seg=10)
    p.lathe([(0, L * 0.06), (r_at(0.06), L * 0.06), (r_at(0.3), L * 0.3), (0, L * 0.3)], "M_LabelDark", seg=10)
    p.lathe([(0, L * 0.3), (r_at(0.3) + 0.0015, L * 0.3), (r_at(0.32) + 0.0015, L * 0.32), (0, L * 0.32)], "M_Brass", seg=10)
    p.lathe([(0, L * 0.32), (r_at(0.32), L * 0.32), (r_at(0.97), L * 0.97), (0, L * 0.97)], "M_Wood", seg=10)
    p.lathe([(0, L * 0.97), (r_at(0.97), L * 0.97), (rt, L * 0.99), (0, L * 0.99)], "M_Foam", seg=10)
    p.lathe(toon.smooth_profile([(0, L * 0.99), (rt, L * 0.99), (rt * 0.9, L), (0, L)], steps=1), "M_AwningBlue", seg=10)
    rot = Vector((0, 0, 1)).rotation_difference(axis).to_matrix().to_4x4()
    return p.transform(Matrix.Translation(a) @ rot)


def neon_good(old, o):
    """Same letters, lit pink (the mesh had lost its material)."""
    import bmesh
    p = toon.Part()
    bm = bmesh.new()
    bm.from_mesh(old)
    for f in bm.faces:
        f.smooth = False
    p.add(bm, "M_NeonPink")
    return p


# ---------------------------------------------------------------- palette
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
    # Viewport/preview colours in the .blend for every palette material.
    for m in pal["materials"]:
        mat = bpy.data.materials.get(m["name"]) or bpy.data.materials.new(m["name"])
        mat.use_nodes = True
        b = next((n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
        if b is None or m["name"] not in NEW_MATERIALS:
            continue
        lin = [c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4 for c in m["color"]] + [1.0]
        b.inputs["Base Color"].default_value = lin
        b.inputs["Roughness"].default_value = 1 - m["smoothness"]
        if "Emission Color" in b.inputs:
            b.inputs["Emission Color"].default_value = lin
        b.inputs["Emission Strength"].default_value = m["emissionStrength"]
        mat.diffuse_color = lin
    print("[restyle] palette updated:", path)


GROUPS = {
    "bottles": [("Bottle", bottle)],
    "street": [("Tree", tree), ("StreetLamp", street_lamp), ("Hydrant", hydrant)],
    "furniture": [("BarStool", stool), ("Chair", chair), ("Table", table)],
    "tableware": [("BeerMug", mug), ("Candle", candle)],
    "lamps": [("PendantLamp", hanging_lamp), ("BarLamp", hanging_lamp), ("PoolLamp", hanging_lamp)],
    "counter": [("BeerTaps", beer_taps)],
    "billiards": [("PoolTable", pool_table)],
    "bar": [("BarCounter", bar_counter), ("BackShelf", back_shelf), ("BackCounter", back_counter),
            ("CashRegister", cash_register), ("Jukebox", jukebox), ("TV", tv), ("Picture", picture),
            ("CoatRack", coat_rack), ("Dartboard", dartboard_model), ("BackDoor", back_door), ("Pillar", pillar),
            ("Ceiling", ceiling), ("WallShelf", wall_shelf), ("ShelfItem", potted_plant),
            ("NeonSign_Good", neon_good)],
    "front": [("BarPlanter", planter), ("BarBenchPlanters", bench_planters), ("BarTrashCan", street_can)],
}
# Unity finds these by mesh name (ItemPrefabBuilder), so their meshes keep their names.
NAMED_MESHES = {"pool": [("PoolBall", pool_ball), ("PoolCue", pool_cue)]}


def main():
    update_palette()
    for group, items in list(GROUPS.items()) + list(NAMED_MESHES.items()):
        if ONLY and group not in ONLY:
            continue
        for prefix, build in items:
            objs = objects(prefix)
            if objs:
                swap(objs, build, prefix, keep_name=group in NAMED_MESHES)
    bpy.ops.wm.save_mainfile()
    print("[restyle] saved", bpy.data.filepath)


main()
