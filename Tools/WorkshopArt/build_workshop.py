"""UPRAISE Module 1 - Workshop art pass (Blender 5.x, run headless with the bpy module).

Builds the automotive helmet-inspection workshop around the existing, unchanged gameplay layout
and exports one merged mesh per material as JSON (Unity coordinates, metres, Y up), which the Unity
editor installer converts into native Mesh assets with generated lightmap UVs.

Geometry is authored directly in Unity coordinates (x right, y up, z toward the back wall).
Because Unity is left-handed, exported triangles keep Blender's index order and are front-facing
in Unity.

Gameplay anchors this art respects (from HelmetDefectInspection.unity):
  room shell interior  x,z in [-2.44, 2.44], ceiling underside 2.97
  bench collider       top 0.85, x in [-0.8, 0.8], z in [0.2, 1.0], legs at x +-0.66, z 0.30 / 0.90
  side-table collider  top 0.715, x [1.82, 2.42], z [1.44, 2.44]
  cabinet collider     centre (-2.18, 0.82, 1.68), size (0.48, 1.64, 0.55)
  back-wall UI         canvases at z 2.39: header (0, 2.50) 1.9x0.22, start (-1.006, 1.54) 1.02x0.9,
                       findings (1.421, 1.55) 1.02x0.9; control plinth (0.2, 1.31) 0.72x0.54 at z 2.385
Nothing is placed in front of z = 2.395 inside those UI rectangles.
"""
import json
import math
import os
import sys

import bpy
import bmesh
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = sys.argv[sys.argv.index("--out") + 1] if "--out" in sys.argv else os.path.join(HERE, "Export")
os.makedirs(OUT, exist_ok=True)
ATLAS = json.load(open(os.path.join(HERE, "signs_atlas.json")))["uv"]
PANELS = json.load(open(os.path.join(HERE, "panels_atlas.json")))["uv"]  # make_panels.py

# material key -> box-projection tile size in metres (texture repeat length)
MATS = {
    "Concrete": 2.0, "BlockWall": 1.6, "PaintGraphite": 1.0, "PaintLight": 1.0, "PaintOrange": 1.0,
    "PaintYellow": 1.0, "PaintRed": 1.0, "Cardboard": 1.0, "Brushed": 0.5, "Rubber": 0.5, "Wood": 1.0,
    "Pegboard": 0.8, "Hazard": 0.5, "Corrugated": 1.0, "Emissive": 1.0, "Signs": 1.0, "SignsLit": 1.0,
    "GlossBlack": 1.0, "ShellWhite": 1.0, "ShellBlue": 1.0, "Panels": 1.0, "PanelsLit": 1.0,
}
PARTS = []  # (material, bpy object)
# Every part belongs to one movable item (one GameObject in Unity, one submesh per material).
# detail: few-cm trims that need a denser lightmap; solid: gets a BoxCollider (blocks walking);
# lm: lightmap scale.
# Inside an item, part(name) starts a separately selectable child object (a drawer, a tool, a marker...).
CUR = {"group": "Room", "item": "Shell", "part": "", "detail": False, "solid": False, "lm": 1.0}


def item(group, name, detail=False, solid=False, lm=1.0):
    CUR.update(group=group, item=name, part="", detail=detail, solid=solid, lm=lm)


def part(name):
    CUR["part"] = name

IX, IZ, CEIL = 2.44, 2.44, 2.965


# ------------------------------------------------------------------ primitives
def _finish(bm, mat, uv_mode="box", smooth_angle=35.0):
    tile = MATS[mat]
    uv = bm.loops.layers.uv.verify()
    if uv_mode == "box":
        for f in bm.faces:
            n = f.normal
            ax = max(range(3), key=lambda i: abs(n[i]))
            for l in f.loops:
                p = l.vert.co
                if ax == 0:
                    l[uv].uv = (p.z / tile, p.y / tile)
                elif ax == 1:
                    l[uv].uv = (p.x / tile, p.z / tile)
                else:
                    l[uv].uv = (p.x / tile, p.y / tile)
    me = bpy.data.meshes.new(mat)
    bm.to_mesh(me)
    bm.free()
    for p in me.polygons:
        p.use_smooth = True
    me.set_sharp_from_angle(angle=math.radians(smooth_angle))
    ob = bpy.data.objects.new(mat, me)
    bpy.context.scene.collection.objects.link(ob)
    for k in ("group", "item", "part", "detail", "solid", "lm"):
        ob[k] = CUR[k]
    PARTS.append((mat, ob))
    return ob


def box(mat, center, size, bevel=0.004, segs=1, yaw=0.0, pitch=0.0, roll=0.0):
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    bmesh.ops.scale(bm, vec=Vector(size), verts=bm.verts)
    if bevel > 0:
        b = min(bevel, min(size) * 0.45)
        bmesh.ops.bevel(bm, geom=list(bm.edges) + list(bm.verts), offset=b, segments=segs,
                        profile=0.5, affect="EDGES", clamp_overlap=True)
    rot = (Matrix.Rotation(math.radians(yaw), 4, "Y") @ Matrix.Rotation(math.radians(pitch), 4, "X")
           @ Matrix.Rotation(math.radians(roll), 4, "Z"))
    bmesh.ops.transform(bm, matrix=Matrix.Translation(Vector(center)) @ rot, verts=bm.verts)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return _finish(bm, mat)


def cyl(mat, center, radius, length, axis="y", segs=16, bevel=0.0, cap=True, radius2=None):
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=cap, cap_tris=False, segments=segs, radius1=radius,
                          radius2=radius if radius2 is None else radius2, depth=length)
    # created along Z; orient
    if axis == "y":
        m = Matrix.Rotation(math.radians(-90), 4, "X")
    elif axis == "x":
        m = Matrix.Rotation(math.radians(90), 4, "Y")
    else:
        m = Matrix.Identity(4)
    bmesh.ops.transform(bm, matrix=m, verts=bm.verts)
    if bevel > 0 and cap:
        edges = [e for e in bm.edges if len(e.link_faces) == 2 and
                 abs(e.link_faces[0].normal.dot(e.link_faces[1].normal)) < 0.5]
        bmesh.ops.bevel(bm, geom=edges, offset=bevel, segments=1, profile=0.5, affect="EDGES", clamp_overlap=True)
    bmesh.ops.translate(bm, vec=Vector(center), verts=bm.verts)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return _finish(bm, mat, smooth_angle=50)


def dome(mat, center, rx, ry, rz, segs=20, rings=8, yaw=0.0):
    """Half ellipsoid shell (helmet-shell prop / light shade), open at the bottom."""
    bm = bmesh.new()
    bmesh.ops.create_uvsphere(bm, u_segments=segs, v_segments=rings * 2, radius=1.0)
    bmesh.ops.delete(bm, geom=[v for v in bm.verts if v.co.z < -0.02], context="VERTS")
    m = Matrix.Rotation(math.radians(-90), 4, "X")  # z-up sphere -> y-up
    bmesh.ops.transform(bm, matrix=m, verts=bm.verts)
    bmesh.ops.scale(bm, vec=Vector((rx, ry, rz)), verts=bm.verts)
    bmesh.ops.transform(bm, matrix=Matrix.Translation(Vector(center)) @ Matrix.Rotation(math.radians(yaw), 4, "Y"),
                        verts=bm.verts)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return _finish(bm, mat, smooth_angle=80)


def quad(mat, center, right, up, w, h, uvrect=None, offset=0.0):
    """Flat panel facing cross(up, right) direction (toward the viewer). right/up are unit vectors."""
    R, U = Vector(right).normalized(), Vector(up).normalized()
    c = Vector(center)
    hw, hh = w / 2, h / 2
    # order BL, TL, TR, BR: Blender normal = -cross(R, U) = toward the viewer, and front-facing in Unity
    pts = [c - R * hw - U * hh, c - R * hw + U * hh, c + R * hw + U * hh, c + R * hw - U * hh]
    bm = bmesh.new()
    vs = [bm.verts.new(p) for p in pts]
    f = bm.faces.new(vs)
    bm.normal_update()
    uv = bm.loops.layers.uv.verify()
    if uvrect:
        u0, v0, u1, v1 = uvrect
        for l, t in zip(f.loops, [(u0, v0), (u0, v1), (u1, v1), (u1, v0)]):
            l[uv].uv = t
        return _finish(bm, mat, uv_mode="explicit", smooth_angle=10)
    return _finish(bm, mat)


def sign(key, center, right, up, width, mat="Signs"):
    u0, v0, u1, v1 = ATLAS[key]
    aspect = (v1 - v0) / (u1 - u0)
    return quad(mat, center, right, up, width, width * aspect, ATLAS[key])


def disc(mat, center, right, up, radius, key, uv_radius_frac, segs=48):
    """Round face textured from the circular middle of a square sign-atlas region (the clock)."""
    R, U = Vector(right).normalized(), Vector(up).normalized()
    c = Vector(center)
    u0, v0, u1, v1 = ATLAS[key]
    uc, vc = (u0 + u1) / 2, (v0 + v1) / 2
    ru, rv = (u1 - u0) / 2 * uv_radius_frac, (v1 - v0) / 2 * uv_radius_frac
    bm = bmesh.new()
    mid = bm.verts.new(c)
    ring = []
    for i in range(segs):
        a = 2 * math.pi * i / segs
        ring.append(bm.verts.new(c + R * (math.cos(a) * radius) + U * (math.sin(a) * radius)))
    uv = bm.loops.layers.uv.verify()
    for i in range(segs):
        a0, a1 = 2 * math.pi * i / segs, 2 * math.pi * (i + 1) / segs
        f = bm.faces.new((mid, ring[(i + 1) % segs], ring[i]))
        for l, t in zip(f.loops, [(uc, vc), (uc + math.cos(a1) * ru, vc + math.sin(a1) * rv),
                                  (uc + math.cos(a0) * ru, vc + math.sin(a0) * rv)]):
            l[uv].uv = t
    bm.normal_update()
    # face the viewer like quad(): normal = -cross(R, U) in Blender maths
    want = -R.cross(U)
    bm.faces.ensure_lookup_table()
    if bm.faces[0].normal.dot(want) < 0:
        bmesh.ops.reverse_faces(bm, faces=bm.faces, flip_multires=False)
    return _finish(bm, mat, uv_mode="explicit", smooth_angle=10)


def panel(key, center, right, up, w, h=None, mat="Panels"):
    """Quad textured from the display / header atlas (make_panels.py). h defaults to the region aspect."""
    u0, v0, u1, v1 = PANELS[key]
    if h is None:
        h = w * (v1 - v0) / (u1 - u0)
    return quad(mat, center, right, up, w, h, PANELS[key])


# Facing helpers: a sign on a wall must face into the room.
# Viewer-facing normal for quad(...) is -cross(right, up) in Blender maths == cross(right, up) in Unity.
BACK = dict(right=(1, 0, 0), up=(0, 1, 0))      # on back wall (z=+2.44), faces -z
FRONT = dict(right=(-1, 0, 0), up=(0, 1, 0))    # on front wall, faces +z
LEFT = dict(right=(0, 0, 1), up=(0, 1, 0))      # on left wall (x=-2.44), faces +x  (reads toward +z)
RIGHT = dict(right=(0, 0, -1), up=(0, 1, 0))    # on right wall, faces -x
FLOOR = dict(right=(1, 0, 0), up=(0, 0, 1))     # on floor, faces +y, reads from -z


# ------------------------------------------------------------------ room shell
def shell():
    # floor and ceiling (subdivided a little so lightmap texels pack well)
    item("Room", "Floor", lm=1.5)
    for i in range(4):
        for j in range(4):
            x0, z0 = -IX + i * IX / 2, -IZ + j * IZ / 2
            quad("Concrete", (x0 + IX / 4, 0.0, z0 + IZ / 4), (1, 0, 0), (0, 0, 1), IX / 2, IZ / 2)
    item("Room", "Ceiling deck")
    quad("Corrugated", (0, CEIL, 0), (1, 0, 0), (0, 0, -1), IX * 2, IZ * 2)

    wains = 1.05
    walls = [  # (axis, sign, length along wall, centre-coordinate builder)
        ("z", 1), ("z", -1), ("x", -1), ("x", 1)]
    for axis, s in walls:
        item("Room", {("z", 1): "Back wall", ("z", -1): "Front wall", ("x", -1): "Left wall", ("x", 1): "Right wall"}[(axis, s)])
        if axis == "z":
            right = (1, 0, 0) if s > 0 else (-1, 0, 0)
            pos = lambda u, y, d=0.0: (u * (1 if s > 0 else -1), y, s * (IZ - d))
        else:
            right = (0, 0, 1) if s < 0 else (0, 0, -1)
            pos = lambda u, y, d=0.0: (s * (IX - d), y, u * (1 if s < 0 else -1))
        # upper painted block wall
        part("Block wall")
        quad("BlockWall", pos(0, (wains + CEIL) / 2), right, (0, 1, 0), 2 * IX, CEIL - wains)
        # lower wainscot: powder-coated panels with visible seams
        n = 4
        pw = 2 * IX / n
        for k in range(n):
            part(f"Wainscot panel {k + 1}")
            u = -IX + pw * (k + 0.5)
            c = pos(u, wains / 2, 0.012)
            size = (pw - 0.008, wains - 0.004, 0.024) if axis == "z" else (0.024, wains - 0.004, pw - 0.008)
            box("PaintGraphite", c, size, bevel=0.004)
        # orange safety band capping the wainscot
        part("Safety band")
        c = pos(0, wains + 0.02, 0.018)
        size = (2 * IX, 0.05, 0.036) if axis == "z" else (0.036, 0.05, 2 * IZ)
        box("PaintOrange", c, size, bevel=0.006)
        # rubber cove base
        part("Cove base")
        c = pos(0, 0.05, 0.03)
        size = (2 * IX, 0.10, 0.012) if axis == "z" else (0.012, 0.10, 2 * IZ)
        box("Rubber", c, size, bevel=0.003)
    # yellow corner guards
    for sx in (-1, 1):
        for sz in (-1, 1):
            item("Room", "Corner guard " + ("back" if sz > 0 else "front") + (" right" if sx > 0 else " left"))
            box("PaintYellow", (sx * (IX - 0.03), 0.62, sz * (IZ - 0.03)), (0.07, 1.2, 0.07), bevel=0.01, segs=2)


# ------------------------------------------------------------------ ceiling structure and lights
def ceiling():
    item("Ceiling", "I-beams")
    for z in (-0.55, 1.35):  # I-beams across the room
        box("PaintGraphite", (0, CEIL - 0.012, z), (2 * IX, 0.024, 0.16), bevel=0.003)
        box("PaintGraphite", (0, CEIL - 0.11, z), (2 * IX, 0.18, 0.012), bevel=0.002)
        box("PaintGraphite", (0, CEIL - 0.21, z), (2 * IX, 0.024, 0.16), bevel=0.003)
    # two long linear LED fixtures running front-to-back (the baked area lights sit under these)
    for x in (-0.9, 0.9):
        item("Ceiling", "LED fixture left" if x < 0 else "LED fixture right")
        z0, z1 = -1.85, 1.45
        L = z1 - z0
        zc = (z0 + z1) / 2
        part("Housing")
        box("PaintLight", (x, 2.69, zc), (0.13, 0.055, L), bevel=0.008, segs=2)
        part("Diffuser")
        box("Emissive", (x, 2.66, zc), (0.10, 0.012, L - 0.04), bevel=0.003)
        part("Hanger rods")
        for zz in (z0 + 0.25, z1 - 0.25):  # suspension rods
            cyl("Brushed", (x, (2.72 + CEIL - 0.21) / 2, zz), 0.004, CEIL - 0.21 - 2.72, segs=6)
    # pendant inspection spots over the two helmet stations (A1/A2 inspection spot lights)
    for x in (-0.75, 0.75):
        item("Ceiling", "Inspection spot A1" if x < 0 else "Inspection spot A2")
        cyl("Brushed", (x, (2.5 + CEIL) / 2, 0.32), 0.006, CEIL - 2.5, segs=6)
        cyl("PaintGraphite", (x, 2.46, 0.32), 0.05, 0.09, segs=20, bevel=0.004, radius2=0.11)
        cyl("Emissive", (x, 2.412, 0.32), 0.095, 0.004, segs=20)
    # galvanised round duct along the right wall, with hangers
    item("Ceiling", "Duct")
    part("Duct")
    cyl("Brushed", (2.05, 2.62, 0), 0.16, 2 * IZ, axis="z", segs=24)
    for hi, z in enumerate((-1.6, 0.0, 1.6)):
        part(f"Hanger {hi + 1}")
        box("Brushed", (2.05, 2.62, z), (0.36, 0.36, 0.03), bevel=0.0)  # flange ring (square-ish clamp)
        cyl("Brushed", (2.05, (2.78 + CEIL) / 2, z), 0.006, CEIL - 2.78, segs=6)
    # cable tray along the left wall
    item("Ceiling", "Cable tray")
    part("Tray")
    box("Brushed", (-2.15, 2.70, 0), (0.30, 0.008, 2 * IZ), bevel=0.0)
    for sx in (-1, 1):
        box("Brushed", (-2.15 + sx * 0.15, 2.73, 0), (0.008, 0.06, 2 * IZ), bevel=0.0)
    for z in (-2.0, -0.7, 0.6, 1.9):
        box("Brushed", (-2.15, 2.75, z), (0.33, 0.012, 0.03), bevel=0.0)
        cyl("Brushed", (-2.15, (2.75 + CEIL) / 2, z), 0.006, CEIL - 2.75, segs=6)
    # cables in the tray
    part("Cables")
    for i, yoff in enumerate((0.0, 0.016, 0.008)):
        cyl("Rubber", (-2.22 + i * 0.05, 2.716 + yoff, 0), 0.012, 2 * IZ, axis="z", segs=8)


# ------------------------------------------------------------------ back wall (instruction wall)
def back_wall():
    z = IZ
    # Instruction displays: powder-coated graphite housings (same paint as the wainscot) with an
    # orange safety cap, machined corner screws and an engraved plate, around a textured screen face
    # that sits 2 mm behind each live TextMeshPro canvas (canvases at z 2.39, faces at 2.392).
    # The trims are only a few cm wide, so they bake into denser "_Detail" lightmap charts.
    for cx, cy, w, h, label in ((-1.006, 1.54, 1.02, 0.90, "label_brief"), (1.421, 1.55, 1.02, 0.90, "label_qa")):
        item("Back wall", "Display briefing" if cx < 0 else "Display QA findings", detail=True)
        t, z0 = 0.05, 2.384
        dz = z - z0
        zc = z0 + dz / 2
        part("Housing")
        box("PaintGraphite", (cx, cy + h / 2 + t / 2, zc), (w + 2 * t, t, dz), bevel=0.01, segs=2)
        box("PaintGraphite", (cx, cy - h / 2 - t / 2, zc), (w + 2 * t, t, dz), bevel=0.01, segs=2)
        box("PaintGraphite", (cx - w / 2 - t / 2, cy, zc), (t, h, dz), bevel=0.01, segs=2)
        box("PaintGraphite", (cx + w / 2 + t / 2, cy, zc), (t, h, dz), bevel=0.01, segs=2)
        # orange cap along the top edge, like the safety band that caps the wainscot
        box("PaintOrange", (cx, cy + h / 2 + t + 0.009, zc + 0.002), (w + 2 * t + 0.01, 0.018, dz - 0.004), bevel=0.005)
        # thin machined lip framing the glass
        for dy in (1, -1):
            box("Brushed", (cx, cy + dy * (h / 2 + 0.004), 2.387), (w + 0.016, 0.008, 0.006), bevel=0.002)
        for dx in (1, -1):
            box("Brushed", (cx + dx * (w / 2 + 0.004), cy, 2.387), (0.008, h, 0.006), bevel=0.002)
        # corner screws
        for sx in (-1, 1):
            for sy in (-1, 1):
                cyl("Brushed", (cx + sx * (w / 2 + t / 2), cy + sy * (h / 2 + t / 2), z0 - 0.002), 0.008, 0.006,
                    axis="z", segs=12, bevel=0.002)
        part("Screen")
        panel("screen", (cx, cy, 2.392), **BACK, w=w, h=h, mat="PanelsLit")
        part("Name plate")
        panel(label, (cx - w / 2 + 0.19, cy - h / 2 - t / 2, z0 - 0.0015), **BACK, w=0.30, mat="Panels")
        part("Wall mount")
        box("Brushed", (cx, cy - h / 2 - t - 0.025, z - 0.02), (0.30, 0.05, 0.03), bevel=0.004)  # wall mount foot
    item("Back wall", "Module header", detail=True)
    # module header: a printed graphite sign box in the banner's style (live text sits on top of it)
    cx, cy, w, h = 0.0, 2.50, 1.90, 0.22
    part("Backing")
    box("PaintGraphite", (cx, cy, (2.3935 + z) / 2), (w + 0.03, h + 0.03, z - 2.3935), bevel=0.006, segs=2)
    part("Header sign")
    panel("header", (cx, cy, 2.392), **BACK, w=w, h=h, mat="Panels")
    # hazard frame around the START / RESET control plinth
    item("Back wall", "Control hazard frame")
    cx, cy, w, h = 0.2, 1.31, 0.72, 0.54
    t = 0.05
    for dy in (1, -1):
        box("Hazard", (cx, cy + dy * (h / 2 + t / 2), z - 0.018), (w + 2 * t, t, 0.03), bevel=0.004)
    for dx in (1, -1):
        box("Hazard", (cx + dx * (w / 2 + t / 2), cy, z - 0.018), (t, h, 0.03), bevel=0.004)
    # training-centre banner above the header, bay plate, clock, first aid
    item("Back wall", "UPRAISE banner")
    part("Sign")
    sign("banner", (0.0, 2.795, z - 0.016), **BACK, width=1.55)
    part("Backing")
    box("PaintGraphite", (0.0, 2.795, z - 0.006), (1.58, 0.33, 0.012), bevel=0.003)
    item("Back wall", "Bay plate")
    sign("bay", (1.45, 2.33, z - 0.012), **BACK, width=0.36)
    item("Back wall", "Clock")
    part("Body")
    cyl("PaintGraphite", (-1.45, 2.42, z - 0.025), 0.165, 0.04, axis="z", segs=32, bevel=0.006)
    part("Face")
    disc("Signs", (-1.45, 2.42, z - 0.047), **BACK, radius=0.146, key="clock", uv_radius_frac=138 / 150)
    # first-aid cabinet above the side bench
    item("Back wall", "First-aid cabinet")
    part("Cabinet")
    box("PaintLight", (2.19, 1.62, z - 0.07), (0.38, 0.40, 0.14), bevel=0.012, segs=2)
    part("Sign")
    sign("sign_firstaid", (2.19, 1.62, z - 0.141), **BACK, width=0.20)
    # electrical distribution board above the cabinet on the left
    item("Back wall", "Electrical board")
    part("Box")
    box("PaintLight", (-2.0, 2.05, z - 0.08), (0.52, 0.62, 0.16), bevel=0.012, segs=2)
    part("Door panel")
    box("PaintGraphite", (-2.0, 2.05, z - 0.162), (0.44, 0.54, 0.006), bevel=0.002)
    part("Sign")
    sign("sign_electric", (-2.0, 2.18, z - 0.167), **BACK, width=0.22)
    part("Handle")
    box("Brushed", (-1.80, 2.0, z - 0.17), (0.02, 0.10, 0.02), bevel=0.003)
    # orange conduit from the board up into the cable tray and down to a socket strip
    item("Back wall", "Conduit and socket")
    cyl("PaintOrange", (-2.28, 2.55, z - 0.04), 0.018, 0.66, segs=10)
    box("PaintLight", (-2.28, 1.65, z - 0.04), (0.08, 0.16, 0.06), bevel=0.008)
    cyl("PaintOrange", (-2.28, 1.36, z - 0.04), 0.018, 0.42, segs=10)


# ------------------------------------------------------------------ left wall: PPE store, tool chest, pegboard
def left_wall():
    x = -IX
    # PPE cabinet over the existing hidden cabinet collider (centre -2.18, 0.82, 1.68; 0.48 x 1.64 x 0.55)
    cx, cz = -2.18, 1.68
    item("Left wall", "PPE cabinet")  # already blocked by the original hidden cabinet collider
    part("Cabinet body")
    box("PaintGraphite", (cx, 0.84, cz), (0.48, 1.64, 0.55), bevel=0.01, segs=2)
    for dz in (-0.137, 0.137):
        part("Door front" if dz < 0 else "Door back")
        box("PaintLight", (cx + 0.245, 0.88, cz + dz), (0.012, 1.40, 0.26), bevel=0.004)
        box("Brushed", (cx + 0.258, 0.95, cz + (0.10 if dz < 0 else -0.10)), (0.018, 0.16, 0.022), bevel=0.004)
        for k in range(5):  # vent louvres
            box("PaintGraphite", (cx + 0.252, 1.42 + k * 0.03, cz + dz), (0.004, 0.012, 0.16), bevel=0.0)
    part("Label")
    sign("label_ppe", (cx + 0.253, 1.18, cz), **LEFT, width=0.30)
    part("Plinth")
    box("PaintGraphite", (cx, 0.03, cz), (0.44, 0.06, 0.51), bevel=0.004)  # plinth
    item("Left wall", "Gloves sign")
    sign("sign_gloves", (x + 0.006, 2.08, 1.68), **LEFT, width=0.30)

    # rolling tool chest, orange, with top box
    item("Left wall", "Tool chest", solid=True)
    cz0, cz1 = 0.30, 1.16
    cz = (cz0 + cz1) / 2
    w = cz1 - cz0
    body_x = x + 0.26
    part("Chest body")
    box("PaintOrange", (body_x, 0.54, cz), (0.46, 0.84, w), bevel=0.012, segs=2)
    for k in range(5):
        part(f"Drawer {5 - k}")
        y = 0.22 + k * 0.155
        box("PaintGraphite", (body_x + 0.232, y, cz), (0.006, 0.006, w - 0.06), bevel=0.0)  # drawer seam
        box("Brushed", (body_x + 0.245, y + 0.06, cz), (0.02, 0.022, w - 0.16), bevel=0.006)  # pull bar
    part("Top mat")
    box("Rubber", (body_x, 0.965, cz), (0.47, 0.012, w + 0.01), bevel=0.003)  # top mat
    part("Top box")
    box("PaintOrange", (body_x - 0.02, 1.14, cz), (0.38, 0.33, w - 0.02), bevel=0.012, segs=2)
    for k in range(3):
        box("Brushed", (body_x + 0.175, 1.03 + k * 0.1, cz), (0.016, 0.018, w - 0.2), bevel=0.005)
    part("Label")
    sign("label_tools", (body_x + 0.172, 1.25, cz), **LEFT, width=0.24)
    for dz in (-w / 2 + 0.06, w / 2 - 0.06):  # casters
        for dx in (-0.16, 0.16):
            part("Caster " + ("front" if dz < 0 else "back") + (" outer" if dx > 0 else " wall side"))
            cyl("Rubber", (body_x + dx, 0.05, cz + dz), 0.05, 0.035, axis="z", segs=14)
            box("Brushed", (body_x + dx, 0.10, cz + dz), (0.05, 0.03, 0.05), bevel=0.004)
    # side handle
    part("Side handle")
    cyl("Brushed", (body_x, 0.80, cz1 + 0.04), 0.012, 0.36, axis="x", segs=10)

    # pegboard with tools above the chest
    item("Left wall", "Pegboard with tools")
    pz0, pz1, py0, py1 = 0.20, 1.26, 1.36, 2.16
    pz, py = (pz0 + pz1) / 2, (py0 + py1) / 2
    part("Board")
    box("Brushed", (x + 0.012, py, pz), (0.02, py1 - py0 + 0.05, pz1 - pz0 + 0.05), bevel=0.006)
    quad("Pegboard", (x + 0.024, py, pz), (0, 0, 1), (0, 1, 0), pz1 - pz0, py1 - py0)
    tx = x + 0.04
    # wrenches (flat bar + ring ends), graded sizes
    for i in range(6):
        part(f"Wrench {i + 1}")
        z = 0.30 + i * 0.075
        L = 0.16 + i * 0.022
        yc = 1.86
        box("Brushed", (tx, yc, z), (0.008, L, 0.016 + i * 0.002), bevel=0.002)
        cyl("Brushed", (tx, yc + L / 2, z), 0.016 + i * 0.002, 0.009, axis="x", segs=12)
        cyl("Brushed", (tx, yc - L / 2, z), 0.013 + i * 0.002, 0.009, axis="x", segs=12)
    # screwdrivers
    for i, m in enumerate(("PaintYellow", "PaintRed", "PaintYellow", "PaintRed")):
        z = 0.80 + i * 0.055
        part(f"Screwdriver {i + 1}")
        cyl(m, (tx + 0.01, 1.98, z), 0.014, 0.10, segs=10, bevel=0.003)
        cyl("Brushed", (tx + 0.01, 1.86, z), 0.003, 0.14, segs=6)
    # hammer
    part("Hammer")
    box("Wood", (tx + 0.01, 1.62, 1.08), (0.022, 0.30, 0.03), bevel=0.006)
    box("PaintGraphite", (tx + 0.01, 1.78, 1.08), (0.03, 0.04, 0.12), bevel=0.006)
    # pliers (two crossed bars with red grips)
    part("Pliers")
    for s in (-1, 1):
        box("PaintRed", (tx, 1.56, 0.42 + s * 0.012), (0.01, 0.13, 0.016), bevel=0.004, roll=0, pitch=s * 6)
        box("Brushed", (tx, 1.66, 0.42 - s * 0.004), (0.008, 0.08, 0.012), bevel=0.002, pitch=-s * 4)
    # torque wrench (long)
    part("Torque wrench")
    box("Brushed", (tx, 1.52, 0.68), (0.012, 0.012, 0.42), bevel=0.003)
    cyl("Rubber", (tx, 1.52, 0.83), 0.014, 0.12, axis="z", segs=10)

    # front part: wall monitor (QA queue), extinguisher, signs
    mz, my = -0.62, 1.72
    item("Left wall", "QA queue monitor")
    part("Monitor")
    box("GlossBlack", (x + 0.03, my, mz), (0.04, 0.40, 0.84), bevel=0.01, segs=2)
    part("Screen")
    sign("screen_queue", (x + 0.0515, my, mz), **LEFT, width=0.78, mat="SignsLit")
    part("Wall bracket")
    box("Brushed", (x + 0.012, my, mz), (0.02, 0.18, 0.12), bevel=0.003)
    item("Left wall", "Eye protection sign")
    sign("sign_glasses", (x + 0.006, 1.70, -1.55), **LEFT, width=0.30)
    # fire extinguisher on bracket + sign
    ez = -2.05
    item("Left wall", "Fire extinguisher", solid=True)
    part("Sign")
    sign("sign_fire", (x + 0.006, 1.42, ez), **LEFT, width=0.22)
    part("Extinguisher")
    cyl("PaintRed", (x + 0.12, 0.56, ez), 0.075, 0.46, segs=20, bevel=0.02)
    dome("PaintRed", (x + 0.12, 0.79, ez), 0.075, 0.05, 0.075, segs=20, rings=5)
    box("PaintGraphite", (x + 0.12, 0.88, ez), (0.035, 0.07, 0.035), bevel=0.005)
    box("PaintGraphite", (x + 0.12, 0.92, ez + 0.03), (0.02, 0.012, 0.10), bevel=0.003)
    cyl("Rubber", (x + 0.17, 0.70, ez + 0.06), 0.008, 0.30, segs=8)
    part("Bracket")
    box("Brushed", (x + 0.03, 0.60, ez), (0.04, 0.32, 0.06), bevel=0.004)
    box("Brushed", (x + 0.10, 0.40, ez), (0.12, 0.012, 0.10), bevel=0.003)


# ------------------------------------------------------------------ right wall: shell stock rack, side bench, whiteboard
def right_wall():
    x = IX
    # pallet-style shelving rack: graphite uprights, orange beams, galvanised decks
    rz0, rz1 = -0.30, 1.25
    item("Right wall", "Shell stock rack", solid=True)
    rx0, rx1 = x - 0.47, x - 0.03
    rzc, rxc = (rz0 + rz1) / 2, (rx0 + rx1) / 2
    part("Frame")
    for zz in (rz0, rz1):
        for xx in (rx0, rx1):
            box("PaintGraphite", (xx, 1.0, zz), (0.05, 2.0, 0.05), bevel=0.006)
        for k in range(6):  # diagonal side bracing look
            box("PaintGraphite", (rxc, 0.2 + k * 0.33, zz), (rx1 - rx0, 0.02, 0.02), bevel=0.003)
    levels = (0.14, 0.68, 1.22, 1.76)
    for li, y in enumerate(levels):
        part(f"Shelf {li + 1}")
        for xx in (rx0, rx1):
            box("PaintOrange", (xx, y, rzc), (0.045, 0.09, rz1 - rz0 + 0.04), bevel=0.006)
        box("Brushed", (rxc, y + 0.05, rzc), (rx1 - rx0 - 0.02, 0.012, rz1 - rz0 - 0.02), bevel=0.002)
    part("Label")
    sign("label_rack", (rx0 - 0.026, 1.76, rzc), **RIGHT, width=0.42)
    # stock on the shelves: helmet shells, cartons and a labelled bin
    shells = [("ShellWhite", 0.68, 0.0), ("ShellBlue", 0.68, 0.34), ("ShellWhite", 0.68, 0.68),
              ("ShellWhite", 1.22, 0.05), ("PaintOrange", 1.22, 0.42), ("ShellBlue", 1.22, 0.85)]
    for i, (mat, y, z) in enumerate(shells):
        item("Right wall", f"Rack helmet shell {i + 1}")
        dome(mat, (rxc, y + 0.058, z), 0.12, 0.13, 0.15, segs=20, rings=7, yaw=90)
    for i, (y, z, w, h) in enumerate( ((0.14, 0.1, 0.36, 0.28), (0.14, 0.55, 0.40, 0.30), (0.14, 0.98, 0.30, 0.22),
                         (1.76, 0.2, 0.34, 0.26), (1.76, 0.65, 0.32, 0.20), (0.68, 1.05, 0.30, 0.24))):
        item("Right wall", f"Rack carton {i + 1}")
        box("Cardboard", (rxc + 0.02, y + 0.058 + h / 2, z), (0.34, h, w), bevel=0.006)
    # side bench over the hidden side-table collider (top 0.715, x 1.82..2.42, z 1.44..2.44)
    bx0, bx1, bz0, bz1 = 1.82, 2.42, 1.44, 2.42
    item("Right wall", "Side bench", lm=1.5)  # already blocked by the original hidden side-table collider
    bxc, bzc = (bx0 + bx1) / 2, (bz0 + bz1) / 2
    part("Top")
    box("Wood", (bxc, 0.70, bzc), (bx1 - bx0, 0.03, bz1 - bz0), bevel=0.004)
    part("Legs")
    for xx in (1.85, 2.39):
        for zz in (1.47, 2.39):
            box("PaintGraphite", (xx, 0.343, zz), (0.04, 0.686, 0.04), bevel=0.004)
    part("Lower shelf")
    box("Brushed", (bxc, 0.18, bzc), (bx1 - bx0 - 0.04, 0.012, bz1 - bz0 - 0.04), bevel=0.0)
    part("Apron")
    box("PaintGraphite", (bxc, 0.66, bzc), (bx1 - bx0 - 0.02, 0.05, bz1 - bz0 - 0.02), bevel=0.003)
    # labelled parts bins on the side bench
    for i, (key, mat) in enumerate((("bin_qa hold", "PaintRed"), ("bin_passed", "PaintLight"),
                                   ("bin_rework", "PaintOrange"), ("bin_incoming", "PaintLight"))):
        z = 1.56 + i * 0.215
        item("Right wall", "Bin " + key[4:].upper())
        part("Bin")
        box(mat, (bxc + 0.02, 0.715 + 0.075, z), (0.36, 0.15, 0.19), bevel=0.01, segs=2)
        part("Label")
        sign(key, (bxc - 0.162, 0.80, z), **RIGHT, width=0.16)
    # helmet shell waiting for inspection on the lower deck of the side bench
    item("Right wall", "Side bench helmet shell")
    dome("ShellWhite", (bxc, 0.186 + 0.0, 1.75), 0.12, 0.13, 0.15, segs=20, rings=7, yaw=90)
    # whiteboard with the procedure, front part of the right wall
    wz, wy, ww = -1.25, 1.62, 1.20
    item("Right wall", "Procedure whiteboard")
    part("Board")
    sign("board", (x - 0.027, wy, wz), **RIGHT, width=ww)
    hh = ww * (620 / 1000)
    part("Frame")
    box("Brushed", (x - 0.012, wy, wz), (0.02, hh + 0.05, ww + 0.05), bevel=0.006)
    part("Marker tray")
    box("Brushed", (x - 0.05, wy - hh / 2 - 0.035, wz), (0.07, 0.015, ww * 0.6), bevel=0.003)  # marker tray
    for i, m in enumerate(("PaintRed", "GlossBlack", "ShellBlue")):
        part("Marker " + ("red", "black", "blue")[i])
        cyl(m, (x - 0.05, wy - hh / 2 - 0.018, wz - 0.1 + i * 0.07), 0.008, 0.12, axis="z", segs=8)


# ------------------------------------------------------------------ front wall: roller door, exit door
def front_wall():
    z = -IZ
    # roller shutter door
    dx0, dx1, dh = -2.0, 0.4, 2.55
    item("Front wall", "Roller door")
    dxc, dw = (dx0 + dx1) / 2, dx1 - dx0
    # corrugation faces +z; project via a thin box so the ribs read horizontally
    part("Curtain")
    box("PaintLight", (dxc, dh / 2, z + 0.03), (dw, dh, 0.02), bevel=0.0)
    for k in range(int(dh / 0.075)):
        box("Corrugated", (dxc, 0.04 + k * 0.075, z + 0.045), (dw - 0.02, 0.06, 0.012), bevel=0.004)
    part("Guide rails")
    for sx in (-1, 1):  # guide channels
        box("PaintGraphite", (dxc + sx * (dw / 2 + 0.05), dh / 2 + 0.05, z + 0.06), (0.10, dh + 0.1, 0.10), bevel=0.006)
    part("Coil box")
    box("PaintGraphite", (dxc, dh + 0.18, z + 0.16), (dw + 0.3, 0.34, 0.32), bevel=0.012, segs=2)  # coil box
    part("Bottom bar")
    box("Brushed", (dxc, 0.07, z + 0.07), (dw - 0.04, 0.05, 0.04), bevel=0.006)  # bottom bar
    part("Lift handle")
    box("Brushed", (dxc + 0.5, 0.42, z + 0.08), (0.18, 0.025, 0.03), bevel=0.006)  # lift handle
    # hazard band and bollards in front of the roller door
    item("Front wall", "Door hazard band")
    box("Hazard", (dxc, 0.0015, z + 0.20), (dw, 0.003, 0.22), bevel=0.0)
    for bxp in (dx0 - 0.25, dx1 + 0.25):
        item("Front wall", "Bollard left" if bxp < 0 else "Bollard right", solid=True)
        cyl("PaintYellow", (bxp, 0.50, z + 0.22), 0.06, 1.0, segs=18, bevel=0.012)
        for yb in (0.62, 0.80):
            cyl("GlossBlack", (bxp, yb, z + 0.22), 0.0615, 0.06, segs=18)
    # personnel door with exit sign
    ex = 1.55
    item("Front wall", "Exit door")
    part("Frame")
    box("PaintGraphite", (ex, 1.06, z + 0.03), (1.02, 2.14, 0.06), bevel=0.008, segs=2)   # frame
    part("Door leaf")
    box("PaintLight", (ex, 1.03, z + 0.05), (0.90, 2.04, 0.04), bevel=0.006, segs=2)       # leaf
    box("GlossBlack", (ex - 0.2, 1.45, z + 0.071), (0.18, 0.55, 0.006), bevel=0.003)        # vision panel
    box("Brushed", (ex + 0.36, 1.05, z + 0.09), (0.14, 0.025, 0.04), bevel=0.008)          # lever
    box("Brushed", (ex, 0.95, z + 0.085), (0.75, 0.04, 0.035), bevel=0.01)                 # push bar
    part("Exit sign")
    box("PaintGraphite", (ex, 2.30, z + 0.06), (0.44, 0.18, 0.08), bevel=0.01)
    sign("sign_exit", (ex, 2.30, z + 0.101), **FRONT, width=0.40, mat="SignsLit")


# ------------------------------------------------------------------ the inspection workbench (gameplay table visual)
def workbench():
    # top slab exactly over the hidden collider: y 0.75..0.85, x +-0.8, z 0.2..1.0
    item("Workbench", "Inspection bench", lm=1.5)  # the original bench collider already blocks it
    part("Top")
    box("Wood", (0, 0.82, 0.60), (1.60, 0.06, 0.80), bevel=0.006, segs=2)
    part("Frame")
    box("PaintGraphite", (0, 0.77, 0.60), (1.54, 0.04, 0.74), bevel=0.004)  # steel apron
    for x in (-0.66, 0.66):
        for z in (0.30, 0.90):
            box("PaintGraphite", (x, 0.375, z), (0.07, 0.75, 0.07), bevel=0.006)
            cyl("Rubber", (x, 0.012, z), 0.04, 0.024, segs=14, bevel=0.004)
        box("PaintGraphite", (x, 0.16, 0.60), (0.05, 0.05, 0.60), bevel=0.004)  # side stretcher
    part("Lower shelf")
    box("Brushed", (0, 0.20, 0.60), (1.32, 0.02, 0.62), bevel=0.003)  # lower shelf
    # hanging drawer unit with orange pulls
    part("Drawer unit")
    box("PaintGraphite", (0.42, 0.66, 0.60), (0.40, 0.18, 0.70), bevel=0.006)
    for k, y in enumerate((0.70, 0.62)):
        box("PaintLight", (0.42, y, 0.245), (0.36, 0.07, 0.01), bevel=0.003)
        box("PaintOrange", (0.42, y, 0.236), (0.14, 0.018, 0.012), bevel=0.004)
    # rubber inspection mats under each helmet stand, with station border tape
    for x, tape in ((-0.45, "PaintLight"), (0.45, "PaintYellow")):
        item("Workbench", "Station mat A1" if x < 0 else "Station mat A2")
        box("Rubber", (x, 0.8515, 0.60), (0.52, 0.003, 0.52), bevel=0.0015)
        for dz in (-0.25, 0.25):
            box(tape, (x, 0.854, 0.60 + dz), (0.52, 0.002, 0.02), bevel=0.0)
        for dx in (-0.25, 0.25):
            box(tape, (x + dx, 0.854, 0.60), (0.02, 0.002, 0.52), bevel=0.0)
    # small items on the shelf: carton, scanner charging case
    item("Workbench", "Bench shelf carton")
    box("Cardboard", (-0.40, 0.33, 0.62), (0.40, 0.24, 0.36), bevel=0.006)
    item("Workbench", "Scanner case")
    box("GlossBlack", (0.30, 0.27, 0.62), (0.44, 0.12, 0.30), bevel=0.02, segs=2)
    box("PaintOrange", (0.30, 0.334, 0.62), (0.40, 0.008, 0.26), bevel=0.0)


# ------------------------------------------------------------------ floor markings, mats, drain
def floor_details():
    # anti-fatigue mat where the trainee stands in front of the bench, with yellow edges
    item("Floor", "Anti-fatigue mat")
    box("Rubber", (0, 0.008, -0.20), (1.70, 0.016, 0.66), bevel=0.006, segs=2)
    for dz in (-0.335, 0.335):
        box("PaintYellow", (0, 0.009, -0.20 + dz), (1.70, 0.014, 0.03), bevel=0.004)
    # painted inspection-zone boundary (matches the original 2.8 m x 2.2 m safety boundary)
    item("Floor", "Inspection zone lines")
    lw = 0.05
    for zz in (-2.10, 0.10):
        box("PaintYellow", (0, 0.0012, zz), (2.8 + lw, 0.0024, lw), bevel=0.0)
    for xx in (-1.40, 1.40):
        box("PaintYellow", (xx, 0.0012, -1.0), (lw, 0.0024, 2.2), bevel=0.0)
    item("Floor", "Inspection zone stencil")
    sign("stencil_zone", (0, 0.0028, -1.05), **FLOOR, width=0.95)
    # walkway edge lines toward the door and the racks
    item("Floor", "Walkway lines")
    box("PaintYellow", (1.95, 0.0012, -0.6), (lw, 0.0024, 3.4), bevel=0.0)
    box("PaintYellow", (-1.95, 0.0012, -1.0), (lw, 0.0024, 2.6), bevel=0.0)
    # floor drain
    item("Floor", "Floor drain")
    box("GlossBlack", (1.0, 0.0008, -1.55), (0.30, 0.0016, 0.30), bevel=0.0)
    for k in range(7):
        box("Brushed", (1.0, 0.003, -1.55 - 0.13 + k * 0.0433), (0.30, 0.004, 0.012), bevel=0.0)
    for dx in (-0.15, 0.15):
        box("Brushed", (1.0 + dx, 0.003, -1.55), (0.012, 0.005, 0.30), bevel=0.0)


# ------------------------------------------------------------------ export
def _slug(text):
    return "".join(w[:1].upper() + w[1:] for w in "".join(c if c.isalnum() else " " for c in text).split())


def _bounds(parts):
    allv = [ob.matrix_world @ v.co for _, ob in parts for v in ob.data.vertices]
    mn = [min(v[i] for v in allv) for i in range(3)]
    mx = [max(v[i] for v in allv) for i in range(3)]
    return mn, mx


def _pivot(mn, mx):
    return [round((mn[0] + mx[0]) / 2, 4), round(mn[1], 4), round((mn[2] + mx[2]) / 2, 4)]


def export():
    """One JSON per selectable object. A single-part item is one object; a multi-part item becomes an
    empty parent (WS_<Group>_<Item>) with one child per part (WS_<Group>_<Item>_<Part>). Vertices are
    relative to each object's bottom-centre pivot, with one submesh per material."""
    items = {}
    for mat, ob in PARTS:
        items.setdefault((ob["group"], ob["item"]), []).append((mat, ob))
    manifest = {"objects": [], "materials": sorted({m for m, _ in PARTS})}
    total_tris = colliders = 0
    names = set()
    for (group, name), parts in items.items():
        first = parts[0][1]
        item_mn, item_mx = _bounds(parts)
        item_pivot = _pivot(item_mn, item_mx)
        by_part = {}
        for mat, ob in parts:
            by_part.setdefault(ob["part"] or "Main", []).append((mat, ob))
        single = len(by_part) == 1
        item_name = "WS_" + _slug(group) + "_" + _slug(name)
        for part_name, pparts in by_part.items():
            mn, mx = _bounds(pparts)
            pivot = item_pivot if single else _pivot(mn, mx)
            verts, norms, uvs, index, subs = [], [], [], {}, {}
            for mat, ob in pparts:
                me = ob.data
                me.calc_loop_triangles()
                cn = me.corner_normals
                uvl = me.uv_layers.active.data
                tris = subs.setdefault(mat, [])
                for lt in me.loop_triangles:
                    for li in lt.loops:
                        v = me.vertices[me.loops[li].vertex_index].co
                        n = cn[li].vector
                        t = uvl[li].uv
                        p = (round(v.x - pivot[0], 5), round(v.y - pivot[1], 5), round(v.z - pivot[2], 5))
                        k = (mat,) + p + (round(n.x, 3), round(n.y, 3), round(n.z, 3), round(t.x, 4), round(t.y, 4))
                        i = index.get(k)
                        if i is None:
                            i = len(verts) // 3
                            index[k] = i
                            verts += list(p)
                            norms += [round(n.x, 4), round(n.y, 4), round(n.z, 4)]
                            uvs += [round(t.x, 4), round(t.y, 4)]
                        tris.append(i)
            mesh_name = item_name if single else item_name + "_" + _slug(part_name)
            assert mesh_name not in names, mesh_name
            names.add(mesh_name)
            size = [mx[i] - mn[i] for i in range(3)]
            # solid items block walking with their big parts (not with pull bars, casters or labels)
            solid = bool(first["solid"]) and (single or (min(size) >= 0.03 and max(size) >= 0.2))
            colliders += solid
            tri_count = sum(len(t) for t in subs.values()) // 3
            total_tris += tri_count
            info = {"name": mesh_name, "group": group, "item": name, "itemName": item_name,
                    "part": "" if single else part_name, "itemPivot": item_pivot, "pivot": pivot,
                    "castShadows": mn[1] <= 2.30, "detail": bool(first["detail"]), "collider": solid,
                    "lightmapScale": 5.0 if first["detail"] else float(first["lm"])}
            manifest["objects"].append(dict(info, materials=sorted(subs), triangleCount=tri_count))
            data = dict(info, positions=verts, normals=norms, uv=uvs,
                        submeshes=[{"material": m, "triangles": t} for m, t in sorted(subs.items())])
            json.dump(data, open(os.path.join(OUT, mesh_name + ".mesh.json"), "w"), separators=(",", ":"))
    manifest["totalTriangles"] = total_tris
    json.dump(manifest, open(os.path.join(OUT, "workshop_manifest.json"), "w"), indent=1)
    print("exported", len(items), "items as", len(manifest["objects"]), "objects,", total_tris, "triangles,",
          colliders, "prop colliders")


def main():
    for ob in list(bpy.data.objects):
        bpy.data.objects.remove(ob)
    shell()
    ceiling()
    back_wall()
    left_wall()
    right_wall()
    front_wall()
    workbench()
    floor_details()
    export()
    if "--blend" in sys.argv:
        bpy.ops.wm.save_as_mainfile(filepath=sys.argv[sys.argv.index("--blend") + 1])


main()
