"""Build a standalone GoldenMile tree and a lit preview.

Run: blender -b --python Art/Blender/make_tree.py
Uses the town palette and shared mesh cleanup; does not rebuild the town.
"""
import json
import math
import os
import sys

import bpy
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
sys.path.insert(0, HERE)
import toon
import mesh_cleanup


def material(name, color):
    mat = bpy.data.materials.new(name)
    mat.diffuse_color = (*color, 1)
    mat.use_nodes = True
    shader = mat.node_tree.nodes.get('Principled BSDF')
    shader.inputs['Base Color'].default_value = (*color, 1)
    shader.inputs['Roughness'].default_value = 0.85
    return mat


def linear(c):
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4


def object_from_part(part, name, collection):
    obj = bpy.data.objects.new(name, part.mesh(name + '_Mesh'))
    collection.objects.link(obj)
    return obj


def tube(part, points, radii, mat):
    for a, b, ra, rb in zip(points, points[1:], radii, radii[1:]):
        part.cyl(a, b, ra, mat, seg=12, r2=rb)
    for point, radius in zip(points[1:-1], radii[1:-1]):
        part.blob(point, radius, mat, subdiv=2, wobble=0)


def build():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.name = 'GoldenMile Tree'
    tree_collection = bpy.data.collections.new('Tree Asset')
    scene.collection.children.link(tree_collection)
    studio = bpy.data.collections.new('Preview Studio')
    scene.collection.children.link(studio)
    with open(os.path.join(ROOT, 'Assets/Art/Town/Town_palette.json')) as f:
        palette = {m['name']: m for m in json.load(f)['materials']}
    for name in ('M_Trunk', 'M_Tree', 'M_TreeDark', 'M_TreeLight'):
        material(name, [linear(c) for c in palette[name]['color'][:3]])

    wood = toon.Part()
    tube(wood, [(0, 0, 0), (0.02, 0, 0.25), (-0.1, 0.03, 1.1),
                (0.05, 0, 2.05), (0.22, 0.08, 2.9), (0.12, 0.15, 3.9)],
         [0.4, 0.29, 0.24, 0.22, 0.15, 0.055], 'M_Trunk')
    for i in range(5):
        a = i * math.tau / 5 + 0.2
        tube(wood, [(0, 0, 0.34), (0.32 * math.cos(a), 0.32 * math.sin(a), 0.13),
                    (0.63 * math.cos(a), 0.63 * math.sin(a), 0.035)],
             [0.2, 0.13, 0.025], 'M_Trunk')
    for points, radii in [
        ([(0, 0, 1.8), (-0.5, 0, 2.3), (-0.95, 0.08, 2.7), (-1.3, 0.12, 3.4)], [.2, .16, .1, .035]),
        ([(0.13, 0, 2.35), (0.65, -.15, 2.75), (1.1, -.2, 3.5)], [.17, .12, .035]),
        ([(0.05, 0.04, 2.1), (0.05, .6, 2.7), (-.25, 1, 3.6)], [.17, .12, .035]),
        ([(0.2, .08, 2.85), (.2, -.5, 3.2), (.1, -.8, 3.7)], [.12, .08, .025]),
    ]:
        tube(wood, points, radii, 'M_Trunk')
    trunk = object_from_part(wood, 'Tree_Trunk', tree_collection)
    bpy.context.view_layer.objects.active = trunk
    trunk.select_set(True)
    remesh = trunk.modifiers.new('Joined branch junctions', 'REMESH')
    remesh.mode = 'VOXEL'
    remesh.voxel_size = .045
    bpy.ops.object.modifier_apply(modifier=remesh.name)
    smooth = trunk.modifiers.new('Soft bark silhouette', 'SMOOTH')
    smooth.factor = 1.0
    smooth.iterations = 3
    bpy.ops.object.modifier_apply(modifier=smooth.name)
    decimate = trunk.modifiers.new('Game mesh', 'DECIMATE')
    decimate.ratio = .35
    bpy.ops.object.modifier_apply(modifier=decimate.name)
    for face in trunk.data.polygons:
        face.use_smooth = True
    mesh_cleanup.clean(trunk)

    leaves = toon.Part()
    # Overlapping, asymmetrical masses form a broad crown with a readable scalloped edge.
    clumps = [
        ((-.95, .12, 3.35), .9, (1.15, .95, .83), 'M_TreeDark'),
        ((.85, .1, 3.55), 1.02, (1.08, .95, .86), 'M_Tree'),
        ((-.15, .75, 3.75), 1.1, (1.05, .9, .95), 'M_Tree'),
        ((.0, -.55, 3.65), 1.02, (1.15, .85, .85), 'M_Tree'),
        ((-.6, .0, 4.15), 1.08, (1.02, .94, .86), 'M_Tree'),
        ((.45, .1, 4.35), 1.0, (1.02, .93, .95), 'M_TreeLight'),
        ((-1.35, -.15, 3.65), .62, (1.0, .9, .9), 'M_Tree'),
        ((1.35, -.18, 3.78), .62, (1.0, .95, .88), 'M_Tree'),
        ((-.6, -.7, 4.0), .68, (1.12, .85, .8), 'M_TreeLight'),
        ((.55, -.68, 4.1), .66, (1.12, .85, .8), 'M_Tree'),
    ]
    for i, (center, radius, scale, mat) in enumerate(clumps):
        leaves.blob(center, radius, mat, subdiv=3, wobble=.2, seed=31+i*7, scale=scale)
    crown = object_from_part(leaves, 'Tree_Canopy', tree_collection)
    root = bpy.data.objects.new('Tree', None)
    tree_collection.objects.link(root)
    trunk.parent = crown.parent = root
    root['description'] = 'GoldenMile stylized street tree; bottom-center pivot; metres.'

    material('Preview_Ground', (.085, .105, .09))
    ground = toon.Part()
    ground.rbox((-200, -200, -.15), (200, 200, -.06), 'Preview_Ground', bevel=0)
    object_from_part(ground, 'Preview_Ground', studio)
    camera_data = bpy.data.cameras.new('Preview_Camera')
    camera = bpy.data.objects.new('Preview_Camera', camera_data)
    studio.objects.link(camera)
    camera.location = (7, -11, 6.2)
    camera.rotation_euler = (Vector((0, 0, 2.55)) - camera.location).to_track_quat('-Z', 'Y').to_euler()
    camera_data.type = 'ORTHO'
    camera_data.ortho_scale = 6.7
    scene.camera = camera
    for name, position, power, size, color in [
        ('Warm_Key', (-3, -4, 8), 1800, 5, (1, .83, .62)),
        ('Soft_Fill', (5, -1, 5), 950, 5, (.72, .85, 1)),
        ('Sun_Rim', (0, 5, 7), 2000, 4, (1, .9, .65)),
    ]:
        light_data = bpy.data.lights.new(name, 'AREA')
        light_data.energy, light_data.shape, light_data.size = power, 'DISK', size
        light_data.color = color
        light = bpy.data.objects.new(name, light_data)
        studio.objects.link(light)
        light.location = position
        light.rotation_euler = (Vector((0, 0, 2.5)) - light.location).to_track_quat('-Z', 'Y').to_euler()
    scene.world = bpy.data.worlds.new('Tree_Studio_World')
    scene.world.use_nodes = True
    scene.world.node_tree.nodes['Background'].inputs[0].default_value = (.16, .2, .25, 1)
    scene.world.node_tree.nodes['Background'].inputs[1].default_value = .4
    scene.render.engine = 'CYCLES'
    scene.cycles.samples = 32
    scene.cycles.use_denoising = True
    scene.render.resolution_x = 1000
    scene.render.resolution_y = 1000
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = 'PNG'
    scene.render.filepath = os.path.join(HERE, 'Tree_preview.png')
    for obj in scene.objects:
        obj.select_set(False)
    trunk.select_set(True)
    crown.select_set(True)
    bpy.context.view_layer.objects.active = trunk
    for screen in bpy.data.screens:
        for area in screen.areas:
            if area.type == 'VIEW_3D':
                area.spaces.active.region_3d.view_location = (0, 0, 2.5)
                area.spaces.active.region_3d.view_distance = 8
                area.spaces.active.region_3d.view_rotation = camera.rotation_euler.to_quaternion()
                area.spaces.active.shading.type = 'MATERIAL'
    triangles = sum(len(p.vertices)-2 for o in (trunk, crown) for p in o.data.polygons)
    print('TREE_TRIANGLES:', triangles)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, 'Tree.blend'))
    bpy.ops.render.render(write_still=True)


if __name__ == '__main__':
    build()
