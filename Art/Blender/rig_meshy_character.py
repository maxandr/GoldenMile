"""Rigs a Meshy AI character (T-pose, facing -Y, feet at Z=0) for GoldenMile and saves it.

    blender -b <Meshy_AI_..._texture.blend> --python Art/Blender/rig_meshy_character.py -- <Name> [height_m] [hips_ratio]

Builds the same rig as the Mariner and the Bartender: <Name>Rig with 21 bones named after Unity's
humanoid bones (Hips, Spine, Chest, Neck, Head, Left/Right Shoulder, UpperArm, LowerArm, Hand,
UpperLeg, LowerLeg, Foot, Toes), roll 0, and automatic weights, plus finger bones
(add_fingers.py: three per finger, found on the mesh). The mesh is cleaned first
(mesh_cleanup.py: duplicate and hanging vertices removed, holes filled). Joint positions are measured
from the mesh (arm line, armpit, legs, feet); check them in the saved .blend and move bones by
hand where the guess is off, then re-export with export_character_fbx.py.

- height_m: scales the model to this height (Meshy exports some models at the wrong scale).
- hips_ratio: hip joint height as a fraction of the arm line height (default 0.5).

Writes Art/Blender/<Name>.blend, Assets/Art/Characters/<Name>/<Name>_Albedo.png and
Assets/Art/Characters/<Name>/<Name>.fbx (through export_character_fbx.py).
"""
import os
import sys

import bpy
from mathutils import Vector

args = sys.argv[sys.argv.index("--") + 1:]
NAME = args[0]
HEIGHT = float(args[1]) if len(args) > 1 and args[1] != "-" else None
HIPS_RATIO = float(args[2]) if len(args) > 2 else None

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import mesh_cleanup  # noqa: E402
PROJECT = os.path.normpath(os.path.join(HERE, "..", ".."))
OUT_DIR = os.path.join(PROJECT, "Assets", "Art", "Characters", NAME)
os.makedirs(OUT_DIR, exist_ok=True)

if bpy.context.mode != "OBJECT":
    bpy.ops.object.mode_set(mode="OBJECT")

mesh = next(o for o in bpy.data.objects if o.type == "MESH")
mesh.name = NAME
mesh.data.name = NAME

# Re-rigging an already rigged Art/Blender/<Name>.blend: drop the old rig and weights first.
for o in [o for o in bpy.data.objects if o.type == "ARMATURE"]:
    bpy.data.objects.remove(o, do_unlink=True)
mesh.parent = None
for m in [m for m in mesh.modifiers if m.type == "ARMATURE"]:
    mesh.modifiers.remove(m)
mesh.vertex_groups.clear()

# --- scale and apply transforms -------------------------------------------------------------
bpy.ops.object.select_all(action="DESELECT")
mesh.select_set(True)
bpy.context.view_layer.objects.active = mesh
if HEIGHT:
    h = max((mesh.matrix_world @ v.co).z for v in mesh.data.vertices)
    mesh.scale *= HEIGHT / h
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

# --- cleanup (always, before measuring): loose verts, duplicates, holes ------------------------
mesh_cleanup.clean(mesh)

V = [v.co.copy() for v in mesh.data.vertices]
H = max(v.z for v in V)
SPAN = max(abs(v.x) for v in V)


def band(xmin=-1e9, xmax=1e9, zmin=-1e9, zmax=1e9, side=None):
    out = []
    for v in V:
        x = v.x if side is None else v.x * side
        if xmin <= x <= xmax and zmin <= v.z <= zmax:
            out.append(v)
    return out


def mid(vs, axis):
    vals = [getattr(v, axis) for v in vs]
    return (min(vals) + max(vals)) / 2


# --- arms (measured on the model's left, +X; mirrored) --------------------------------------
fore = band(0.6 * SPAN, 0.72 * SPAN, side=1)
ARM_Z = mid(fore, "z")
ARM_Y = mid(fore, "y")
arm_thick = max(v.z for v in fore) - min(v.z for v in fore)

# Armpit: walking inwards along the arm, the first slice that is much taller than the arm.
shoulder_x = 0.25 * SPAN
x = 0.6 * SPAN
step = 0.005 * H
while x > 0.1 * SPAN:
    s = band(x - step, x, zmin=ARM_Z - 0.35 * H, zmax=ARM_Z + 0.15 * H, side=1)
    if s and max(v.z for v in s) - min(v.z for v in s) > 2.2 * arm_thick:
        shoulder_x = x
        break
    x -= step
UPPER_ARM_X = shoulder_x - 0.03 * H


def arm_girth(x0, x1):
    """Height + depth of the arm's cross-section between x0 and x1 (None if too few vertices)."""
    s = band(x0, x1, zmin=ARM_Z - 0.1 * H, zmax=ARM_Z + 0.1 * H, side=1)
    if len(s) < 5:
        return None
    return (max(v.z for v in s) - min(v.z for v in s)) + (max(v.y for v in s) - min(v.y for v in s))


# Wrist: the thinnest slice of the forearm before the hand widens (the outermost of the slices
# within 10% of the thinnest). A fixed fraction of the span puts it inside big hands, and the
# palm then bends with the forearm.
arm_len = SPAN - UPPER_ARM_X
slices = []
x = UPPER_ARM_X + 0.45 * arm_len
while x < SPAN - 0.06 * H:
    g = arm_girth(x, x + 0.01 * H)
    if g is not None:
        slices.append((x + 0.005 * H, g))
    x += 0.005 * H
if slices:
    thinnest = min(g for _, g in slices)
    WRIST_X = max(x for x, g in slices if g <= 1.1 * thinnest)
else:
    WRIST_X = UPPER_ARM_X + 0.72 * arm_len
ELBOW_X = (UPPER_ARM_X + WRIST_X) / 2
HAND_END_X = SPAN - 0.015 * H

# --- legs and feet ---------------------------------------------------------------------------
shin = band(0.0, 1e9, zmin=0.1 * H, zmax=0.18 * H, side=1)
LEG_X = mid(shin, "x")
LEG_Y = mid(shin, "y")
ANKLE_Z = 0.045 * H
feet = band(0.0, 1e9, zmax=0.04 * H, side=1)
TOE_Y = min(v.y for v in feet)
FOOT_X = mid(feet, "x")

# The crotch is often hidden (skirts, robes, belts), so the hips go at a fixed fraction of the
# arm line, as on the Bartender (0.485); hips_ratio overrides it.
HIPS_Z = (HIPS_RATIO if HIPS_RATIO is not None else 0.5) * ARM_Z

CHEST_TOP = ARM_Z - 0.01 * H
KNEE_Z = (HIPS_Z + ANKLE_Z) / 2 + 0.01 * H


def torso_y(zc):
    s = band(-0.08 * H, 0.08 * H, zmin=zc - 0.02 * H, zmax=zc + 0.02 * H)
    return mid(s, "y") if s else 0.0


print(f"[rig] {NAME}: H={H:.3f} span={SPAN:.3f} arm_z={ARM_Z:.3f} shoulder_x={shoulder_x:.3f} "
      f"wrist_x={WRIST_X:.3f} ({(WRIST_X - UPPER_ARM_X) / arm_len:.2f} of the arm) "
      f"leg_x={LEG_X:.3f} hips_z={HIPS_Z:.3f} toe_y={TOE_Y:.3f}")

# --- armature --------------------------------------------------------------------------------
arm_data = bpy.data.armatures.new(NAME + "Rig")
rig = bpy.data.objects.new(NAME + "Rig", arm_data)
bpy.context.scene.collection.objects.link(rig)
bpy.ops.object.select_all(action="DESELECT")
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.object.mode_set(mode="EDIT")
eb = arm_data.edit_bones


def bone(name, head, tail, parent=None, connect=False):
    b = eb.new(name)
    b.head = Vector(head)
    b.tail = Vector(tail)
    b.roll = 0.0
    if parent:
        b.parent = eb[parent]
        b.use_connect = connect
    return b


hy = torso_y(HIPS_Z)
spine_z = HIPS_Z + 0.27 * (CHEST_TOP - HIPS_Z)
chest_z = HIPS_Z + 0.58 * (CHEST_TOP - HIPS_Z)
neck_z = ARM_Z + 0.025 * H
head_z = neck_z + 0.06 * H
bone("Hips", (0, hy, HIPS_Z), (0, torso_y(spine_z), spine_z))
bone("Spine", (0, torso_y(spine_z), spine_z), (0, torso_y(chest_z), chest_z), "Hips", True)
bone("Chest", (0, torso_y(chest_z), chest_z), (0, torso_y(CHEST_TOP), CHEST_TOP), "Spine", True)
ny = torso_y(neck_z)
bone("Neck", (0, ny, neck_z), (0, ny - 0.005 * H, head_z), "Chest")
bone("Head", (0, ny - 0.005 * H, head_z), (0, ny - 0.005 * H, 0.98 * H), "Neck", True)

for side, s in (("Left", 1), ("Right", -1)):
    ay = ARM_Y
    bone(side + "Shoulder", (s * 0.25 * shoulder_x, ay - 0.005 * H, CHEST_TOP), (s * UPPER_ARM_X, ay, ARM_Z), "Chest")
    bone(side + "UpperArm", (s * UPPER_ARM_X, ay, ARM_Z), (s * ELBOW_X, ay, ARM_Z), side + "Shoulder", True)
    bone(side + "LowerArm", (s * ELBOW_X, ay, ARM_Z), (s * WRIST_X, ay, ARM_Z), side + "UpperArm", True)
    bone(side + "Hand", (s * WRIST_X, ay, ARM_Z), (s * HAND_END_X, ay, ARM_Z), side + "LowerArm", True)

    foot_y = LEG_Y + 0.005 * H
    toe_base_y = foot_y + 0.6 * (TOE_Y - foot_y)
    bone(side + "UpperLeg", (s * LEG_X * 0.95, LEG_Y, HIPS_Z), (s * LEG_X, LEG_Y - 0.005 * H, KNEE_Z), "Hips")
    bone(side + "LowerLeg", (s * LEG_X, LEG_Y - 0.005 * H, KNEE_Z), (s * FOOT_X, foot_y, ANKLE_Z), side + "UpperLeg", True)
    bone(side + "Foot", (s * FOOT_X, foot_y, ANKLE_Z), (s * FOOT_X, toe_base_y, 0.015 * H), side + "LowerLeg", True)
    bone(side + "Toes", (s * FOOT_X, toe_base_y, 0.015 * H), (s * FOOT_X, TOE_Y + 0.01 * H, 0.012 * H), side + "Foot", True)

bpy.ops.object.mode_set(mode="OBJECT")

# --- skin ------------------------------------------------------------------------------------
bpy.ops.object.select_all(action="DESELECT")
mesh.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.object.parent_set(type="ARMATURE_AUTO")
# Bone heat fails on loose parts (glasses, hats, bags): every vertex left without weights goes
# fully to the nearest bone.
bones = [(b.name, b.head_local, b.tail_local) for b in rig.data.bones]


def seg_dist(p, a, b):
    ab = b - a
    t = max(0.0, min(1.0, (p - a).dot(ab) / ab.length_squared))
    return (p - (a + ab * t)).length


fixed = 0
for v in mesh.data.vertices:
    if any(e.weight > 0 for e in v.groups):
        continue
    nearest = min(bones, key=lambda b: seg_dist(v.co, b[1], b[2]))[0]
    mesh.vertex_groups[nearest].add([v.index], 1.0, "REPLACE")
    fixed += 1
print(f"[rig] groups={len(mesh.vertex_groups)} verts given to the nearest bone={fixed}")

# Eyes, glasses, brows: loose head parts move with the head alone (bone heat gives them to the neck).
import rigid_head  # noqa: E402
rigid_head.fix(rig, mesh)

# Feet: turn the Foot/Toes chain to the feet's real direction and re-split their weights.
import align_feet  # noqa: E402
align_feet.align(rig, mesh)

# Fingers: three bones per finger found on the mesh, Hand weights split along them.
import add_fingers  # noqa: E402
add_fingers.add(rig, mesh)

# --- material and texture --------------------------------------------------------------------
mat = mesh.data.materials[0]
mat.name = "M_" + NAME
img = next((n.image for n in mat.node_tree.nodes if n.type == "TEX_IMAGE" and n.image), None)
if img:
    png = os.path.join(OUT_DIR, NAME + "_Albedo.png")
    img.name = NAME + "_Albedo"
    img.filepath_raw = png
    img.file_format = "PNG"
    img.save()
    if img.packed_file:
        img.unpack(method="REMOVE")
    img.filepath = png

bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, NAME + ".blend"), relative_remap=False)

sys.argv = [sys.argv[0], "--", NAME]
exec(compile(open(os.path.join(HERE, "export_character_fbx.py")).read(), "export_character_fbx.py", "exec"))
