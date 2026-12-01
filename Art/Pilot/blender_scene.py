"""Run with Blender 4.5 LTS in background mode; all textures are packed."""
import json
import math
import sys
from pathlib import Path
import bpy

sys.path.insert(0, str(Path(__file__).resolve().parent))
from art_paths import SPARXIE, WAVE

rig = json.loads((WAVE / "Wave.json").read_text())
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.name = "Wave | original portrait"
scene.render.engine = "CYCLES"
scene.cycles.samples = 1
scene.render.film_transparent = True
scene.view_settings.view_transform = "Standard"
scene.render.resolution_x,scene.render.resolution_y = 1024,1536
scene.render.resolution_percentage = 100
scene.render.image_settings.color_mode = "RGBA"
scene.render.fps = 50
scene.frame_start,scene.frame_end = 1,121
camera = bpy.data.objects.new("Portrait Camera",bpy.data.cameras.new("Orthographic"))
scene.collection.objects.link(camera)
camera.location = (5.12,-7.68,25)
camera.data.type = "ORTHO"
camera.data.ortho_scale = 15.36
scene.camera = camera


def collection(name):
    c = bpy.data.collections.new(name)
    scene.collection.children.link(c)
    return c


def animate(block, prop, keys, transform=lambda x:x, index=-1):
    if len(keys) == 1:
        if index < 0: setattr(block,prop,transform(keys[0][1]))
        else: getattr(block,prop)[index] = transform(keys[0][1])
        return
    for t,value in keys:
        val = transform(value)
        if index < 0: setattr(block,prop,val)
        else: getattr(block,prop)[index] = val
        block.keyframe_insert(data_path=prop, index=index, frame=1+t/20)
    owner = block.id_data
    curve = owner.animation_data.action.fcurves.find(block.path_from_id(prop),index=max(0,index))
    points = curve.keyframe_points
    for i,k in enumerate(points):
        k.interpolation = "BEZIER"
        k.handle_left_type = k.handle_right_type = "FREE"
        dx0 = 0 if i == 0 else k.co.x-points[i-1].co.x
        dx1 = 0 if i == len(points)-1 else points[i+1].co.x-k.co.x
        left = 0 if not dx0 else (k.co.y-points[i-1].co.y)/dx0
        right = 0 if not dx1 else (points[i+1].co.y-k.co.y)/dx1
        slope = 0 if left*right <= 0 else 2*left*right/(left+right)
        k.handle_left = (k.co.x-dx0/3,k.co.y-slope*dx0/3)
        k.handle_right = (k.co.x+dx1/3,k.co.y+slope*dx1/3)
    curve.update()


def plane(layer, filepath, target, depth):
    x0,y0,x1,y1 = layer["box"]
    px,py = layer["pivot"]
    axis = math.radians(layer["axis"])
    c,s = math.cos(axis),math.sin(axis)
    verts = []
    for x,y in [(x0,y1),(x1,y1),(x1,y0),(x0,y0)]:
        x,y = x-px,y-py
        verts.append(((c*x+s*y)/100,(s*x-c*y)/100,0))
    mesh = bpy.data.meshes.new(layer["name"])
    mesh.from_pydata(verts,[],[(0,1,2,3)]); mesh.update()
    uv = mesh.uv_layers.new()
    for loop,coords in zip(mesh.loops,[(0,0),(1,0),(1,1),(0,1)]):
        uv.data[loop.index].uv = coords
    obj = bpy.data.objects.new(layer["name"],mesh)
    target.objects.link(obj)
    obj.location.z = depth
    material = bpy.data.materials.new(layer["name"])
    material.use_nodes = True
    nt = material.node_tree
    nt.nodes.clear()
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = bpy.data.images.load(str(filepath),check_existing=True)
    tex.extension = "CLIP"
    emission = nt.nodes.new("ShaderNodeEmission")
    nt.links.new(tex.outputs["Color"],emission.inputs["Color"])
    alpha = nt.nodes.new("ShaderNodeMath"); alpha.operation = "MULTIPLY"
    nt.links.new(tex.outputs["Alpha"],alpha.inputs[0])
    mix = nt.nodes.new("ShaderNodeMixShader")
    nt.links.new(alpha.outputs[0],mix.inputs[0])
    nt.links.new(nt.nodes.new("ShaderNodeBsdfTransparent").outputs[0],mix.inputs[1])
    nt.links.new(emission.outputs[0],mix.inputs[2])
    nt.links.new(mix.outputs[0],nt.nodes.new("ShaderNodeOutputMaterial").inputs["Surface"])
    obj.data.materials.append(material)
    keys = layer["keys"]
    def col(i): return [(row[0],row[i]) for row in keys]
    animate(obj,"location",col(1),lambda x:x/100,0)
    animate(obj,"location",col(2),lambda y:-y/100,1)
    animate(obj,"rotation_euler",col(3),lambda a:-math.radians(layer["axis"]+a),2)
    animate(obj,"scale",col(4),index=0); animate(obj,"scale",col(5),index=1)
    animate(alpha.inputs[1],"default_value",col(6))
    return obj


parts = collection("Motion pieces")
home = collection("Exact standing art")
for i,layer in enumerate(rig["layers"]):
    plane(layer,WAVE/layer["file"],parts,.02*i)
plane(dict(name="Rest",pivot=(0,0),axis=0,box=(0,0,1024,1536),keys=[[0,0,0,0,1,1,1]]),
      SPARXIE/"Portraits"/"Standard"/rig["rest"],home,0)
moving = scene.view_layers[0]; moving.name = "Motion"
moving.layer_collection.children[home.name].exclude = True
still = scene.view_layers.new("Standing")
still.layer_collection.children[parts.name].exclude = True
scene.use_nodes = True
nt = scene.node_tree
nt.nodes.clear()
def rendered(layer):
    node = nt.nodes.new("CompositorNodeRLayers"); node.layer = layer
    return node
a,b = rendered(still.name),rendered(moving.name)
weight = nt.nodes.new("CompositorNodeValue"); weight.label = "Release / grip"
animate(weight.outputs[0],"default_value",rig["contact"])
mix = nt.nodes.new("CompositorNodeMixRGB")
nt.links.new(weight.outputs[0],mix.inputs[0])
nt.links.new(a.outputs["Image"],mix.inputs[1]); nt.links.new(b.outputs["Image"],mix.inputs[2])
# Mix alpha independently so semi-transparent silhouettes interpolate exactly.
mask = nt.nodes.new("CompositorNodeMixRGB")
nt.links.new(weight.outputs[0],mask.inputs[0])
nt.links.new(a.outputs["Alpha"],mask.inputs[1]); nt.links.new(b.outputs["Alpha"],mask.inputs[2])
out = nt.nodes.new("CompositorNodeSetAlpha"); out.mode = "REPLACE_ALPHA"
nt.links.new(mix.outputs[0],out.inputs[0]); nt.links.new(mask.outputs[0],out.inputs[1])
nt.links.new(out.outputs[0],nt.nodes.new("CompositorNodeComposite").inputs[0])
for ms,name in [(0,"握表"),(185,"松手"),(520,"抬手"),(720,"挥手一"),(1150,"挥手二"),(1730,"收势"),(2220,"握稳")]:
    scene.timeline_markers.new(name,frame=round(1+ms/20))
scene.frame_set(37)
for screen in bpy.data.screens:
    for area in screen.areas:
        if area.type == "VIEW_3D":
            area.spaces.active.region_3d.view_perspective = "CAMERA"
            area.spaces.active.overlay.show_overlays = False
            area.spaces.active.shading.color_type = "TEXTURE"
bpy.ops.file.pack_all()
bpy.context.preferences.filepaths.save_version = 0
bpy.ops.wm.save_as_mainfile(filepath=str(SPARXIE/"Sources"/"wave"/"Wave.blend"),compress=True)
