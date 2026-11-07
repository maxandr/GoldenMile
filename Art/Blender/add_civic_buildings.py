"""Models the civic buildings (Hospital, Prison) into GoldenMileTown.blend (safe to rerun).

    blender -b Art/Blender/GoldenMileTown.blend --python Art/Blender/add_civic_buildings.py

Both are town modules like the houses (TownKitBuilder cuts them out of Town.fbx), but three plots
wide (TownPlanSettings.CivicLots x 12 m): the module is 35.5 m wide and at most 22 m deep, so it
fits a row backing onto another row. They are built procedurally from boxes, laid out like the
north houses of the original street (front on the building line y = 6.45, facing -Y), beside
the street at x = 80 (Hospital) and x = 125 (Prison), under the folder empty `Civic`:
- `Hospital`: three-storey white block with a taller middle, a glowing red cross, a canopy over
  glass doors with a HOSPITAL sign, an EMERGENCY entrance on the left wing, roof units;
- `Prison`: a 5 m concrete wall with razor wire round a yard and a grey cell block with barred
  slots, two guard towers at the front corners with searchlights, a barred gate and a COUNTY JAIL
  sign over it.
Each building is one mesh (its lights are LIGHT_* empties under it, its markers plain empties:
`Hospital_Entrance`, `Prison_Gate`, on the sidewalk in front of the door). Runs mesh_cleanup on
both, adds their materials and lights to Assets/Art/Town/Town_palette.json and saves the .blend.
Then export with export_town_fbx.py and run GoldenMile > Build Town Scene.
"""
import json
import math
import os
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import mesh_cleanup  # noqa: E402

BUILDING_LINE = 6.45
WIDTH = 35.5
HALF = WIDTH / 2
PALETTE = os.path.join(os.path.dirname(bpy.data.filepath), "..", "..", "Assets", "Art", "Town", "Town_palette.json")

# name: (sRGB colour, smoothness, emission strength). Emission colour = the colour.
NEW_MATERIALS = {
    "M_PlasterWhite": ((0.86, 0.85, 0.81), 0.2, 0.0),
    "M_PlasterBlue": ((0.36, 0.52, 0.66), 0.25, 0.0),
    "M_CrossRed": ((0.95, 0.08, 0.1), 0.6, 4.0),
    "M_WindowCold": ((0.78, 0.9, 1.0), 0.8, 2.0),
    "M_Concrete": ((0.56, 0.56, 0.54), 0.1, 0.0),
    "M_ConcreteDark": ((0.36, 0.37, 0.38), 0.1, 0.0),
    "M_RoofSlate": ((0.2, 0.21, 0.25), 0.3, 0.0),
    "M_PrisonStripe": ((0.85, 0.45, 0.1), 0.3, 0.0),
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
    """Boxes and other closed solids into one mesh, UVs in metres (planar per face, like the town)."""

    def __init__(self):
        self.bm = bmesh.new()
        self.uv = self.bm.loops.layers.uv.new("UVMap")
        self.mats = []

    def mat_index(self, name):
        if name not in self.mats:
            self.mats.append(name)
        return self.mats.index(name)

    def face(self, pts, mat):
        vs = [self.bm.verts.new(p) for p in pts]
        f = self.bm.faces.new(vs)
        f.material_index = self.mat_index(mat)
        f.normal_update()
        n = f.normal
        t = Vector((1, 0, 0)) if abs(n.z) > 0.5 else Vector((0, 0, 1)).cross(n).normalized()
        for loop in f.loops:
            p = loop.vert.co
            loop[self.uv].uv = (p.x, p.y) if abs(n.z) > 0.5 else (p.dot(t), p.z)
        return f

    def box(self, x0, x1, y0, y1, z0, z1, mat):
        x0, x1 = min(x0, x1), max(x0, x1)
        y0, y1 = min(y0, y1), max(y0, y1)
        z0, z1 = min(z0, z1), max(z0, z1)
        P = lambda x, y, z: Vector((x, y, z))
        self.face([P(x0, y0, z1), P(x1, y0, z1), P(x1, y1, z1), P(x0, y1, z1)], mat)  # top
        self.face([P(x0, y1, z0), P(x1, y1, z0), P(x1, y0, z0), P(x0, y0, z0)], mat)  # bottom
        self.face([P(x0, y0, z0), P(x1, y0, z0), P(x1, y0, z1), P(x0, y0, z1)], mat)  # -Y (front)
        self.face([P(x1, y1, z0), P(x0, y1, z0), P(x0, y1, z1), P(x1, y1, z1)], mat)  # +Y
        self.face([P(x0, y1, z0), P(x0, y0, z0), P(x0, y0, z1), P(x0, y1, z1)], mat)  # -X
        self.face([P(x1, y0, z0), P(x1, y1, z0), P(x1, y1, z1), P(x1, y0, z1)], mat)  # +X

    def pyramid(self, cx, cy, half, z0, apex, mat):
        a = [Vector((cx - half, cy - half, z0)), Vector((cx + half, cy - half, z0)),
             Vector((cx + half, cy + half, z0)), Vector((cx - half, cy + half, z0))]
        top = Vector((cx, cy, apex))
        for i in range(4):
            self.face([a[i], a[(i + 1) % 4], top], mat)
        self.face(list(reversed(a)), mat)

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
        bmesh.ops.remove_doubles(self.bm, verts=self.bm.verts, dist=1e-5)
        bmesh.ops.translate(self.bm, vec=offset, verts=self.bm.verts)
        old = bpy.data.objects.get(name)
        if old is not None:
            for c in list(old.children_recursive):
                bpy.data.objects.remove(c)
            bpy.data.objects.remove(old)
        me = bpy.data.meshes.new(name)
        self.bm.to_mesh(me)
        self.bm.free()
        for n in self.mats:
            me.materials.append(material(n))
        ob = bpy.data.objects.new(name, me)
        parent.users_collection[0].objects.link(ob)
        ob.parent = parent
        mesh_cleanup.clean(ob)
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


def windows(b, x0, x1, z, h, w, y, mats, every=3.0, skip=None):
    """A row of windows with sills on the front face y (facing -Y), lit or dark by a fixed pattern."""
    n = int((x1 - x0) // every)
    start = (x0 + x1) / 2 - (n - 1) * every / 2
    for i in range(n):
        cx = start + i * every
        if skip and skip(cx):
            continue
        mat = mats[(i * 7 + int(z * 3)) % len(mats)]
        b.box(cx - w / 2, cx + w / 2, y - 0.05, y + 0.02, z, z + h, mat)
        b.box(cx - w / 2 - 0.1, cx + w / 2 + 0.1, y - 0.18, y + 0.02, z - 0.12, z, "M_Stone")


def hospital(folder, cx):
    b = Builder()
    D = 20.0  # depth
    # Wings (12 m, three floors) and the taller middle block.
    b.box(-HALF, HALF, 0, D, 0, 12, "M_PlasterWhite")
    b.box(-6, 6, -0.4, D - 4, 0, 15.5, "M_PlasterWhite")
    b.box(-HALF, HALF, -0.05, D + 0.05, 0, 0.7, "M_Stone")  # plinth
    # Blue bands under each upper floor and the parapets.
    for z in (3.9, 7.9):
        b.box(-HALF - 0.05, -6, -0.1, D + 0.05, z, z + 0.35, "M_PlasterBlue")
        b.box(6, HALF + 0.05, -0.1, D + 0.05, z, z + 0.35, "M_PlasterBlue")
    b.box(-HALF - 0.1, HALF + 0.1, -0.15, D + 0.1, 11.6, 12.3, "M_PlasterBlue")
    b.box(-6.1, 6.1, -0.55, D - 3.9, 15.1, 15.9, "M_PlasterBlue")
    # Front windows: three floors on the wings, two upper ones on the middle.
    lit = ["M_WindowCold", "M_WindowCold", "M_WindowDim"]
    for z in (1.4, 5.0, 9.0):
        windows(b, -HALF + 0.8, -6.3, z, 1.8, 1.6, 0, lit, skip=(lambda x: x < -13.5) if z < 2 else None)
        windows(b, 6.3, HALF - 0.8, z, 1.8, 1.6, 0, lit)
    for z in (5.0, 9.0):
        windows(b, -5.5, 5.5, z, 1.8, 1.4, -0.4, lit, every=2.6)
    # Side windows (the ends of the wings, seen from the street at an angle).
    for z in (1.4, 5.0, 9.0):
        for i in range(5):
            y = 2.5 + i * 3.6
            for sx in (-1, 1):
                x = sx * (HALF + 0.03)
                b.box(x - 0.05, x + 0.05, y - 0.8, y + 0.8, z, z + 1.8, lit[(i + int(z)) % 3])
    # Red cross on the middle block.
    cz, cyf = 13.3, -0.45
    b.box(-0.45, 0.45, cyf - 0.15, cyf, cz - 1.4, cz + 1.4, "M_CrossRed")
    b.box(-1.4, 1.4, cyf - 0.15, cyf, cz - 0.45, cz + 0.45, "M_CrossRed")
    # Main entrance: glass doors, a canopy on two posts, the sign on its front.
    b.box(-2.6, 2.6, -0.45, -0.38, 0.7, 3.5, "M_Glass")
    b.box(-2.8, 2.8, -0.5, -0.38, 3.5, 3.7, "M_Metal")
    b.box(-0.05, 0.05, -0.5, -0.44, 0.7, 3.5, "M_Metal")
    b.box(-4.5, 4.5, -2.0, -0.4, 3.9, 4.25, "M_PlasterBlue")
    for sx in (-4.1, 4.1):
        b.box(sx - 0.12, sx + 0.12, -1.85, -1.6, 0, 3.9, "M_Metal")
    b.text("HOSPITAL", 0.42, 0, -2.0, 3.95, "M_NeonWhite")
    b.box(-1.6, 1.6, -0.55, -0.4, 0.0, 0.7, "M_Stone")  # step up to the plinth
    # Emergency entrance on the left wing: wide door, red sign above.
    b.box(-16.6, -13.8, -0.08, 0.02, 0.0, 3.2, "M_Metal")
    b.box(-17.4, -13.0, -0.25, 0.0, 3.2, 3.85, "M_PlasterBlue")
    b.text("EMERGENCY", 0.36, -15.2, -0.25, 3.33, "M_CrossRed")
    # Roof: air-conditioning units and a helipad-like H on the middle.
    for (x, y) in ((-12, 6), (-12, 12), (11, 8), (13, 14)):
        b.box(x - 1.3, x + 1.3, y - 1, y + 1, 12, 13.3, "M_Metal")
    b.box(-3.5, 3.5, 3, 11, 15.5, 15.55, "M_ConcreteDark")
    off = Vector((cx, BUILDING_LINE, 0))
    ob = b.to_object("Hospital", folder, off)
    empty("LIGHT_Hospital_canopy", ob, (0, -1.4, 3.6), off)
    empty("LIGHT_Hospital_cross", ob, (0, -1.6, 13.3), off)
    empty("LIGHT_Hospital_emergency", ob, (-15.2, -1.0, 3.0), off)
    empty("Hospital_Entrance", ob, (0, -1.2, 0.15), off)
    return ob


def prison(folder, cx):
    b = Builder()
    D, H = 22.0, 5.0  # depth, wall height
    gate = 3.5        # half width of the gate opening
    t = 0.6           # wall thickness
    # Perimeter wall round the yard, with a dark base and an orange warning stripe near the top.
    b.box(-HALF, -gate, 0, t, 0, H, "M_Concrete")
    b.box(gate, HALF, 0, t, 0, H, "M_Concrete")
    b.box(-HALF, -HALF + t, 0, D, 0, H, "M_Concrete")
    b.box(HALF - t, HALF, 0, D, 0, H, "M_Concrete")
    b.box(-HALF, HALF, D - t, D, 0, H, "M_Concrete")
    for (x0, x1) in ((-HALF, -gate), (gate, HALF)):
        b.box(x0, x1, -0.05, t + 0.05, 0, 0.8, "M_ConcreteDark")
        b.box(x0, x1, -0.04, t + 0.04, H - 0.9, H - 0.6, "M_PrisonStripe")
    # Razor wire on the wall: brackets and coils.
    def wire(a, c):
        d = c - a
        n = max(1, int(d.length / 0.45))
        for i in range(n + 1):
            p = a + d * (i / n)
            b.ring(p + Vector((0, 0, H + 0.35)), d, 0.3, 0.025, "M_Metal")
        for i in range(0, n + 1, 6):
            p = a + d * (i / n)
            b.box(p.x - 0.04, p.x + 0.04, p.y - 0.04, p.y + 0.04, H, H + 0.7, "M_Metal")
    yw = t / 2
    wire(Vector((-HALF + 2.4, yw, 0)), Vector((-gate - 0.2, yw, 0)))
    wire(Vector((gate + 0.2, yw, 0)), Vector((HALF - 2.4, yw, 0)))
    wire(Vector((-HALF + yw, 2.4, 0)), Vector((-HALF + yw, D - yw, 0)))
    wire(Vector((HALF - yw, 2.4, 0)), Vector((HALF - yw, D - yw, 0)))
    wire(Vector((-HALF + yw, D - yw, 0)), Vector((HALF - yw, D - yw, 0)))
    # Gate: posts, a header with the sign, vertical bars and two cross rails.
    b.box(-gate - 0.5, -gate, -0.3, t + 0.3, 0, H + 1.6, "M_ConcreteDark")
    b.box(gate, gate + 0.5, -0.3, t + 0.3, 0, H + 1.6, "M_ConcreteDark")
    b.box(-gate - 0.5, gate + 0.5, -0.3, t + 0.3, H, H + 1.6, "M_ConcreteDark")
    b.text("COUNTY JAIL", 0.7, 0, -0.3, H + 0.45, "M_NeonWhite", depth=0.08)
    x = -gate + 0.1
    while x < gate:
        b.box(x - 0.05, x + 0.05, 0.25, 0.35, 0, H, "M_Metal")
        x += 0.3
    for z in (0.3, 2.5, H - 0.3):
        b.box(-gate, gate, 0.22, 0.38, z - 0.1, z + 0.1, "M_Metal")
    # Yard floor and the cell block behind it.
    b.box(-HALF + t, HALF - t, t, D - t, 0, 0.17, "M_ConcreteDark")
    b.box(-13.5, 13.5, 7, D - 2.5, 0, 11, "M_Concrete")
    b.box(-13.7, 13.7, 6.8, D - 2.3, 10.6, 11.4, "M_ConcreteDark")
    b.box(-13.6, 13.6, 6.9, D - 2.4, 0, 0.8, "M_ConcreteDark")
    b.box(-1.8, 1.8, 6.85, 7, 0, 3.0, "M_Metal")  # cell block door
    for z in (1.6, 5.2, 8.6):
        n = 12
        for i in range(n):
            wx = -12.2 + i * (24.4 / (n - 1))
            if z < 3 and abs(wx) < 2.6:
                continue
            mat = "M_Window" if (i * 5 + int(z)) % 4 == 0 else "M_WindowDim"
            b.box(wx - 0.3, wx + 0.3, 6.92, 7.0, z, z + 1.3, mat)
            for bx in (-0.15, 0.0, 0.15):
                b.box(wx + bx - 0.025, wx + bx + 0.025, 6.86, 6.92, z, z + 1.3, "M_Metal")
    # Guard towers on the front corners: a column, a glazed cab with a walkway and a pyramid roof.
    for sx in (-1, 1):
        tx, ty = sx * (HALF - 1.4), 1.4
        b.box(tx - 1.2, tx + 1.2, ty - 1.2, ty + 1.2, 0, 8, "M_Concrete")
        b.box(tx - 1.9, tx + 1.9, ty - 1.9, ty + 1.9, 8, 8.25, "M_ConcreteDark")
        b.box(tx - 1.9, tx + 1.9, ty - 1.9, ty - 1.82, 8.25, 9.2, "M_Metal")  # railing
        b.box(tx - 1.5, tx + 1.5, ty - 1.5, ty + 1.5, 8.25, 9.0, "M_Concrete")
        b.box(tx - 1.45, tx + 1.45, ty - 1.45, ty + 1.45, 9.0, 10.3, "M_WindowDim")
        for (px, py) in ((-1.45, -1.45), (1.45, -1.45), (-1.45, 1.45), (1.45, 1.45)):
            b.box(tx + px - 0.1, tx + px + 0.1, ty + py - 0.1, ty + py + 0.1, 9.0, 10.3, "M_Concrete")
        b.box(tx - 1.7, tx + 1.7, ty - 1.7, ty + 1.7, 10.3, 10.5, "M_ConcreteDark")
        b.pyramid(tx, ty, 1.9, 10.5, 11.8, "M_RoofSlate")
        # Searchlight on the street side of the cab.
        b.box(tx - 0.3, tx + 0.3, ty - 1.95, ty - 1.55, 9.35, 9.85, "M_Metal")
        b.box(tx - 0.24, tx + 0.24, ty - 2.0, ty - 1.95, 9.41, 9.79, "M_LampGlow")
    # Lamp over the gate.
    b.box(-0.4, 0.4, -0.7, -0.3, H + 1.6, H + 1.75, "M_Metal")
    b.box(-0.3, 0.3, -0.65, -0.35, H + 1.5, H + 1.6, "M_LampGlow")
    off = Vector((cx, BUILDING_LINE, 0))
    ob = b.to_object("Prison", folder, off)
    empty("LIGHT_Prison_gate", ob, (0, -1.2, H + 1.2), off)
    empty("LIGHT_Prison_towerW", ob, (-(HALF - 1.4), -1.2, 9.2), off)
    empty("LIGHT_Prison_towerE", ob, (HALF - 1.4, -1.2, 9.2), off)
    empty("LIGHT_Prison_yard", ob, (0, 4.0, 7.5), off)
    empty("Prison_Gate", ob, (0, -1.6, 0.15), off)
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
