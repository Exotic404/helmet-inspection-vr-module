"""INS-01 handheld 3D laser scanner (Blender 5.x, headless bpy).

Replaces the pistol-shaped "ray gun" with a handheld metrology scanner: a wide stereo head with two
toed-in cameras in blue LED rings either side of a cross-laser projector, a status display facing the
user, and an over-moulded grip below. Authored directly in the scanner's Unity local coordinates
(x right, y up, z = beam direction, metres); the projector exit sits on the authored beam origin at
(0, 0, 0.085). Exported as one merged mesh per material (JSON) for ScannerAndDisplayPass.cs.

    python Tools/ScannerArt/build_scanner.py --out Assets/HelmetInspection/ArtRefresh/Source \
        --blend ArtSource/Scanner/HandheldScanner.blend [--preview ArtSource/Scanner/HandheldScanner-preview.png]
"""
import json
import math
import os
import sys

import bpy
import bmesh
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
ARG = lambda k, d=None: sys.argv[sys.argv.index(k) + 1] if k in sys.argv else d
OUT = ARG("--out", os.path.join(HERE, "Export"))
PANELS = json.load(open(os.path.join(HERE, "..", "WorkshopArt", "panels_atlas.json")))["uv"]

# material -> box-projection tile (m). Textured ones reuse the workshop's paint / rubber / brushed sets.
MATS = {"Shell": 0.25, "Rubber": 0.2, "Metal": 0.15, "Accent": 0.25, "Glass": 1.0, "Emitter": 1.0,
        "Display": 1.0, "Badge": 1.0}
PARTS = []
PROJECTOR_Z = 0.085


def _finish(bm, mat, uv_mode="box", smooth_angle=40.0):
    tile = MATS[mat]
    uv = bm.loops.layers.uv.verify()
    if uv_mode == "box":
        for f in bm.faces:
            n = f.normal
            ax = max(range(3), key=lambda i: abs(n[i]))
            for l in f.loops:
                p = l.vert.co
                l[uv].uv = ((p.z, p.y) if ax == 0 else (p.x, p.z) if ax == 1 else (p.x, p.y))
                l[uv].uv = (l[uv].uv[0] / tile + 0.37, l[uv].uv[1] / tile + 0.21)
    me = bpy.data.meshes.new(mat)
    bm.to_mesh(me)
    bm.free()
    for p in me.polygons:
        p.use_smooth = True
    me.set_sharp_from_angle(angle=math.radians(smooth_angle))
    ob = bpy.data.objects.new(mat, me)
    bpy.context.scene.collection.objects.link(ob)
    PARTS.append((mat, ob))
    return ob


def _xform(bm, center, yaw=0.0, pitch=0.0, roll=0.0):
    rot = (Matrix.Rotation(math.radians(yaw), 4, "Y") @ Matrix.Rotation(math.radians(pitch), 4, "X")
           @ Matrix.Rotation(math.radians(roll), 4, "Z"))
    bmesh.ops.transform(bm, matrix=Matrix.Translation(Vector(center)) @ rot, verts=bm.verts)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)


def box(mat, center, size, bevel=0.003, segs=2, yaw=0.0, pitch=0.0, roll=0.0, smooth=40.0):
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    bmesh.ops.scale(bm, vec=Vector(size), verts=bm.verts)
    if bevel > 0:
        b = min(bevel, min(size) * 0.48)
        bmesh.ops.bevel(bm, geom=list(bm.edges) + list(bm.verts), offset=b, segments=segs,
                        profile=0.5, affect="EDGES", clamp_overlap=True)
    _xform(bm, center, yaw, pitch, roll)
    return _finish(bm, mat, smooth_angle=smooth)


def cyl(mat, center, radius, length, segs=24, bevel=0.0, radius2=None, yaw=0.0, pitch=0.0):
    """Cylinder along local +z (the beam axis) before yaw / pitch."""
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=True, cap_tris=False, segments=segs, radius1=radius,
                          radius2=radius if radius2 is None else radius2, depth=length)
    if bevel > 0:
        edges = [e for e in bm.edges if len(e.link_faces) == 2 and
                 abs(e.link_faces[0].normal.dot(e.link_faces[1].normal)) < 0.5]
        bmesh.ops.bevel(bm, geom=edges, offset=bevel, segments=2, profile=0.5, affect="EDGES", clamp_overlap=True)
    _xform(bm, center, yaw, pitch)
    return _finish(bm, mat, smooth_angle=50)


def ring(mat, center, r_in, r_out, depth, segs=32, yaw=0.0):
    """Flat annulus with a little depth (LED ring / lens bezel), facing +z."""
    bm = bmesh.new()
    rings = []
    for r, z in ((r_out, depth / 2), (r_in, depth / 2), (r_in, -depth / 2), (r_out, -depth / 2)):
        rings.append([bm.verts.new((r * math.cos(2 * math.pi * i / segs), r * math.sin(2 * math.pi * i / segs), z))
                      for i in range(segs)])
    for a in range(4):
        b = (a + 1) % 4
        for i in range(segs):
            j = (i + 1) % segs
            bm.faces.new((rings[a][i], rings[a][j], rings[b][j], rings[b][i]))
    _xform(bm, center, yaw)
    return _finish(bm, mat, smooth_angle=30)


def quad(mat, center, w, h, uvrect, pitch=0.0, yaw=0.0, facing=-1):
    """Decal quad. facing=-1 looks back toward the user (-z), +1 forward, 2 = up (top face)."""
    bm = bmesh.new()
    hw, hh = w / 2, h / 2
    if facing == 2:  # on a top face, text reads from behind the scanner
        pts = [(-hw, 0, -hh), (-hw, 0, hh), (hw, 0, hh), (hw, 0, -hh)]
    else:
        pts = [(-hw, -hh, 0), (-hw, hh, 0), (hw, hh, 0), (hw, -hh, 0)]
        if facing == 1:
            pts = [(-x, y, z) for x, y, z in pts]
    vs = [bm.verts.new(p) for p in pts]
    f = bm.faces.new(vs)
    uv = bm.loops.layers.uv.verify()
    u0, v0, u1, v1 = uvrect
    for l, t in zip(f.loops, [(u0, v0), (u0, v1), (u1, v1), (u1, v0)]):
        l[uv].uv = t
    rot = Matrix.Rotation(math.radians(yaw), 4, "Y") @ Matrix.Rotation(math.radians(pitch), 4, "X")
    bmesh.ops.transform(bm, matrix=Matrix.Translation(Vector(center)) @ rot, verts=bm.verts)
    bm.normal_update()
    return _finish(bm, mat, uv_mode="explicit", smooth_angle=5)


# ------------------------------------------------------------------ model
def head():
    # wide stereo head: 15.2 cm baseline housing, soft industrial radii
    box("Shell", (0, 0.0, 0.062), (0.150, 0.052, 0.046), bevel=0.013, segs=4)
    # recessed dark front fascia between the optics
    box("Glass", (0, 0.0, 0.0842), (0.116, 0.030, 0.003), bevel=0.0012, segs=2)
    # rubber end bumpers
    for sx in (-1, 1):
        box("Rubber", (sx * 0.0735, 0.0, 0.062), (0.009, 0.056, 0.049), bevel=0.0042, segs=3)
    # orange top stripe (same accent as the training-centre banner)
    box("Accent", (0, 0.0262, 0.067), (0.104, 0.002, 0.008), bevel=0.0008, segs=1)
    # stereo cameras, toed in 7 degrees toward ~35 cm stand-off
    for sx in (-1, 1):
        cx = sx * 0.050
        yaw = -sx * 7.0
        cyl("Metal", (cx, 0.0, 0.0868), 0.0140, 0.006, segs=28, bevel=0.0008, yaw=yaw)
        cyl("Glass", (cx, 0.0, 0.0905), 0.0088, 0.002, segs=24, yaw=yaw)
        cyl("Metal", (cx, 0.0, 0.0889), 0.0094, 0.0026, segs=24, yaw=yaw)  # lens barrel lip
        ring("Emitter", (cx, 0.0, 0.0902), 0.0104, 0.0128, 0.0012, segs=32, yaw=yaw)
        # tiny IR emitters above / below each camera
        for sy in (-1, 1):
            cyl("Emitter", (cx, sy * 0.0185, 0.0855), 0.0018, 0.0012, segs=10)
    # cross-laser projector on the beam axis
    box("Metal", (0, 0.0, 0.0858), (0.026, 0.017, 0.0026), bevel=0.001, segs=2)
    box("Glass", (0, 0.0, 0.0874), (0.019, 0.011, 0.0012), bevel=0.0005, segs=1)
    box("Emitter", (0, 0.0, 0.0882), (0.0105, 0.0016, 0.0006), bevel=0.0, segs=1)
    box("Emitter", (0, 0.0, 0.0882), (0.0016, 0.0074, 0.0006), bevel=0.0, segs=1)
    # printed badge on the top face, readable from the user's side
    quad("Badge", (0, 0.0262, 0.050), 0.060, 0.015, PANELS["scanner_badge"], facing=2)


def body_and_display():
    # central housing behind the head: carries the status display and the grip
    box("Shell", (0, -0.003, 0.030), (0.064, 0.044, 0.044), bevel=0.012, segs=4)
    # display bezel + screen on the back, tilted 22 degrees up toward the user's eyes
    tilt = 22.0
    n = Vector((0, math.sin(math.radians(tilt)), -math.cos(math.radians(tilt))))
    c = Vector((0, 0.001, 0.0048))
    box("Rubber", tuple(c), (0.056, 0.032, 0.004), bevel=0.0015, segs=2, pitch=tilt)
    quad("Display", tuple(c + n * 0.00215), 0.048, 0.024, PANELS["scanner_display"], pitch=tilt)
    # two soft keys under the display
    for sx in (-1, 1):
        k = c + Vector((sx * 0.012, -0.024, 0.006))
        cyl("Rubber", tuple(k), 0.0038, 0.003, segs=16, bevel=0.0008, pitch=tilt)


def grip():
    # over-moulded grip, raked back 14 degrees
    pitch = 14.0
    top = Vector((0, -0.024, 0.036))
    axis = Vector((0, -math.cos(math.radians(pitch)), -math.sin(math.radians(pitch))))
    L = 0.094
    c = top + axis * (L / 2)
    box("Shell", tuple(c), (0.028, L, 0.038), bevel=0.011, segs=4, pitch=-pitch)
    for sx in (-1, 1):  # rubber side panels with finger relief
        box("Rubber", tuple(c + Vector((sx * 0.0128, 0, 0))), (0.0036, L * 0.70, 0.026), bevel=0.0016, segs=2,
            pitch=-pitch)
    # scan trigger (rocker) on the front of the grip, under the index finger
    t = top + axis * 0.020 + Vector((0, 0, 0.0195))
    box("Accent", tuple(t), (0.016, 0.022, 0.008), bevel=0.0035, segs=3, pitch=-pitch)
    # machined end cap and lanyard loop
    e = top + axis * L
    box("Rubber", tuple(e + Vector((0, 0.003, 0))), (0.0295, 0.009, 0.0395), bevel=0.0042, segs=3, pitch=-pitch)
    ring_c = e + Vector((0, -0.004, -0.016))
    ring("Metal", tuple(ring_c), 0.0045, 0.0065, 0.0025, segs=16, yaw=90)


# ------------------------------------------------------------------ export
def export():
    groups = {}
    for mat, ob in PARTS:
        groups.setdefault(mat, []).append(ob)
    out = {"version": 1, "coordinateSystem": "UnityLeftHandedYUp", "projector": [0, 0, PROJECTOR_Z], "meshes": []}
    total = 0
    for mat, obs in sorted(groups.items()):
        verts, norms, uvs, tris, index = [], [], [], [], {}
        for ob in obs:
            me = ob.data
            me.calc_loop_triangles()
            cn = me.corner_normals
            uvl = me.uv_layers.active.data
            for lt in me.loop_triangles:
                for li in lt.loops:
                    v = me.vertices[me.loops[li].vertex_index].co
                    n = cn[li].vector
                    t = uvl[li].uv
                    key = (round(v.x, 6), round(v.y, 6), round(v.z, 6), round(n.x, 3), round(n.y, 3), round(n.z, 3),
                           round(t.x, 4), round(t.y, 4))
                    i = index.get(key)
                    if i is None:
                        i = len(verts) // 3
                        index[key] = i
                        verts += [round(v.x, 6), round(v.y, 6), round(v.z, 6)]
                        norms += [round(n.x, 4), round(n.y, 4), round(n.z, 4)]
                        uvs += [round(t.x, 5), round(t.y, 5)]
                    tris.append(i)
        total += len(tris) // 3
        out["meshes"].append({"name": "Scanner_" + mat, "material": mat, "positions": verts, "normals": norms,
                              "uv": uvs, "triangles": tris})
    os.makedirs(OUT, exist_ok=True)
    json.dump(out, open(os.path.join(OUT, "HandheldScanner.mesh.json"), "w"), separators=(",", ":"))
    allv = [v.co for _, ob in PARTS for v in ob.data.vertices]
    mn = [min(v[i] for v in allv) for i in range(3)]
    mx = [max(v[i] for v in allv) for i in range(3)]
    print("scanner: %d meshes, %d triangles, bounds min %s max %s" % (len(groups), total,
          [round(a, 4) for a in mn], [round(a, 4) for a in mx]))


def preview(path):
    """Cycles turntable-style still (flipped horizontally so it matches Unity's left-handed view)."""
    from PIL import Image
    tex = os.path.join(HERE, "..", "WorkshopArt", "Textures")
    spec = {"Shell": ("Paint", (0.11, 0.12, 0.13), 0.5, 0), "Rubber": ("Rubber", (0.55, 0.55, 0.56), 0.75, 0),
            "Metal": ("Brushed", (0.75, 0.76, 0.78), 0.35, 1), "Accent": ("Paint", (0.92, 0.30, 0.05), 0.45, 0),
            "Glass": (None, (0.01, 0.012, 0.015), 0.06, 0), "Emitter": (None, (0.25, 0.6, 1.0), 0.3, 0),
            "Display": ("Panels", (1, 1, 1), 0.2, 0), "Badge": ("Panels", (1, 1, 1), 0.5, 0)}
    for mat, ob in PARTS:
        key = mat
        m = bpy.data.materials.get("pv_" + key)
        if m is None:
            m = bpy.data.materials.new("pv_" + key)
            m.use_nodes = True
            nt = m.node_tree
            b = nt.nodes["Principled BSDF"]
            t, tint, rough, metal = spec[key]
            tint = tuple(c ** 2.2 for c in tint)  # Unity colours are sRGB, Blender's are linear
            b.inputs["Roughness"].default_value = rough
            b.inputs["Metallic"].default_value = metal
            if t:
                it = nt.nodes.new("ShaderNodeTexImage")
                it.image = bpy.data.images.load(os.path.join(tex, f"T_WS_{t}_Albedo.png"))
                mix = nt.nodes.new("ShaderNodeMix")
                mix.data_type = "RGBA"
                mix.blend_type = "MULTIPLY"
                mix.inputs["Factor"].default_value = 1
                mix.inputs[7].default_value = (*tint, 1)
                nt.links.new(it.outputs["Color"], mix.inputs[6])
                nt.links.new(mix.outputs[2], b.inputs["Base Color"])
                if key == "Display":
                    nt.links.new(mix.outputs[2], b.inputs["Emission Color"])
                    b.inputs["Emission Strength"].default_value = 2.0
            else:
                b.inputs["Base Color"].default_value = (*tint, 1)
                if key == "Emitter":
                    b.inputs["Emission Color"].default_value = (*tint, 1)
                    b.inputs["Emission Strength"].default_value = 6.0
        ob.data.materials.append(m)
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = int(ARG("--samples", "48"))
    scene.cycles.use_denoising = True
    scene.render.resolution_x, scene.render.resolution_y = 1200, 900
    scene.render.film_transparent = False
    scene.view_settings.view_transform = "Standard"
    w = bpy.data.worlds.new("w")
    w.use_nodes = True
    w.node_tree.nodes["Background"].inputs[0].default_value = (0.20, 0.21, 0.22, 1)
    w.node_tree.nodes["Background"].inputs[1].default_value = 0.6
    scene.world = w
    for loc, energy, size in (((0.35, 0.45, -0.35), 22, 0.35), ((-0.4, 0.2, 0.3), 10, 0.5), ((0.0, -0.3, -0.4), 4, 0.6)):
        ld = bpy.data.lights.new("k", "AREA")
        ld.energy, ld.size = energy, size
        lo = bpy.data.objects.new("k", ld)
        scene.collection.objects.link(lo)
        lo.location = loc
        d = (Vector((0, -0.03, 0.05)) - Vector(loc)).normalized()
        lo.rotation_euler = d.to_track_quat("-Z", "Y").to_euler()
    shots = [("back", (0.26, 0.22, -0.30), (0, -0.035, 0.04)), ("front", (-0.24, 0.12, 0.42), (0, -0.035, 0.04))]
    paths = []
    for name, pos, tgt in shots:
        cd = bpy.data.cameras.new(name)
        cd.lens = 70
        cd.clip_start = 0.01
        cam = bpy.data.objects.new(name, cd)
        scene.collection.objects.link(cam)
        f = (Vector(tgt) - Vector(pos)).normalized()
        r = f.cross(Vector((0, 1, 0))).normalized()
        u = r.cross(f)
        cam.location = pos
        cam.rotation_mode = "QUATERNION"
        cam.rotation_quaternion = Matrix((r, u, -f)).transposed().to_quaternion()
        scene.camera = cam
        p = path.replace(".png", "_" + name + ".png")
        scene.render.filepath = p
        bpy.ops.render.render(write_still=True)
        Image.open(p).transpose(Image.FLIP_LEFT_RIGHT).save(p)
        paths.append(p)
    a, b = Image.open(paths[0]), Image.open(paths[1])
    sheet = Image.new("RGB", (a.width + b.width, a.height))
    sheet.paste(a, (0, 0))
    sheet.paste(b, (a.width, 0))
    sheet.save(path)


def main():
    for ob in list(bpy.data.objects):
        bpy.data.objects.remove(ob)
    head()
    body_and_display()
    grip()
    export()
    blend = ARG("--blend")
    if blend:
        os.makedirs(os.path.dirname(blend), exist_ok=True)
        bpy.ops.wm.save_as_mainfile(filepath=blend)
    if ARG("--preview"):
        preview(ARG("--preview"))


main()
