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
    Door_<colour>              front door with its stoop (ground floor only)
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
DOORS = {"Green": "M_DoorGreen", "Blue": "M_DoorBlue", "Red": "M_DoorRed", "Dark": "M_WoodDark"}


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
    s = style(name, door=material)
    lamp = rb.front_door(p, s, 0.0, DOOR_FLOOR_Z, stoop=True)
    o = add_object(root, name, p)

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
    add_corner(root)

    bpy.ops.wm.save_as_mainfile(filepath=BLEND)
    export(root)


main()
