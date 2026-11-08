"""Models the bar's football TV: a flat screen on a wall arm, in the corner over the end of the counter.

    blender -b Art/Blender/GoldenMileTown.blend --python Art/Blender/add_football_tv.py

Safe to rerun. Two objects under Decor, in both bar variants: TV_Football (case, arm) and TV_Football_Screen,
a plain quad with UVs 0..1 and the material M_FootballTV, whose picture is the shader Assets/Art/Town/FootballTv.shader
(TownKitBuilder swaps it in). Then export_town_fbx.py and Build Town Scene.
"""
import json
import math
import os
import sys

import bpy
from mathutils import Matrix

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import toon

PALETTE = os.path.join(os.path.dirname(bpy.data.filepath), "..", "..", "Assets", "Art", "Town", "Town_palette.json")
SCREEN_MATERIAL = "M_FootballTV"

# In Blender's axes (Unity x = -x, z = -y). Faces the room, a little down, seen from the stools and the tables.
CENTRE = (-4.34, 25.05, 3.05)
YAW = math.radians(41.3)
TILT = math.radians(8.0)
WIDTH, HEIGHT, DEPTH = 1.5, 0.88, 0.07
WALL_X = -5.12


def update_palette():
    path = os.path.normpath(PALETTE)
    with open(path, encoding="utf-8") as f:
        pal = json.load(f)
    mats = {m["name"]: m for m in pal["materials"]}
    # The colour is only what Blender shows; Unity's material gets the football shader.
    colour = [0.1, 0.5, 0.15]
    mats[SCREEN_MATERIAL] = {"name": SCREEN_MATERIAL, "color": colour, "smoothness": 0.0, "emission": colour,
                             "emissionStrength": 1.0, "texture": "", "tile": 1.0}
    pal["materials"] = sorted(mats.values(), key=lambda m: m["name"])
    with open(path, "w", encoding="utf-8") as f:
        json.dump(pal, f, indent=1)
    mat = bpy.data.materials.get(SCREEN_MATERIAL) or bpy.data.materials.new(SCREEN_MATERIAL)
    mat.diffuse_color = (*colour, 1.0)
    return mat


for name in ("TV_Football", "TV_Football_Arm", "TV_Football_Screen"):
    old = bpy.data.objects.get(name)
    if old is not None:
        bpy.data.objects.remove(old, do_unlink=True)
screen_mat = update_palette()
decor = bpy.data.objects["Decor"]
collection = decor.users_collection[0]
pose = Matrix.Translation(CENTRE) @ Matrix.Rotation(YAW, 4, "Z") @ Matrix.Rotation(TILT, 4, "X")

# The case (the screen looks along local -Y), the bracket behind it.
w, h = WIDTH / 2, HEIGHT / 2
p = toon.Part()
p.rbox((-w, 0.0, -h), (w, DEPTH, h), "M_LabelDark", bevel=0.025, segs=2)
p.rbox((-w * 0.9, DEPTH, -h * 0.5), (w * 0.9, DEPTH + 0.05, h * 0.5), "M_Metal", bevel=0.012)
p.rbox((-0.22, -0.006, -h - 0.002), (0.22, 0.01, -h + 0.018), "M_Brass", bevel=0.004)
case = bpy.data.objects.new("TV_Football", p.mesh("TV_Football"))
collection.objects.link(case)
case.parent = decor
case.matrix_local = pose

# The arm from the side wall to the middle of the case's back, in the room's axes, as a child of the case.
back = pose @ toon.Vector((0.0, DEPTH + 0.04, 0.0))
wall = toon.Vector((WALL_X, back.y, back.z + 0.02))
arm = toon.Part()
arm.cyl(tuple(back), tuple(wall), 0.035, "M_Metal", seg=10, bevel=0.008)
arm.rbox((wall.x - 0.03, wall.y - 0.11, wall.z - 0.11), (wall.x + 0.02, wall.y + 0.11, wall.z + 0.11), "M_Metal", bevel=0.012)
arm_me = arm.mesh("TV_Football_Arm")
arm_obj = bpy.data.objects.new("TV_Football_Arm", arm_me)
collection.objects.link(arm_obj)
arm_obj.parent = decor
arm_obj.matrix_local = Matrix.Identity(4)

# The screen: UVs 0..1, u to the viewer's right (+X seen from -Y), v up, a hair in front of the case.
s = 0.965
sx, sz = w * s, h * (s - 0.012)
y = -0.002
mesh = bpy.data.meshes.new("TV_Football_Screen")
mesh.from_pydata([(-sx, y, -sz), (sx, y, -sz), (sx, y, sz), (-sx, y, sz)], [], [(0, 1, 2, 3)])
mesh.update()
uv = mesh.uv_layers.new(name="UVMap")
for loop, co in zip(mesh.loops, ((0, 0), (1, 0), (1, 1), (0, 1))):
    uv.data[loop.index].uv = co
mesh.materials.append(screen_mat)
screen = bpy.data.objects.new("TV_Football_Screen", mesh)
collection.objects.link(screen)
screen.parent = decor
screen.matrix_local = pose

picture = bpy.data.objects.get("Picture_05")
print("[tv] Decor world", decor.matrix_world.translation, "Picture_05", picture.matrix_world.translation if picture else None,
      "TV normal", (pose.to_3x3() @ toon.Vector((0, -1, 0))))
bpy.ops.wm.save_mainfile()
