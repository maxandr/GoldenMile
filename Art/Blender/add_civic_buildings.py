"""Models the civic buildings (Hospital, Prison) into GoldenMileTown.blend (safe to rerun).

    blender -b Art/Blender/GoldenMileTown.blend --python Art/Blender/add_civic_buildings.py

Both are town modules like the houses (TownKitBuilder cuts them out of Town.fbx), but three plots
wide (TownPlanSettings.CivicLots x 12 m): the module is 35.5 m wide and at most 22 m deep, so it
fits a row backing onto another row. They are built procedurally, laid out like the north houses
of the original street (front on the building line y = 6.45, facing -Y), beside the street at
x = 80 (Hospital) and x = 125 (Prison), under the folder empty `Civic`, in the GoldenMile look of
restyle_buildings.py (toon.py primitives: soft bevels, chunky frames, sills and cornices):
- `Hospital`: three-storey white block with a taller middle, a glowing red cross, a canopy on
  round columns over glass doors with a HOSPITAL sign, an EMERGENCY entrance on the left wing,
  roof units;
- `Prison`: a 5 m wall of concrete panels and piers with razor wire round a yard and a grey cell
  block with barred windows, two guard towers at the front corners with searchlights, a barred
  gate and a COUNTY JAIL sign over it, and a clerk booth against the inside of the front wall right
  of the gate with a barred BAIL window through the wall (the bail desk), plus markers for the
  window, the clerk's stool and four cells in the yard.
Each building is one mesh (its lights are LIGHT_* empties under it, its markers plain empties:
`Hospital_Entrance`, `Prison_Gate`, on the sidewalk in front of the door; `Prison_Window`,
`Prison_Clerk`, `Prison_Cell_0..3`) plus a plain-box
`<name>_Collider` child that TownKitBuilder uses as its collider. Adds their materials and lights
to Assets/Art/Town/Town_palette.json and saves the .blend.
Then export with export_town_fbx.py and run GoldenMile > Build Town Scene.
"""
import json
import math
import os
import sys

import bpy
from mathutils import Matrix, Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bmesh  # noqa: E402
import mesh_cleanup  # noqa: E402
import restyle_buildings as rb  # noqa: E402
import toon  # noqa: E402

BUILDING_LINE = 6.45
# Prison bail window (module space, front wall y 0..0.6, yard behind it at +Y).
WIN_X0, WIN_X1 = 6.0, 11.0       # wall stretch carrying the booth, between two piers
WIN_CX = 8.5                     # window / booth / stool centre
WIN_HALF = 0.65                  # half width of the opening
SILL_Z, TOP_Z = 1.0, 2.0         # opening bottom and top
STOOL_Y, SEAT_Z = 1.15, 0.8      # the clerk's seat surface: seated Grandma head top is 1.05 m above it, shoulders 0.5 m
CELL_X, CELL_Y = (-11.0, -5.5, 0.0, 12.5), 4.0
WIDTH = 35.5
HALF = WIDTH / 2
PALETTE = os.path.join(os.path.dirname(bpy.data.filepath), "..", "..", "Assets", "Art", "Town", "Town_palette.json")

# name: (sRGB colour, smoothness, emission strength). Emission colour = the colour.
NEW_MATERIALS = {
    "M_PlasterWhite": ((0.92, 0.88, 0.8), 0.2, 0.0),
    "M_PlasterBlue": ((0.3, 0.5, 0.72), 0.3, 0.0),
    "M_CrossRed": ((0.95, 0.08, 0.1), 0.6, 4.0),
    "M_WindowCold": ((0.78, 0.9, 1.0), 0.8, 2.0),
    "M_Concrete": ((0.6, 0.58, 0.55), 0.1, 0.0),
    "M_ConcreteDark": ((0.36, 0.37, 0.4), 0.1, 0.0),
    "M_RoofSlate": ((0.22, 0.23, 0.3), 0.3, 0.0),
    "M_PrisonStripe": ((0.92, 0.5, 0.12), 0.3, 0.0),
}
# name: (sRGB colour, range, intensity), in the palette's units.
NEW_LIGHTS = {
    "LIGHT_Hospital_canopy": ((0.86, 0.94, 1.0), 9, 2.5),
    "LIGHT_Hospital_cross": ((1.0, 0.2, 0.2), 8, 2.0),
    "LIGHT_Hospital_emergency": ((1.0, 0.35, 0.3), 6, 1.6),
    "LIGHT_Prison_gate": ((1.0, 0.85, 0.62), 8, 2.2),
    "LIGHT_Prison_towerW": ((0.85, 0.92, 1.0), 14, 3.0),
    "LIGHT_Prison_towerE": ((0.85, 0.92, 1.0), 14, 3.0),
    "LIGHT_Prison_yard": ((0.85, 0.92, 1.0), 12, 2.0),
    "LIGHT_Prison_booth": ((1.0, 0.92, 0.78), 7, 1.4),
}


def srgb_to_linear(c):
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4


def material(name):
    m = bpy.data.materials.get(name)
    if m is not None and name not in NEW_MATERIALS:
        return m
    if m is None:
        m = bpy.data.materials.new(name)
    m.use_nodes = True
    col, smooth, emit = NEW_MATERIALS[name]
    bsdf = next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    lin = [srgb_to_linear(c) for c in col] + [1.0]
    bsdf.inputs["Base Color"].default_value = lin
    bsdf.inputs["Roughness"].default_value = 1.0 - smooth
    if "Emission Color" in bsdf.inputs:
        bsdf.inputs["Emission Color"].default_value = lin
    bsdf.inputs["Emission Strength"].default_value = emit
    m.diffuse_color = lin
    return m


class Builder:
    """Soft-bevelled solids into one toon.Part; `solid` boxes also go into the collider."""

    def __init__(self):
        self.p = toon.Part()
        self.col = []

    def face(self, pts, mat):
        bm = self.p.bm
        f = bm.faces.new([bm.verts.new(p) for p in pts])
        f.material_index = self.p._mi(mat)
        f.smooth = False
        return f

    def box(self, x0, x1, y0, y1, z0, z1, mat, bevel=0.05, segs=1, solid=False):
        x0, x1 = sorted((x0, x1))
        y0, y1 = sorted((y0, y1))
        z0, z1 = sorted((z0, z1))
        self.p.rbox((x0, y0, z0), (x1, y1, z1), mat, bevel=bevel, segs=segs)
        if solid:
            self.col.append((x0, x1, y0, y1, z0, z1))

    def roof(self, cx, cy, half, z0, apex, mat):
        """A four-sided roof with a fat rounded eave (lathe with 4 segments)."""
        self.p.lathe(toon.smooth_profile([(0, z0 - 0.12), (half * 1.41, z0 - 0.12), (half * 1.47, z0),
                                          (half * 1.38, z0 + 0.12), (0.25, apex - 0.1), (0, apex)], steps=1),
                     mat, seg=4, matrix=Matrix.Translation((cx, cy, 0)) @ Matrix.Rotation(math.pi / 4, 4, "Z"),
                     smooth=False)

    def ring(self, centre, axis, major, minor, mat, seg=8, sides=3):
        """A coil of razor wire: a torus round `axis`."""
        axis = axis.normalized()
        u = axis.cross(Vector((0, 0, 1)))
        if u.length < 1e-3:
            u = axis.cross(Vector((1, 0, 0)))
        u.normalize()
        v = axis.cross(u)
        grid = []
        for i in range(seg):
            a = 2 * math.pi * i / seg
            radial = u * math.cos(a) + v * math.sin(a)
            row = []
            for j in range(sides):
                b = 2 * math.pi * j / sides
                row.append(centre + radial * (major + minor * math.cos(b)) + axis * (minor * math.sin(b)))
            grid.append(row)
        for i in range(seg):
            for j in range(sides):
                i2, j2 = (i + 1) % seg, (j + 1) % sides
                self.face([grid[i][j], grid[i2][j], grid[i2][j2], grid[i][j2]], mat)

    def text(self, body, size, x, y, z, mat, depth=0.06):
        """Solid letters on a front face (y), reading left to right from the street, centred on x."""
        cu = bpy.data.curves.new("tmp_text", "FONT")
        cu.body = body
        cu.size = size
        cu.extrude = depth / 2
        cu.bevel_depth = depth * 0.3
        cu.align_x = "CENTER"
        cu.align_y = "BOTTOM"
        ob = bpy.data.objects.new("tmp_text", cu)
        bpy.context.scene.collection.objects.link(ob)
        dg = bpy.context.evaluated_depsgraph_get()
        me = ob.evaluated_get(dg).to_mesh()
        # Text lies in XY facing +Z; turn it to face -Y and move it onto the face.
        m = Matrix.Translation((x, y - depth / 2, z)) @ Matrix.Rotation(math.radians(90), 4, "X")
        tmp = bmesh.new()
        tmp.from_mesh(me)
        bmesh.ops.transform(tmp, matrix=m, verts=tmp.verts)
        for f in tmp.faces:
            self.face([v.co.copy() for v in f.verts], mat)
        tmp.free()
        ob.evaluated_get(dg).to_mesh_clear()
        bpy.data.objects.remove(ob)
        bpy.data.curves.remove(cu)

    def to_object(self, name, parent, offset):
        old = bpy.data.objects.get(name)
        if old is not None:
            for c in list(old.children_recursive):
                bpy.data.objects.remove(c)
            bpy.data.objects.remove(old)
        self.p.transform(Matrix.Translation(offset))
        for n in self.p.mats:
            material(n)
        me = self.p.mesh(name, sharp_angle=35)
        ob = bpy.data.objects.new(name, me)
        parent.users_collection[0].objects.link(ob)
        ob.parent = parent
        rb.collider(ob, self.col, Matrix.Translation(offset))
        print(f"[civic] {name}: {len(me.polygons)} faces")
        return ob


def empty(name, parent, local, offset):
    o = bpy.data.objects.get(name)
    if o is not None:
        bpy.data.objects.remove(o)
    o = bpy.data.objects.new(name, None)
    o.empty_display_size = 0.3
    parent.users_collection[0].objects.link(o)
    o.parent = parent
    o.matrix_parent_inverse = parent.matrix_world.inverted()
    o.location = Vector(local) + offset
    return o


def window_row(b, s, x0, x1, z, h, w, y=0.0, every=3.0, skip=None):
    """A row of framed windows (restyle_buildings.window) on the front face y."""
    n = int((x1 - x0) // every)
    start = (x0 + x1) / 2 - (n - 1) * every / 2
    for i in range(n):
        cx = start + i * every
        if skip and skip(cx):
            continue
        rb.window(b.p, s, cx, z, w=w, h=h, m=Matrix.Translation((0, y, 0)))


def cornice(b, x0, x1, y, z, mat, depth=0.35):
    """Brackets under a fat crown, on the front face y at height z (crown top)."""
    n = max(4, round((x1 - x0) / 0.7))
    for i in range(n + 1):
        x = x0 + 0.15 + (x1 - x0 - 0.3) * i / n
        rb.prism(b.p, x - 0.09, x + 0.09, [(y - 0.08, z - 0.2), (y - 0.08, z - 0.5), (y - 0.18, z - 0.38),
                                           (y - depth + 0.05, z - 0.2)], mat)


def hospital(folder, cx):
    b = Builder()
    s = rb.Style("Hospital", "M_PlasterWhite")
    s.frame, s.glass, s.curtain, s.keystone = "M_PlasterBlue", "M_WindowCold", "M_AwningWhite", False
    s.lit = 0.7
    D = 20.0  # depth
    # Wings (12 m, three floors) and the taller middle block.
    b.box(-HALF, HALF, 0, D, 0, 12, "M_PlasterWhite", bevel=0.1, solid=True)
    b.box(-6, 6, -0.4, D - 4, 0, 15.5, "M_PlasterWhite", bevel=0.1, solid=True)
    rb.plinth_blocks(b.p, s, -HALF, -6.0, [-15.2], 3.0)
    rb.plinth_blocks(b.p, s, 6.0, HALF, [], 0)
    b.box(-HALF - 0.05, HALF + 0.05, -0.06, D + 0.05, 0, 0.12, "M_Stone", bevel=0.03)
    # Pilasters at the wing corners and where the wings meet the middle.
    for x in (-HALF + 0.35, -6.35, 6.35, HALF - 0.35):
        b.box(x - 0.4, x + 0.4, -0.18, 0.2, 0.6, 11.6, "M_PlasterWhite", bevel=0.08)
        b.box(x - 0.5, x + 0.5, -0.26, 0.2, 0.0, 0.7, "M_Stone", bevel=0.06)
    # Blue bands under each upper floor, a cornice on brackets and the parapets.
    for z in (3.9, 7.9):
        for x0, x1 in ((-HALF - 0.05, -6), (6, HALF + 0.05)):
            b.box(x0, x1, -0.24, D + 0.05, z, z + 0.35, "M_PlasterBlue", bevel=0.08, segs=2)
    for x0, x1 in ((-HALF, -6.3), (6.3, HALF)):
        cornice(b, x0, x1, 0.0, 11.75, "M_PlasterBlue")
    b.box(-HALF - 0.15, HALF + 0.15, -0.4, D + 0.15, 11.6, 11.95, "M_PlasterBlue", bevel=0.1, segs=2)
    b.box(-HALF, HALF, -0.05, D, 11.95, 12.6, "M_PlasterWhite", bevel=0.08)
    b.box(-HALF - 0.08, HALF + 0.08, -0.13, D + 0.08, 12.6, 12.75, "M_PlasterBlue", bevel=0.05)
    cornice(b, -6.0, 6.0, -0.4, 15.25, "M_PlasterBlue")
    b.box(-6.15, 6.15, -0.8, D - 3.85, 15.1, 15.45, "M_PlasterBlue", bevel=0.1, segs=2)
    b.box(-6.0, 6.0, -0.45, D - 4.0, 15.45, 16.0, "M_PlasterWhite", bevel=0.08)
    b.box(-6.08, 6.08, -0.53, D - 3.92, 16.0, 16.15, "M_PlasterBlue", bevel=0.05)
    # Front windows: three floors on the wings, two upper ones on the middle.
    for z in (1.4, 5.0, 9.0):
        window_row(b, s, -HALF + 0.8, -6.3, z, 1.8, 1.6, skip=(lambda x: x < -13.0) if z < 2 else None)
        window_row(b, s, 6.3, HALF - 0.8, z, 1.8, 1.6)
    for z in (5.0, 9.0):
        window_row(b, s, -5.5, 5.5, z, 1.8, 1.4, y=-0.4, every=2.6)
    # Side windows (the ends of the wings, seen from the street at an angle).
    for z in (1.4, 5.0, 9.0):
        for i in range(5):
            y = 2.5 + i * 3.6
            rb.window(b.p, s, y, z, w=1.6, h=1.8, m=rb.T(HALF, 0, 0) @ rb.rz(90), simple=True)
            rb.window(b.p, s, -y, z, w=1.6, h=1.8, m=rb.T(-HALF, 0, 0) @ rb.rz(-90), simple=True)
    # Red cross on the middle block, on a round white disc.
    cz, cyf = 13.3, -0.45
    b.p.lathe([(0, 0), (1.85, 0), (1.95, 0.08), (1.85, 0.16), (0, 0.16)], "M_PlasterWhite", seg=24,
              matrix=rb.T(0, cyf + 0.02, cz) @ Matrix.Rotation(math.pi / 2, 4, "X"))
    b.box(-0.45, 0.45, cyf - 0.36, cyf - 0.1, cz - 1.4, cz + 1.4, "M_CrossRed", bevel=0.1, segs=2)
    b.box(-1.4, 1.4, cyf - 0.36, cyf - 0.1, cz - 0.45, cz + 0.45, "M_CrossRed", bevel=0.1, segs=2)
    # Main entrance: glass doors, a canopy on two round columns, the sign on its front.
    b.box(-2.6, 2.6, -0.47, -0.38, 0.7, 3.5, "M_WindowCold", bevel=0)
    for x in (-2.65, -0.05, 2.55):
        b.box(x, x + 0.1, -0.56, -0.38, 0.7, 3.5, "M_Metal", bevel=0.02)
    b.box(-2.8, 2.8, -0.58, -0.38, 3.45, 3.7, "M_Metal", bevel=0.03)
    for x in (-1.35, 1.35):
        b.box(x - 0.04, x + 0.04, -0.58, -0.38, 0.7, 3.45, "M_Metal", bevel=0.01)
    b.box(-4.6, 4.6, -2.1, -0.4, 3.85, 4.3, "M_PlasterBlue", bevel=0.15, segs=2)
    b.box(-4.4, 4.4, -1.95, -0.4, 3.75, 3.86, "M_PlasterWhite", bevel=0.03)
    for sx in (-4.0, 4.0):
        b.p.lathe(toon.smooth_profile([(0, 0.0), (0.32, 0.0), (0.32, 0.18), (0.2, 0.26), (0.18, 3.5),
                                       (0.26, 3.6), (0.3, 3.75), (0, 3.75)], steps=1), "M_PlasterWhite", seg=12,
                  matrix=rb.T(sx, -1.72, 0))
        b.col.append((sx - 0.3, sx + 0.3, -2.02, -1.42, 0.0, 3.8))
    b.text("HOSPITAL", 0.46, 0, -2.12, 3.92, "M_NeonWhite")
    b.box(-1.8, 1.8, -0.75, -0.4, 0.0, 0.7, "M_Stone", bevel=0.05, solid=True)  # steps up to the plinth
    b.box(-2.1, 2.1, -1.1, -0.4, 0.0, 0.45, "M_Stone", bevel=0.05, solid=True)
    b.box(-2.4, 2.4, -1.45, -0.4, 0.0, 0.25, "M_Stone", bevel=0.05, solid=True)
    # Emergency entrance on the left wing: wide door, red sign on a hood above.
    b.box(-16.6, -13.8, -0.1, 0.02, 0.0, 3.2, "M_MetalLight", bevel=0.03)
    b.box(-15.24, -15.16, -0.14, -0.08, 0.1, 3.1, "M_Metal", bevel=0)
    for x in (-16.2, -14.2):
        b.box(x - 0.35, x + 0.35, -0.16, -0.09, 1.7, 2.6, "M_WindowCold", bevel=0.02)
    b.box(-17.5, -12.9, -1.2, 0.0, 3.25, 3.95, "M_PlasterBlue", bevel=0.12, segs=2)
    b.text("EMERGENCY", 0.38, -15.2, -1.22, 3.38, "M_CrossRed")
    # Roof: air-conditioning units, vents and a helipad-like H on the middle.
    for (x, y) in ((-12, 6), (-12, 12), (11, 8), (13, 14), (-9, 15), (15, 4)):
        rb.roof_unit(b.p, x, y, 12.6)
    b.box(-3.5, 3.5, 3, 11, 16.0, 16.06, "M_ConcreteDark", bevel=0)
    b.box(-1.6, -1.1, 5.0, 9.0, 16.05, 16.09, "M_AwningWhite", bevel=0)
    b.box(1.1, 1.6, 5.0, 9.0, 16.05, 16.09, "M_AwningWhite", bevel=0)
    b.box(-1.1, 1.1, 6.75, 7.25, 16.05, 16.09, "M_AwningWhite", bevel=0)
    off = Vector((cx, BUILDING_LINE, 0))
    ob = b.to_object("Hospital", folder, off)
    empty("LIGHT_Hospital_canopy", ob, (0, -1.4, 3.6), off)
    empty("LIGHT_Hospital_cross", ob, (0, -1.6, 13.3), off)
    empty("LIGHT_Hospital_emergency", ob, (-15.2, -1.0, 3.0), off)
    empty("Hospital_Entrance", ob, (0, -1.6, 0.15), off)
    return ob


def wall_run(b, a, c, H, t, outward):
    """A prison wall from a to c (on the ground), thickness t towards `outward`'s opposite:
    concrete panels between piers, a dark base and an orange stripe on the outer face."""
    a, c = Vector(a), Vector(c)
    d = c - a
    L = d.length
    u = d / L
    n = max(1, round(L / 3.2))
    for i in range(n + 1):
        p = a + u * (L * i / n)
        lo = p - Vector((0.35, 0.35, 0)) - Vector(outward) * 0.12
        hi = p + Vector((0.35, 0.35, 0)) - Vector(outward) * 0.12
        b.box(lo.x, hi.x, lo.y, hi.y, 0.0, H + 0.25, "M_ConcreteDark", bevel=0.08)
        b.box(lo.x - 0.06, hi.x + 0.06, lo.y - 0.06, hi.y + 0.06, H + 0.25, H + 0.4, "M_Concrete", bevel=0.05)
    across = Vector((-u.y, u.x, 0))
    for i in range(n):
        p0 = a + u * (L * i / n + 0.38)
        p1 = a + u * (L * (i + 1) / n - 0.38)
        q0 = p0 - across * (t / 2)
        q1 = p1 + across * (t / 2)
        b.box(q0.x, q1.x, q0.y, q1.y, 0.0, H, "M_Concrete", bevel=0.06)
        o = Vector(outward) * (t / 2 + 0.04)
        r0, r1 = (p0 + o), (p1 + o)
        lo = Vector((min(r0.x, r1.x), min(r0.y, r1.y), 0))
        hi = Vector((max(r0.x, r1.x), max(r0.y, r1.y), 0))
        b.box(lo.x - 0.05, hi.x + 0.05, lo.y - 0.05, hi.y + 0.05, 0.0, 0.8, "M_ConcreteDark", bevel=0.04)
        b.box(lo.x - 0.04, hi.x + 0.04, lo.y - 0.04, hi.y + 0.04, H - 0.9, H - 0.6, "M_PrisonStripe", bevel=0.03)
    q0 = a - across * (t / 2)
    q1 = c + across * (t / 2)
    b.col.append((min(q0.x, q1.x), max(q0.x, q1.x), min(q0.y, q1.y), max(q0.y, q1.y), 0.0, H + 0.4))


def bail_booth(b, H, t):
    """The front wall right of the gate with a bail window, and the closed clerk booth behind it:
    a see-through barred opening, orange frame, hood and BAIL $100 sign on the street side, a desk and
    a stool inside. The collider closes the opening and fills the booth (nobody gets in)."""
    cx, w = WIN_CX, WIN_HALF
    x0, x1 = WIN_X0 + 0.3, WIN_X1 - 0.3
    # Wall panels round the opening.
    b.box(x0, x1, 0, t, 0, SILL_Z, "M_Concrete", bevel=0.04)
    b.box(x0, x1, 0, t, TOP_Z, H, "M_Concrete", bevel=0.04)
    b.box(x0, cx - w, 0, t, SILL_Z, TOP_Z, "M_Concrete", bevel=0.04)
    b.box(cx + w, x1, 0, t, SILL_Z, TOP_Z, "M_Concrete", bevel=0.04)
    b.box(x0, x1, -0.09, 0.04, 0.0, 0.8, "M_ConcreteDark", bevel=0.04)
    b.box(x0, x1, -0.04, 0.04, H - 0.9, H - 0.6, "M_PrisonStripe", bevel=0.03)
    b.col.append((WIN_X0, WIN_X1, 0.0, t, 0.0, H + 0.4))  # also shuts the opening
    # Chunky frame, counter shelf and hood.
    for xa, xb in ((cx - w - 0.2, cx - w), (cx + w, cx + w + 0.2)):
        b.box(xa, xb, -0.16, 0.04, SILL_Z - 0.04, TOP_Z + 0.2, "M_PrisonStripe", bevel=0.05, segs=2)
    b.box(cx - w - 0.2, cx + w + 0.2, -0.16, 0.04, TOP_Z, TOP_Z + 0.2, "M_PrisonStripe", bevel=0.05, segs=2)
    b.box(cx - w - 0.3, cx + w + 0.3, -0.5, t - 0.1, SILL_Z - 0.06, SILL_Z + 0.06, "M_WoodDark", bevel=0.03, segs=2)
    prism_pts = [(0.04, TOP_Z + 0.6), (-0.9, TOP_Z + 0.36), (-0.9, TOP_Z + 0.24), (0.04, TOP_Z + 0.44)]
    rb.prism(b.p, cx - w - 0.45, cx + w + 0.45, prism_pts, "M_ConcreteDark")
    b.box(cx - w - 0.47, cx + w + 0.47, -0.95, -0.85, TOP_Z + 0.2, TOP_Z + 0.4, "M_PrisonStripe", bevel=0.03)
    # Plain round bars over the whole opening (the clerk is seen through them); a low slot strip at counter level.
    x = cx - w + 0.1
    while x < cx + w:
        b.p.cyl((x, 0.2, SILL_Z), (x, 0.2, TOP_Z), 0.03, "M_Metal", seg=6)
        x += 0.2
    b.box(cx - w, cx + w, 0.14, 0.26, SILL_Z, SILL_Z + 0.08, "M_Metal", bevel=0.02)
    b.box(cx - 0.4, cx + 0.4, 0.1, 0.14, SILL_Z + 0.02, SILL_Z + 0.06, "M_WindowDim", bevel=0)
    # Sign over the window.
    b.box(cx - 1.75, cx + 1.75, -0.14, -0.02, TOP_Z + 0.75, TOP_Z + 1.5, "M_Metal", bevel=0.05)
    b.text("BAIL $100", 0.5, cx, -0.14, TOP_Z + 0.9, "M_NeonWhite", depth=0.07)
    # Booth: floor, walls, flat roof, warm bulb.
    bx0, bx1, by1 = cx - 2.0, cx + 2.0, 3.2
    b.box(bx0 + 0.2, bx1 - 0.2, t, by1 - 0.2, 0.17, 0.22, "M_WoodFloor", bevel=0)
    for xa, xb in ((bx0, bx0 + 0.2), (bx1 - 0.2, bx1)):
        b.box(xa, xb, t, by1, 0.17, 2.6, "M_PlasterBlue", bevel=0.04)
    b.box(bx0, bx1, by1 - 0.2, by1, 0.17, 2.6, "M_PlasterBlue", bevel=0.04)
    b.box(bx0 + 0.2, bx0 + 0.24, t, by1 - 0.2, 0.22, 2.6, "M_PlasterWhite", bevel=0)
    b.box(bx1 - 0.24, bx1 - 0.2, t, by1 - 0.2, 0.22, 2.6, "M_PlasterWhite", bevel=0)
    b.box(bx0 + 0.2, bx1 - 0.2, by1 - 0.24, by1 - 0.2, 0.22, 2.6, "M_PlasterWhite", bevel=0)
    b.box(bx0 - 0.12, bx1 + 0.12, t - 0.1, by1 + 0.12, 2.6, 2.8, "M_ConcreteDark", bevel=0.05, segs=2)
    b.box(bx0, bx1, by1 - 0.2, by1 + 0.02, 1.7, 1.85, "M_PrisonStripe", bevel=0.02)
    b.box(cx - 0.25, cx + 0.25, 0.8, 1.1, 2.45, 2.6, "M_LampGlow", bevel=0.03)
    # Side desk (clear of the window view), paper, stool.
    b.box(cx + 0.55, cx + 1.7, t + 0.4, t + 1.4, 0.22, 0.82, "M_Wood", bevel=0.03)
    b.box(cx + 0.5, cx + 1.75, t + 0.35, t + 1.45, 0.82, 0.88, "M_WoodDark", bevel=0.03)
    b.box(cx + 0.8, cx + 1.2, t + 0.6, t + 0.95, 0.88, 0.9, "M_Paper", bevel=0)
    seat = SEAT_Z
    b.p.cyl((cx, STOOL_Y, seat - 0.08), (cx, STOOL_Y, seat), 0.25, "M_RedFabric", seg=12, bevel=0.03)
    for dx, dy in ((-0.15, -0.15), (0.15, -0.15), (-0.15, 0.15), (0.15, 0.15)):
        b.p.cyl((cx + dx, STOOL_Y + dy, 0.22), (cx + dx * 1.3, STOOL_Y + dy * 1.3, seat - 0.08), 0.025, "M_Metal", seg=5)
    b.col.append((bx0, bx1, t, by1, 0.17, 2.8))


def prison(folder, cx):
    b = Builder()
    D, H = 22.0, 5.0  # depth, wall height
    gate = 3.5        # half width of the gate opening
    t = 0.6           # wall thickness
    yw = t / 2
    # Perimeter wall round the yard.
    wall_run(b, (-HALF + yw, yw, 0), (-gate - 0.5, yw, 0), H, t, (0, -1, 0))
    wall_run(b, (gate + 0.5, yw, 0), (WIN_X0, yw, 0), H, t, (0, -1, 0))
    wall_run(b, (WIN_X1, yw, 0), (HALF - yw, yw, 0), H, t, (0, -1, 0))
    bail_booth(b, H, t)
    wall_run(b, (-HALF + yw, yw, 0), (-HALF + yw, D - yw, 0), H, t, (-1, 0, 0))
    wall_run(b, (HALF - yw, yw, 0), (HALF - yw, D - yw, 0), H, t, (1, 0, 0))
    wall_run(b, (-HALF + yw, D - yw, 0), (HALF - yw, D - yw, 0), H, t, (0, 1, 0))

    # Razor wire on the wall: brackets and coils.
    def wire(a, c):
        d = c - a
        n = max(1, int(d.length / 0.45))
        for i in range(n + 1):
            p = a + d * (i / n)
            b.ring(p + Vector((0, 0, H + 0.75)), d, 0.3, 0.025, "M_Metal")
        for i in range(0, n + 1, 6):
            p = a + d * (i / n)
            b.box(p.x - 0.04, p.x + 0.04, p.y - 0.04, p.y + 0.04, H + 0.4, H + 1.1, "M_Metal", bevel=0)
    wire(Vector((-HALF + 2.4, yw, 0)), Vector((-gate - 0.7, yw, 0)))
    wire(Vector((gate + 0.7, yw, 0)), Vector((HALF - 2.4, yw, 0)))
    wire(Vector((-HALF + yw, 2.4, 0)), Vector((-HALF + yw, D - yw, 0)))
    wire(Vector((HALF - yw, 2.4, 0)), Vector((HALF - yw, D - yw, 0)))
    wire(Vector((-HALF + yw, D - yw, 0)), Vector((HALF - yw, D - yw, 0)))
    # Gate: chunky posts with caps, a header with the sign, round bars and cross rails.
    for x0, x1 in ((-gate - 0.7, -gate), (gate, gate + 0.7)):
        b.box(x0, x1, -0.35, t + 0.35, 0, H + 1.6, "M_ConcreteDark", bevel=0.1, segs=2, solid=True)
        b.box(x0 - 0.1, x1 + 0.1, -0.45, t + 0.45, H + 1.6, H + 1.85, "M_Concrete", bevel=0.08, segs=2)
        b.box(x0 - 0.06, x1 + 0.06, -0.41, t + 0.41, 0.0, 0.6, "M_Concrete", bevel=0.06)
    b.box(-gate - 0.2, gate + 0.2, -0.35, t + 0.35, H, H + 1.6, "M_ConcreteDark", bevel=0.1, segs=2)
    b.box(-gate + 0.1, gate - 0.1, -0.42, -0.3, H + 0.25, H + 1.35, "M_Metal", bevel=0.05)
    b.text("COUNTY JAIL", 0.7, 0, -0.42, H + 0.45, "M_NeonWhite", depth=0.08)
    x = -gate + 0.15
    while x < gate:
        b.p.cyl((x, 0.3, 0.0), (x, 0.3, H), 0.05, "M_Metal", seg=6)
        b.p.lathe([(0, H), (0.08, H), (0, H + 0.2)], "M_Metal", seg=6, matrix=rb.T(x, 0.3, 0))
        x += 0.3
    for z in (0.3, 2.5, H - 0.3):
        b.box(-gate, gate, 0.2, 0.4, z - 0.1, z + 0.1, "M_Metal", bevel=0.03)
    b.col.append((-gate, gate, 0.2, 0.4, 0.0, H))
    # Yard floor and the cell block behind it.
    b.box(-HALF + t, HALF - t, t, D - t, 0, 0.17, "M_ConcreteDark", bevel=0.02, solid=True)  # walkable yard
    b.box(-13.5, 13.5, 7, D - 2.5, 0, 11, "M_Concrete", bevel=0.12, solid=True)
    cornice(b, -13.5, 13.5, 7.0, 11.0, "M_ConcreteDark", depth=0.4)
    b.box(-13.7, 13.7, 6.6, D - 2.3, 10.8, 11.5, "M_ConcreteDark", bevel=0.1, segs=2)
    b.box(-13.6, 13.6, 6.9, D - 2.4, 0, 0.8, "M_ConcreteDark", bevel=0.06)
    for z in (3.9, 7.4):
        b.box(-13.6, 13.6, 6.85, D - 2.4, z, z + 0.25, "M_ConcreteDark", bevel=0.06)
    for x in (-13.35, 13.35):
        b.box(x - 0.35, x + 0.35, 6.8, 7.3, 0.0, 10.8, "M_ConcreteDark", bevel=0.08)
    # Cell block door: steel with rivets under a hood.
    b.box(-1.8, 1.8, 6.82, 7.02, 0, 3.0, "M_Metal", bevel=0.04)
    for x in (-1.0, 0.0, 1.0):
        b.box(x - 0.42, x + 0.42, 6.78, 6.84, 0.25, 2.75, "M_MetalLight", bevel=0.02)
    b.box(-2.3, 2.3, 6.1, 7.05, 3.05, 3.4, "M_ConcreteDark", bevel=0.1, segs=2)
    for z in (1.6, 5.2, 8.6):
        n = 12
        for i in range(n):
            wx = -12.2 + i * (24.4 / (n - 1))
            if z < 3 and abs(wx) < 2.6:
                continue
            mat = "M_Window" if (i * 5 + int(z)) % 4 == 0 else "M_WindowDim"
            b.box(wx - 0.3, wx + 0.3, 6.95, 7.03, z, z + 1.3, mat, bevel=0)
            b.box(wx - 0.42, wx + 0.42, 6.75, 7.02, z - 0.16, z - 0.02, "M_ConcreteDark", bevel=0.04)
            b.box(wx - 0.4, wx + 0.4, 6.82, 7.02, z + 1.32, z + 1.5, "M_ConcreteDark", bevel=0.04)
            for bx in (-0.15, 0.0, 0.15):
                b.p.cyl((wx + bx, 6.9, z), (wx + bx, 6.9, z + 1.3), 0.03, "M_Metal", seg=5)
    # Guard towers on the front corners: a column, a glazed cab with a walkway and a roof.
    for sx in (-1, 1):
        tx, ty = sx * (HALF - 1.4), 1.4
        b.box(tx - 1.2, tx + 1.2, ty - 1.2, ty + 1.2, 0, 8, "M_Concrete", bevel=0.12, solid=True)
        b.box(tx - 1.35, tx + 1.35, ty - 1.35, ty + 1.35, 0, 0.9, "M_ConcreteDark", bevel=0.08)
        for z in (2.5, 5.0):
            b.box(tx - 1.26, tx + 1.26, ty - 1.26, ty + 1.26, z, z + 0.2, "M_ConcreteDark", bevel=0.05)
        b.box(tx - 1.9, tx + 1.9, ty - 1.9, ty + 1.9, 7.85, 8.25, "M_ConcreteDark", bevel=0.1, segs=2)
        for (a, c) in (((-1.85, -1.85), (1.85, -1.85)), ((1.85, -1.85), (1.85, 1.85)),
                       ((1.85, 1.85), (-1.85, 1.85)), ((-1.85, 1.85), (-1.85, -1.85))):
            b.p.cyl((tx + a[0], ty + a[1], 9.2), (tx + c[0], ty + c[1], 9.2), 0.04, "M_Metal", seg=6)
            b.p.cyl((tx + a[0], ty + a[1], 8.7), (tx + c[0], ty + c[1], 8.7), 0.025, "M_Metal", seg=5)
            for k in range(5):
                f = k / 5
                px, py = a[0] + (c[0] - a[0]) * f, a[1] + (c[1] - a[1]) * f
                b.p.cyl((tx + px, ty + py, 8.25), (tx + px, ty + py, 9.2), 0.025, "M_Metal", seg=4)
        b.box(tx - 1.5, tx + 1.5, ty - 1.5, ty + 1.5, 8.25, 9.0, "M_Concrete", bevel=0.08)
        b.box(tx - 1.42, tx + 1.42, ty - 1.42, ty + 1.42, 9.0, 10.3, "M_WindowDim", bevel=0)
        for (px, py) in ((-1.45, -1.45), (1.45, -1.45), (-1.45, 1.45), (1.45, 1.45)):
            b.box(tx + px - 0.13, tx + px + 0.13, ty + py - 0.13, ty + py + 0.13, 9.0, 10.3, "M_Concrete", bevel=0.05)
        b.box(tx - 1.6, tx + 1.6, ty - 1.6, ty + 1.6, 10.3, 10.5, "M_ConcreteDark", bevel=0.08)
        b.roof(tx, ty, 1.9, 10.5, 11.8, "M_RoofSlate")
        # Searchlight on the street side of the cab.
        b.p.cyl((tx, ty - 1.55, 9.6), (tx, ty - 1.98, 9.6), 0.3, "M_Metal", seg=12, bevel=0.04)
        b.p.lathe([(0, 0), (0.25, 0), (0.25, 0.02), (0, 0.02)], "M_LampGlow", seg=12,
                  matrix=rb.T(tx, ty - 1.98, 9.6) @ Matrix.Rotation(math.pi / 2, 4, "X"))
    # Lamp over the gate.
    b.box(-0.45, 0.45, -0.75, -0.3, H + 1.85, H + 2.0, "M_Metal", bevel=0.04)
    b.box(-0.32, 0.32, -0.7, -0.35, H + 1.7, H + 1.85, "M_LampGlow", bevel=0.03)
    off = Vector((cx, BUILDING_LINE, 0))
    ob = b.to_object("Prison", folder, off)
    mesh_cleanup.clean(ob)
    empty("LIGHT_Prison_gate", ob, (0, -1.2, H + 1.2), off)
    empty("LIGHT_Prison_towerW", ob, (-(HALF - 1.4), -1.2, 9.2), off)
    empty("LIGHT_Prison_towerE", ob, (HALF - 1.4, -1.2, 9.2), off)
    empty("LIGHT_Prison_yard", ob, (0, 4.0, 7.5), off)
    empty("Prison_Gate", ob, (0, -1.6, 0.15), off)
    empty("LIGHT_Prison_booth", ob, (WIN_CX, 0.95, 2.35), off)
    empty("Prison_Window", ob, (WIN_CX, -1.2, 0.15), off)
    empty("Prison_Clerk", ob, (WIN_CX, STOOL_Y, SEAT_Z), off)
    for i, cell_x in enumerate(CELL_X):
        empty(f"Prison_Cell_{i}", ob, (cell_x, CELL_Y, 0.2), off)
    return ob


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
    lights = [l for l in pal["lights"] if l["name"] not in NEW_LIGHTS]
    for name, (col, rng, inten) in NEW_LIGHTS.items():
        lights.append({"name": name, "color": list(col), "range": rng, "intensity": inten})
    pal["lights"] = lights
    with open(path, "w", encoding="utf-8") as f:
        json.dump(pal, f, indent=1)
    print("Palette updated:", path)


def main():
    root = bpy.data.objects["GoldenMileTown"]
    folder = bpy.data.objects.get("Civic")
    if folder is None:
        folder = bpy.data.objects.new("Civic", None)
        root.users_collection[0].objects.link(folder)
    folder.parent = root
    folder.matrix_parent_inverse = Matrix.Identity(4)
    hospital(folder, 80.0)
    prison(folder, 125.0)
    update_palette()
    bpy.ops.wm.save_mainfile()
    print("Civic buildings added")


main()
