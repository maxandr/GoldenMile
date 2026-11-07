"""Aligns the Foot/Toes bones with the feet of a rigged character and re-splits their weights.

    blender -b Art/Blender/<Name>.blend --python Art/Blender/align_feet.py -- <Name>

Meshy models stand with the feet turned out, but a rig's Foot -> Toes chain built straight
forward (-Y) from the ankle runs along the inner edge of the foot. Bending the toes then folds
the foot along a diagonal and twists it. This keeps each ankle (Foot head) where it is, turns the
chain to the foot's real direction (measured from the sole, the same angle mirrored on both
sides), keeps the ball joint (Toes head) at its distance along the foot, and re-splits each
vertex's Foot + Toes weight between the two by its position along the foot. Below the ankle the
LowerLeg weight fades out into Foot (the heel and sole otherwise stay with the shin when the foot
points down). Safe to run again. Run as a script it saves the .blend; re-export with
export_character_fbx.py / export_mariner_fbx.py / export_bartender_fbx.py.
rig_meshy_character.py calls align() itself after skinning.
"""
import math
import sys

import bpy
import numpy as np
from mathutils import Vector


def align(rig, mesh):
    mw = mesh.matrix_world
    P = np.array([(mw @ v.co)[:] for v in mesh.data.vertices])
    height = P[:, 2].max() - P[:, 2].min()
    blend = 0.03 * height  # half-width of the Foot -> Toes weight blend around the ball joint

    def sole_yaw(sign):
        """Outward yaw (radians) of one foot, from the sole's principal direction."""
        m = (P[:, 2] < 0.03 * height) & (P[:, 0] * sign > 0.01 * height)
        xy = P[m, :2] - P[m, :2].mean(0)
        d = np.linalg.svd(xy)[2][0]
        if d[1] > 0:
            d = -d
        return math.atan2(d[0] * sign, -d[1])

    yaw = (sole_yaw(1) + sole_yaw(-1)) / 2
    print(f"[feet] {mesh.name}: yaw {math.degrees(yaw):.1f} deg "
          f"(L {math.degrees(sole_yaw(1)):.1f}, R {math.degrees(sole_yaw(-1)):.1f})")

    if bpy.context.mode != "OBJECT":
        bpy.ops.object.mode_set(mode="OBJECT")
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.mode_set(mode="EDIT")
    eb = rig.data.edit_bones
    axes = {}
    for side, s in (("Left", 1), ("Right", -1)):
        foot, toes = eb[side + "Foot"], eb[side + "Toes"]
        d = Vector((s * math.sin(yaw), -math.cos(yaw), 0))
        ankle = foot.head.copy()
        # The ball keeps its distance along the foot; the tip reaches the furthest toe vertex.
        side_v = P[(P[:, 0] * s > 0.01 * height) & (P[:, 2] < 0.08 * height)]
        t_ball = Vector((toes.head.x - ankle.x, toes.head.y - ankle.y, 0)).dot(d)
        t_tip = max(Vector((x - ankle.x, y - ankle.y, 0)).dot(d) for x, y, _ in side_v)
        ball = ankle + d * t_ball
        ball.z = toes.head.z
        tip = ankle + d * (t_tip - 0.01 * height)
        tip.z = toes.tail.z
        foot.tail = ball
        toes.head = ball
        toes.tail = tip
        foot.align_roll(Vector((0, 0, 1)))
        toes.align_roll(Vector((0, 0, 1)))
        axes[side] = (ankle.copy(), d, t_ball)
    bpy.ops.object.mode_set(mode="OBJECT")

    groups = {g.name: g for g in mesh.vertex_groups}
    for side, (ankle, d, t_ball) in axes.items():
        gl, gf, gt = groups[side + "LowerLeg"], groups[side + "Foot"], groups[side + "Toes"]
        for v in mesh.data.vertices:
            w = {g.group: g.weight for g in v.groups}
            co = mw @ v.co
            leg = w.get(gl.index, 0)
            if leg > 0 and (w.get(gf.index, 0) + w.get(gt.index, 0)) > 0:
                k = min(1, max(0, (co.z - 0.75 * ankle.z) / (0.5 * ankle.z)))
                keep = leg * k * k * (3 - 2 * k)
                gl.add([v.index], keep, "REPLACE")
                w[gf.index] = w.get(gf.index, 0) + leg - keep
            total = w.get(gf.index, 0) + w.get(gt.index, 0)
            if total <= 0:
                continue
            t = Vector((co.x - ankle.x, co.y - ankle.y, 0)).dot(d)
            k = min(1, max(0, (t - (t_ball - blend)) / (2 * blend)))
            k = k * k * (3 - 2 * k)
            gf.add([v.index], total * (1 - k), "REPLACE")
            gt.add([v.index], total * k, "REPLACE")


if __name__ == "__main__":
    name = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else "Mariner"
    align(bpy.data.objects[name + "Rig"], bpy.data.objects[name])
    bpy.ops.wm.save_mainfile()
    print("Saved", bpy.data.filepath)
