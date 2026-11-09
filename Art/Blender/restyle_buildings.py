"""Rebuilds the town's buildings in GoldenMileTown.blend in the GoldenMile look (safe to rerun).

    blender -b Art/Blender/GoldenMileTown.blend --python Art/Blender/restyle_buildings.py [-- only=houses,ends,bar]

The look is the concept art in the repo root (the bar street view above all): chunky brick blocks
with soft bevels, a rusticated stone plinth, corner quoins, deep wooden window frames with fat
stone sills and lintels, a bracketed cornice, striped awnings with a scalloped valance, stoops,
fire escapes, water tanks and chimneys on the roofs. Everything is built from toon.py primitives.

Like restyle_town.py it only swaps mesh data (the original mesh stays in the .blend as a
fake-user `orig_mesh` and every run builds from it), so the objects keep their names, parents
and LIGHT_* children, and TownKitBuilder cuts the same modules:
- houses (House_N0..S4): same plot, front wall on y = +-7.6 (the building line 6.45 is the
  limit for stoops and fire escapes), same width (cornice +-5.75 around the plot centre), so
  the module pivot does not move. Floors (4 or 5), brick, shop or front door, awning colour
  and fire escape come from the old mesh. A door house's LIGHT_*_door moves to its new lamp.
- end blocks (EndBlock_E/W): the street face stays at x = +-43.9, the back at +-54.
- bar (Bar_Shell, Bar_Facade): the shell is rebuilt hollow around the same interior (inner
  faces x = +-5.3, y = 7.9 .. 26.7, ceiling at 4.5) with the same door and window openings; the
  open door leaf, the neon, the sign's letters and the lamps are kept, the awning and the sign
  board are rebuilt.
New materials go into Assets/Art/Town/Town_palette.json. Then export with export_town_fbx.py and
run GoldenMile > Build Town Scene.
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
    "M_AwningWhite": ((0.96, 0.89, 0.8), 0.2, 0.0),
    "M_MetalLight": ((0.55, 0.57, 0.6), 0.5, 0.0),
    "M_RoofTar": ((0.2, 0.18, 0.21), 0.15, 0.0),
    "M_DoorGreen": ((0.17, 0.4, 0.3), 0.45, 0.0),
    "M_DoorBlue": ((0.2, 0.3, 0.5), 0.45, 0.0),
    "M_DoorRed": ((0.55, 0.14, 0.13), 0.45, 0.0),
    "M_Flower": ((0.95, 0.42, 0.6), 0.2, 0.15),
    "M_FlowerYellow": ((0.98, 0.78, 0.25), 0.2, 0.15),
}

WALL_Y = 7.6          # front wall plane of the original street's buildings
G = 4.0               # ground floor height (to the middle of the belt course)
F = 3.0               # upper floor height
WIN_W, WIN_H = 1.25, 1.75
SILL_Z = 0.85         # window bottom above its floor


def zf(k, g=G):
    """Floor level of storey k (0 = ground)."""
    return 0.0 if k == 0 else g + (k - 1) * F


def rz(deg):
    return Matrix.Rotation(math.radians(deg), 4, "Z")


def T(x, y, z):
    return Matrix.Translation((x, y, z))


# ---------------------------------------------------------------- small pieces
def box(p, x0, x1, y0, y1, z0, z1, mat, bevel=0.03, segs=1, m=None):
    p.rbox((min(x0, x1), min(y0, y1), min(z0, z1)), (max(x0, x1), max(y0, y1), max(z0, z1)), mat,
           bevel=bevel, segs=segs, matrix=m)


def prism(p, x0, x1, pts, mat):
    """Polygon (y, z) points extruded along x from x0 to x1 (awning cheeks, wedges)."""
    bm = bmesh.new()
    a = [bm.verts.new((x0, y, z)) for y, z in pts]
    b = [bm.verts.new((x1, y, z)) for y, z in pts]
    bm.faces.new(list(reversed(a)))
    bm.faces.new(b)
    n = len(pts)
    for i in range(n):
        j = (i + 1) % n
        bm.faces.new((a[i], a[j], b[j], b[i]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    for f in bm.faces:
        f.smooth = False
    p.add(bm, mat)


class Style:
    """Per-building choices, deterministic from the object name."""

    def __init__(self, name, brick):
        r = toon.rng(name, "style")
        self.rnd = toon.rng(name, "detail")
        self.brick = brick
        self.frame = r.choice(["M_WoodDark", "M_WoodDark", "M_Trim", "M_DoorGreen", "M_Wood"])
        self.stone = "M_Stone"
        self.quoin = r.choice([brick, "M_Stone", "M_Stone"])
        self.cornice = r.choice(["M_Trim", "M_Stone", "M_WoodDark"])
        self.door = r.choice(["M_WoodDark", "M_DoorGreen", "M_DoorBlue", "M_DoorRed", "M_Wood"])
        self.keystone = r.random() < 0.5
        self.curtain = r.choice(["M_RedFabric", "M_AwningWhite", "M_AwningGreen", "M_Label"])
        self.lit = r.uniform(0.5, 0.75)
        self.glass = "M_Window"


# ---------------------------------------------------------------- windows and doors
def window(p, s, x, z, w=WIN_W, h=WIN_H, m=None, simple=False, extras=True):
    """A window on a wall whose face is the plane y = 0 (outside towards -y), bottom at z."""
    rnd = s.rnd
    lit = rnd.random() < s.lit
    glass = s.glass if lit else "M_WindowDim"
    box(p, x - w / 2, x + w / 2, -0.03, 0.03, z, z + h, glass, bevel=0, m=m)
    box(p, x - w / 2 - 0.18, x + w / 2 + 0.18, -0.24, 0.02, z - 0.17, z - 0.03, s.stone, bevel=0.04, m=m)
    lt = 0.28
    box(p, x - w / 2 - 0.15, x + w / 2 + 0.15, -0.11, 0.02, z + h + 0.07, z + h + 0.07 + lt, s.stone, bevel=0.04, m=m)
    if simple:
        box(p, x - 0.035, x + 0.035, -0.07, 0.0, z, z + h, s.frame, bevel=0, m=m)
        return lit
    if s.keystone:
        box(p, x - 0.13, x + 0.13, -0.16, 0.02, z + h + 0.03, z + h + 0.07 + lt + 0.06, s.stone, bevel=0.035, m=m)
    t = 0.1
    f = s.frame
    box(p, x - w / 2 - t, x - w / 2, -0.12, 0.02, z - 0.03, z + h + 0.07, f, bevel=0.025, m=m)
    box(p, x + w / 2, x + w / 2 + t, -0.12, 0.02, z - 0.03, z + h + 0.07, f, bevel=0.025, m=m)
    box(p, x - w / 2, x + w / 2, -0.12, 0.02, z + h - 0.02, z + h + 0.07, f, bevel=0.025, m=m)
    box(p, x - w / 2, x + w / 2, -0.12, 0.02, z - 0.03, z + 0.06, f, bevel=0.025, m=m)
    # Sash cross: two-by-two panes like the concept's windows.
    box(p, x - 0.035, x + 0.035, -0.08, 0.0, z, z + h, f, bevel=0.012, m=m)
    box(p, x - w / 2, x + w / 2, -0.09, 0.0, z + h * 0.52 - 0.04, z + h * 0.52 + 0.04, f, bevel=0.012, m=m)
    if not extras:
        return lit
    if lit and rnd.random() < 0.55:
        cw = w * rnd.uniform(0.16, 0.24)
        for sx in (-1, 1):
            xa = x + sx * (w / 2 - 0.01)
            box(p, xa, xa - sx * cw, -0.05, -0.035, z + 0.05, z + h - 0.03, s.curtain, bevel=0.0, m=m)
        box(p, x - w / 2, x + w / 2, -0.05, -0.035, z + h - 0.25, z + h - 0.03, s.curtain, bevel=0.0, m=m)
    r = rnd.random()
    if r < 0.14:
        flower_box(p, s, x, z, w, m)
    elif r < 0.2:
        # Window air conditioner in the lower sash, as on the concept's corner.
        box(p, x - 0.36, x + 0.36, -0.5, 0.0, z + 0.02, z + 0.5, "M_MetalLight", bevel=0.04, m=m)
        for k in range(4):
            zz = z + 0.1 + k * 0.09
            box(p, x - 0.3, x + 0.3, -0.53, -0.49, zz, zz + 0.04, "M_Metal", bevel=0.0, m=m)
        box(p, x - 0.3, x - 0.26, -0.5, -0.3, z - 0.2, z + 0.03, "M_Metal", bevel=0.0, m=m)
        box(p, x + 0.26, x + 0.3, -0.5, -0.3, z - 0.2, z + 0.03, "M_Metal", bevel=0.0, m=m)
    return lit


def flower_box(p, s, x, z, w, m=None):
    rnd = s.rnd
    box(p, x - w / 2 + 0.02, x + w / 2 - 0.02, -0.5, -0.22, z - 0.03, z + 0.2, s.frame, bevel=0.04, m=m)
    n = 4
    for i in range(n):
        cx = x - w / 2 + 0.15 + (w - 0.3) * i / (n - 1)
        c = Vector((cx, -0.36, z + 0.24))
        if m is not None:
            c = m @ c
        p.blob(c, 0.15, "M_Plant", subdiv=2, wobble=0.25, seed=rnd.random() * 50, scale=(1.1, 0.9, 0.8))
    for i in range(5):
        cx = x - w / 2 + 0.12 + (w - 0.24) * rnd.random()
        c = Vector((cx, -0.42 + rnd.uniform(-0.05, 0.08), z + 0.33 + rnd.uniform(-0.04, 0.05)))
        if m is not None:
            c = m @ c
        p.blob(c, 0.05, rnd.choice(["M_Flower", "M_FlowerYellow", "M_AwningWhite"]), subdiv=1, wobble=0.1,
               seed=rnd.random() * 50)


def front_door(p, s, xd, zb, stoop=True, w=1.2, h=2.4, leaf=None):
    """Panelled door with a stone surround, transom and hood; returns the lamp position.
    leaf: a separate toon.Part for the door leaf itself (panels, glass, knob), so it can swing
    (make_wall_kit.py); by default the leaf goes into p with the rest."""
    d = s.door
    q = leaf if leaf is not None else p
    if stoop:
        for i in range(3):
            box(p, xd - 0.95, xd + 0.95, -1.12 + 0.34 * i, 0.0, 0.0, zb - 0.4 + 0.2 * i, s.stone, bevel=0.04)
        for sx in (-1, 1):  # low cheek walls with a cap
            box(p, xd + sx * 0.95, xd + sx * 1.2, -1.12, 0.0, 0.0, zb + 0.15, s.brick, bevel=0.05)
            box(p, xd + sx * 0.92, xd + sx * 1.23, -1.15, 0.03, zb + 0.15, zb + 0.27, s.stone, bevel=0.04)
    else:
        box(p, xd - 0.8, xd + 0.8, -0.3, 0.0, 0.0, zb, s.stone, bevel=0.03)
    box(q, xd - w / 2, xd + w / 2, -0.05, 0.02, zb, zb + h, d, bevel=0.02)
    for cx in (xd - w / 4, xd + w / 4):
        box(q, cx - w / 4 + 0.09, cx + w / 4 - 0.09, -0.1, -0.04, zb + 0.15, zb + h * 0.42, d, bevel=0.03)
        box(q, cx - w / 4 + 0.09, cx + w / 4 - 0.09, -0.08, -0.04, zb + h * 0.5, zb + h - 0.15, "M_Window", bevel=0.02)
    box(q, xd - 0.03, xd + 0.03, -0.1, -0.04, zb + h * 0.5, zb + h - 0.12, d, bevel=0.0)
    q.cyl((xd + w / 2 - 0.16, -0.05, zb + 1.05), (xd + w / 2 - 0.16, -0.15, zb + 1.05), 0.045, "M_Brass", seg=8, bevel=0.015)
    if leaf is not None:  # the knob inside too
        q.cyl((xd + w / 2 - 0.16, 0.02, zb + 1.05), (xd + w / 2 - 0.16, 0.12, zb + 1.05), 0.045, "M_Brass", seg=8, bevel=0.015)
    # Surround: pilasters, transom light, hood on two brackets.
    for sx in (-1, 1):
        box(p, xd + sx * (w / 2), xd + sx * (w / 2 + 0.3), -0.17, 0.02, zb - 0.02, zb + h + 0.5, s.stone, bevel=0.04)
    box(p, xd - w / 2, xd + w / 2, -0.1, 0.02, zb + h, zb + h + 0.07, s.frame, bevel=0.02)
    box(p, xd - w / 2, xd + w / 2, -0.04, 0.02, zb + h + 0.07, zb + h + 0.48, "M_Window", bevel=0.0)
    box(p, xd - 0.03, xd + 0.03, -0.08, 0.0, zb + h + 0.07, zb + h + 0.48, s.frame, bevel=0.0)
    box(p, xd - w / 2 - 0.45, xd + w / 2 + 0.45, -0.38, 0.02, zb + h + 0.5, zb + h + 0.7, s.cornice, bevel=0.05, segs=2)
    for sx in (-1, 1):
        prism(p, xd + sx * (w / 2 + 0.3) - 0.08, xd + sx * (w / 2 + 0.3) + 0.08,
              [(0.0, zb + h + 0.15), (0.0, zb + h + 0.5), (-0.33, zb + h + 0.5)], s.cornice)
    return wall_lantern(p, xd + w / 2 + 0.75, zb + h - 0.15)


def wall_lantern(p, x, z):
    box(p, x - 0.035, x + 0.035, -0.3, 0.0, z + 0.33, z + 0.39, "M_Metal", bevel=0.0)
    box(p, x - 0.035, x + 0.035, -0.06, 0.0, z + 0.05, z + 0.42, "M_Metal", bevel=0.0)
    box(p, x - 0.12, x + 0.12, -0.42, -0.18, z - 0.17, z + 0.15, "M_LampGlow", bevel=0.02)
    box(p, x - 0.16, x + 0.16, -0.46, -0.14, z + 0.15, z + 0.22, "M_Metal", bevel=0.03)
    p.lathe([(0, z + 0.22), (0.1, z + 0.22), (0.02, z + 0.33), (0, z + 0.34)], "M_Metal", seg=4,
            matrix=T(x, -0.3, 0) @ rz(45))
    box(p, x - 0.14, x + 0.14, -0.44, -0.16, z - 0.23, z - 0.17, "M_Metal", bevel=0.02)
    return Vector((x, -0.55, z))


def gooseneck(p, x, z, reach=0.55):
    p.cyl((x, 0.0, z), (x, -0.12, z + 0.25), 0.03, "M_Metal", seg=6)
    p.cyl((x, -0.12, z + 0.25), (x, -reach, z + 0.3), 0.03, "M_Metal", seg=6)
    p.lathe(toon.smooth_profile([(0, 0.17), (0.04, 0.17), (0.14, 0.06), (0.2, 0.0), (0.17, -0.01), (0.04, 0.12),
                                 (0, 0.12)], steps=1), "M_Metal", seg=10, matrix=T(x, -reach, z + 0.1))
    p.blob((x, -reach, z + 0.1), 0.07, "M_LampGlow", subdiv=1, wobble=0.0)


def awning(p, x0, x1, ztop, depth, drop, stripe, white="M_AwningWhite", sw=0.5):
    """Sloped striped awning with a scalloped valance, its top edge on the wall (y = 0)."""
    n = max(2, round((x1 - x0) / sw))
    sw = (x1 - x0) / n
    L = math.hypot(depth, drop)
    a = math.atan2(drop, depth)
    rot = T(0, 0, ztop) @ Matrix.Rotation(a, 4, "X")
    zf_ = ztop - drop
    for i in range(n):
        xs = x0 + i * sw
        col = stripe if i % 2 == 0 else white
        box(p, xs, xs + sw, -L, 0.0, -0.03, 0.03, col, bevel=0.012, m=rot)
        box(p, xs, xs + sw, -depth - 0.035, -depth + 0.02, zf_ - 0.2, zf_ + 0.03, col, bevel=0.01)
        r = sw / 2
        p.lathe([(0, 0), (r, 0), (r, 0.04), (0, 0.04)], col, seg=12,
                matrix=T(xs + sw / 2, -depth + 0.015, zf_ - 0.2) @ Matrix.Rotation(math.pi / 2, 4, "X"))
    for x in (x0, x1):
        prism(p, x - 0.02, x + 0.02, [(0.0, ztop), (-depth, zf_), (-depth, zf_ - 0.2), (0.0, ztop - 0.35)], stripe)
        p.cyl((x, 0.0, ztop - 0.9), (x, -depth + 0.05, zf_ - 0.05), 0.022, "M_Metal", seg=6)
    p.cyl((x0, -depth + 0.02, zf_ + 0.02), (x1, -depth + 0.02, zf_ + 0.02), 0.03, "M_Metal", seg=6)


def shopfront(p, s, x0, x1, door_side, top, frame):
    """Wooden shopfront from x0 to x1 (ground floor, sidewalk at z 0.15); returns the door x."""
    dw = 1.3
    xd = x1 - dw / 2 - 0.15 if door_side > 0 else x0 + dw / 2 + 0.15
    wx0, wx1 = (x0, xd - dw / 2 - 0.15) if door_side > 0 else (xd + dw / 2 + 0.15, x1)
    # Riser with sunk panels, a sill, the display glass, mullions and a transom bar.
    box(p, wx0, wx1, -0.14, 0.02, 0.0, 0.78, frame, bevel=0.04)
    n = max(1, round((wx1 - wx0) / 2.0))
    pw = (wx1 - wx0) / n
    for i in range(n):
        box(p, wx0 + i * pw + 0.15, wx0 + (i + 1) * pw - 0.15, -0.2, -0.1, 0.18, 0.62, frame, bevel=0.04)
    box(p, wx0 - 0.04, wx1 + 0.04, -0.26, 0.02, 0.74, 0.84, frame, bevel=0.035)
    box(p, wx0, wx1, -0.05, 0.02, 0.84, top - 0.12, "M_Window", bevel=0)
    for i in range(n + 1):
        xm = wx0 + i * pw
        box(p, xm - 0.07, xm + 0.07, -0.17, 0.02, 0.84, top, frame, bevel=0.03)
    box(p, wx0 - 0.07, wx1 + 0.07, -0.18, 0.02, top - 0.62, top - 0.52, frame, bevel=0.025)
    box(p, x0 - 0.1, x1 + 0.1, -0.2, 0.02, top - 0.12, top + 0.05, frame, bevel=0.03)
    # Door: glazed leaf in a frame, a stone step.
    box(p, xd - dw / 2 - 0.12, xd - dw / 2, -0.17, 0.02, 0.0, top, frame, bevel=0.03)
    box(p, xd + dw / 2, xd + dw / 2 + 0.12, -0.17, 0.02, 0.0, top, frame, bevel=0.03)
    box(p, xd - dw / 2, xd + dw / 2, -0.06, 0.02, 0.18, 2.75, s.door, bevel=0.02)
    box(p, xd - dw / 2 + 0.16, xd + dw / 2 - 0.16, -0.1, -0.05, 1.05, 2.55, "M_Window", bevel=0.02)
    box(p, xd - dw / 2 + 0.16, xd + dw / 2 - 0.16, -0.1, -0.04, 0.3, 0.85, s.door, bevel=0.03)
    box(p, xd - dw / 2, xd + dw / 2, -0.1, 0.02, 2.75, 2.85, frame, bevel=0.02)
    box(p, xd - dw / 2, xd + dw / 2, -0.04, 0.02, 2.85, top - 0.12, "M_Window", bevel=0)
    p.cyl((xd - dw / 2 + 0.12, -0.08, 1.0), (xd - dw / 2 + 0.12, -0.08, 1.6), 0.025, "M_Brass", seg=6)
    box(p, xd - 0.85, xd + 0.85, -0.35, 0.02, 0.0, 0.18, s.stone, bevel=0.03)
    # A hanging OPEN-style plaque on the door glass.
    box(p, xd - 0.25, xd + 0.25, -0.13, -0.1, 1.75, 2.0, "M_SignBoard", bevel=0.015)
    return xd


# ---------------------------------------------------------------- fire escape
def fire_escape(p, xc, zs, half=1.5, depth=1.1):
    M = "M_Metal"
    yo, yi = -depth, -0.06
    ym = (yo + yi) / 2
    x_lo, x_hi = xc - half + 0.15, xc - half + 2.15  # stair: low end right, high end left
    for k, z in enumerate(zs):
        box(p, xc - half, xc + half, ym, yi, z - 0.06, z, M, bevel=0)
        if k == 0:
            box(p, xc - half, xc + half, yo, ym, z - 0.06, z, M, bevel=0)
        else:
            box(p, x_hi, xc + half, yo, ym, z - 0.06, z, M, bevel=0)
        # Slatted look: thin cross bars under the deck.
        for i in range(7):
            x = xc - half + 0.2 + (2 * half - 0.4) * i / 6
            box(p, x - 0.02, x + 0.02, yo, yi, z - 0.1, z - 0.06, M, bevel=0)
        # Railing on the three open sides.
        rail_z = z + 1.0
        p.cyl((xc - half, yo, rail_z), (xc + half, yo, rail_z), 0.028, M, seg=5)
        p.cyl((xc - half, yo, z + 0.5), (xc + half, yo, z + 0.5), 0.016, M, seg=4)
        for sx in (-1, 1):
            p.cyl((xc + sx * half, yi, rail_z), (xc + sx * half, yo, rail_z), 0.028, M, seg=5)
        nposts = 9
        for i in range(nposts):
            x = xc - half + 2 * half * i / (nposts - 1)
            p.cyl((x, yo, z), (x, yo, rail_z), 0.016, M, seg=4)
        for sx in (-1, 1):
            for yy in (yo * 0.5, yi):
                p.cyl((xc + sx * half, yy, z), (xc + sx * half, yy, rail_z), 0.016, M, seg=4)
        # Brackets into the wall.
        for sx in (-1, 1):
            p.cyl((xc + sx * (half - 0.15), 0.0, z - 0.7), (xc + sx * (half - 0.15), yo + 0.1, z - 0.06), 0.025, M, seg=4)
        # Stair up to the next deck.
        if k + 1 < len(zs):
            z1 = zs[k + 1]
            for yy in (yo + 0.05, ym - 0.03):
                p.cyl((x_hi, yy, z), (x_lo, yy, z1), 0.03, M, seg=4)
            n = 11
            for i in range(n):
                t = (i + 0.5) / n
                x = x_hi + (x_lo - x_hi) * t
                zz = z + (z1 - z) * t
                box(p, x - 0.09, x + 0.09, yo + 0.07, ym - 0.05, zz - 0.03, zz, M, bevel=0)
            p.cyl((x_hi, yo + 0.04, z + 0.9), (x_lo, yo + 0.04, z1 + 0.9), 0.022, M, seg=5)
    # Drop ladder under the lowest deck.
    z0 = zs[0]
    xl = x_hi - 0.5
    for xx in (xl - 0.22, xl + 0.22):
        p.cyl((xx, yo + 0.12, z0 - 0.06), (xx, yo + 0.12, z0 - 1.9), 0.02, M, seg=4)
    for i in range(6):
        zz = z0 - 0.25 - i * 0.3
        p.cyl((xl - 0.22, yo + 0.12, zz), (xl + 0.22, yo + 0.12, zz), 0.014, M, seg=4)


# ---------------------------------------------------------------- roof
def water_tank(p, x, y, z):
    for sx in (-1, 1):
        for sy in (-1, 1):
            p.cyl((x + sx * 0.75, y + sy * 0.75, z), (x + sx * 0.7, y + sy * 0.7, z + 1.5), 0.06, "M_Metal", seg=5)
    p.cyl((x - 0.75, y - 0.75, z + 0.7), (x + 0.75, y + 0.75, z + 0.7), 0.03, "M_Metal", seg=4)
    p.cyl((x + 0.75, y - 0.75, z + 0.7), (x - 0.75, y + 0.75, z + 0.7), 0.03, "M_Metal", seg=4)
    box(p, x - 1.05, x + 1.05, y - 1.05, y + 1.05, z + 1.5, z + 1.62, "M_WoodDark", bevel=0.03)
    zb = z + 1.62
    p.lathe(toon.smooth_profile([(0, zb), (1.0, zb), (1.04, zb + 0.15), (1.06, zb + 1.0), (1.04, zb + 1.85),
                                 (1.0, zb + 2.0), (0, zb + 2.0)], steps=1), "M_Wood", seg=16,
            matrix=T(x, y, 0))
    for zz in (0.35, 1.0, 1.65):
        p.torus((x, y, zb + zz), 1.07, 0.035, "M_Metal", seg=16, rseg=4)
    p.lathe(toon.smooth_profile([(0, zb + 2.0), (1.12, zb + 2.0), (1.1, zb + 2.08), (0.25, zb + 2.75),
                                 (0.08, zb + 2.85), (0.1, zb + 2.95), (0, zb + 3.0)], steps=1), "M_WoodDark", seg=16,
            matrix=T(x, y, 0))


def chimney(p, s, x, y, z, h=1.5, w=0.75):
    box(p, x - w / 2, x + w / 2, y - w / 2, y + w / 2, z - 0.1, z + h, s.brick, bevel=0.05)
    box(p, x - w / 2 - 0.08, x + w / 2 + 0.08, y - w / 2 - 0.08, y + w / 2 + 0.08, z + h, z + h + 0.15, s.stone, bevel=0.04)
    for dx in (-0.15, 0.15):
        p.cyl((x + dx, y, z + h + 0.1), (x + dx, y, z + h + 0.4), 0.09, "M_Trim", seg=8, bevel=0.02)


def roof_unit(p, x, y, z):
    box(p, x - 0.6, x + 0.6, y - 0.45, y + 0.45, z, z + 0.75, "M_MetalLight", bevel=0.05)
    p.cyl((x, y, z + 0.75), (x, y, z + 0.8), 0.33, "M_Metal", seg=12)
    for k in range(4):
        zz = z + 0.15 + k * 0.13
        box(p, x - 0.5, x + 0.5, y - 0.49, y - 0.44, zz, zz + 0.05, "M_Metal", bevel=0)


# ---------------------------------------------------------------- the building
class Spec:
    def __init__(self, name, width, depth, floors, ground, brick, cols, awning=None, fire_escape=None,
                 g=G, door_col=None, hollow=None, quoins=True, stoop=True, drainpipe=True):
        self.name, self.W, self.D, self.n = name, width, depth, floors
        self.ground, self.brick, self.cols = ground, brick, cols
        self.awning, self.fire_escape, self.g = awning, fire_escape, g
        self.door_col, self.hollow, self.quoins, self.stoop = door_col, hollow, quoins, stoop
        self.drainpipe = drainpipe


def building(spec):
    """Builds the spec in canonical space: front wall plane y = 0 facing -y, x centred, ground z = 0.
    Returns (part, {light name suffix: canonical position}, collision boxes)."""
    p = toon.Part()
    s = Style(spec.name, spec.brick)
    rnd = s.rnd
    hw, D, n, g = spec.W / 2, spec.D, spec.n, spec.g
    Ht = zf(n, g)
    top = Ht + 1.1
    lights = {}
    # Collision: plain boxes that a walking character slides along (the front face 0.15 out,
    # over the plinth and the sills of the ground floor), plus steps.
    col = []

    # Body (hollow ground floor for the bar).
    if spec.hollow:
        ins = spec.hollow  # (inner half width, inner front y, inner back y, ceiling z)
        ix, iy0, iy1, cz = ins
        box(p, -hw, -ix, 0.0, D, 0.0, cz, s.brick, bevel=0.05)
        box(p, ix, hw, 0.0, D, 0.0, cz, s.brick, bevel=0.05)
        box(p, -ix, ix, iy1, D, 0.0, cz, s.brick, bevel=0.05)
        box(p, -hw, hw, 0.0, D, cz, top, s.brick, bevel=0.06)
        col += [(-hw - 0.1, -ix, -0.15, D, 0.0, cz), (ix, hw + 0.1, -0.15, D, 0.0, cz), (-ix, ix, iy1, D, 0.0, cz),
                (-hw - 0.1, hw + 0.1, -0.15, D, cz, top + 0.15)]
    else:
        box(p, -hw, hw, 0.0, D, 0.0, top, s.brick, bevel=0.06)
        col.append((-hw - 0.1, hw + 0.1, -0.15, D + 0.1, 0.0, top + 0.15))

    # Roof: coping round the parapet, a tar deck inside.
    box(p, -hw - 0.06, hw + 0.06, -0.06, 0.3, top, top + 0.14, s.stone, bevel=0.04)
    box(p, -hw - 0.06, hw + 0.06, D - 0.3, D + 0.06, top, top + 0.14, s.stone, bevel=0.04)
    box(p, -hw - 0.06, -hw + 0.3, -0.06, D + 0.06, top, top + 0.14, s.stone, bevel=0.04)
    box(p, hw - 0.3, hw + 0.06, -0.06, D + 0.06, top, top + 0.14, s.stone, bevel=0.04)
    box(p, -hw + 0.3, hw - 0.3, 0.3, D - 0.3, top - 0.05, top + 0.02, "M_RoofTar", bevel=0)

    # Cornice: frieze, brackets, crown.
    box(p, -hw - 0.04, hw + 0.04, -0.1, D + 0.04, Ht - 0.05, Ht + 0.32, s.cornice, bevel=0.04)
    nb = max(4, round(spec.W / 0.62))
    for i in range(nb + 1):
        x = -hw + 0.12 + (spec.W - 0.24) * i / nb
        prism(p, x - 0.09, x + 0.09, [(-0.1, Ht + 0.32), (-0.1, Ht + 0.05), (-0.22, Ht + 0.15), (-0.3, Ht + 0.32)],
              s.cornice)
    box(p, -hw - 0.15, hw + 0.15, -0.4, D + 0.15, Ht + 0.32, Ht + 0.55, s.cornice, bevel=0.06, segs=2)

    # Stone plinth and belt course over the ground floor.
    box(p, -hw - 0.05, hw + 0.05, -0.08, D + 0.05, 0.0, 0.08, s.stone, bevel=0.02)
    box(p, -hw - 0.08, hw + 0.08, -0.15, D + 0.08, g - 0.12, g + 0.1, s.stone, bevel=0.05, segs=2)

    # Corner quoins on the front corners, wrapping onto the side walls.
    if spec.quoins:
        z = 0.65
        i = 0
        while z + 0.42 < Ht - 0.1:
            if abs(z - (g - 0.01)) > 0.3:
                long_ = i % 2 == 0
                a, b = (0.6, 0.32) if long_ else (0.32, 0.6)
                for sx in (-1, 1):
                    xo = sx * (hw + 0.06)
                    xi = sx * (hw - a)
                    box(p, xo, xi, -0.06, b, z, z + 0.4, s.quoin, bevel=0.05)
            z += 0.5
            i += 1

    # Upper floors.
    cols = spec.cols
    fe_col = spec.fire_escape
    for k in range(1, n):
        zb = zf(k, g) + SILL_Z
        for ci, x in enumerate(cols):
            if spec.ground == "bar" and k == 1 and abs(x) < 3.5:
                continue  # the BAR sign hangs here
            window(p, s, x, zb)

    # Ground floor.
    if spec.ground == "door":
        dc = spec.door_col
        for ci, x in enumerate(cols):
            if ci == dc:
                zb = 0.75 if spec.stoop else 0.3
                lamp = front_door(p, s, x, zb, stoop=spec.stoop)
                lights["door"] = lamp
                if spec.stoop:
                    for i in range(3):
                        col.append((x - 0.95, x + 0.95, -1.12 + 0.34 * i, 0.0, 0.0, zb - 0.4 + 0.2 * i))
                    for sx in (-1, 1):
                        col.append((x + sx * 0.92, x + sx * 1.23, -1.15, 0.0, 0.0, zb + 0.27))
            else:
                window(p, s, x, 1.15, h=1.95)
        plinth_blocks(p, s, -hw, hw, [cols[dc]] if dc is not None else [], 1.3)
    elif spec.ground == "shop":
        side = 1 if rnd.random() < 0.5 else -1
        frame = rnd.choice(["M_WoodDark", "M_Wood", s.door])
        x0, x1 = -hw + 0.62, hw - 0.62
        top_ = g - 0.3
        xd = shopfront(p, s, x0, x1, side, top_, frame)
        col.append((xd - 0.85, xd + 0.85, -0.35, 0.0, 0.0, 0.18))
        box(p, -hw + 0.5, hw - 0.5, -0.2, 0.02, top_ + 0.05, g - 0.1, "M_SignBoard", bevel=0.03)
        awning(p, -hw + 0.45, hw - 0.45, g - 0.14, 1.85, 0.7, spec.awning)
        for x in (-hw * 0.5, hw * 0.5):
            gooseneck(p, x, g + 0.2)
        plinth_blocks(p, s, -hw, x0, [], 0)
        plinth_blocks(p, s, x1, hw, [], 0)
    elif spec.ground == "plain":
        doors = spec.door_col or []
        for ci, x in enumerate(cols):
            if ci in doors:
                lamp = front_door(p, s, x, 0.3, stoop=False)
                lights.setdefault("doors", []).append(lamp)
                col.append((x - 0.8, x + 0.8, -0.3, 0.0, 0.0, 0.3))
            else:
                window(p, s, x, 1.15, h=1.95)
        plinth_blocks(p, s, -hw, hw, [cols[c] for c in doors], 1.4)

    # Fire escape over one column (decks just above each upper floor).
    if fe_col is not None:
        zs = [zf(k, g) + 0.3 for k in range(1, n)]
        fire_escape(p, cols[fe_col], zs)

    # Drainpipe down a front corner.
    dx = (hw - 0.85) * (1 if rnd.random() < 0.5 else -1)
    if fe_col is not None and abs(dx - cols[fe_col]) < 2.0:
        dx = -dx
    if spec.drainpipe:
        p.cyl((dx, -0.14, 0.1), (dx, -0.14, Ht - 0.1), 0.065, "M_Metal", seg=8)
        p.cyl((dx, -0.14, Ht - 0.1), (dx, -0.35, Ht + 0.2), 0.065, "M_Metal", seg=8)
        box(p, dx - 0.2, dx + 0.2, -0.5, -0.2, Ht + 0.15, Ht + 0.38, "M_Metal", bevel=0.03)
        for z in range(2, int(Ht), 3):
            box(p, dx - 0.09, dx + 0.09, -0.24, 0.0, z, z + 0.08, "M_Metal", bevel=0.01)

    # Side and back walls: simple windows (visible down side streets and over yards).
    side_cols = [D * 0.3, D * 0.7] if D > 7 else [D * 0.5]
    for k in range(1, n):
        zb = zf(k, g) + SILL_Z
        for y in side_cols:
            window(p, s, y, zb, m=T(hw, 0, 0) @ rz(90), simple=True)
            window(p, s, -y, zb, m=T(-hw, 0, 0) @ rz(-90), simple=True)
        if not spec.hollow or k > 0:
            for x in cols:
                window(p, s, -x, zb, m=T(0, D, 0) @ rz(180), simple=True)

    # Roof furniture.
    rz_ = top + 0.02
    nch = 1 + (rnd.random() < 0.5) + (spec.W > 20)
    for i in range(nch):
        cx = rnd.uniform(-hw + 1.0, hw - 1.0)
        chimney(p, s, cx, rnd.choice([0.9, D - 0.9]), rz_, h=rnd.uniform(1.0, 1.8))
    if rnd.random() < 0.45 or spec.W > 20:
        water_tank(p, rnd.uniform(-hw + 2.0, hw - 2.0), D * rnd.uniform(0.5, 0.7), rz_)
    for i in range(1 + (rnd.random() < 0.5) + 2 * (spec.W > 20)):
        roof_unit(p, rnd.uniform(-hw + 1.2, hw - 1.2), rnd.uniform(1.5, D - 1.5), rz_)
    return p, lights, col


def plinth_blocks(p, s, x0, x1, gaps, gap_w):
    """Rusticated stone blocks along the base of the front between x0 and x1."""
    rnd = s.rnd
    x = x0 + 0.02
    while x < x1 - 0.2:
        w = rnd.uniform(0.8, 1.4)
        xe = min(x + w, x1 - 0.02)
        if x1 - xe < 0.4:
            xe = x1 - 0.02
        blocked = any(xe > g - gap_w / 2 - 0.3 and x < g + gap_w / 2 + 0.3 for g in gaps)
        if not blocked:
            box(p, x, xe, -0.1, 0.05, 0.0, 0.62, s.stone, bevel=0.06, segs=2)
        x = xe + 0.04


# ---------------------------------------------------------------- helpers
def keep_orig(o):
    if "orig_mesh" not in o or o["orig_mesh"] not in bpy.data.meshes:
        o["orig_mesh"] = o.data.name
        o.data.use_fake_user = True
    return bpy.data.meshes[o["orig_mesh"]]


def world_bounds(me):
    xs = [v.co for v in me.vertices]
    return (Vector([min(v[i] for v in xs) for i in range(3)]), Vector([max(v[i] for v in xs) for i in range(3)]))


def mat_bounds(me, names):
    idx = {i for i, m in enumerate(me.materials) if m and m.name in names}
    pts = [me.vertices[v].co for poly in me.polygons if poly.material_index in idx for v in poly.vertices]
    if not pts:
        return None
    return (Vector([min(v[i] for v in pts) for i in range(3)]), Vector([max(v[i] for v in pts) for i in range(3)]))


def loose_parts(me):
    """[(material name, bmesh of the part, lo, hi)] for every connected part of the mesh."""
    bm = bmesh.new()
    bm.from_mesh(me)
    seen, out = set(), []
    for f in bm.faces:
        if f in seen:
            continue
        stack, comp = [f], []
        seen.add(f)
        while stack:
            g = stack.pop()
            comp.append(g)
            for e in g.edges:
                for h in e.link_faces:
                    if h not in seen:
                        seen.add(h)
                        stack.append(h)
        vs = [v.co for g in comp for v in g.verts]
        lo = Vector([min(v[i] for v in vs) for i in range(3)])
        hi = Vector([max(v[i] for v in vs) for i in range(3)])
        for mi in {g.material_index for g in comp}:
            sub = bmesh.new()
            vmap = {}
            for g in comp:
                if g.material_index != mi:
                    continue
                for v in g.verts:
                    if v not in vmap:
                        vmap[v] = sub.verts.new(v.co)
                nf = sub.faces.new([vmap[v] for v in g.verts])
                nf.smooth = g.smooth
            out.append((me.materials[mi].name if me.materials[mi] else "M_Foam", sub, lo, hi))
    bm.free()
    return out


def finish(o, part, label):
    me = part.mesh(f"{o.name}_toon", sharp_angle=35)
    o.data = me
    for m in list(bpy.data.meshes):
        if m.users == 0:
            bpy.data.meshes.remove(m)
    print(f"[buildings] {label}: {len(me.polygons)} faces")


def collider(o, boxes, matrix):
    """Child mesh `<name>_Collider`: the plain boxes (canonical space, moved by matrix). TownKitBuilder
    gives the module this mesh as its only collider and drops its renderer."""
    bm = bmesh.new()
    for x0, x1, y0, y1, z0, z1 in boxes:
        c = bmesh.ops.create_cube(bm, size=1.0)
        for v in c["verts"]:
            v.co = matrix @ Vector((x0 + (v.co.x + 0.5) * (x1 - x0), y0 + (v.co.y + 0.5) * (y1 - y0),
                                    z0 + (v.co.z + 0.5) * (z1 - z0)))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    name = f"{o.name}_Collider"
    me = bpy.data.meshes.get(name) or bpy.data.meshes.new(name)
    me.clear_geometry()
    me.materials.clear()
    bm.to_mesh(me)
    bm.free()
    me.materials.append(toon._mat("M_Concrete"))
    c = bpy.data.objects.get(name)
    if c is None:
        c = bpy.data.objects.new(name, me)
        o.users_collection[0].objects.link(c)
    c.data = me
    c.parent = o
    c.matrix_parent_inverse = o.matrix_world.inverted()
    c.matrix_world = Matrix.Identity(4)
    c.display_type = "WIRE"
    c.hide_render = True
    return c


def place_light(o, name, pos):
    e = bpy.data.objects.get(name)
    if e is None:
        print(f"[buildings] no light empty {name}")
        return
    e.matrix_world = Matrix.Translation(pos)


# ---------------------------------------------------------------- houses
BRICKS = ("M_BrickRed", "M_BrickDark", "M_BrickBrown", "M_BrickOrange", "M_BrickPlum")
AWNINGS = ("M_AwningRed", "M_AwningGreen", "M_AwningBlue")


def houses():
    for o in sorted((o for o in bpy.data.objects if o.name.startswith("House_") and o.type == "MESH"),
                    key=lambda o: o.name):
        old = keep_orig(o)
        lo, hi = world_bounds(old)
        north = (lo.y + hi.y) / 2 > 0
        cx = (lo.x + hi.x) / 2
        mats = [m.name for m in old.materials if m]
        brick = next((m for m in mats if m in BRICKS), "M_BrickRed")
        aw = next((m for m in mats if m in AWNINGS), None)
        floors = 5 if hi.z > 15 else 4
        metal = mat_bounds(old, {"M_Metal"})
        fire = metal is not None and (metal[0].y < 6.6 if north else metal[1].y > -6.6)
        cols = [-3.7, 0.0, 3.7]
        rnd = toon.rng(o.name, "layout")
        door_col = rnd.choice([0, 2])
        fe = None
        if fire:
            fe = 2 - door_col if aw is None else rnd.choice([0, 2])
        spec = Spec(o.name, 11.2, 10.0, floors, "shop" if aw else "door", brick, cols, awning=aw,
                    fire_escape=fe, door_col=door_col)
        part, lights, col = building(spec)
        m = T(cx, WALL_Y, 0) if north else T(cx, -WALL_Y, 0) @ rz(180)
        part.transform(m)
        finish(o, part, o.name)
        collider(o, col, m)
        if "door" in lights:
            for c in o.children:
                if c.name.startswith("LIGHT_") and c.name.endswith("_door"):
                    place_light(o, c.name, m @ lights["door"])


def end_blocks():
    for name in ("EndBlock_E", "EndBlock_W"):
        o = bpy.data.objects.get(name)
        if o is None:
            continue
        old = keep_orig(o)
        lo, hi = world_bounds(old)
        east = (lo.x + hi.x) / 2 > 0
        cols = [-19.2 + 3.2 * i for i in range(13)]
        spec = Spec(name, 44.0, 9.6, 5, "plain", "M_BrickBrown" if east else "M_BrickRed", cols,
                    door_col=[2, 6, 10] if east else [3, 7, 11], quoins=True, stoop=False)
        part, lights, col = building(spec)
        # Canonical -y (the street) -> -x for the east block, +x for the west one.
        rot = rz(-90) if east else rz(90)
        part.transform(rot)
        xs = [v.co.x for v in part.bm.verts]
        m = (T(43.9 - min(xs), 0, 0) if east else T(-43.9 - max(xs), 0, 0)) @ rot
        part.transform(m @ rot.inverted())
        finish(o, part, name)
        collider(o, col, m)


# ---------------------------------------------------------------- bar
def bar():
    shell = bpy.data.objects.get("Bar_Shell")
    facade = bpy.data.objects.get("Bar_Facade")
    if shell is None:
        return
    old = keep_orig(shell)
    cols = [-4.13, -1.37, 1.37, 4.13]
    spec = Spec("Bar_Shell", 11.2, 27.0 - WALL_Y, 3, "bar", "M_BrickRed", cols, g=4.5,
                hollow=(5.3, 0.3, 27.0 - WALL_Y - 0.3, 4.5), drainpipe=False)
    part, _, col = building(spec)
    s = Style("Bar_Shell_front", "M_BrickRed")
    s.frame = "M_WoodDark"
    p = part
    hw = 5.6
    # Front wall of the bar room: piers round the door (|x| < 0.8, to 2.75) and two windows
    # (1.32 < |x| < 4.68, z 1.0 .. 3.4), 0.3 thick.
    t0, t1 = 0.0, 0.3
    for sx in (-1, 1):
        box(p, sx * hw, sx * 4.68, t0, t1, 0.0, 4.5, s.brick, bevel=0.04)
        box(p, sx * 1.32, sx * 0.8, t0, t1, 0.0, 4.5, s.brick, bevel=0.04)
        box(p, sx * 4.68, sx * 1.32, t0, t1, 0.0, 1.0, s.brick, bevel=0.04)
        box(p, sx * 4.68, sx * 1.32, t0, t1, 3.4, 4.5, s.brick, bevel=0.04)
    box(p, -0.8, 0.8, t0, t1, 2.75, 4.5, s.brick, bevel=0.04)
    for sx in (-1, 1):
        col += [tuple(sorted((sx * hw, sx * 4.68))) + (-0.15, t1, 0.0, 4.5),
                tuple(sorted((sx * 1.32, sx * 0.8))) + (-0.15, t1, 0.0, 4.5),
                tuple(sorted((sx * 4.68, sx * 1.32))) + (-0.15, t1, 0.0, 1.0),
                tuple(sorted((sx * 4.68, sx * 1.32))) + (-0.15, t1, 3.4, 4.5)]
    col.append((-0.8, 0.8, -0.15, t1, 2.75, 4.5))
    for sx in (-1, 1):
        xa, xb = sorted((sx * 1.32, sx * 4.68))
        # Chunky wooden window frame, mullion and transom (open, so the room shows).
        box(p, xa - 0.14, xa + 0.02, -0.14, t1 + 0.02, 0.95, 3.5, s.frame, bevel=0.03)
        box(p, xb - 0.02, xb + 0.14, -0.14, t1 + 0.02, 0.95, 3.5, s.frame, bevel=0.03)
        box(p, xa - 0.14, xb + 0.14, -0.14, t1 + 0.02, 3.36, 3.55, s.frame, bevel=0.03)
        box(p, xa - 0.2, xb + 0.2, -0.26, t1 + 0.04, 0.86, 1.02, s.stone, bevel=0.04)
        box(p, sx * 3.0 - 0.05, sx * 3.0 + 0.05, -0.08, 0.04, 1.0, 3.4, s.frame, bevel=0.015)
        box(p, xa, xb, -0.08, 0.04, 2.58, 2.68, s.frame, bevel=0.015)
        plinth_blocks(p, s, xa - 0.1, xb + 0.1, [], 0)
    # Door surround.
    for sx in (-1, 1):
        box(p, sx * 0.8, sx * 1.02, -0.15, t1 + 0.02, 0.0, 2.95, s.frame, bevel=0.03)
    box(p, -1.1, 1.1, -0.18, t1 + 0.02, 2.75, 2.98, s.frame, bevel=0.03)
    part.transform(T(0, WALL_Y, 0))
    # Keep the open door leaf (with its glass and OPEN plaque) from the old shell.
    for mat, sub, lo, hi in loose_parts(old):
        if mat in ("M_Wood", "M_Glass", "M_Chalk") and hi.y > 7.7:
            part.add(sub, mat)
        else:
            sub.free()
    finish(shell, part, "Bar_Shell")
    collider(shell, col, T(0, WALL_Y, 0))

    if facade is None:
        return
    oldf = keep_orig(facade)
    fp = toon.Part()
    for mat, sub, lo, hi in loose_parts(oldf):
        drop = mat in ("M_AwningRed", "M_Foam", "M_SignBoard") or (mat == "M_Metal" and hi.z > 2.8)
        if drop:
            sub.free()
        else:
            fp.add(sub, mat)
    # New awning over the windows and door, and a planked sign board behind the BAR letters.
    sp = toon.Part()
    awning(sp, -5.0, 5.0, 3.95, 1.7, 0.75, "M_AwningRed")
    x0, x1, z0, z1 = -3.15, 2.15, 4.7, 6.2
    box(sp, x0, x1, -0.22, 0.0, z0, z1, "M_WoodDark", bevel=0.05, segs=2)
    for i in range(3):
        za = z0 + 0.1 + (z1 - z0 - 0.2) * i / 3
        box(sp, x0 + 0.1, x1 - 0.1, -0.27, -0.2, za + 0.02, za + (z1 - z0 - 0.2) / 3 - 0.02, "M_Wood", bevel=0.03)
    for x in (x0 + 0.25, x1 - 0.25):
        for z in (z0 + 0.25, z1 - 0.25):
            p_ = (x, -0.28, z)
            sp.cyl(p_, (x, -0.31, z), 0.04, "M_Metal", seg=6)
    for x in (-1.9, 0.9):
        gooseneck(sp, x, z1 + 0.15, reach=0.6)
    sp.transform(T(0, WALL_Y, 0))
    merge(fp, sp)
    finish(facade, fp, "Bar_Facade")


def merge(dst, src):
    """Moves every face of toon.Part src into dst, keeping each face's material."""
    vmap = {v: dst.bm.verts.new(v.co) for v in src.bm.verts}
    for f in src.bm.faces:
        try:
            nf = dst.bm.faces.new([vmap[v] for v in f.verts])
        except ValueError:
            continue
        nf.material_index = dst._mi(src.mats[f.material_index])
        nf.smooth = f.smooth
    src.bm.free()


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
    for name in NEW_MATERIALS:
        m = mats[name]
        mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
        mat.use_nodes = True
        b = next((n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
        lin = [c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4 for c in m["color"]] + [1.0]
        if b is not None:
            b.inputs["Base Color"].default_value = lin
            b.inputs["Roughness"].default_value = 1 - m["smoothness"]
            if "Emission Color" in b.inputs:
                b.inputs["Emission Color"].default_value = lin
            b.inputs["Emission Strength"].default_value = m["emissionStrength"]
        mat.diffuse_color = lin
    print("[buildings] palette updated:", path)


GROUPS = {"houses": houses, "ends": end_blocks, "bar": bar}


def main():
    update_palette()
    for name, fn in GROUPS.items():
        if ONLY and name not in ONLY:
            continue
        fn()
    bpy.ops.wm.save_mainfile()
    print("[buildings] saved", bpy.data.filepath)


if __name__ == "__main__":  # add_civic_buildings.py imports the pieces
    main()
