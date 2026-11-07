"""Turns GoldenMileTown.blend into a kit of self-contained modules (run once; safe to rerun).

    blender -b Art/Blender/GoldenMileTown.blend --python Art/Blender/split_town_props.py

Unity builds the town from modules (bar, houses, end blocks, street lamps, trees: TownKitBuilder),
so every module must be its own object with everything that belongs to it underneath:
- the merged street mesh `Props` is split into one object per item, pivot at the bottom centre:
  `StreetLamp_##` (Street/Props/StreetLamps), `Tree_##` (Street/Props/Trees), `Hydrant`
  (Street/Props), and the things in front of the bar (chalkboard, planters, bench, bin) go to
  Bar/Bar_Exterior/FrontProps;
- each LIGHT_Street_* empty is parented to its lamp and each LIGHT_House_<house>_* to its house.
Then re-export with export_town_fbx.py.
"""
import bmesh
import bpy
from mathutils import Matrix, Vector


def empty(name, parent):
    o = bpy.data.objects.get(name)
    if o is None:
        o = bpy.data.objects.new(name, None)
        parent.users_collection[0].objects.link(o)
    o.parent = parent
    o.matrix_parent_inverse = Matrix.Identity(4)
    return o


def loose_parts(bm):
    seen, parts = set(), []
    for v in bm.verts:
        if v.index in seen:
            continue
        stack, comp = [v], []
        seen.add(v.index)
        while stack:
            x = stack.pop()
            comp.append(x.index)
            for e in x.link_edges:
                y = e.other_vert(x)
                if y.index not in seen:
                    seen.add(y.index)
                    stack.append(y)
        parts.append(comp)
    return parts


def split_props():
    props = bpy.data.objects.get("Props")
    if props is None or props.type != "MESH":
        print("No Props mesh: already split")
        return
    me = props.data
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.verts.ensure_lookup_table()

    parts = loose_parts(bm)
    boxes = []
    for p in parts:
        co = [bm.verts[i].co for i in p]
        boxes.append((min(c.x for c in co), max(c.x for c in co), min(c.y for c in co), max(c.y for c in co)))
    # Parts whose footprints touch belong to one item (a lamp is pole + head + glow ...).
    parent = list(range(len(parts)))

    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i

    m = 0.05
    for i, a in enumerate(boxes):
        for j in range(i + 1, len(boxes)):
            b = boxes[j]
            if a[0] - m <= b[1] and b[0] - m <= a[1] and a[2] - m <= b[3] and b[2] - m <= a[3]:
                parent[find(i)] = find(j)
    clusters = {}
    for i, p in enumerate(parts):
        clusters.setdefault(find(i), []).extend(p)

    street = bpy.data.objects["Street"]
    folder = empty("Props_Street", street)
    lamps = empty("StreetLamps", folder)
    trees = empty("Trees", folder)
    bar_front = empty("FrontProps", bpy.data.objects["Bar_Exterior"])
    counters = {}

    for verts in sorted(clusters.values(), key=lambda v: (bm.verts[v[0]].co.y > 0, bm.verts[v[0]].co.x)):
        keep = set(verts)
        mats = set()
        for f in bm.faces:
            if f.verts[0].index in keep:
                mats.add(me.materials[f.material_index].name)
        if "M_LampGlow" in mats:
            name, folder_obj = "StreetLamp", lamps
        elif "M_Tree" in mats:
            name, folder_obj = "Tree", trees
        elif "M_Hydrant" in mats:
            name, folder_obj = "Hydrant", folder
        elif "M_Chalk" in mats:
            name, folder_obj = "BarChalkboard", bar_front
        elif "M_Wood" in mats:
            name, folder_obj = "BarBenchPlanters", bar_front
        elif "M_Plant" in mats:
            name, folder_obj = "BarPlanter", bar_front
        else:
            name, folder_obj = "BarTrashCan", bar_front
        counters[name] = counters.get(name, 0) + 1
        if name.startswith("StreetLamp") or name.startswith("Tree"):
            name = f"{name}_{counters[name]:02d}"

        part = bm.copy()
        part.verts.ensure_lookup_table()
        bmesh.ops.delete(part, geom=[v for v in part.verts if v.index not in keep], context="VERTS")
        co = [v.co for v in part.verts]
        pivot = Vector(((min(c.x for c in co) + max(c.x for c in co)) / 2,
                        (min(c.y for c in co) + max(c.y for c in co)) / 2, min(c.z for c in co)))
        bmesh.ops.translate(part, verts=part.verts, vec=-pivot)
        # Only the material slots this item uses.
        used = sorted({f.material_index for f in part.faces})
        remap = {old: new for new, old in enumerate(used)}
        for f in part.faces:
            f.material_index = remap[f.material_index]
        new_me = bpy.data.meshes.new(name)
        part.to_mesh(new_me)
        part.free()
        for old in used:
            new_me.materials.append(me.materials[old])
        obj = bpy.data.objects.new(name, new_me)
        props.users_collection[0].objects.link(obj)
        obj.parent = folder_obj
        obj.matrix_parent_inverse = Matrix.Identity(4)
        obj.location = pivot
        print("Prop", name, tuple(round(v, 2) for v in pivot))

    bm.free()
    bpy.data.objects.remove(props)
    bpy.data.meshes.remove(me) if me.users == 0 else None


def reparent_lights():
    def keep_world(o, new_parent):
        mw = o.matrix_world.copy()
        o.parent = new_parent
        o.matrix_parent_inverse = Matrix.Identity(4)
        o.matrix_world = mw

    # The lamps made by split_props() have no evaluated matrix_world until the view layer updates.
    bpy.context.view_layer.update()
    lamps = [o for o in bpy.data.objects if o.name.startswith("StreetLamp_")]
    for o in list(bpy.data.objects):
        if o.name.startswith("LIGHT_Street_") and lamps:
            p = o.matrix_world.translation
            lamp = min(lamps, key=lambda l: (l.matrix_world.translation.xy - p.xy).length)
            keep_world(o, lamp)
        elif o.name.startswith("LIGHT_House_"):
            house = bpy.data.objects.get("House_" + o.name.split("_")[2])
            if house is not None:
                keep_world(o, house)


split_props()
reparent_lights()
bpy.ops.wm.save_mainfile()
print("Saved", bpy.data.filepath)
