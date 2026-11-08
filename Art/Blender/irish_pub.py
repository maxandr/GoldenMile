"""Models the Irish pub's own dressing and furniture (concept: green leather, stone hearth, garlands).

    blender -b Art/Blender/GoldenMileTown.blend --python Art/Blender/irish_pub.py

Safe to rerun. Everything is an IrishPub_* object in the bar module; TownKitBuilder keeps those only in
the IrishBar prefab and removes from it what they replace (ReplacedInIrishBar: chairs, stools, rugs,
jukebox, neon). Gameplay furniture and markers stay as they are. Then export_town_fbx.py and Build Town Scene.
"""
import json
import math
import os
import random
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import mesh_cleanup
import toon

PALETTE = os.path.join(os.path.dirname(bpy.data.filepath), "..", "..", "Assets", "Art", "Town", "Town_palette.json")
FLOOR = 0.18
WALL_X = 5.2
PANEL_X = 5.11  # in front of the wall panelling of the base bar (5.14, its rail 5.12)

# name: (colour, smoothness, emission strength)
NEW_MATERIALS = {
    "M_IrishLeather": ((0.05, 0.25, 0.15), 0.35, 0.0),
    "M_IrishGreen": ((0.06, 0.2, 0.13), 0.3, 0.0),
    "M_IrishCarpet": ((0.05, 0.22, 0.13), 0.05, 0.0),
    "M_Ivy": ((0.14, 0.4, 0.1), 0.1, 0.0),
    "M_Hearthstone": ((0.45, 0.39, 0.33), 0.1, 0.0),
    "M_HearthstoneDark": ((0.28, 0.24, 0.22), 0.1, 0.0),
    "M_Soot": ((0.04, 0.03, 0.03), 0.05, 0.0),
    "M_Fire": ((1.0, 0.42, 0.08), 0.0, 5.0),
    "M_FireCore": ((1.0, 0.78, 0.3), 0.0, 8.0),
}
NEW_LIGHTS = [{"name": "LIGHT_IrishPub_fire", "color": [1.0, 0.5, 0.2], "range": 7, "intensity": 1.2}]


def update_palette():
    path = os.path.normpath(PALETTE)
    with open(path, encoding="utf-8") as f:
        pal = json.load(f)
    mats = {m["name"]: m for m in pal["materials"]}
    for name, (col, smooth, emit) in NEW_MATERIALS.items():
        mats[name] = {"name": name, "color": list(col), "smoothness": smooth,
                      "emission": list(col) if emit > 0 else [1.0, 1.0, 1.0],
                      "emissionStrength": emit, "texture": "", "tile": 1.0}
        mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
        mat.diffuse_color = (*col, 1.0)
    pal["materials"] = sorted(mats.values(), key=lambda m: m["name"])
    lights = {l["name"]: l for l in pal["lights"]}
    for light in NEW_LIGHTS:
        lights[light["name"]] = light
    pal["lights"] = list(lights.values())
    with open(path, "w", encoding="utf-8") as f:
        json.dump(pal, f, indent=1)


for obj in list(bpy.data.objects):
    if obj.name.startswith(("IrishPub_", "LIGHT_IrishPub_")):
        bpy.data.objects.remove(obj, do_unlink=True)
update_palette()
parent = bpy.data.objects["Decor"]
collection = parent.users_collection[0]


def save(part, name, matrix=None):
    obj = bpy.data.objects.new("IrishPub_" + name, part.mesh("IrishPub_" + name))
    collection.objects.link(obj)
    obj.parent = parent
    if matrix is not None:
        obj.matrix_local = matrix
    return obj


def box(p, x, y, z, w, d, h, mat, bevel=0.025):
    p.rbox((x - w / 2, y - d / 2, z - h / 2), (x + w / 2, y + d / 2, z + h / 2), mat, bevel=bevel)


def span(p, lo, hi, mat, bevel=0.02):
    """Box between two corners given in any order."""
    a = [min(u, v) for u, v in zip(lo, hi)]
    b = [max(u, v) for u, v in zip(lo, hi)]
    p.rbox(a, b, mat, bevel=bevel)


def shamrock(p, x, y, z, size, mat="M_Brass", plane="XZ"):
    """Three leaves and a stem, flat on a wall (XZ, YZ) or on the floor (XY)."""
    for du, dv in [(-0.55, 0), (0.55, 0), (0, 0.7)]:
        u, v = du * size, dv * size
        if plane == "XZ":
            p.blob((x + u, y, z + v), size * 0.57, mat, subdiv=2, wobble=0, scale=(1, 0.18, 1))
        elif plane == "YZ":
            p.blob((x, y + u, z + v), size * 0.57, mat, subdiv=2, wobble=0, scale=(0.18, 1, 1))
        else:
            p.blob((x + u, y + v, z), size * 0.57, mat, subdiv=2, wobble=0, scale=(1, 1, 0.02))
    if plane == "XZ":
        p.cyl((x, y, z - size * 0.8), (x, y, z), size * 0.12, mat)
    elif plane == "YZ":
        p.cyl((x, y, z - size * 0.8), (x, y, z), size * 0.12, mat)
    else:
        p.rbox((x - size * 0.08, y - size * 0.85, z - 0.002), (x + size * 0.08, y, z + 0.002), mat, bevel=0)


# ---------------------------------------------------------------- back bar: sign, panels, foot rail
p = toon.Part()
box(p, 0, 26.1, 3.55, 5.0, 0.18, 0.83, "M_Brass")
box(p, 0, 25.98, 3.55, 4.85, 0.12, 0.69, "M_IrishGreen")
shamrock(p, -2.1, 25.89, 3.52, 0.22)
shamrock(p, 2.1, 25.89, 3.52, 0.22)
save(p, "Sign")
curve = bpy.data.curves.new("IrishPub_Lettering", "FONT")
curve.body = "IRISH PUB"
curve.align_x = "CENTER"
curve.size = 0.56
curve.extrude = 0.012
curve.bevel_depth = 0.004
lettering = bpy.data.objects.new("IrishPub_Lettering", curve)
collection.objects.link(lettering)
lettering.parent = parent
lettering.location = (0, 25.88, 3.34)
lettering.rotation_euler = (math.pi / 2, 0, 0)
curve.materials.append(bpy.data.materials["M_Brass"])
bpy.context.view_layer.objects.active = lettering
bpy.ops.object.select_all(action="DESELECT")
lettering.select_set(True)
bpy.ops.object.convert(target="MESH")
mesh_cleanup.clean(lettering)

p = toon.Part()
for i in range(7):
    x = (i - 3) * 0.94
    box(p, x, 23.805, 0.68, 0.82, 0.06, 0.65, "M_IrishGreen")
    for dx in [-0.41, 0.41]:
        box(p, x + dx, 23.76, 0.68, 0.035, 0.03, 0.66, "M_Brass")
    shamrock(p, x, 23.75, 0.67, 0.15)
# The brass foot rail along the counter.
p.cyl((-3.4, 23.62, 0.36), (3.4, 23.62, 0.36), 0.022, "M_Brass", seg=8)
for x in (-3.3, -1.65, 0, 1.65, 3.3):
    p.cyl((x, 23.62, 0.36), (x, 23.8, 0.36), 0.016, "M_Brass", seg=6)
save(p, "CounterPanels")

p = toon.Part()
for row in range(9):
    for col in range(18):
        x = -4.9 + col * 0.56 + (row % 2) * 0.28
        if x > 5:
            continue
        box(p, x, 26.67, 1.55 + row * 0.255, 0.53, 0.08, 0.23, ["M_BrickRed", "M_BrickBrown", "M_BrickOrange"][(row + col) % 3])
save(p, "Brickwork")


# ---------------------------------------------------------------- green panelling
# The bar's own wainscot shares one mesh and material with the floor, so this stands just in front of it.
def panelling(p, a, b, x_wall=None, y_wall=None, into=-1):
    """Panels from a to b along one wall; the wall is at x_wall or y_wall and `into` points to the room."""
    def rect(u0, u1, depth, z0, z1, mat, bevel=0.012):
        if x_wall is not None:
            span(p, (x_wall, u0, z0), (x_wall + into * depth, u1, z1), mat, bevel=bevel)
        else:
            span(p, (u0, y_wall, z0), (u1, y_wall + into * depth, z1), mat, bevel=bevel)
    rect(a, b, 0.05, FLOOR, 1.3, "M_IrishGreen", bevel=0.004)
    rect(a, b, 0.09, FLOOR, 0.3, "M_WoodDark")
    rect(a, b, 0.09, 1.24, 1.32, "M_WoodDark")
    n = max(1, round((b - a) / 1.1))
    for i in range(n + 1):
        u = a + (b - a) * i / n
        rect(u - 0.035, u + 0.035, 0.08, 0.3, 1.24, "M_WoodDark")


p = toon.Part()
panelling(p, 7.95, 26.6, x_wall=-PANEL_X, into=1)
panelling(p, 7.95, 24.65, x_wall=PANEL_X, into=-1)  # the back door is at y 24.7..25.9
panelling(p, 25.95, 26.6, x_wall=PANEL_X, into=-1)
panelling(p, -5.1, 5.1, y_wall=26.61, into=-1)
save(p, "Panelling")


# ---------------------------------------------------------------- chairs and stools
def curved_back(p, radius=0.42, half=math.radians(33), n=18, thick=0.042):
    """One solid concave panel with an arched top, its middle at y = 0.255."""
    bm = bmesh.new()
    rings = []
    for i in range(n + 1):
        a = -half + 2 * half * i / n
        t = (a / half) ** 2
        ring = []
        for r, z in ((radius, 0.66), (radius, 0.94 - 0.13 * t), (radius + thick, 0.94 - 0.13 * t), (radius + thick, 0.66)):
            ring.append(bm.verts.new((r * math.sin(a), 0.255 - radius + r * math.cos(a), z)))
        rings.append(ring)
    for u, v in zip(rings, rings[1:]):
        for k in range(4):
            bm.faces.new((u[k], u[(k + 1) % 4], v[(k + 1) % 4], v[k]))
    bm.faces.new(rings[0])
    bm.faces.new(reversed(rings[-1]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bmesh.ops.bevel(bm, geom=list(bm.edges), offset=0.009, segments=1, affect="EDGES", clamp_overlap=True)
    p.add(bm, "M_Wood")


def chair_part():
    """A round-seated pub chair with a concave arched back; faces -Y, stands on z = 0."""
    p = toon.Part()
    for sx in (-1, 1):
        for sy in (-1, 1):
            p.cyl((sx * 0.235, sy * 0.215, 0), (sx * 0.175, sy * 0.16, 0.42), 0.032, "M_Wood", seg=8, r2=0.024, bevel=0.008)
        p.cyl((sx * 0.215, -0.19, 0.19), (sx * 0.215, 0.19, 0.19), 0.013, "M_WoodDark", seg=6)
    p.cyl((-0.215, 0, 0.19), (0.215, 0, 0.19), 0.013, "M_WoodDark", seg=6)
    p.lathe(toon.smooth_profile([(0, 0.4), (0.225, 0.4), (0.25, 0.43), (0.23, 0.46), (0, 0.46)], steps=2), "M_Wood", seg=20, sy=0.95)
    p.lathe(toon.smooth_profile([(0, 0.45), (0.215, 0.45), (0.225, 0.48), (0.16, 0.51), (0, 0.52)], steps=2), "M_IrishLeather", seg=20, sy=0.95)
    p.torus((0, 0, 0.455), 0.222, 0.008, "M_Brass", seg=20, rseg=4, matrix=Matrix.Scale(0.95, 4, (0, 1, 0)))
    # Back: posts, then a panel of narrow staves on an arc, its top arched.
    for sx in (-1, 1):
        p.cyl((sx * 0.17, 0.17, 0.44), (sx * 0.18, 0.205, 0.68), 0.021, "M_WoodDark", seg=6)
    p.cyl((0, 0.195, 0.46), (0, 0.235, 0.66), 0.02, "M_WoodDark", seg=6)
    curved_back(p)
    return p


def stool_part():
    """A chunky bar stool with a buttoned leather dome; stands on z = 0."""
    p = toon.Part()
    for i in range(4):
        a = math.radians(45 + i * 90)
        d = Vector((math.cos(a), math.sin(a), 0))
        p.cyl(d * 0.27, d * 0.15 + Vector((0, 0, 0.58)), 0.036, "M_Wood", seg=8, r2=0.03, bevel=0.01)
    p.torus((0, 0, 0.24), 0.215, 0.018, "M_WoodDark", seg=20, rseg=5)
    p.lathe(toon.smooth_profile([(0, 0.57), (0.21, 0.57), (0.24, 0.6), (0.225, 0.63), (0, 0.63)], steps=2), "M_Wood", seg=20)
    p.lathe(toon.smooth_profile([(0, 0.62), (0.235, 0.62), (0.26, 0.655), (0.225, 0.72), (0.11, 0.765), (0, 0.775)], steps=3),
            "M_IrishLeather", seg=20)
    p.torus((0, 0, 0.635), 0.25, 0.012, "M_Brass", seg=24, rseg=4)
    p.blob((0, 0, 0.77), 0.022, "M_IrishGreen", subdiv=1, wobble=0, scale=(1, 1, 0.5))
    return p


def facing(old):
    """World yaw of an old chair: its backrest (the top of its mesh) is on its +Y."""
    pts = [old.matrix_world @ v.co for v in old.data.vertices]
    centre = sum(pts, Vector()) / len(pts)
    top_z = max(q.z for q in pts) - 0.18
    top = [q for q in pts if q.z > top_z]
    back = sum(top, Vector()) / len(top) - centre
    return math.atan2(back.y, back.x) - math.pi / 2


# Table_03 and Table_06 stand in the booths below, so their three chairs each are not rebuilt.
IN_BOOTHS = {"Chair_08", "Chair_09", "Chair_10", "Chair_18", "Chair_19", "Chair_20"}
for old in bpy.data.objects:
    if old.name.startswith("Chair_") and old.type == "MESH" and old.name not in IN_BOOTHS:
        base = old.matrix_world.translation
        m = Matrix.Translation((base.x, base.y, FLOOR)) @ Matrix.Rotation(facing(old), 4, "Z")
        save(chair_part(), old.name, m)
    elif old.name.startswith("BarStool_") and old.type == "MESH":
        base = old.matrix_world.translation
        save(stool_part(), old.name, Matrix.Translation((base.x, base.y, FLOOR)))


# ---------------------------------------------------------------- tufted booths
def bench(p, x0, x1, y_back, into):
    """A buttoned leather bench along X with its back at y_back; `into` (+1/-1) is where it faces."""
    seat_z, top_z = 0.5, 1.38
    span(p, (x0, y_back, FLOOR), (x1, y_back + into * 0.62, 0.32), "M_WoodDark")
    span(p, (x0, y_back, FLOOR), (x1, y_back + into * 0.1, top_z), "M_Wood", bevel=0.03)
    span(p, (x0 - 0.03, y_back - into * 0.02, top_z - 0.03), (x1 + 0.03, y_back + into * 0.13, top_z + 0.05), "M_WoodDark", bevel=0.025)
    span(p, (x0, y_back + into * 0.08, 0.3), (x1, y_back + into * 0.64, seat_z - 0.06), "M_IrishLeather", bevel=0.05)
    # A wooden wing at the aisle end.
    span(p, (x0 - 0.05, y_back, FLOOR), (x0 + 0.03, y_back + into * 0.68, 1.0), "M_Wood", bevel=0.025)
    step = 0.3
    n = int((x1 - x0 - 0.1) / step)
    start = x0 + (x1 - x0 + 0.05 - (n - 1) * step) / 2
    for i in range(n):
        x = start + i * step
        p.blob((x, y_back + into * 0.36, seat_z - 0.05), 0.16, "M_IrishLeather", subdiv=2, wobble=0, scale=(0.98, 1.55, 0.3))
    for row, z in enumerate((0.68, 0.87, 1.06, 1.24)):
        shift = 0.0 if row % 2 == 0 else step / 2
        for i in range(n - row % 2):
            x = start + i * step + shift
            p.blob((x, y_back + into * 0.12, z), 0.16, "M_IrishLeather", subdiv=2, wobble=0, scale=(1.0, 0.3, 0.72))
            if row < 3:  # the button in the dent between four puffs
                p.blob((x + step / 2, y_back + into * 0.17, z + 0.095), 0.016, "M_Brass", subdiv=1, wobble=0)


p = toon.Part()
for y_back, into in ((10.85, 1), (13.95, -1), (17.85, 1), (20.95, -1)):
    bench(p, 2.2, WALL_X - 0.02, y_back, into)
save(p, "Booths")


# ---------------------------------------------------------------- stone fireplace on the right wall
rng = random.Random(7)


def stones_x(p, x0, x1, y0, y1, z0, z1, course=0.2):
    """Courses of rough stone blocks, seen from -X."""
    z, row = z0, 0
    while z < z1 - 0.02:
        h = min(course * rng.uniform(0.85, 1.15), z1 - z)
        y = y0
        while y < y1 - 0.02:
            w = min(rng.uniform(0.26, 0.46) * (0.7 if row % 2 and y == y0 else 1), y1 - y)
            out = rng.uniform(-0.018, 0.018)
            mat = "M_Hearthstone" if rng.random() < 0.72 else "M_HearthstoneDark"
            p.rbox((x0 + out, y + 0.008, z + 0.008), (x1, y + w - 0.008, z + h - 0.008), mat, bevel=0.028, segs=1)
            y += w
        z += h
        row += 1


FIRE_Y = 15.1
p = toon.Part()
span(p, (4.25, FIRE_Y - 1.0, FLOOR), (WALL_X, FIRE_Y + 1.0, 0.3), "M_HearthstoneDark", bevel=0.03)
span(p, (4.7, FIRE_Y - 0.62, 0.3), (WALL_X, FIRE_Y + 0.62, 1.3), "M_Soot", bevel=0.005)
stones_x(p, 4.56, WALL_X, FIRE_Y - 0.92, FIRE_Y - 0.58, 0.3, 1.26)
stones_x(p, 4.56, WALL_X, FIRE_Y + 0.58, FIRE_Y + 0.92, 0.3, 1.26)
stones_x(p, 4.56, WALL_X, FIRE_Y - 0.92, FIRE_Y + 0.92, 1.1, 1.42)
span(p, (4.42, FIRE_Y - 1.04, 1.42), (WALL_X, FIRE_Y + 1.04, 1.55), "M_WoodDark", bevel=0.03)
span(p, (4.85, FIRE_Y - 0.74, 1.55), (WALL_X, FIRE_Y + 0.74, 3.72), "M_HearthstoneDark", bevel=0.005)
stones_x(p, 4.7, WALL_X, FIRE_Y - 0.78, FIRE_Y + 0.78, 1.55, 3.72, course=0.22)
for dy, dz, turn in ((-0.22, 0.36, 0.12), (0.22, 0.36, -0.1), (0.0, 0.46, 0.0)):
    p.cyl((4.72, FIRE_Y + dy - 0.28, 0.3 + dz - turn), (5.05, FIRE_Y + dy + 0.28, 0.3 + dz + turn), 0.07, "M_WoodDark", seg=8, bevel=0.015)
for dy, r, h, seed in ((-0.28, 0.17, 1.5, 1), (0.28, 0.16, 1.4, 2), (0.0, 0.24, 1.9, 3), (-0.12, 0.13, 2.0, 4), (0.15, 0.13, 1.8, 5)):
    p.blob((4.84, FIRE_Y + dy, 0.74), r, "M_Fire", subdiv=2, wobble=0.22, seed=seed, scale=(0.6, 1, h))
for dy, r, h, seed in ((-0.14, 0.11, 1.3, 6), (0.14, 0.1, 1.2, 7), (0.0, 0.14, 1.5, 8)):
    p.blob((4.76, FIRE_Y + dy, 0.68), r, "M_FireCore", subdiv=2, wobble=0.18, seed=seed, scale=(0.5, 1, h))
# On the mantel: candles and a framed shamrock on the chimney breast.
for dy in (-0.75, -0.62, 0.68):
    p.cyl((4.6, FIRE_Y + dy, 1.55), (4.6, FIRE_Y + dy, 1.7), 0.03, "M_Candle", seg=8)
    p.blob((4.6, FIRE_Y + dy, 1.74), 0.016, "M_FireCore", subdiv=1, wobble=0, scale=(1, 1, 1.7))
span(p, (4.66, FIRE_Y - 0.36, 1.95), (4.7, FIRE_Y + 0.36, 2.75), "M_WoodDark", bevel=0.012)
span(p, (4.645, FIRE_Y - 0.29, 2.02), (4.67, FIRE_Y + 0.29, 2.68), "M_IrishGreen", bevel=0.005)
shamrock(p, 4.635, FIRE_Y, 2.32, 0.17, plane="YZ")
fireplace = save(p, "Fireplace")
fire_light = bpy.data.objects.new("LIGHT_IrishPub_fire", None)
collection.objects.link(fire_light)
fire_light.parent = fireplace
fire_light.location = (4.2, FIRE_Y, 0.9)


# ---------------------------------------------------------------- carpets with a shamrock
p = toon.Part()
for name in ("Rug", "Rug_01"):
    centre = bpy.data.objects[name].matrix_world.translation
    cx, cy = centre.x, centre.y
    span(p, (cx - 1.5, cy - 1.8, FLOOR), (cx + 1.5, cy + 1.8, 0.2), "M_IrishCarpet", bevel=0.006)
    for hx, hy, w, d in ((0, 1.65, 2.76, 0.05), (0, -1.65, 2.76, 0.05), (1.35, 0, 0.05, 3.3), (-1.35, 0, 0.05, 3.3)):
        p.rbox((cx + hx - w / 2, cy + hy - d / 2, 0.198), (cx + hx + w / 2, cy + hy + d / 2, 0.204), "M_Brass", bevel=0)
    for dy in (-1.15, 1.15):
        shamrock(p, cx, cy + dy, 0.2, 0.26, plane="XY")
save(p, "Carpets")


# ---------------------------------------------------------------- garlands
def catenary(a, b, sag, t):
    a, b = Vector(a), Vector(b)
    q = a.lerp(b, t)
    q.z -= sag * 4 * t * (1 - t)
    return q


def string_of_bulbs(p, a, b, sag, spacing=0.5, bulb=0.05):
    length = (Vector(b) - Vector(a)).length
    n = max(2, round(length / spacing))
    points = [catenary(a, b, sag, i / (n * 2)) for i in range(n * 2 + 1)]
    for u, v in zip(points, points[1:]):
        p.cyl(u, v, 0.006, "M_LabelDark", seg=4)
    for i in range(1, n):
        q = catenary(a, b, sag, i / n)
        p.cyl(q, q - Vector((0, 0, 0.04)), 0.014, "M_Brass", seg=5)
        p.blob((q.x, q.y, q.z - 0.08), bulb, "M_LampGlow", subdiv=2, wobble=0, scale=(1, 1, 1.2))


def ivy(p, a, b, sag, density=11):
    """Leaves along a swag (or a hanging strand, with sag 0)."""
    length = (Vector(b) - Vector(a)).length
    n = max(3, int(length * density))
    for i in range(n + 1):
        q = catenary(a, b, sag, i / n)
        d = Vector((rng.uniform(-0.09, 0.09), rng.uniform(-0.05, 0.02), rng.uniform(-0.09, 0.09)))
        size = rng.uniform(0.055, 0.095)
        mat = "M_Ivy" if rng.random() < 0.65 else "M_Plant"
        p.blob(q + d, size, mat, subdiv=1, wobble=0.1, seed=i, scale=(1, 0.35, 0.75))
    if sag == 0:
        p.cyl(a, b, 0.008, "M_WoodDark", seg=4)


# Strings of warm bulbs zigzag from wall to wall under the beams, all the way to the counter.
p = toon.Part()
y = 9.2
side = -1
while y < 22.3:
    string_of_bulbs(p, (side * (WALL_X - 0.05), y, 3.5), (-side * (WALL_X - 0.05), y + 2.2, 3.5), 0.5)
    y += 2.2
    side = -side
save(p, "Garland_Bulbs")

# Ivy swags with bulbs along the top of the back shelf, under the sign, and strands either side of it.
p = toon.Part()
points = [-3.6, -1.8, 0.0, 1.8, 3.6]
for x0, x1 in zip(points, points[1:]):
    ivy(p, (x0, 25.92, 3.14), (x1, 25.92, 3.14), 0.26)
    string_of_bulbs(p, (x0, 25.86, 3.14), (x1, 25.86, 3.14), 0.26, spacing=0.3, bulb=0.04)
for x in (-3.9, 3.9, -4.55, 4.55):
    ivy(p, (x, 26.55, 3.62), (x + rng.uniform(-0.12, 0.12), 26.55, 3.62 - rng.uniform(1.2, 2.0)), 0.0, density=16)
save(p, "Garland_Ivy")

bpy.ops.wm.save_as_mainfile(filepath=bpy.data.filepath)
print("Irish pub dressing complete")
