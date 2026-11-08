"""Repairs OfficerDonut's eyes: clean white eyeballs, round dark pupils and sleepy lids.

    blender -b Art/Blender/OfficerDonut.blend --python Art/Blender/fix_officer_eyes.py
    (then export: export_character_fbx.py -- OfficerDonut)

What Meshy made: the eyes' visible surface is part of the body mesh, with UVs scattered all over the
texture atlas, so it showed torn white/orange/blue scraps; the real eyeballs and pupils (loose parts)
sit just behind it, lumpy and with scattered UVs too. The fix:
  1. the body's broken eye surface (faces lying within SURFACE_MARGIN of an eyeball) is deleted;
  2. the eyeballs and pupils are replaced by a smooth sphere and a round spherical cap looking where
     the old pupil looked;
  3. an upper lid (heavy, like the other townsfolk's), a thin lower lid and a skin socket behind
     close the eye, so no hole shows round it.
The atlas has no room for new swatches (the texture is not changed): every new part has one UV on
the flattest patch of its colour already in it (eye white, black, the forehead's skin). All new parts
are weighted wholly to Head. Runs once: the mesh is marked (custom property "eyes_fixed").
"""
import math
import os
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Vector

sys.path.append(os.path.dirname(os.path.abspath(__file__)))
import rigid_head  # noqa: E402  (islands)

NAME = "OfficerDonut"
EYE_Z = (1.34, 1.45)          # eyeballs and pupils lie between these heights (m)
FRONT_Y = -0.07               # and in front of this (the character faces -Y)
PUPIL_MAX_VERTS = 45          # the pupils are the small ones
SURFACE_MARGIN = 0.014        # body faces within eyeball radius + this are the broken eye surface
PUPIL_ANGLE = 22.0            # degrees, half-angle of the pupil on the eyeball
UPPER_LID_EDGE = 0.1          # the upper lid's edge above the eyeball centre (fraction of its radius)
LOWER_LID_EDGE = -0.62        # the lower lid's edge
LID_TILT = 8.0                # degrees: the outer corners droop (tired look)
LID_SCALE = 1.08              # lid radius / eyeball radius

obj = bpy.data.objects[NAME]
me = obj.data
if me.get("eyes_fixed"):
    print("[eyes] already fixed")
    sys.exit(0)
mw = obj.matrix_world
mwi = mw.inverted()
img = next(n.image for n in me.materials[0].node_tree.nodes if n.type == "TEX_IMAGE" and n.image)
W, H = img.size
px = np.array(img.pixels[:], dtype=np.float32).reshape(H, W, 4)[:, :, :3]

bm = bmesh.new()
bm.from_mesh(me)
bm.verts.ensure_lookup_table()
uv_layer = bm.loops.layers.uv.active
deform = bm.verts.layers.deform.active
head_group = obj.vertex_groups["Head"].index

# ------------------------------------------------------------------ find the parts (BMVert sets)
parts = rigid_head.islands(bm)
body = {bm.verts[i] for i in max(parts, key=len)}
eyes, pupils, balls = set(), set(), []
for comp in parts:
    pts = [mw @ bm.verts[i].co for i in comp]
    if len(comp) > 200 or min(p.z for p in pts) < EYE_Z[0] or max(p.z for p in pts) > EYE_Z[1]:
        continue
    if max(p.y for p in pts) > FRONT_Y or min(abs(p.x) for p in pts) < 0.005:
        continue
    if len(comp) <= PUPIL_MAX_VERTS:
        pupils.update(bm.verts[i] for i in comp)
    else:
        eyes.update(bm.verts[i] for i in comp)
        c = sum(pts, Vector()) / len(pts)
        balls.append((c, sum((p - c).length for p in pts) / len(pts)))
balls.sort(key=lambda b: b[0].x)
print(f"[eyes] eyeballs {len(balls)} ({len(eyes)} verts), pupil verts {len(pupils)}")
if len(balls) != 2 or not pupils:
    raise RuntimeError("eye parts not found")

# Where each pupil looks: from its eyeball's centre to the pupil part's middle.
looks = []
for c, r in balls:
    near = [mw @ v.co for v in pupils if ((mw @ v.co) - c).length < r * 2]
    looks.append(((sum(near, Vector()) / len(near)) - c).normalized() if near else Vector((0, -1, 0)))


# ------------------------------------------------------------------ colours (UVs in the atlas)
def texel(uv):
    x = min(W - 1, max(0, int(uv[0] * W)))
    y = min(H - 1, max(0, int(uv[1] * H)))
    return px[y, x]


def find_patch(test):
    """Centre (uv) of the flattest, biggest patch in the atlas whose colour passes `test`."""
    for size in (64, 48, 32, 24, 16):
        best = None
        for y in range(8, H - size - 8, 8):
            for x in range(8, W - size - 8, 8):
                blk = px[y:y + size, x:x + size]
                m = blk.mean((0, 1))
                dev = float(np.abs(blk - m).max())
                if dev < 0.05 and test(m) and (best is None or dev < best[0]):
                    best = (dev, x, y, size)
        if best:
            _, x, y, size = best
            return (x + size / 2) / W, (y + size / 2) / H
    raise RuntimeError("no flat patch of that colour in the texture")


# The skin: the median colour of the forehead (between the brows and the cap) and the temples
# (the cheeks would catch the moustache).
cheek = []
for f in bm.faces:
    if f.verts[0] not in body:
        continue
    p = mw @ f.calc_center_median()
    if p.y < -0.05 and ((1.46 < p.z < 1.52 and abs(p.x) < 0.04) or (1.38 < p.z < 1.44 and 0.11 < abs(p.x) < 0.14)):
        cheek.extend(texel(loop[uv_layer].uv) for loop in f.loops)
skin_colour = np.median(np.array(cheek), axis=0)
print(f"[eyes] skin colour {np.round(skin_colour, 2)} from {len(cheek)} samples")
white = find_patch(lambda m: m.mean() > 0.8 and m.max() - m.min() < 0.12)
black = find_patch(lambda m: m.mean() < 0.08)
skin = find_patch(lambda m: float(np.abs(m - skin_colour).max()) < 0.06)

# ------------------------------------------------------------------ 1. remove the broken eyes
kill_faces = [f for f in bm.faces if f.verts[0] in body
              and any(all(((mw @ v.co) - c).length < r + SURFACE_MARGIN for v in f.verts) for c, r in balls)]
bmesh.ops.delete(bm, geom=kill_faces, context="FACES")
bmesh.ops.delete(bm, geom=[v for v in eyes | pupils if v.is_valid], context="VERTS")
print(f"[eyes] removed {len(kill_faces)} faces of the broken eye surface")


# ------------------------------------------------------------------ 2-3. new eyes and lids
def frame(axis):
    """Two unit vectors perpendicular to `axis` (and to each other)."""
    a = axis.normalized()
    t = Vector((1, 0, 0)) if abs(a.x) < 0.9 else Vector((0, 0, 1))
    u = a.cross(t).normalized()
    return a, u, a.cross(u)


def add_cap(centre, radius, axis, max_angle, uv, rings=10, segs=32, thickness=0.0):
    """A spherical cap round `axis` (polar angle 0..max_angle, closed at the pole), one flat UV,
    rigid on Head; `thickness` > 0 makes it a solid shell (lids)."""
    a, u, w = frame(axis)
    src = bmesh.new()
    pole = src.verts.new(a * radius)
    prev = None
    for k in range(1, rings + 1):
        th = max_angle * k / rings
        ring = [src.verts.new((a * math.cos(th) + (u * math.cos(2 * math.pi * s / segs)
                                                   + w * math.sin(2 * math.pi * s / segs)) * math.sin(th)) * radius)
                for s in range(segs)]
        for s in range(segs):
            if prev is None:
                src.faces.new((pole, ring[s], ring[(s + 1) % segs]))
            else:
                src.faces.new((prev[s], ring[s], ring[(s + 1) % segs], prev[(s + 1) % segs]))
        prev = ring
    bmesh.ops.recalc_face_normals(src, faces=list(src.faces))
    if thickness > 0:
        bmesh.ops.solidify(src, geom=list(src.faces), thickness=thickness)
    vmap = {}
    for v in src.verts:
        nv = bm.verts.new(mwi @ (centre + v.co))
        nv[deform][head_group] = 1.0
        vmap[v] = nv
    new_faces = []
    for f in src.faces:
        nf = bm.faces.new([vmap[v] for v in f.verts])
        nf.smooth = True
        nf.material_index = 0
        for loop in nf.loops:
            loop[uv_layer].uv = uv
        new_faces.append(nf)
    src.free()
    bmesh.ops.recalc_face_normals(bm, faces=new_faces)


for (c, r), look in zip(balls, looks):
    # The socket: a skin bowl behind the eye, open to the front, filling the gap between the eye and
    # the cut face (without it the background shows through, as the engine culls back faces).
    add_cap(c, r + SURFACE_MARGIN * 0.8, -look, math.radians(100), skin, rings=8, thickness=0.002)
    add_cap(c, r, look, math.pi, white, rings=20)                                   # eyeball
    add_cap(c, r * 1.01, look, math.radians(PUPIL_ANGLE), black, rings=4)           # pupil
    # Lids: caps round axes tilted so the outer corner (away from the nose) is lower.
    tilt = math.radians(LID_TILT) * (1.0 if c.x > 0 else -1.0)
    up = Vector((math.sin(tilt), 0.0, math.cos(tilt)))
    R = r * LID_SCALE
    add_cap(c, R, up, math.acos(UPPER_LID_EDGE * r / R), skin, thickness=r * 0.1)
    add_cap(c, R * 0.99, -up, math.acos(-LOWER_LID_EDGE * r / (R * 0.99)), skin, rings=6, thickness=r * 0.08)

bm.to_mesh(me)
bm.free()
me["eyes_fixed"] = True
bpy.ops.wm.save_mainfile()
print("[eyes] done; export with export_character_fbx.py -- OfficerDonut")
