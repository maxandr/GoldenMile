"""Builds the street hooligans' wooden club and exports it.

    blender -b --python Art/Blender/make_stick.py

A rough club in the toon.py style (chunky, soft): a slightly crooked shaft swept along a bent
path, thin at the grip and fattening towards the striking end, with a couple of dark knots, the
nub of a broken-off twig, a cut end showing dark end grain and a black tape sleeve with three
wraps over the grip. The origin is where the fist holds it, the middle of the tape; the club runs
up +Z (Unity: +Y) towards the striking end, the butt sticks out 0.08 m below the fist.
Writes Assets/Art/Items/Stick.fbx (materials Stick_Wood, Stick_WoodDark, Stick_Tape; the Unity
builder makes the URP materials). Builds in an empty scene; nothing is saved.
"""
import math
import os
import sys

import bmesh
import bpy
from mathutils import Vector

sys.path.append(os.path.dirname(os.path.abspath(__file__)))
import mesh_cleanup  # noqa: E402
import toon  # noqa: E402

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
OUT = os.path.join(ROOT, "Assets", "Art", "Items", "Stick.fbx")

BUTT = -0.08      # bottom of the club, below the fist
TIP = 0.715       # top of the striking end (the end-grain disk adds a few mm)
R_GRIP = 0.018    # shaft radius at the grip
R_END = 0.03      # shaft radius at the striking end
TAPE = 0.075      # the tape covers -TAPE .. +TAPE around the fist
SEG = 10          # sides round the shaft

COLOURS = {
    "Stick_Wood": (0.42, 0.26, 0.13, 1.0),
    "Stick_WoodDark": (0.20, 0.11, 0.05, 1.0),
    "Stick_Tape": (0.04, 0.04, 0.045, 1.0),
}

# The crooked centreline: straight through the grip, then two small bends.
KEYS = [Vector(k) for k in ((0, 0, BUTT), (0, 0, 0.10), (0.011, 0.003, 0.34),
                            (0.002, 0.013, 0.56), (0.009, 0.018, TIP))]

bpy.ops.wm.read_factory_settings(use_empty=True)
rnd = toon.rng("Stick")


def path(t):
    """Catmull-Rom point on the centreline, t in 0..1."""
    n = len(KEYS) - 1
    i = min(int(t * n), n - 1)
    u = t * n - i
    p = [KEYS[max(i - 1, 0)], KEYS[i], KEYS[i + 1], KEYS[min(i + 2, n)]]
    return 0.5 * ((2 * p[1]) + (-p[0] + p[2]) * u + (2 * p[0] - 5 * p[1] + 4 * p[2] - p[3]) * u * u
                  + (-p[0] + 3 * p[1] - 3 * p[2] + p[3]) * u * u * u)


def tangent(t, h=1e-3):
    return (path(min(t + h, 1)) - path(max(t - h, 0))).normalized()


def t_at(z):
    """Path parameter at height z (the path climbs monotonically)."""
    lo, hi = 0.0, 1.0
    for _ in range(40):
        mid = (lo + hi) / 2
        lo, hi = (mid, hi) if path(mid).z < z else (lo, mid)
    return (lo + hi) / 2


def radius(z):
    s = max(0.0, min(1.0, (z - TAPE) / (TIP - TAPE)))
    return R_GRIP + (R_END - R_GRIP) * s * s * (3 - 2 * s)


def frame(t):
    """Ring orientation at t: the minimal rotation taking +Z onto the tangent."""
    return Vector((0, 0, 1)).rotation_difference(tangent(t)).to_matrix()


def sweep(stations):
    """Closed tube along the path: stations are (t, r, wobble); both ends capped flat."""
    bm = bmesh.new()
    rings = []
    for t, r, wob in stations:
        c, m = path(t), frame(t)
        ring = []
        for i in range(SEG):
            a = 2 * math.pi * i / SEG
            rr = r * (1 + wob * (rnd.random() - 0.5))
            ring.append(bm.verts.new(c + m @ Vector((rr * math.cos(a), rr * math.sin(a), 0))))
        rings.append(ring)
    for a, b in zip(rings, rings[1:]):
        for i in range(SEG):
            bm.faces.new((a[i], a[(i + 1) % SEG], b[(i + 1) % SEG], b[i]))
    bm.faces.new(list(reversed(rings[0])))
    bm.faces.new(rings[-1])
    for f in bm.faces:
        f.smooth = True
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return bm


def on_surface(z, angle, out=0.0):
    """Point on the shaft surface at height z, round angle (radians), pushed `out` metres."""
    t = t_at(z)
    d = frame(t) @ Vector((math.cos(angle), math.sin(angle), 0))
    return path(t) + d * (radius(z) + out), d


p = toon.Part()

# Shaft: rounded butt, rough taper, the striking end rounded off down to a flat cut face.
stations = [(0.0, R_GRIP * 0.72, 0.0), (t_at(BUTT + 0.006), R_GRIP * 0.95, 0.0)]
for z in (0.02, 0.10, 0.19, 0.28, 0.37, 0.46, 0.54, 0.62, 0.67):
    stations.append((t_at(z), radius(z), 0.12 if z > TAPE else 0.0))
stations += [(t_at(TIP - 0.022), R_END * 1.02, 0.08), (t_at(TIP - 0.007), R_END * 0.9, 0.0),
             (1.0, R_END * 0.72, 0.0)]
p.add(sweep(stations), "Stick_Wood")

# End grain: a thin dark disk on the cut face.
tip, tip_dir = path(1.0), tangent(1.0)
p.cyl(tip - tip_dir * 0.003, tip + tip_dir * 0.004, R_END * 0.66, "Stick_WoodDark", seg=SEG)

# Knots: dark lumps half sunk into the fat end.
for z, ang, r, seed in ((0.50, 0.6, 0.011, 1), (0.63, 3.4, 0.010, 2)):
    c, _ = on_surface(z, ang, out=0.001)
    p.blob(c, r, "Stick_WoodDark", subdiv=1, wobble=0.2, seed=seed, scale=(1, 1, 1.3))

# A broken-off twig: a short stub angled up and out, with its cut end showing.
base, out = on_surface(0.33, 4.6, out=-0.006)
twig = (out + Vector((0, 0, 0.9))).normalized()
p.cyl(base, base + twig * 0.04, 0.009, "Stick_Wood", seg=8, r2=0.0065, bevel=0.002)
p.cyl(base + twig * 0.038, base + twig * 0.043, 0.0055, "Stick_WoodDark", seg=8)

# Grip tape: a sleeve over the grip and three slightly skewed wraps on top of it.
p.cyl((0, 0, -TAPE), (0, 0, TAPE), R_GRIP + 0.0022, "Stick_Tape", seg=SEG, bevel=0.002)
for z0 in (-0.062, -0.017, 0.028):
    p.cyl((0.0025, 0, z0), (-0.0025, 0, z0 + 0.03), R_GRIP + 0.0038, "Stick_Tape", seg=SEG)

me = p.mesh("Stick")   # runs mesh_cleanup once on the merged pieces
obj = bpy.data.objects.new("Stick", me)
bpy.context.scene.collection.objects.link(obj)
bpy.ops.object.select_all(action="DESELECT")
obj.select_set(True)
bpy.context.view_layer.objects.active = obj

# The project's cleanup on the finished object, results printed before the export.
stats = mesh_cleanup.clean(obj)
print("Cleanup Stick: merged {merged}, degenerate {degenerate}, loose edges {loose_edges}, "
      "loose verts {loose_verts}, open edges {open_edges} -> filled faces {filled_faces}, "
      "open left {open_left}, normals recalculated".format(**stats))

for m in me.materials:
    m.diffuse_color = COLOURS[m.name]
    m.use_nodes = True
    bsdf = next((n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
    if bsdf is not None:
        bsdf.inputs["Base Color"].default_value = COLOURS[m.name]
        bsdf.inputs["Roughness"].default_value = 0.85

os.makedirs(os.path.dirname(OUT), exist_ok=True)
bpy.ops.export_scene.fbx(
    filepath=OUT,
    use_selection=True,
    object_types={"MESH"},
    apply_scale_options="FBX_SCALE_UNITS",
    axis_forward="-Z",
    axis_up="Y",
    bake_space_transform=True,
    mesh_smooth_type="FACE",
    path_mode="STRIP",
)
print("Exported", OUT, "tris", sum(len(f.vertices) - 2 for f in me.polygons))
