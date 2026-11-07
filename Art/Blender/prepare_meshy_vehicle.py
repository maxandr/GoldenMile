"""Prepares a Meshy AI vehicle for GoldenMile: cleans the mesh, splits off the wheels, saves and exports.

    blender -b <Meshy_AI_..._texture.blend> --python Art/Blender/prepare_meshy_vehicle.py -- <Name> [length_m] [front]

Steps:
1. Cleanup (mesh_cleanup.py, always done for downloaded models): merge duplicate vertices, delete degenerate
   faces and loose vertices/edges, fill every hole (open boundary loop) and give the new faces
   the UVs and material of their neighbours, recalculate normals. Prints what it did.
2. Orientation and size: the model is turned so its front faces -Y (like the characters; in
   Unity it then faces +Z). front is the axis the front points along in the Meshy file (+X, -X,
   +Y or -Y; default: guessed, the cabin sits towards the rear). length_m scales it to that
   bumper-to-bumper length ("-" keeps the size). Wheels on Z=0, centred on X/Y.
3. Wheels: the four biggest mesh islands that touch the ground, plus any island inside them
   (hubs), become separate objects Wheel_FL, Wheel_FR, Wheel_RL, Wheel_RR with the origin at
   the wheel centre, so Unity can spin them around their local X axis. The rest is <Name>_Body.
   All five are children of an empty <Name> at the origin.

Writes Art/Blender/<Name>.blend, Assets/Art/Vehicles/<Name>/<Name>_Albedo.png and
Assets/Art/Vehicles/<Name>/<Name>.fbx (through export_vehicle_fbx.py).
"""
import math
import os
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector

args = sys.argv[sys.argv.index("--") + 1:]
NAME = args[0]
LENGTH = float(args[1]) if len(args) > 1 and args[1] != "-" else None
FRONT = args[2] if len(args) > 2 else None

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import mesh_cleanup  # noqa: E402
PROJECT = os.path.normpath(os.path.join(HERE, "..", ".."))
OUT_DIR = os.path.join(PROJECT, "Assets", "Art", "Vehicles", NAME)
os.makedirs(OUT_DIR, exist_ok=True)

if bpy.context.mode != "OBJECT":
    bpy.ops.object.mode_set(mode="OBJECT")

mesh = next(o for o in bpy.data.objects if o.type == "MESH")
for o in list(bpy.data.objects):
    if o is not mesh:
        bpy.data.objects.remove(o)
mesh.name = mesh.data.name = NAME + "_Body"

bpy.ops.object.select_all(action="DESELECT")
mesh.select_set(True)
bpy.context.view_layer.objects.active = mesh
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)


def islands(bm):
    seen, out = set(), []
    for v in bm.verts:
        if v in seen:
            continue
        stack, comp = [v], []
        seen.add(v)
        while stack:
            a = stack.pop()
            comp.append(a)
            for e in a.link_edges:
                b = e.other_vert(a)
                if b not in seen:
                    seen.add(b)
                    stack.append(b)
        out.append(comp)
    return out


def box(vs):
    return (Vector([min(v.co[i] for v in vs) for i in range(3)]),
            Vector([max(v.co[i] for v in vs) for i in range(3)]))


def wheel_islands(bm):
    """The four biggest islands that reach the ground."""
    isl = islands(bm)
    lo, hi = box(bm.verts)
    ground = [c for c in isl if box(c)[0].z < lo.z + 0.02 * (hi.z - lo.z)]
    wheels = sorted(ground, key=len, reverse=True)[:4]
    assert len(wheels) == 4, f"found {len(wheels)} wheel islands, expected 4"
    return isl, wheels, hi.z - lo.z


# --- 1. cleanup (mesh_cleanup.py) ------------------------------------------------------------
mesh_cleanup.clean(mesh)

# --- 2. orientation and size ------------------------------------------------------------------
bm = bmesh.new()
bm.from_mesh(mesh.data)
_, wheels, _ = wheel_islands(bm)
centres = [sum(box(c), Vector()) / 2 for c in wheels]
if FRONT:
    long_axis = "XY".index(FRONT[1].upper())
    front_sign = -1 if FRONT[0] == "-" else 1
else:
    spread = [max(c[i] for c in centres) - min(c[i] for c in centres) for i in range(2)]
    long_axis = 0 if spread[0] > spread[1] else 1
    mn, mx = box(bm.verts)
    roof = [v.co[long_axis] for v in bm.verts if v.co.z > mn.z + 0.7 * (mx.z - mn.z)]
    front_sign = -1 if sum(roof) / len(roof) > (mn[long_axis] + mx[long_axis]) / 2 else 1
bm.free()
print(f"[vehicle] front towards {'-' if front_sign < 0 else '+'}{'XY'[long_axis]}")

front_dir = Vector((0, 0, 0))
front_dir[long_axis] = front_sign
mesh.data.transform(Matrix.Rotation(math.atan2(-1, 0) - math.atan2(front_dir.y, front_dir.x), 4, "Z"))

vs = [v.co for v in mesh.data.vertices]
mn = Vector([min(v[i] for v in vs) for i in range(3)])
mx = Vector([max(v[i] for v in vs) for i in range(3)])
scale = LENGTH / (mx.y - mn.y) if LENGTH else 1.0
centre = Vector(((mn.x + mx.x) / 2, (mn.y + mx.y) / 2, mn.z))
mesh.data.transform(Matrix.Diagonal((scale, scale, scale, 1)) @ Matrix.Translation(-centre))
mesh.data.update()
size = (mx - mn) * scale
print(f"[vehicle] scale x{scale:.3f}: {size.x:.2f} wide, {size.y:.2f} long, {size.z:.2f} high (m)")

# --- 3. wheels --------------------------------------------------------------------------------
bm = bmesh.new()
bm.from_mesh(mesh.data)
isl, wheels, height = wheel_islands(bm)
groups = []
pad = 0.01 * height
for comp in wheels:
    a, b = box(comp)
    members = {v.index for v in comp}
    for c in isl:  # hubs, bolts...: islands entirely inside the wheel's box
        ca, cb = box(c)
        if c is not comp and all(a[i] - pad <= ca[i] and cb[i] <= b[i] + pad for i in range(3)):
            members.update(v.index for v in c)
    groups.append((members, (a + b) / 2))
bm.free()

# Tag the wheel vertices first: separating one wheel renumbers the vertices that stay behind.
tag = mesh.data.attributes.new("wheel", "INT", "POINT")
for i, (members, _) in enumerate(groups):
    for vi in members:
        tag.data[vi].value = i + 1

wheel_objects = []
for i, (_, c) in enumerate(groups):
    end = "F" if c.y < 0 else "R"   # the front faces -Y...
    side = "L" if c.x > 0 else "R"  # ...so the driver's left hand points to +X
    bpy.ops.object.select_all(action="DESELECT")
    mesh.select_set(True)
    bpy.context.view_layer.objects.active = mesh
    for p in mesh.data.polygons:
        p.select = False
    for e in mesh.data.edges:
        e.select = False
    values = mesh.data.attributes["wheel"].data
    for v in mesh.data.vertices:
        v.select = values[v.index].value == i + 1
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_mode(type="VERT")
    bpy.ops.mesh.separate(type="SELECTED")
    bpy.ops.object.mode_set(mode="OBJECT")
    w = next(o for o in bpy.context.selected_objects if o is not mesh)
    w.name = w.data.name = f"Wheel_{end}{side}"
    ws = [v.co for v in w.data.vertices]
    axle = Vector([(min(v[i] for v in ws) + max(v[i] for v in ws)) / 2 for i in range(3)])
    w.data.transform(Matrix.Translation(-axle))
    w.location = axle
    wheel_objects.append(w)
    print(f"[vehicle] {w.name}: {len(w.data.vertices)} verts, axle at {tuple(round(x, 3) for x in axle)}, "
          f"radius {max(v.co.z for v in w.data.vertices):.3f} m")

for o in [mesh] + wheel_objects:
    o.data.attributes.remove(o.data.attributes["wheel"])

root = bpy.data.objects.new(NAME, None)
bpy.context.scene.collection.objects.link(root)
for o in [mesh] + wheel_objects:
    o.parent = root

# --- material and texture ---------------------------------------------------------------------
mat = mesh.data.materials[0]
mat.name = "M_" + NAME
img = next((n.image for n in mat.node_tree.nodes if n.type == "TEX_IMAGE" and n.image), None)
if img is not None:
    png = os.path.join(OUT_DIR, NAME + "_Albedo.png")
    img.name = NAME + "_Albedo"
    img.filepath_raw = png
    img.file_format = "PNG"
    img.save()
    print("[vehicle] albedo", png)

bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, NAME + ".blend"), relative_remap=False)
print("[vehicle] saved", os.path.join(HERE, NAME + ".blend"))

exec(compile(open(os.path.join(HERE, "export_vehicle_fbx.py")).read(), "export_vehicle_fbx.py", "exec"))
