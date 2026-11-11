"""Mesh cleanup for downloaded/generated models (Meshy etc.). Every import script runs it first.

    import mesh_cleanup  # Art/Blender is on sys.path when the caller adds it
    mesh_cleanup.clean(obj)

clean() works on a mesh object in object mode:
- merges duplicate vertices (closer than 1e-5),
- deletes degenerate faces, loose edges and loose (hanging) vertices,
- fills every hole (open boundary loop): a simple loop gets a fan of triangles round a new vertex
  in its middle (a fan never reuses an edge that already has two faces, which a folded hull has
  across its holes); anything else (pinched, self-touching) goes to holes_fill and is then closed
  loop by loop. New faces take the material and shading of their neighbours and their UVs, unless
  the hole lies across UV islands (the patch would show a smear of everything between them):
  then the whole patch gets one neighbour's UV, i.e. one flat colour,
- recalculates normals; if holes were filled, drops the file's custom normals (the patches have
  none and would render black), so shading is computed from the faces again.
Prints what it did and returns the counts, plus "patches": the middle of every filled hole (object
space), for callers that tidy the surface round them.
"""
import bmesh
import bpy
from mathutils import Vector

# A hole whose rim spans more than this in UV space lies across UV islands.
UV_ISLAND_GAP = 0.05


def boundary_loops(bm):
    """Open edges grouped into connected loops."""
    todo = {e for e in bm.edges if e.is_boundary}
    loops = []
    while todo:
        stack, loop = [todo.pop()], []
        while stack:
            e = stack.pop()
            loop.append(e)
            for v in e.verts:
                for e2 in v.link_edges:
                    if e2 in todo:
                        todo.discard(e2)
                        stack.append(e2)
        loops.append(loop)
    return loops


def ordered_ring(loop):
    """The vertices of a simple boundary loop in order, or None if it is pinched or open."""
    edges = set(loop)
    start = loop[0].verts[0]
    ring, v, came = [start], start, None
    while True:
        onward = [e for e in v.link_edges if e in edges and e is not came]
        if len(onward) != (2 if came is None else 1):
            return None
        came = onward[0]
        v = came.other_vert(v)
        if v is start:
            break
        ring.append(v)
        if len(ring) > len(loop):
            return None
    return ring if len(ring) == len(loop) and len(ring) >= 3 else None


def face_groups(faces):
    """Faces grouped into edge-connected patches."""
    todo, groups = set(faces), []
    while todo:
        stack, group = [todo.pop()], []
        while stack:
            f = stack.pop()
            group.append(f)
            for e in f.edges:
                for g in e.link_faces:
                    if g in todo:
                        todo.discard(g)
                        stack.append(g)
        groups.append(group)
    return groups


def fill_holes(bm):
    """Closes every open boundary loop; returns the patches as (faces, middle)."""
    patches, leftover = [], []
    for loop in boundary_loops(bm):
        ring = ordered_ring(loop)
        if ring is None:
            leftover.extend(loop)
            continue
        middle = sum((v.co for v in ring), Vector()) / len(ring)
        if len(ring) == 3:
            faces = [bm.faces.new(ring)]
        else:
            centre = bm.verts.new(middle)
            faces = [bm.faces.new((ring[i], ring[(i + 1) % len(ring)], centre)) for i in range(len(ring))]
        patches.append((faces, middle))
    if leftover:
        before = set(bm.faces)
        bmesh.ops.holes_fill(bm, edges=[e for e in leftover if e.is_valid and e.is_boundary], sides=0)
        for loop in boundary_loops(bm):
            try:
                bmesh.ops.contextual_create(bm, geom=loop)
            except Exception:
                try:
                    bmesh.ops.edgenet_fill(bm, edges=loop)
                except Exception as ex:
                    print(f"[cleanup] could not fill a hole of {len(loop)} edges: {ex}")
        made = [f for f in bm.faces if f not in before]
        if made:
            bmesh.ops.triangulate(bm, faces=made, quad_method="BEAUTY", ngon_method="BEAUTY")
            made = [f for f in bm.faces if f not in before]
            for group in face_groups(made):
                vs = {v for f in group for v in f.verts}
                patches.append((group, sum((v.co for v in vs), Vector()) / len(vs)))
    return patches


def dress_patch(bm, faces, old_faces):
    """Material, shading and UVs for the faces that closed one hole."""
    donors = {}   # vertex on the hole's rim -> a loop of an old face there
    for f in faces:
        for v in f.verts:
            if v not in donors:
                src = next((l for l in v.link_loops if l.face in old_faces), None)
                if src is not None:
                    donors[v] = src
    if not donors:
        return
    old = next(iter(donors.values())).face
    for f in faces:
        f.material_index = old.material_index
        f.smooth = old.smooth
    uv = bm.loops.layers.uv.active
    if uv is None:
        return
    uvs = [d[uv].uv.copy() for d in donors.values()]
    spread = max(max(u[i] for u in uvs) - min(u[i] for u in uvs) for i in range(2))
    mean = sum(uvs, Vector((0.0, 0.0))) / len(uvs)
    for f in faces:
        for loop in f.loops:
            if spread > UV_ISLAND_GAP:
                loop[uv].uv = uvs[0]
            elif loop.vert in donors:
                loop[uv].uv = donors[loop.vert][uv].uv.copy()
            else:
                loop[uv].uv = mean


def clean(obj, merge_distance=1e-5):
    if bpy.context.mode != "OBJECT":
        bpy.ops.object.mode_set(mode="OBJECT")
    me = obj.data
    bm = bmesh.new()
    bm.from_mesh(me)
    v0, f0 = len(bm.verts), len(bm.faces)

    merged = len(bm.verts)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=merge_distance)
    merged -= len(bm.verts)
    degenerate = [f for f in bm.faces if f.calc_area() < 1e-12]
    bmesh.ops.delete(bm, geom=degenerate, context="FACES_ONLY")
    loose_edges = [e for e in bm.edges if not e.link_faces]
    bmesh.ops.delete(bm, geom=loose_edges, context="EDGES")
    loose_verts = [v for v in bm.verts if not v.link_faces]
    bmesh.ops.delete(bm, geom=loose_verts, context="VERTS")

    open_edges = sum(1 for e in bm.edges if e.is_boundary)
    old_faces = set(bm.faces)
    patches = fill_holes(bm)
    for faces, _ in patches:
        dress_patch(bm, faces, old_faces)
    new_faces = sum(len(faces) for faces, _ in patches)
    open_left = sum(1 for e in bm.edges if e.is_boundary)

    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    patch_points = [middle.copy() for _, middle in patches]
    bm.to_mesh(me)
    bm.free()
    # Custom normals know nothing of the new faces (they come out black): back to computed ones.
    dropped_normals = bool(patches) and "custom_normal" in me.attributes
    if dropped_normals:
        me.attributes.remove(me.attributes["custom_normal"])
    me.update()

    stats = dict(merged=merged, degenerate=len(degenerate), loose_edges=len(loose_edges),
                 loose_verts=len(loose_verts), open_edges=open_edges, filled_faces=new_faces,
                 open_left=open_left, patches=patch_points)
    print(f"[cleanup] {obj.name}: {v0} verts / {f0} faces -> {len(me.vertices)} / {len(me.polygons)}; "
          f"merged {merged} duplicate verts; removed {len(degenerate)} degenerate faces, "
          f"{len(loose_edges)} loose edges, {len(loose_verts)} loose verts; "
          f"filled holes: {open_edges} open edges -> {new_faces} faces; open edges left: {open_left}"
          + ("; custom normals dropped (the patches had none)" if dropped_normals else ""))
    return stats
