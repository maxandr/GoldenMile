"""Builds the anti-alcohol patrol grannies' walking cane and exports it.

    blender -b --python Art/Blender/make_cane.py

A crook cane in the toon.py style (chunky, soft): a wooden shaft with a black rubber tip and a
brass collar, and the crook curling over the top. The origin is where the fist holds it, just
under the crook; the shaft runs down -Z (Unity: -Y), the crook curls over +Z towards +Y.
Writes Assets/Art/Characters/Grandma/Cane.fbx (materials Cane_Wood, Cane_Rubber, Cane_Brass;
GrandmaPatrolBuilder makes the URP materials). Builds in an empty scene; nothing is saved.
"""
import math
import os
import sys

import bpy
from mathutils import Matrix

sys.path.append(os.path.dirname(os.path.abspath(__file__)))
import toon  # noqa: E402

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
OUT = os.path.join(ROOT, "Assets", "Art", "Characters", "Grandma", "Cane.fbx")

SHAFT = 0.58      # from the fist to the floor
R = 0.016         # shaft radius
CROOK_R = 0.05    # radius of the crook's bend
ABOVE = 0.035     # straight bit above the fist before the bend

bpy.ops.wm.read_factory_settings(use_empty=True)

p = toon.Part()
# Shaft, slightly tapering to the tip, with a brass collar and a fat rubber foot.
p.cyl((0, 0, -SHAFT + 0.05), (0, 0, ABOVE), R * 0.9, "Cane_Wood", seg=12, r2=R, bevel=0.004)
p.cyl((0, 0, -0.06), (0, 0, -0.035), R * 1.25, "Cane_Brass", seg=12, bevel=0.006)
p.cyl((0, 0, -SHAFT), (0, 0, -SHAFT + 0.06), R * 1.35, "Cane_Rubber", seg=12, r2=R * 1.15, bevel=0.01)

# The crook: a half torus over the top, then a short tail hanging down.
seg = 10
cx = CROOK_R
pts = []
for i in range(seg + 1):
    a = math.pi * i / seg            # 0 .. 180 degrees, from the shaft over to the tail
    pts.append((cx - CROOK_R * math.cos(a), ABOVE + CROOK_R * math.sin(a)))
for (x0, z0), (x1, z1) in zip(pts, pts[1:]):
    p.cyl((x0, 0, z0), (x1, 0, z1), R, "Cane_Wood", seg=12)
    p.lathe([(0, -R), (R * 0.7, -R * 0.7), (R, 0), (R * 0.7, R * 0.7), (0, R)], "Cane_Wood", seg=12,
            matrix=Matrix.Translation((x1, 0, z1)))
tail = 2 * CROOK_R
p.cyl((tail, 0, ABOVE), (tail, 0, ABOVE - 0.03), R, "Cane_Wood", seg=12, bevel=0.006)
# Curl the crook towards +Y (Unity: +Z after the axis conversion).
p.transform(Matrix.Rotation(math.radians(90), 4, "Z"))

me = p.mesh("Cane")
obj = bpy.data.objects.new("Cane", me)
bpy.context.scene.collection.objects.link(obj)
bpy.ops.object.select_all(action="DESELECT")
obj.select_set(True)
bpy.context.view_layer.objects.active = obj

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
