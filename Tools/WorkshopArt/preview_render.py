"""Cycles preview of Workshop.blend with textured materials and stand-ins for gameplay objects.
Scene coordinates are Unity's (y up); the image is flipped horizontally to match Unity's view."""
import math
import os
import sys

import bpy
from mathutils import Vector
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
TEX = os.path.join(HERE, "Textures")
argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
OUTDIR = argv[0] if argv else "/tmp/ws_preview"
SAMPLES = int(argv[1]) if len(argv) > 1 else 48
os.makedirs(OUTDIR, exist_ok=True)
bpy.ops.wm.open_mainfile(filepath=os.path.join(HERE, "Workshop.blend"))

# material key -> (albedo texture or None, tint, roughness, metallic, emission strength, normal texture)
SPEC = {
    "Concrete": ("Concrete", (1, 1, 1), 0.55, 0, 0),
    "BlockWall": ("BlockWall", (1, 1, 1), 0.68, 0, 0),
    "PaintGraphite": ("Paint", (0.16, 0.17, 0.18), 0.45, 0, 0),
    "PaintLight": ("Paint", (0.72, 0.73, 0.72), 0.45, 0, 0),
    "PaintOrange": ("Paint", (0.95, 0.33, 0.06), 0.42, 0, 0),
    "PaintYellow": ("Paint", (0.95, 0.68, 0.06), 0.45, 0, 0),
    "PaintRed": ("Paint", (0.70, 0.06, 0.05), 0.4, 0, 0),
    "Cardboard": ("Paint", (0.58, 0.43, 0.27), 0.8, 0, 0),
    "Brushed": ("Brushed", (0.75, 0.76, 0.77), 0.4, 1, 0),
    "Rubber": ("Rubber", (1, 1, 1), 0.7, 0, 0),
    "Wood": ("Wood", (1, 1, 1), 0.45, 0, 0),
    "Pegboard": ("Pegboard", (1, 1, 1), 0.6, 0, 0),
    "Hazard": ("Hazard", (1, 1, 1), 0.5, 0, 0),
    "Corrugated": ("Corrugated", (0.70, 0.71, 0.72), 0.5, 0, 0),
    "Emissive": (None, (1, 0.97, 0.9), 0.5, 0, 6.0),
    "Signs": ("Signs", (1, 1, 1), 0.6, 0, 0),
    "SignsLit": ("Signs", (1, 1, 1), 0.3, 0, 1.5),
    "GlossBlack": (None, (0.03, 0.03, 0.035), 0.15, 0, 0),
    "ShellWhite": (None, (0.85, 0.85, 0.83), 0.2, 0, 0),
    "ShellBlue": (None, (0.08, 0.22, 0.5), 0.2, 0, 0),
    "Panels": ("Panels", (1, 1, 1), 0.6, 0, 0),
    "PanelsLit": ("Panels", (1, 1, 1), 0.45, 0, 0.6),
}


def make_mat(key):
    tex, tint, rough, metal, emis = SPEC[key]
    m = bpy.data.materials.new(key)
    m.use_nodes = True
    nt = m.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    bsdf.inputs["Roughness"].default_value = rough
    bsdf.inputs["Metallic"].default_value = metal
    if tex:
        alb = os.path.join(TEX, f"T_WS_{tex}_Albedo.png")
        it = nt.nodes.new("ShaderNodeTexImage")
        it.image = bpy.data.images.load(alb)
        mix = nt.nodes.new("ShaderNodeMixRGB")
        mix.blend_type = "MULTIPLY"
        mix.inputs[0].default_value = 1
        mix.inputs[2].default_value = (*tint, 1)
        nt.links.new(it.outputs["Color"], mix.inputs[1])
        nt.links.new(mix.outputs[0], bsdf.inputs["Base Color"])
        nrm = os.path.join(TEX, f"T_WS_{tex}_Normal.png")
        if os.path.exists(nrm):
            nimg = nt.nodes.new("ShaderNodeTexImage")
            nimg.image = bpy.data.images.load(nrm)
            nimg.image.colorspace_settings.name = "Non-Color"
            nm = nt.nodes.new("ShaderNodeNormalMap")
            nt.links.new(nimg.outputs["Color"], nm.inputs["Color"])
            nt.links.new(nm.outputs["Normal"], bsdf.inputs["Normal"])
        if emis:
            nt.links.new(mix.outputs[0], bsdf.inputs["Emission Color"])
            bsdf.inputs["Emission Strength"].default_value = emis
    else:
        bsdf.inputs["Base Color"].default_value = (*tint, 1)
        if emis:
            bsdf.inputs["Emission Color"].default_value = (*tint, 1)
            bsdf.inputs["Emission Strength"].default_value = emis
    return m


mats = {k: make_mat(k) for k in SPEC}
for ob in bpy.data.objects:
    if ob.type == "MESH":
        key = ob.name.split(".")[0]
        ob.data.materials.clear()
        ob.data.materials.append(mats[key])


def solid(name, color, rough=0.5, emit=0.0):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (*color, 1)
    b.inputs["Roughness"].default_value = rough
    if emit:
        b.inputs["Emission Color"].default_value = (*color, 1)
        b.inputs["Emission Strength"].default_value = emit
    return m


def add_box(name, c, s, mat):
    bpy.ops.mesh.primitive_cube_add(size=1, location=c)
    o = bpy.context.active_object
    o.scale = s
    o.data.materials.append(mat)
    return o


navy = solid("navy", (0.03, 0.05, 0.07), 0.4, 0.4)
# The live canvases are text only now; a few stand-in lines show where their text lands.
def stand_in_text(txt, pos, size, color, emit=3.0):
    bpy.ops.object.text_add(location=pos)
    o = bpy.context.active_object
    o.data.body = txt
    o.data.size = size
    o.data.materials.append(solid("txt", color, 0.5, emit))
    return o


stand_in_text("LISTEN AND FOLLOW", (-1.006 - 0.425, 1.54 + 0.34, 2.388), 0.032, (0.94, 0.70, 0.08))
stand_in_text("Helmet inspection", (-1.006 - 0.425, 1.54 + 0.22, 2.388), 0.055, (0.93, 0.93, 0.93))
stand_in_text("QA FINDINGS  00 / 10", (1.421 - 0.425, 1.55 + 0.34, 2.388), 0.04, (0.94, 0.70, 0.08))
stand_in_text("MODULE 1  /  HELMET DEFECT INSPECTION", (-0.84, 2.49, 2.388), 0.07, (0.93, 0.93, 0.93))
add_box("plinth", (0.2, 1.31, 2.385), (0.72, 0.54, 0.026), solid("plinth", (0.1, 0.1, 0.1)))
for x, col in ((0.035, (0.1, 0.7, 0.2)), (0.365, (0.75, 0.1, 0.1))):
    bpy.ops.mesh.primitive_uv_sphere_add(radius=0.07, location=(x, 1.30, 2.36))
    bpy.context.active_object.data.materials.append(solid("btn", col, 0.3))
helmet = solid("helmet", (0.45, 0.02, 0.02), 0.12)
for x in (-0.45, 0.45):
    bpy.ops.mesh.primitive_uv_sphere_add(radius=0.14, location=(x, 1.08, 0.6))
    o = bpy.context.active_object
    o.scale = (1, 0.9, 1.15)
    o.data.materials.append(helmet)
    bpy.ops.mesh.primitive_cylinder_add(radius=0.06, depth=0.10, location=(x, 0.90, 0.6), rotation=(math.radians(90), 0, 0))
    bpy.context.active_object.data.materials.append(solid("stand", (0.03, 0.03, 0.03)))

# lights (y-up world): area lights under the linear fixtures, spots over stations
for x in (-0.9, 0.9):
    bpy.ops.object.light_add(type="AREA", location=(x, 2.64, -0.2), rotation=(math.radians(-90), 0, 0))
    L = bpy.context.active_object
    L.data.shape = "RECTANGLE"
    L.data.size, L.data.size_y = 0.1, 3.2
    L.data.energy = 260
    L.data.color = (1.0, 0.95, 0.88)
for x in (-0.75, 0.75):
    bpy.ops.object.light_add(type="SPOT", location=(x, 2.40, 0.32), rotation=(math.radians(-90), 0, 0))
    S = bpy.context.active_object
    S.data.energy = 60
    S.data.spot_size = math.radians(60)
    S.data.color = (1.0, 0.97, 0.92)

scene = bpy.context.scene
scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.samples = SAMPLES
scene.cycles.use_denoising = True
scene.cycles.max_bounces = 4
scene.render.resolution_x, scene.render.resolution_y = 1100, 825
scene.view_settings.view_transform = "Standard"
scene.view_settings.exposure = 0.0
scene.world = bpy.data.worlds.new("w")
scene.world.color = (0.0, 0.0, 0.0)


def shoot(name, pos, target, vfov):
    cam_data = bpy.data.cameras.new(name)
    cam_data.sensor_fit = "VERTICAL"
    cam_data.angle_y = math.radians(vfov)
    cam_data.clip_start = 0.03
    cam = bpy.data.objects.new(name, cam_data)
    scene.collection.objects.link(cam)
    cam.location = pos
    from mathutils import Matrix
    f = (Vector(target) - Vector(pos)).normalized()
    r = f.cross(Vector((0, 1, 0))).normalized()
    u = r.cross(f)
    m = Matrix((r, u, -f)).transposed()
    cam.rotation_mode = "QUATERNION"
    cam.rotation_quaternion = m.to_quaternion()
    scene.camera = cam
    path = os.path.join(OUTDIR, name + ".png")
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    Image.open(path).transpose(Image.FLIP_LEFT_RIGHT).save(path)


views = {
    "arrival": ((0, 1.68, -1.72), (0, 1.35, 0.85), 76),
    "workbench": ((-1.70, 1.56, -0.55), (0, 1.12, 0.72), 72),
    "left": ((1.2, 1.6, -0.4), (-2.4, 1.3, 0.6), 72),
    "right": ((-1.1, 1.6, -0.6), (2.4, 1.3, 0.4), 72),
    "behind": ((0.2, 1.6, 1.4), (-0.5, 1.2, -2.4), 72),
    "backwall": ((0.15, 1.75, -0.6), (0.15, 1.95, 2.4), 62),
}
pick = argv[2].split(",") if len(argv) > 2 else list(views)
for n in pick:
    shoot(n, *views[n])
print("done")
