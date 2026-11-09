"""Models the wall sections that SplineWall strings along a spline, and exports them (safe to rerun).

    blender -b --python Art/Blender/make_wall_kit.py

Saves Art/Blender/WallKit.blend and writes Assets/Art/Town/WallKit/WallKit.fbx. Then run
GoldenMile > Build Wall Kit in Unity.

A section is only what stands on the wall: the brick body, the plinth, belts and cornice are swept
along the spline by code (Assets/Scripts/Town/Walls/), which is what lets corners have any angle.
The pieces come from restyle_buildings.py, so walls match the town's houses. Canonical space is
that script's: the wall face is the plane y = 0, outside towards -y, x centred on the bay, z = 0
at the section's own floor level. Objects:

    Window_<floor>_<variant>   framed window; <floor> is Ground (tall) or Upper
    Door_<colour>              front door with its stoop (ground floor only); its leaf is the child
                               Door_<colour>_Leaf, pivot on the hinge, opening inwards
    Vestibule_<variant>        the little hall behind a door (doorway reveals, room, ceiling lamp)
    Corner                     stone pillar, placed on each corner of a wall, one floor unit tall
    <name>_Collider            plain boxes for the steps and cheeks of a door
    LIGHT_<name>               empty: where a door's lamp is
"""
import math
import os
import sys

import bpy
from mathutils import Matrix, Vector

SCRIPTS = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, SCRIPTS)
BLEND = os.path.join(SCRIPTS, "WallKit.blend")
OUT = os.path.normpath(os.path.join(SCRIPTS, "..", "..", "Assets", "Art", "Town", "WallKit", "WallKit.fbx"))

# restyle_buildings only needs the path of a saved .blend to find the palette, so start from one.
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.wm.save_as_mainfile(filepath=BLEND)

import restyle_buildings as rb  # noqa: E402
import toon  # noqa: E402

GROUND_WINDOW_Z, GROUND_WINDOW_H = 1.15, 1.95
DOOR_FLOOR_Z = 0.75   # the stoop climbs to this
DOOR_W, DOOR_H = 1.2, 2.4
# WallMesher cuts the wall's face over the doorway (WallMesher.DoorHalfWidth/DoorBottom/DoorTop).
DOOR_HINGE = (-DOOR_W / 2, 0.02, DOOR_FLOOR_Z)
DOORS = {"Green": "M_DoorGreen", "Blue": "M_DoorBlue", "Red": "M_DoorRed", "Dark": "M_WoodDark"}

# The little room behind every door, seen when a townsperson opens it (the player cannot go in:
# the wall's collider stays whole). Inside is +y; the wall is WALL_T thick.
WALL_T = 0.3
ROOM_X, ROOM_Y0, ROOM_Y1, ROOM_TOP = 0.8, WALL_T, 2.3, 3.45
VESTIBULES = {
    "Stairs": {"paper": "M_PlasterBlue", "dado": "M_Wood"},
    "Hall": {"paper": "M_PlasterWhite", "dado": "M_WoodDark"},
    "Green": {"paper": "M_IrishGreen", "dado": "M_Wood"},
}


def style(name, lit=True, frame="M_WoodDark", door="M_WoodDark", keystone=True):
    s = rb.Style(name, "M_BrickRed")
    s.lit = 1.0 if lit else 0.0
    s.frame, s.door, s.keystone = frame, door, keystone
    s.cornice = "M_Trim"
    return s


def add_object(root, name, part):
    me = part.mesh(name, sharp_angle=35)
    o = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(o)
    o.parent = root
    print(f"[wall kit] {name}: {len(me.polygons)} faces")
    return o


def add_window(root, name, z, h, extras, lit=True, frame="M_WoodDark"):
    """extras: None, "flowers" or "curtains". The random extras of rb.window are switched off, so a
    variant always looks the same and the choice is the wall's."""
    p = toon.Part()
    s = style(name, lit=lit, frame=frame)
    rb.window(p, s, 0.0, z, h=h, extras=False)
    if extras == "flowers":
        rb.flower_box(p, s, 0.0, z, rb.WIN_W)
    elif extras == "curtains":
        w, cw = rb.WIN_W, rb.WIN_W * 0.2
        for sx in (-1, 1):
            xa = sx * (w / 2 - 0.01)
            rb.box(p, xa, xa - sx * cw, -0.05, -0.035, z + 0.05, z + h - 0.03, s.curtain, bevel=0.0)
        rb.box(p, -w / 2, w / 2, -0.05, -0.035, z + h - 0.25, z + h - 0.03, s.curtain, bevel=0.0)
    add_object(root, name, p)


def add_door(root, colour, material):
    name = f"Door_{colour}"
    p = toon.Part()
    leaf = toon.Part()
    s = style(name, door=material)
    lamp = rb.front_door(p, s, 0.0, DOOR_FLOOR_Z, stoop=True, w=DOOR_W, h=DOOR_H, leaf=leaf)
    o = add_object(root, name, p)

    # The leaf swings on its own object, pivot on the hinge (back face, left edge, at the sill);
    # it opens inwards (+y), into the vestibule.
    hinge = Vector(DOOR_HINGE)
    leaf.transform(Matrix.Translation(-hinge))
    lo = add_object(root, f"{name}_Leaf", leaf)
    lo.parent = o
    lo.location = hinge

    # Same boxes as the houses' colliders in restyle_buildings.building().
    zb = DOOR_FLOOR_Z
    boxes = [(-0.95, 0.95, -1.12 + 0.34 * i, 0.0, 0.0, zb - 0.4 + 0.2 * i) for i in range(3)]
    boxes += [(sx * 0.92, sx * 1.23, -1.15, 0.0, 0.0, zb + 0.27) for sx in (-1, 1)]
    boxes = [(min(a, b), max(a, b), c, d, e, f) for a, b, c, d, e, f in boxes]
    rb.collider(o, boxes, Matrix.Identity(4))

    e = bpy.data.objects.new(f"LIGHT_{name}", None)
    bpy.context.scene.collection.objects.link(e)
    e.parent = o
    e.matrix_world = Matrix.Translation(Vector(lamp))


def add_vestibule(root, variant, look):
    """Vestibule_<variant>: reveals of the doorway, a closed little hall behind it (floor at the
    door's sill), a ceiling lamp (LIGHT_ empty) and a few things that say people live here.
    Keeps clear of the leaf's swing (hinge on the left, x < 0, leaf along the left wall to y ~1.3)."""
    name = f"Vestibule_{variant}"
    p = toon.Part()
    box = rb.box
    zb, zt = DOOR_FLOOR_Z, DOOR_FLOOR_Z + DOOR_H
    hw = DOOR_W / 2
    x, y0, y1, top = ROOM_X, ROOM_Y0, ROOM_Y1, ROOM_TOP
    paper, dado = look["paper"], look["dado"]
    T = rb.T

    # Doorway: casing reveals through the wall, a stone threshold.
    for sx in (-1, 1):
        box(p, sx * hw, sx * (hw + 0.15), -0.01, y0 + 0.02, zb - 0.1, zt + 0.15, "M_Trim", bevel=0.01)
    box(p, -hw - 0.15, hw + 0.15, -0.01, y0 + 0.02, zt, zt + 0.15, "M_Trim", bevel=0.01)
    box(p, -hw, hw, -0.03, y0 + 0.02, zb - 0.1, zb, "M_Stone", bevel=0.01)

    # The room: floor, ceiling, the inner face of the front wall, side and back walls.
    box(p, -x - 0.1, x + 0.1, y0, y1 + 0.1, zb - 0.15, zb, "M_WoodFloor", bevel=0.0)
    box(p, -x - 0.1, x + 0.1, y0, y1 + 0.1, top, top + 0.1, "M_PlasterWhite", bevel=0.0)
    for sx in (-1, 1):
        box(p, sx * hw, sx * (x + 0.1), y0, y0 + 0.06, zb - 0.15, top + 0.1, paper, bevel=0.0)
        box(p, sx * x, sx * (x + 0.1), y0, y1 + 0.1, zb - 0.15, top + 0.1, paper, bevel=0.0)
    box(p, -hw, hw, y0, y0 + 0.06, zt + 0.15, top + 0.1, paper, bevel=0.0)
    box(p, -x - 0.1, x + 0.1, y1, y1 + 0.1, zb - 0.15, top + 0.1, paper, bevel=0.0)

    # Dado panelling, rail and skirting on the sides and the back.
    for sx in (-1, 1):
        box(p, sx * x, sx * (x - 0.025), y0 + 0.06, y1, zb, zb + 0.95, dado, bevel=0.005)
        box(p, sx * x, sx * (x - 0.05), y0 + 0.06, y1, zb + 0.92, zb + 1.0, "M_Trim", bevel=0.01)
    box(p, -x, x, y1, y1 - 0.025, zb, zb + 0.95, dado, bevel=0.005)
    box(p, -x, x, y1, y1 - 0.05, zb + 0.92, zb + 1.0, "M_Trim", bevel=0.01)
    box(p, -x + 0.05, x - 0.05, y0 + 0.4, y1 - 0.25, zb, zb + 0.015, "M_Rug", bevel=0.005)

    # Ceiling lamp.
    lamp = Vector((0.0, (y0 + y1) / 2, top - 0.45))
    p.cyl((lamp.x, lamp.y, top), (lamp.x, lamp.y, lamp.z + 0.12), 0.012, "M_Metal", seg=6)
    p.lathe([(0.0, lamp.z + 0.14), (0.16, lamp.z + 0.1), (0.2, lamp.z - 0.02), (0.0, lamp.z - 0.02)],
            "M_LampGlow", seg=12, matrix=T(lamp.x, lamp.y, 0.0))

    def coats(y):
        """Hook rail on the left wall, behind the leaf's swing, with two coats and a hat."""
        box(p, -x, -x + 0.05, y - 0.4, y + 0.4, zb + 1.75, zb + 1.85, "M_WoodDark", bevel=0.01)
        for k, (dy, mat) in enumerate(((-0.2, "M_RedFabric"), (0.18, "M_AwningGreen"))):
            p.blob((-x + 0.16, y + dy, zb + 1.3), 0.32, mat, seed=k + 3, scale=(0.45, 0.55, 1.6), wobble=0.12)
        p.lathe([(0.0, 0.0), (0.16, 0.0), (0.16, 0.02), (0.1, 0.03), (0.09, 0.14), (0.0, 0.15)],
                "M_WoodDark", seg=12, matrix=T(-x + 0.13, y, zb + 1.86))

    def picture(sx, y, mat):
        box(p, sx * x, sx * (x - 0.04), y - 0.3, y + 0.3, zb + 1.35, zb + 1.85, "M_WoodDark", bevel=0.01)
        box(p, sx * (x - 0.04), sx * (x - 0.05), y - 0.24, y + 0.24, zb + 1.41, zb + 1.79, mat, bevel=0.0)

    if variant == "Stairs":
        # A flight up along the right wall, disappearing into the ceiling.
        rise, tread = 0.19, 0.26
        for i in range(9):
            yy = y0 + 0.75 + i * tread
            if yy + tread > y1:
                break
            box(p, 0.05, x, yy, y1, zb, zb + (i + 1) * rise, "M_Wood", bevel=0.01)
        for i in range(5):
            yy = y0 + 0.8 + i * 0.3
            p.cyl((0.08, yy, zb), (0.08, yy, zb + 0.9 + (yy - y0 - 0.75) / tread * rise), 0.02, "M_WoodDark", seg=6)
        p.cyl((0.08, y0 + 0.75, zb + 0.95), (0.08, y1, zb + 0.95 + (y1 - y0 - 0.75) / tread * rise),
              0.035, "M_WoodDark", seg=8)
        coats(1.85)
    elif variant == "Hall":
        # A closed inner door at the back, a console table with a lamp, a picture.
        box(p, -0.5, 0.5, y1, y1 - 0.06, zb, zb + 2.15, "M_Trim", bevel=0.01)
        box(p, -0.42, 0.42, y1 - 0.06, y1 - 0.08, zb, zb + 2.07, "M_WoodDark", bevel=0.01)
        p.cyl((0.3, y1 - 0.08, zb + 1.0), (0.3, y1 - 0.15, zb + 1.0), 0.035, "M_Brass", seg=8)
        box(p, -x + 0.02, -x + 0.4, 1.45, 2.05, zb + 0.78, zb + 0.82, "M_WoodDark", bevel=0.01)
        for dy in (1.5, 2.0):
            box(p, -x + 0.05, -x + 0.09, dy - 0.02, dy + 0.02, zb, zb + 0.78, "M_WoodDark", bevel=0.0)
        p.lathe([(0.0, 0.0), (0.07, 0.0), (0.06, 0.3), (0.0, 0.3)], "M_Brass", seg=10, matrix=T(-x + 0.2, 1.75, zb + 0.82))
        p.lathe([(0.0, 0.0), (0.15, 0.0), (0.09, 0.18), (0.0, 0.18)], "M_LampGlow", seg=10, matrix=T(-x + 0.2, 1.75, zb + 1.12))
        picture(1, 1.3, "M_SignBoard")
    else:
        coats(1.75)
        # Umbrella stand by the right wall, a plant in the corner, a picture.
        p.lathe([(0.0, 0.0), (0.12, 0.0), (0.12, 0.5), (0.0, 0.5)], "M_Copper", seg=12, matrix=T(x - 0.18, 0.75, zb))
        p.cyl((x - 0.15, 0.75, zb + 0.1), (x - 0.24, 0.72, zb + 0.95), 0.025, "M_RedFabric", seg=6)
        p.lathe([(0.0, 0.0), (0.16, 0.0), (0.2, 0.38), (0.0, 0.38)], "M_Concrete", seg=12, matrix=T(x - 0.25, y1 - 0.28, zb))
        p.blob((x - 0.25, y1 - 0.28, zb + 0.62), 0.24, "M_Plant", seed=7, wobble=0.15)
        picture(1, 1.55, "M_Label")

    o = add_object(root, name, p)
    e = bpy.data.objects.new(f"LIGHT_{name}", None)
    bpy.context.scene.collection.objects.link(e)
    e.parent = o
    e.matrix_world = Matrix.Translation(lamp - Vector((0.0, 0.0, 0.1)))


def add_corner(root):
    """Quoined stone pillar, 1 m tall around the origin; the code stretches it to the wall's height
    and it hides the joint of any two walls, whatever the angle."""
    p = toon.Part()
    r = 0.25
    rb.box(p, -r, r, -r, r, 0.0, 1.0, "M_Stone", bevel=0.05)
    add_object(root, "Corner", p)


def export(root):
    def descendants(o):
        yield o
        for c in o.children:
            yield from descendants(c)

    import fbx_bake_fix  # noqa: F401

    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    for o in descendants(root):
        o.select_set(True)
    bpy.context.view_layer.objects.active = root
    bpy.ops.export_scene.fbx(
        filepath=OUT,
        use_selection=True,
        object_types={"EMPTY", "MESH"},
        apply_scale_options="FBX_SCALE_UNITS",
        bake_space_transform=True,
        mesh_smooth_type="FACE",
    )
    print("[wall kit] exported", OUT)


def main():
    root = bpy.data.objects.new("WallKit", None)
    bpy.context.scene.collection.objects.link(root)

    upper_z = rb.SILL_Z
    for floor, z, h in (("Ground", GROUND_WINDOW_Z, GROUND_WINDOW_H), ("Upper", upper_z, rb.WIN_H)):
        add_window(root, f"Window_{floor}_Plain", z, h, None)
        add_window(root, f"Window_{floor}_Dim", z, h, None, lit=False)
        add_window(root, f"Window_{floor}_Curtains", z, h, "curtains")
        add_window(root, f"Window_{floor}_Flowers", z, h, "flowers")
    for colour, material in DOORS.items():
        add_door(root, colour, material)
    for variant, look in VESTIBULES.items():
        add_vestibule(root, variant, look)
    add_corner(root)

    bpy.ops.wm.save_as_mainfile(filepath=BLEND)
    export(root)


main()
