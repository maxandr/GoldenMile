"""Repeatable Irish pub dressing; preserves gameplay furniture and markers.

Run against GoldenMileTown.blend, then export_town_fbx.py and Build Town Scene.
"""
import os
import sys
import math
import bpy
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import toon
import mesh_cleanup

for obj in list(bpy.data.objects):
    if obj.name.startswith('IrishPub_'):
        bpy.data.objects.remove(obj, do_unlink=True)
parent = bpy.data.objects['Decor']

def save(part, name):
    obj = bpy.data.objects.new('IrishPub_' + name, part.mesh('IrishPub_' + name))
    bpy.context.collection.objects.link(obj)
    obj.parent = parent
    return obj

def box(p, x, y, z, w, d, h, mat):
    p.rbox((x-w/2,y-d/2,z-h/2),(x+w/2,y+d/2,z+h/2),mat,bevel=.025)

def shamrock(p, x, y, z, size):
    for dx,dz in [(-.55,0),(.55,0),(0,.7)]:
        p.blob((x+dx*size,y,z+dz*size),size*.57,'M_Brass',subdiv=2,wobble=0,scale=(1,.18,1))
    p.cyl((x,y,z-size*.8),(x,y,z),size*.12,'M_Brass')

p=toon.Part()
box(p,0,26.1,3.55,5.0,.18,.83,'M_Brass')
box(p,0,25.98,3.55,4.85,.12,.69,'M_DoorGreen')
shamrock(p,-2.1,25.89,3.52,.22)
shamrock(p,2.1,25.89,3.52,.22)
save(p,'Sign')
curve=bpy.data.curves.new('IrishPub_Lettering','FONT')
curve.body='IRISH PUB'
curve.align_x='CENTER'
curve.size=.56
curve.extrude=.012
curve.bevel_depth=.004
obj=bpy.data.objects.new('IrishPub_Lettering',curve)
bpy.context.collection.objects.link(obj)
obj.parent=parent
obj.location=(0,25.88,3.34)
obj.rotation_euler=(math.pi/2,0,0)
curve.materials.append(bpy.data.materials['M_Brass'])
bpy.context.view_layer.objects.active=obj
obj.select_set(True)
bpy.ops.object.convert(target='MESH')
mesh_cleanup.clean(obj)

p=toon.Part()
for i in range(7):
    x=(i-3)*.94
    box(p,x,23.805,.68,.82,.06,.65,'M_DoorGreen')
    for dx in [-.41,.41]:
        box(p,x+dx,23.76,.68,.035,.03,.66,'M_Brass')
    shamrock(p,x,23.75,.67,.15)
save(p,'CounterPanels')
p=toon.Part()
for row in range(9):
    for col in range(18):
        x=-4.9+col*.56+(row%2)*.28
        if x>5: continue
        box(p,x,26.67,1.55+row*.255,.53,.08,.23,['M_BrickRed','M_BrickBrown','M_BrickOrange'][(row+col)%3])
save(p,'Brickwork')
p=toon.Part()
for x in [-4.5,4.5]:
    for k in range(15):
        z=3.8-k*.095
        p.blob((x+.15*math.sin(k*1.8),26.05,z),.13,'M_Plant',subdiv=1,wobble=.1,scale=(1,.4,.7))
save(p,'TrailingPlants')
# Only the bar's upholstery is recoloured; shared town palette stays intact.
for obj in bpy.data.objects:
    if obj.type=='MESH' and any(t in obj.name for t in ['Stool','Chair','Wainscot']):
        for slot in obj.material_slots:
            if slot.material and slot.material.name in ['M_RedFabric','M_WoodDark']:
                slot.material=bpy.data.materials['M_DoorGreen']
bpy.ops.wm.save_as_mainfile(filepath=bpy.data.filepath)
print('Irish pub dressing complete')
