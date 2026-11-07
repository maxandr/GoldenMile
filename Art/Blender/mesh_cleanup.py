"""Mesh cleanup for downloaded/generated models (Meshy etc.). Every import script runs it first.

    import mesh_cleanup  # Art/Blender is on sys.path when the caller adds it
    mesh_cleanup.clean(obj)

clean() works on a mesh object in object mode:
- merges duplicate vertices (closer than 1e-5),
- deletes degenerate faces, loose edges and loose (hanging) vertices,
- fills every hole (open boundary loop): holes_fill first, then each loop it skipped (pinched,
  self-touching) on its own; new faces are triangulated and take the UVs, material and shading
  of their neighbours,
- recalculates normals.
Prints what it did and returns the counts.
"""
import bmesh
import bpy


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
    bmesh.ops.holes_fill(bm, edges=[e for e in bm.edges if e.is_boundary], sides=0)
    for loop in boundary_loops(bm):
        try:
            bmesh.ops.contextual_create(bm, geom=loop)
        except Exception:
            try:
                bmesh.ops.edgenet_fill(bm, edges=loop)
            except Exception as ex:
                print(f"[cleanup] could not fill a hole of {len(loop)} edges: {ex}")
    new_faces = [f for f in bm.faces if f not in old_faces]
    if new_faces:
        bmesh.ops.triangulate(bm, faces=new_faces, quad_method="BEAUTY", ngon_method="BEAUTY")
        new_faces = [f for f in bm.faces if f not in old_faces]
        uv = bm.loops.layers.uv.active
        for f in new_faces:
            old = next((lf for v in f.verts for lf in v.link_faces if lf in old_faces), None)
            if old is not None:
                f.material_index = old.material_index
                f.smooth = old.smooth
            if uv is not None:
                for loop in f.loops:
                    src = next((l for l in loop.vert.link_loops if l.face in old_faces), None)
                    if src is not None:
                        loop[uv].uv = src[uv].uv.copy()
    open_left = sum(1 for e in bm.edges if e.is_boundary)

    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(me)
    bm.free()
    me.update()

    stats = dict(merged=merged, degenerate=len(degenerate), loose_edges=len(loose_edges),
                 loose_verts=len(loose_verts), open_edges=open_edges, filled_faces=len(new_faces),
                 open_left=open_left)
    print(f"[cleanup] {obj.name}: {v0} verts / {f0} faces -> {len(me.vertices)} / {len(me.polygons)}; "
          f"merged {merged} duplicate verts; removed {len(degenerate)} degenerate faces, "
          f"{len(loose_edges)} loose edges, {len(loose_verts)} loose verts; "
          f"filled holes: {open_edges} open edges -> {len(new_faces)} faces; open edges left: {open_left}")
    return stats
