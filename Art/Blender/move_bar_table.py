"""Moves the table that stood right in front of the bar's door to the gap between the pool tables.

    blender -b Art/Blender/GoldenMileTown.blend --python Art/Blender/move_bar_table.py

Applies to every bar (they all come from this one module). Safe to rerun: the shift is measured from
where Table_02 is now. Then export_town_fbx.py and Build Town Scene.
"""
import bpy
from mathutils import Vector

TARGET = Vector((-3.1, 14.1))
GROUP = ["Table_02", "Chair_04", "Chair_05", "Chair_06", "Chair_07", "BeerMug_02", "Candle_02", "PendantLamp_02",
         "Rug", "LIGHT_BarIn_lamp_0.3_11.0", "LIGHT_BarIn_candle_0_11"]

now = bpy.data.objects["Table_02"].matrix_world.translation
shift = Vector((TARGET.x - now.x, TARGET.y - now.y, 0.0))
for name in GROUP:
    bpy.data.objects[name].location += shift  # every parent in the bar is at the identity
bpy.ops.wm.save_as_mainfile(filepath=bpy.data.filepath)
print("[move_bar_table] moved by", tuple(round(v, 2) for v in shift))
