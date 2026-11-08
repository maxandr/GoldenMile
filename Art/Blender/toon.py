"""Building blocks for GoldenMile's stylised props (chunky cartoon shapes, soft bevels).

    import toon
    p = toon.Part()                      # one mesh, several materials
    p.lathe([(0.04, 0), (0.04, 0.2), (0, 0.21)], "M_BottleGreen", seg=16)
    p.rbox((-0.2, -0.2, 0), (0.2, 0.2, 0.05), "M_Wood", bevel=0.01)
    me = p.mesh("Bottle_Wine")           # cleaned (mesh_cleanup), UVs in metres, smooth by angle

Everything is built in the object's local space with the pivot where the town expects it
(usually the bottom centre). Materials are looked up by name in the .blend (the town's palette
names: M_Wood, M_Brass...) and created when missing; their colours in Unity come from
Assets/Art/Town/Town_palette.json, see restyle_town.py.
"""
import math
import random

import bmesh
import bpy
from mathutils import Matrix, Vector, noise

import mesh_cleanup


def smooth_profile(points, steps=3):
    """Catmull-Rom through (r, z) points: soft curves instead of kinks. Keys repeated twice stay sharp."""
    if steps <= 1:
        return list(points)
    out = []
    p = [points[0]] + list(points) + [points[-1]]
    for i in range(1, len(p) - 2):
        p0, p1, p2, p3 = (Vector(q) for q in p[i - 1:i + 3])
        if (p1 - p2).length < 1e-9:
            continue
        for s in range(steps):
            t = s / steps
            t2, t3 = t * t, t * t * t
            v = 0.5 * ((2 * p1) + (-p0 + p2) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t2
                       + (-p0 + 3 * p1 - 3 * p2 + p3) * t3)
            out.append((max(v.x, 0.0), v.y))
    out.append(points[-1])
    return out


def _mat(name):
    m = bpy.data.materials.get(name)
    if m is None:
        m = bpy.data.materials.new(name)
    return m


class Part:
    """Collects closed pieces (each with one material) and turns them into one mesh."""

    def __init__(self):
        self.bm = bmesh.new()
        self.mats = []

    def _mi(self, mat):
        if mat not in self.mats:
            self.mats.append(mat)
        return self.mats.index(mat)

    def add(self, src, mat, matrix=None):
        """Copies bmesh `src` into the part with material `mat`, transformed by `matrix`."""
        mi = self._mi(mat)
        vmap = {}
        for v in src.verts:
            vmap[v] = self.bm.verts.new(matrix @ v.co if matrix else v.co)
        for f in src.faces:
            try:
                nf = self.bm.faces.new([vmap[v] for v in f.verts])
                nf.material_index = mi
                nf.smooth = f.smooth
            except ValueError:
                pass
        src.free()
        return self

    # ------------------------------------------------------------ primitives
    def lathe(self, profile, mat, seg=16, matrix=None, sq=0.0, sx=1.0, sy=1.0, smooth=True):
        """Revolves (r, z) points around Z (r == 0 at an end makes a pole, otherwise the end is
        capped). sq > 0 squares the section (0 round .. 1 nearly square); sx/sy stretch it."""
        bm = bmesh.new()
        dirs = []
        for i in range(seg):
            a = 2 * math.pi * i / seg + (math.pi / seg if sq > 0 else 0)
            c, s = math.cos(a), math.sin(a)
            if sq > 0:
                # superellipse |x|^n + |y|^n = 1
                n = 2 + sq * 8
                k = (abs(c) ** n + abs(s) ** n) ** (-1 / n)
                c, s = c * k, s * k
            dirs.append((c * sx, s * sy))
        rings = []
        for r, z in profile:
            if r < 1e-7:
                rings.append([bm.verts.new((0, 0, z))])
            else:
                rings.append([bm.verts.new((r * c, r * s, z)) for c, s in dirs])
        for a, b in zip(rings, rings[1:]):
            if len(a) == 1 and len(b) == 1:
                continue
            if len(a) == 1:
                for i in range(seg):
                    bm.faces.new((a[0], b[i], b[(i + 1) % seg]))
            elif len(b) == 1:
                for i in range(seg):
                    bm.faces.new((a[i], b[0], a[(i + 1) % seg]))
            else:
                for i in range(seg):
                    bm.faces.new((a[i], a[(i + 1) % seg], b[(i + 1) % seg], b[i]))
        if len(rings[0]) > 1:
            bm.faces.new(list(reversed(rings[0])))
        if len(rings[-1]) > 1:
            bm.faces.new(rings[-1])
        for f in bm.faces:
            f.smooth = smooth
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        return self.add(bm, mat, matrix)

    def cyl(self, a, b, r, mat, seg=12, r2=None, bevel=0.0, smooth=True):
        """Cylinder (or cone with r2) from point a to point b, ends softly bevelled."""
        a, b = Vector(a), Vector(b)
        L = (b - a).length
        r2 = r if r2 is None else r2
        bv = min(bevel, L / 3, r * 0.9, r2 * 0.9)
        if bv > 0:
            prof = [(0, 0), (r - bv, 0), (r - bv * 0.3, bv * 0.3), (r, bv),
                    (r2, L - bv), (r2 - bv * 0.3, L - bv * 0.3), (r2 - bv, L), (0, L)]
        else:
            prof = [(0, 0), (r, 0), (r2, L), (0, L)]
        rot = (b - a).to_track_quat("Z", "Y").to_matrix().to_4x4()
        return self.lathe(prof, mat, seg=seg, matrix=Matrix.Translation(a) @ rot, smooth=smooth)

    def rbox(self, lo, hi, mat, bevel=0.01, segs=2, matrix=None):
        """Box from corner lo to corner hi with rounded (bevelled) edges."""
        lo, hi = Vector(lo), Vector(hi)
        bm = bmesh.new()
        bmesh.ops.create_cube(bm, size=1.0)
        size = hi - lo
        for v in bm.verts:
            v.co = Vector((lo.x + (v.co.x + 0.5) * size.x, lo.y + (v.co.y + 0.5) * size.y,
                           lo.z + (v.co.z + 0.5) * size.z))
        bv = min(bevel, min(size) * 0.45)
        if bv > 1e-5:
            bmesh.ops.bevel(bm, geom=list(bm.edges), offset=bv, segments=segs, profile=0.5,
                            affect="EDGES", clamp_overlap=True)
        for f in bm.faces:
            f.smooth = True
        return self.add(bm, mat, matrix)

    def blob(self, center, radius, mat, subdiv=2, wobble=0.18, seed=0, scale=(1, 1, 1), flat_bottom=None):
        """Lumpy ball (icosphere pushed by noise): foliage clumps, foam, cushions."""
        bm = bmesh.new()
        bmesh.ops.create_icosphere(bm, subdivisions=subdiv, radius=1.0)
        off = Vector((seed * 1.7, seed * 3.1, seed * 0.7))
        for v in bm.verts:
            n = noise.noise(v.co * 1.6 + off)
            d = v.co * (1 + wobble * n)
            v.co = Vector((center[0] + d.x * radius * scale[0], center[1] + d.y * radius * scale[1],
                           center[2] + d.z * radius * scale[2]))
            if flat_bottom is not None and v.co.z < flat_bottom:
                v.co.z = flat_bottom
        for f in bm.faces:
            f.smooth = True
        return self.add(bm, mat)

    def ring(self, section, mat, seg=16, matrix=None):
        """Revolves a closed (r, z) section around Z without caps: an open tube, a rim, a liner."""
        bm = bmesh.new()
        rings = []
        for i in range(seg):
            a = 2 * math.pi * i / seg
            rings.append([bm.verts.new((r * math.cos(a), r * math.sin(a), z)) for r, z in section])
        n = len(section)
        for i in range(seg):
            a, b = rings[i], rings[(i + 1) % seg]
            for j in range(n):
                bm.faces.new((a[j], b[j], b[(j + 1) % n], a[(j + 1) % n]))
        for f in bm.faces:
            f.smooth = True
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        return self.add(bm, mat, matrix)

    def carve(self, cutter, op="DIFFERENCE"):
        """Boolean of the whole part with `cutter` (a closed bmesh, left untouched): real holes
        through bevelled pieces. Use it on a part holding one material, then add its .bm to the
        final part."""
        a, b = bpy.data.meshes.new("__carve_a"), bpy.data.meshes.new("__carve_b")
        self.bm.to_mesh(a)
        cutter.to_mesh(b)
        oa, ob = bpy.data.objects.new("__carve_a", a), bpy.data.objects.new("__carve_b", b)
        coll = bpy.context.scene.collection
        coll.objects.link(oa)
        coll.objects.link(ob)
        mod = oa.modifiers.new("carve", "BOOLEAN")
        mod.operation = op
        mod.solver = "EXACT"
        mod.object = ob
        bpy.context.view_layer.update()
        result = bpy.data.meshes.new_from_object(oa.evaluated_get(bpy.context.evaluated_depsgraph_get()))
        self.bm.clear()
        self.bm.from_mesh(result)
        for f in self.bm.faces:
            f.smooth = True
        bpy.data.objects.remove(oa)
        bpy.data.objects.remove(ob)
        for me in (a, b, result):
            bpy.data.meshes.remove(me)
        return self

    def torus(self, center, R, r, mat, seg=16, rseg=6, matrix=None):
        bm = bmesh.new()
        rings = []
        for i in range(seg):
            a = 2 * math.pi * i / seg
            ring = []
            for j in range(rseg):
                b = 2 * math.pi * j / rseg
                rr = R + r * math.cos(b)
                ring.append(bm.verts.new((center[0] + rr * math.cos(a), center[1] + rr * math.sin(a),
                                          center[2] + r * math.sin(b))))
            rings.append(ring)
        for i in range(seg):
            a, b = rings[i], rings[(i + 1) % seg]
            for j in range(rseg):
                bm.faces.new((a[j], b[j], b[(j + 1) % rseg], a[(j + 1) % rseg]))
        for f in bm.faces:
            f.smooth = True
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        return self.add(bm, mat, matrix)

    def curved_slab(self, radius_at, z0, z1, a_mid, arc, off_out, mat, cols=8, rows=3, off_in=-0.0008):
        """A label-like slab hugging a lathed surface (radius_at(z)), centred on angle a_mid."""
        bm = bmesh.new()
        a0 = a_mid - arc / 2
        grid = {}
        for side, off in (("o", off_out), ("i", off_in)):
            for j in range(rows + 1):
                z = z0 + (z1 - z0) * j / rows
                r = radius_at(z) + off
                for i in range(cols + 1):
                    a = a0 + arc * i / cols
                    grid[side, i, j] = bm.verts.new((r * math.cos(a), r * math.sin(a), z))
        for j in range(rows):
            for i in range(cols):
                bm.faces.new([grid["o", i, j], grid["o", i + 1, j], grid["o", i + 1, j + 1], grid["o", i, j + 1]])
                bm.faces.new([grid["i", i, j + 1], grid["i", i + 1, j + 1], grid["i", i + 1, j], grid["i", i, j]])
        rim = [(i, 0) for i in range(cols)] + [(cols, j) for j in range(rows)] + \
              [(i, rows) for i in range(cols, 0, -1)] + [(0, j) for j in range(rows, 0, -1)]
        for k, (i, j) in enumerate(rim):
            i2, j2 = rim[(k + 1) % len(rim)]
            bm.faces.new([grid["o", i, j], grid["i", i, j], grid["i", i2, j2], grid["o", i2, j2]])
        for f in bm.faces:
            f.smooth = True
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        return self.add(bm, mat)

    # ------------------------------------------------------------ output
    def transform(self, matrix):
        bmesh.ops.transform(self.bm, matrix=matrix, verts=self.bm.verts)
        return self

    def tris(self):
        return sum(len(f.verts) - 2 for f in self.bm.faces)

    def mesh(self, name, sharp_angle=40):
        """Finished mesh datablock: metre UVs (box projection), cleaned, smooth by angle."""
        bm = self.bm
        uv = bm.loops.layers.uv.verify()
        for f in bm.faces:
            n = f.normal
            ax = max(range(3), key=lambda i: abs(n[i]))
            for loop in f.loops:
                c = loop.vert.co
                loop[uv].uv = (c.y, c.z) if ax == 0 else (c.x, c.z) if ax == 1 else (c.x, c.y)
        me = bpy.data.meshes.get(name)
        if me is None:
            me = bpy.data.meshes.new(name)
        else:
            me.clear_geometry()
            me.materials.clear()
        bm.to_mesh(me)
        bm.free()
        for m in self.mats:
            me.materials.append(_mat(m))
        tmp = bpy.data.objects.new("__toon_tmp", me)
        bpy.context.scene.collection.objects.link(tmp)
        bpy.context.view_layer.objects.active = tmp
        mesh_cleanup.clean(tmp)
        bpy.data.objects.remove(tmp)
        try:
            me.set_sharp_from_angle(angle=math.radians(sharp_angle))
        except AttributeError:
            pass
        return me


def rng(name, salt=""):
    return random.Random(f"{name}{salt}")
