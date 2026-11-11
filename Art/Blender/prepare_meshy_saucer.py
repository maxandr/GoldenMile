"""Prepares the Meshy AI flying saucer for GoldenMile: cleans the mesh, centres and sizes it, exports.

    blender -b <Meshy_AI_..._texture.blend> --python Art/Blender/prepare_meshy_saucer.py -- [Name] [diameter_m]

Steps:
1. Cleanup (mesh_cleanup.py, always done for downloaded models): merge duplicate vertices, delete
   degenerate faces and loose vertices/edges, fill every hole, recalculate normals.
2. Axis: the axis of revolution (the centre of the rim) goes to X = Y = 0, the lowest point to Z = 0.
3. Dents. Meshy's holes sit in folds and chips of the surface, textured with the dark smear that
   was baked inside the fold. The saucer is a body of revolution, so every vertex has a place on
   its profile (radius, height), and the same profile is there in every other sector. The
   vertices round each patched hole (and any vertex further than DENT off the profile) are moved
   to where the other sectors have the profile nearest to them and relaxed once; the faces at the
   hole are repainted with one texel of the clean hull next to it. Panel lines and lamps are
   shallower than DENT and stay. The file's custom normals are dropped (the vertices have moved)
   and edges sharper than SHARP degrees are marked hard instead.
4. Size: the diameter is scaled to diameter_m (default 7).
5. Emission map: the green lamps round the rim, the ring underneath and the dome glow. They are
   the only saturated green / teal pixels of the albedo, so the map is cut from it by colour.

Writes Art/Blender/<Name>.blend and Assets/Art/Ufo/<Name>.fbx, <Name>_Albedo.png and
<Name>_Emission.png (UfoPrefabBuilder makes the material). In Unity the saucer's origin is the
middle of its underside (where the beam comes out), +Y up.
"""
import math
import os
import statistics
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector, kdtree

args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
NAME = args[0] if args else "Saucer"
DIAMETER = float(args[1]) if len(args) > 1 else 7.0
DENT = 0.03       # share of the radius a vertex may be off the profile before it is pulled back
SHARP = 42        # edges bent more than this (degrees) stay hard, the rest shade smooth
SECTOR = math.radians(10)   # "other sectors" are at least this far round the axis
REACH = 0.06      # ...and their profile is looked for within this share of the radius

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import fbx_bake_fix  # noqa: E402,F401
import mesh_cleanup  # noqa: E402
PROJECT = os.path.normpath(os.path.join(HERE, "..", ".."))
OUT_DIR = os.path.join(PROJECT, "Assets", "Art", "Ufo")
os.makedirs(OUT_DIR, exist_ok=True)

if bpy.context.mode != "OBJECT":
    bpy.ops.object.mode_set(mode="OBJECT")
mesh = next(o for o in bpy.data.objects if o.type == "MESH")
for o in list(bpy.data.objects):
    if o is not mesh:
        bpy.data.objects.remove(o)
mesh.name = mesh.data.name = NAME
bpy.ops.object.select_all(action="DESELECT")
mesh.select_set(True)
bpy.context.view_layer.objects.active = mesh
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

mat = mesh.data.materials[0]
mat.name = "M_" + NAME
img = next(n.image for n in mat.node_tree.nodes if n.type == "TEX_IMAGE" and n.image)
tex_w, tex_h = img.size
px = np.empty(tex_w * tex_h * 4, dtype=np.float32)
img.pixels.foreach_get(px)
px = px.reshape(tex_h, tex_w, 4)

# --- 1. cleanup -------------------------------------------------------------------------------
holes = mesh_cleanup.clean(mesh)["patches"]

# --- 2. axis ------------------------------------------------------------------------------------
vs = [v.co.copy() for v in mesh.data.vertices]
zmin = min(v.z for v in vs)
rmax = max(math.hypot(v.x, v.y) for v in vs)
rim = [v for v in vs if math.hypot(v.x, v.y) > 0.9 * rmax]
cx = (min(v.x for v in rim) + max(v.x for v in rim)) / 2
cy = (min(v.y for v in rim) + max(v.y for v in rim)) / 2
mesh.data.transform(Matrix.Translation((-cx, -cy, -zmin)))
holes = [h - Vector((cx, cy, zmin)) for h in holes]
print(f"[saucer] axis was off by ({cx:.3f}, {cy:.3f}); {len(holes)} holes patched")

# --- 3. dents: back onto the profile ------------------------------------------------------------
bm = bmesh.new()
bm.from_mesh(mesh.data)
bm.verts.ensure_lookup_table()
radius = max(math.hypot(v.co.x, v.co.y) for v in bm.verts)


def polar(v):
    return math.hypot(v.co.x, v.co.y), v.co.z, math.atan2(v.co.y, v.co.x)


# Every vertex as a point of the profile's plane (radius, height).
tree = kdtree.KDTree(len(bm.verts))
angles = []
for v in bm.verts:
    r, z, a = polar(v)
    tree.insert((r, z, 0.0), v.index)
    angles.append(a)
tree.balance()


def on_profile(v):
    """Where the hull's other sectors have the profile nearest to v: (radius, height), or None."""
    r, z, a = polar(v)
    if r < 0.02 * radius:
        return None
    near = []
    for co, index, distance in tree.find_n((r, z, 0.0), 80):
        turn = abs((angles[index] - a + math.pi) % (2 * math.pi) - math.pi)
        if turn > SECTOR and distance < REACH * radius:
            near.append(co)
            if len(near) == 9:
                break
    if len(near) < 5:
        return None
    return statistics.median(c[0] for c in near), statistics.median(c[1] for c in near)


def off_profile(v):
    p = on_profile(v)
    return 0.0 if p is None else math.hypot(p[0] - math.hypot(v.co.x, v.co.y), p[1] - v.co.z)


def grow(seed, steps):
    out, edge = set(seed), set(seed)
    for _ in range(steps):
        edge = {e.other_vert(v) for v in edge for e in v.link_edges} - out
        out |= edge
    return out


fix = set()
for h in holes:
    fix |= grow({min(bm.verts, key=lambda v: (v.co - h).length_squared)}, 2)
around_holes = len(fix)
dents = {v for v in bm.verts if off_profile(v) > DENT * radius}
fix |= grow(dents, 1)
targets = {v: on_profile(v) for v in fix}
moved = 0
for v, p in targets.items():
    if p is None:
        continue
    r = math.hypot(v.co.x, v.co.y)
    v.co.x *= p[0] / r
    v.co.y *= p[0] / r
    v.co.z = p[1]
    moved += 1
for _ in range(1):
    bmesh.ops.smooth_vert(bm, verts=list(fix), factor=0.5, use_axis_x=True, use_axis_y=True, use_axis_z=True)
print(f"[saucer] dents: {around_holes} vertices round the patched holes, {len(dents)} more off the profile; "
      f"{moved} moved onto it")
# The faces at a repaired spot are the folded ones, textured with whatever was baked inside the
# fold (dark smears). They all get one UV: the texel of median brightness among the clean faces
# two rings out, i.e. the hull's own colour there.
uv = bm.loops.layers.uv.active


def texel(u):
    return px[min(tex_h - 1, int(u[1] % 1.0 * tex_h)), min(tex_w - 1, int(u[0] % 1.0 * tex_w)), :3]


repainted = 0
for h_ in holes:
    centre = min(bm.verts, key=lambda v: (v.co - h_).length_squared)
    core = grow({centre}, 1)
    smeared = {f for v in core for f in v.link_faces}
    clean = [l[uv].uv.copy() for v in grow(core, 2) - grow(core, 1) for l in v.link_loops if l.face not in smeared]
    if not clean:
        continue
    clean.sort(key=lambda u: float(texel(u).sum()))
    flat = clean[len(clean) // 2]
    for f in smeared:
        for l in f.loops:
            l[uv].uv = flat
    repainted += len(smeared)
print(f"[saucer] {repainted} faces at the repaired spots repainted with the hull's colour")
mesh["patches"] = [c for h_ in holes for c in h_]
bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
bm.to_mesh(mesh.data)
bm.free()

# --- 4. size ------------------------------------------------------------------------------------
vs = [v.co for v in mesh.data.vertices]
scale = DIAMETER / (2 * max(math.hypot(v.x, v.y) for v in vs))
zmin = min(v.z for v in vs)
mesh.data.transform(Matrix.Diagonal((scale, scale, scale, 1)) @ Matrix.Translation((0, 0, -zmin)))
if "custom_normal" in mesh.data.attributes:   # the vertices have moved
    mesh.data.attributes.remove(mesh.data.attributes["custom_normal"])
for p in mesh.data.polygons:
    p.use_smooth = True
mesh.data.set_sharp_from_angle(angle=math.radians(SHARP))
mesh.data.update()
print(f"[saucer] scale x{scale:.3f}: {DIAMETER:.2f} m across, {max(v.co.z for v in mesh.data.vertices):.2f} m high")

# --- 5. textures --------------------------------------------------------------------------------
rgb = px[..., :3]
mx, mn = rgb.max(axis=2), rgb.min(axis=2)
sat = (mx - mn) / np.maximum(mx, 1e-5)
lead = np.maximum(rgb[..., 1], rgb[..., 2]) - rgb[..., 0]   # green or blue ahead of red
glow = np.clip(lead * 5.0, 0, 1) * np.clip((sat - 0.25) * 5, 0, 1) * np.clip((mx - 0.2) * 4, 0, 1)
em = np.zeros_like(px)
em[..., :3] = rgb * glow[..., None]
em[..., 3] = 1
img.name = NAME + "_Albedo"
img.filepath_raw = os.path.join(OUT_DIR, NAME + "_Albedo.png")
img.file_format = "PNG"
img.save()
eimg = bpy.data.images.new(NAME + "_Emission", tex_w, tex_h, alpha=False)
eimg.pixels.foreach_set(em.ravel())
eimg.filepath_raw = os.path.join(OUT_DIR, NAME + "_Emission.png")
eimg.file_format = "PNG"
eimg.save()
print(f"[saucer] albedo and emission written ({glow.mean() * 100:.1f}% of the texture glows)")

# --- save and export ----------------------------------------------------------------------------
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, NAME + ".blend"), relative_remap=False)
bpy.ops.object.select_all(action="DESELECT")
mesh.select_set(True)
bpy.context.view_layer.objects.active = mesh
out = os.path.join(OUT_DIR, NAME + ".fbx")
bpy.ops.export_scene.fbx(
    filepath=out,
    use_selection=True,
    object_types={"MESH"},
    apply_scale_options="FBX_SCALE_UNITS",
    axis_forward="-Z",
    axis_up="Y",
    bake_space_transform=True,
    mesh_smooth_type="FACE",
    path_mode="STRIP",
)
print("[saucer] exported", out)
