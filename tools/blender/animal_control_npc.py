"""Placeholder animal control worker: a blocky, rigged, animated humanoid exported as one GLB.

Run headless (Blender 4.2+ or the `bpy` pip module):

    blender --background --python tools/blender/animal_control_npc.py -- [--out PATH] [--preview DIR]
    python tools/blender/animal_control_npc.py [--out PATH] [--preview DIR]        # with `pip install bpy`

Defaults: --out Raccoon.Core/Content/Models/animal_control.glb. --preview renders PNG previews (and a GIF if Pillow
is installed) into DIR.

What it makes (so real models and extra animations can reuse the same skeleton later):
- Units are meters, the figure is 1.8 m tall, origin between the feet, facing +Z in glTF (-Y in Blender), Y up.
  The game works in tiles (a door is 1.04 tiles high), so scale by about 0.53 when placing it.
- 23 bones with humanoid names (Root, Hips, Spine, Chest, Neck, Head, Shoulder/UpperArm/LowerArm/Hand, UpperLeg/
  LowerLeg/Foot/Toes, each .L/.R) plus Prop.R under Hand.R for the held catch pole. No finger bones.
  Every limb bone's local X is its hinge axis (positive X swings it forward / bends the elbow forward),
  local Y runs along the bone.
- One mesh, one material, one 16x16 palette texture (each color is a 4x4 cell, sampled nearest). Every vertex is
  weighted 100% to a single bone, so it is a rigid "puppet": cheap to skin on the GPU (1 bone per vertex).
- Animations (one glTF animation each, in place, looping, 24 fps): Idle, Walk, Run, Alert (look around).
"""

import math
import os
import struct
import sys
import tempfile
import zlib

import bpy
import bmesh
from mathutils import Matrix, Vector

# ---------------------------------------------------------------------------------------------------------------------
# Arguments

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT = os.path.join(REPO, "Raccoon.Core", "Content", "Models", "animal_control.glb")
PREVIEW = None
for i, a in enumerate(argv):
    if a == "--out":
        OUT = os.path.abspath(argv[i + 1])
    elif a == "--preview":
        PREVIEW = os.path.abspath(argv[i + 1])

FPS = 24

# ---------------------------------------------------------------------------------------------------------------------
# Palette: one 16x16 texture, 4x4 cells of 4x4 px. Colors are sRGB.

PALETTE = {
    "skin": (222, 170, 132),
    "shirt": (186, 163, 116),      # khaki uniform shirt
    "trousers": (44, 52, 74),      # navy
    "vest": (58, 72, 52),          # dark olive vest
    "stripe": (240, 214, 60),      # reflective stripe, readable at night
    "boots": (38, 27, 20),
    "belt": (66, 44, 26),
    "cap": (34, 44, 70),
    "metal": (150, 156, 164),
    "dark": (14, 14, 18),
    "badge": (214, 176, 72),
    "hair": (78, 52, 32),
    "cable": (232, 116, 40),       # orange catch-pole loop
    "grip": (30, 30, 34),
}
CELL = {name: i for i, name in enumerate(PALETTE)}


def palette_uv(name):
    i = CELL[name]
    cx, cy = i % 4, i // 4
    return ((cx * 4 + 2) / 16.0, 1.0 - (cy * 4 + 2) / 16.0)


def _palette_png():
    """The 16x16 palette as PNG bytes, written directly so the colors are exact sRGB values."""
    rows = []
    for y in range(16):
        row = bytearray([0])  # filter: none
        for x in range(16):
            i = (y // 4) * 4 + x // 4
            names = list(PALETTE)
            row += bytes(PALETTE[names[i]] if i < len(names) else (255, 0, 255))
        rows.append(bytes(row))

    def chunk(tag, data):
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", 16, 16, 8, 2, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(b"".join(rows), 9)) + chunk(b"IEND", b""))


def make_palette_material():
    path = os.path.join(tempfile.mkdtemp(), "animal_control_palette.png")
    with open(path, "wb") as f:
        f.write(_palette_png())
    img = bpy.data.images.load(path)
    img.name = "animal_control_palette"
    img.colorspace_settings.name = "sRGB"
    img.pack()

    mat = bpy.data.materials.new("AnimalControl")
    mat.use_backface_culling = True  # exported as single-sided
    nt = mat.node_tree
    bsdf = nt.nodes.get("Principled BSDF")
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = img
    tex.interpolation = "Closest"
    nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    bsdf.inputs["Roughness"].default_value = 1.0
    if "Specular IOR Level" in bsdf.inputs:
        bsdf.inputs["Specular IOR Level"].default_value = 0.0
    return mat


# ---------------------------------------------------------------------------------------------------------------------
# Skeleton. Rest pose: standing, arms hanging slightly out. Blender space: Z up, character faces -Y, left is +X.

BONES = [
    # name, parent, head, tail, z-axis hint (bone roll: local Z points this way)
    ("Root", None, (0, 0, 0), (0, 0, 0.25), (0, -1, 0)),
    ("Hips", "Root", (0, 0, 0.98), (0, 0, 1.10), (0, -1, 0)),
    ("Spine", "Hips", (0, 0, 1.10), (0, 0, 1.28), (0, -1, 0)),
    ("Chest", "Spine", (0, 0, 1.28), (0, 0, 1.50), (0, -1, 0)),
    ("Neck", "Chest", (0, 0, 1.50), (0, 0, 1.58), (0, -1, 0)),
    ("Head", "Neck", (0, 0, 1.58), (0, 0, 1.82), (0, -1, 0)),
]
for s, x in (("L", 1.0), ("R", -1.0)):
    BONES += [
        (f"Shoulder.{s}", "Chest", (0.05 * x, 0, 1.45), (0.19 * x, 0, 1.45), (0, -1, 0)),
        (f"UpperArm.{s}", f"Shoulder.{s}", (0.20 * x, 0, 1.44), (0.235 * x, 0, 1.16), (0, -1, 0)),
        (f"LowerArm.{s}", f"UpperArm.{s}", (0.235 * x, 0, 1.16), (0.265 * x, 0, 0.92), (0, -1, 0)),
        (f"Hand.{s}", f"LowerArm.{s}", (0.265 * x, 0, 0.92), (0.275 * x, 0, 0.82), (0, -1, 0)),
        (f"UpperLeg.{s}", "Hips", (0.1 * x, 0, 0.98), (0.1 * x, 0, 0.53), (0, -1, 0)),
        (f"LowerLeg.{s}", f"UpperLeg.{s}", (0.1 * x, 0, 0.53), (0.1 * x, 0.01, 0.10), (0, -1, 0)),
        (f"Foot.{s}", f"LowerLeg.{s}", (0.1 * x, 0.01, 0.10), (0.1 * x, -0.12, 0.03), (0, 0, 1)),
        (f"Toes.{s}", f"Foot.{s}", (0.1 * x, -0.12, 0.03), (0.1 * x, -0.19, 0.03), (0, 0, 1)),
    ]
# The catch pole: grip in the right fist, pointing forward and a little down.
_grip = Vector((-0.27, -0.01, 0.865))
_dir = Vector((0, -1, -0.32)).normalized()
BONES.append(("Prop.R", "Hand.R", tuple(_grip), tuple(_grip + _dir * 0.3), (0, 0, 1)))


def build_armature():
    arm_data = bpy.data.armatures.new("AnimalControlRig")
    arm = bpy.data.objects.new("AnimalControlRig", arm_data)
    bpy.context.collection.objects.link(arm)
    bpy.context.view_layer.objects.active = arm
    bpy.ops.object.mode_set(mode="EDIT")
    for name, parent, head, tail, zhint in BONES:
        eb = arm_data.edit_bones.new(name)
        eb.head, eb.tail = head, tail
        eb.align_roll(Vector(zhint))
        if parent:
            eb.parent = arm_data.edit_bones[parent]
            eb.use_connect = False
    bpy.ops.object.mode_set(mode="OBJECT")
    return arm


# ---------------------------------------------------------------------------------------------------------------------
# Mesh: rigid parts built in each bone's rest space (x = sideways, y = along the bone, z = forward).

class Builder:
    def __init__(self, arm):
        self.arm = arm
        self.bm = bmesh.new()
        self.uv = self.bm.loops.layers.uv.new("UVMap")
        self.deform = self.bm.verts.layers.deform.new()
        self.bone_index = {b.name: i for i, b in enumerate(arm.data.bones)}

    def _bone_matrix(self, bone):
        return self.arm.data.bones[bone].matrix_local

    def box(self, bone, color, y0, y1, w0, d0, w1=None, d1=None, x=0.0, z=0.0, bevel=0.25):
        """Tapered box along the bone from y0 to y1 (meters from the bone head). w = width (x), d = depth (z)."""
        w1 = w0 if w1 is None else w1
        d1 = d0 if d1 is None else d1
        tmp = bmesh.new()
        vs = []
        for (y, w, d) in ((y0, w0, d0), (y1, w1, d1)):
            for sx, sz in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
                vs.append(tmp.verts.new((x + sx * w / 2, y, z + sz * d / 2)))
        faces = [(0, 1, 2, 3), (7, 6, 5, 4), (0, 4, 5, 1), (1, 5, 6, 2), (2, 6, 7, 3), (3, 7, 4, 0)]
        for f in faces:
            tmp.faces.new([vs[i] for i in f])
        bmesh.ops.recalc_face_normals(tmp, faces=tmp.faces)
        if bevel > 0:
            off = bevel * min(w0, d0, w1, d1, abs(y1 - y0)) * 0.5
            bmesh.ops.bevel(tmp, geom=list(tmp.edges), offset=off, segments=1, affect="EDGES", profile=0.5)
        self._merge(tmp, bone, color)

    def sphere(self, bone, color, center, radii, segs=8, rings=5):
        tmp = bmesh.new()
        bmesh.ops.create_uvsphere(tmp, u_segments=segs, v_segments=rings, radius=1.0)
        for v in tmp.verts:
            v.co = Vector((v.co.x * radii[0] + center[0], v.co.y * radii[1] + center[1], v.co.z * radii[2] + center[2]))
        self._merge(tmp, bone, color)

    def cylinder(self, bone, color, y0, y1, r, segs=6, x=0.0, z=0.0):
        tmp = bmesh.new()
        bmesh.ops.create_cone(tmp, cap_ends=True, segments=segs, radius1=r, radius2=r, depth=abs(y1 - y0))
        # create_cone builds along Z: turn it to run along Y
        rot = Matrix.Rotation(math.radians(-90), 4, "X")
        for v in tmp.verts:
            v.co = rot @ v.co + Vector((x, (y0 + y1) / 2, z))
        self._merge(tmp, bone, color)

    def torus(self, bone, color, center, major, minor, segs=10, minor_segs=4):
        """Ring lying in the bone's x/y plane (the catch-pole loop)."""
        tmp = bmesh.new()
        rings = []
        for i in range(segs):
            a = 2 * math.pi * i / segs
            ring = []
            for j in range(minor_segs):
                b = 2 * math.pi * j / minor_segs
                rr = major + minor * math.cos(b)
                ring.append(tmp.verts.new((center[0] + rr * math.cos(a), center[1] + rr * math.sin(a),
                                           center[2] + minor * math.sin(b))))
            rings.append(ring)
        for i in range(segs):
            for j in range(minor_segs):
                a, b = rings[i], rings[(i + 1) % segs]
                tmp.faces.new((a[j], b[j], b[(j + 1) % minor_segs], a[(j + 1) % minor_segs]))
        bmesh.ops.recalc_face_normals(tmp, faces=tmp.faces)
        self._merge(tmp, bone, color)

    def _merge(self, tmp, bone, color):
        """Copy a temporary bmesh into the main one, transformed into armature space and weighted to `bone`."""
        m = self._bone_matrix(bone)
        u = palette_uv(color)
        gi = self.bone_index[bone]
        vmap = {}
        for v in tmp.verts:
            nv = self.bm.verts.new(m @ v.co)
            nv[self.deform][gi] = 1.0
            vmap[v] = nv
        for f in tmp.faces:
            nf = self.bm.faces.new([vmap[v] for v in f.verts])
            for loop in nf.loops:
                loop[self.uv].uv = u
        tmp.free()


def build_body(arm, mat):
    b = Builder(arm)
    # Torso. Bone space: y up the spine, z forward (towards -Y in Blender), x towards the character's right.
    b.box("Hips", "trousers", -0.06, 0.13, 0.34, 0.2, 0.32, 0.19)
    b.box("Hips", "belt", 0.08, 0.13, 0.335, 0.205, bevel=0.1)
    b.box("Hips", "metal", 0.085, 0.125, 0.06, 0.02, z=0.103, bevel=0)              # buckle
    b.box("Spine", "shirt", -0.01, 0.19, 0.31, 0.19, 0.36, 0.21)
    b.box("Chest", "shirt", -0.01, 0.2, 0.37, 0.215, 0.42, 0.22)
    # Vest over the shirt, with a reflective stripe around the middle
    b.box("Spine", "vest", 0.01, 0.2, 0.33, 0.21, 0.375, 0.225)
    b.box("Chest", "vest", -0.01, 0.17, 0.385, 0.23, 0.43, 0.235)
    b.box("Spine", "stripe", 0.11, 0.15, 0.36, 0.225, bevel=0.1)
    b.box("Chest", "badge", 0.09, 0.14, 0.06, 0.02, x=0.09, z=0.118, bevel=0)        # badge on the left chest
    b.box("Neck", "skin", -0.02, 0.1, 0.11, 0.11)
    # Head: skin block, hair at the back, cap with a brim, simple face
    b.box("Head", "skin", 0.0, 0.24, 0.2, 0.22, 0.19, 0.21)
    b.box("Head", "hair", 0.06, 0.2, 0.205, 0.08, 0.195, 0.08, z=-0.08)
    b.box("Head", "cap", 0.17, 0.27, 0.215, 0.235, 0.2, 0.22)
    b.box("Head", "cap", 0.17, 0.19, 0.18, 0.12, z=0.15, bevel=0.15)               # brim
    b.box("Head", "badge", 0.205, 0.24, 0.05, 0.02, z=0.118, bevel=0)              # cap patch
    b.box("Head", "skin", 0.08, 0.12, 0.04, 0.05, z=0.12, bevel=0.2)               # nose
    for sx in (-1, 1):
        b.box("Head", "dark", 0.125, 0.155, 0.03, 0.02, x=0.05 * sx, z=0.105, bevel=0)  # eyes
        b.box("Head", "skin", 0.08, 0.14, 0.02, 0.05, x=0.105 * sx, bevel=0.2)          # ears

    for s in ("L", "R"):
        b.box(f"Shoulder.{s}", "shirt", 0.0, 0.17, 0.12, 0.16, 0.13, 0.15)
        b.box(f"UpperArm.{s}", "shirt", -0.02, 0.29, 0.12, 0.13, 0.1, 0.11)
        b.sphere(f"LowerArm.{s}", "skin", (0, 0, 0), (0.05, 0.05, 0.05), segs=6, rings=4)   # elbow fills the hinge gap
        b.box(f"LowerArm.{s}", "skin", 0.0, 0.25, 0.09, 0.09, 0.075, 0.075)
        b.box(f"Hand.{s}", "skin", -0.01, 0.1, 0.085, 0.07, 0.08, 0.075)
        b.box(f"UpperLeg.{s}", "trousers", -0.03, 0.46, 0.16, 0.17, 0.13, 0.14)
        b.sphere(f"LowerLeg.{s}", "trousers", (0, 0, 0), (0.068, 0.068, 0.07), segs=6, rings=4)  # knee
        b.box(f"LowerLeg.{s}", "trousers", 0.0, 0.3, 0.13, 0.14, 0.12, 0.13)
        b.box(f"LowerLeg.{s}", "boots", 0.28, 0.45, 0.13, 0.14, 0.125, 0.135)
        # Foot bone: y forward along the foot, z up
        b.box(f"Foot.{s}", "boots", -0.06, 0.15, 0.12, 0.08, 0.12, 0.07, z=-0.005)
        b.box(f"Toes.{s}", "boots", -0.01, 0.07, 0.12, 0.065, 0.11, 0.055, z=-0.012)
    # Catch pole: grip, shaft and the orange loop at the far end
    b.cylinder("Prop.R", "grip", -0.25, 0.12, 0.022)
    b.cylinder("Prop.R", "metal", 0.12, 1.45, 0.016)
    b.torus("Prop.R", "cable", (0, 1.53, 0), 0.08, 0.012)

    bmesh.ops.remove_doubles(b.bm, verts=b.bm.verts, dist=1e-6)
    mesh = bpy.data.meshes.new("AnimalControl")
    b.bm.to_mesh(mesh)
    b.bm.free()
    mesh.materials.append(mat)
    obj = bpy.data.objects.new("AnimalControl", mesh)
    bpy.context.collection.objects.link(obj)
    for bone in arm.data.bones:
        obj.vertex_groups.new(name=bone.name)
    # bmesh deform layer indexes by vertex group order, which matches the bone order above
    obj.parent = arm
    mod = obj.modifiers.new("Armature", "ARMATURE")
    mod.object = arm
    return obj


# ---------------------------------------------------------------------------------------------------------------------
# Animations. Each pose function takes phase t in [0, 1) and returns {bone: (rx, ry, rz)} in radians,
# plus optional "Hips@loc" = (x, y, z) bone-space offset (y is up along the hips bone).

def walk_pose(t, run=False):
    p = 2 * math.pi * t
    s, c = math.sin(p), math.cos(p)
    thigh = 0.85 if run else 0.42
    knee_max = 1.5 if run else 0.8
    arm = 0.75 if run else 0.32
    pose = {}
    for side, ph in (("L", 0.0), ("R", math.pi)):
        sp, cp = math.sin(p + ph), math.cos(p + ph)
        th = thigh * sp
        kn = -((0.25 if run else 0.06) + knee_max * max(0.0, cp))   # knee bends while the leg swings forward
        ft = -(th + kn) * 0.6 + (0.25 * max(0.0, -cp) if run else 0.0)
        pose[f"UpperLeg.{side}"] = (th, 0, 0)
        pose[f"LowerLeg.{side}"] = (kn, 0, 0)
        pose[f"Foot.{side}"] = (ft, 0, 0)
    # Left arm swings against the left leg; the right hand carries the pole, so it barely swings.
    pose["UpperArm.L"] = (-arm * s, 0, 0.06)
    pose["LowerArm.L"] = ((1.3 if run else 0.25) + (0.15 if run else 0.1) * -s, 0, 0)
    pose["UpperArm.R"] = ((0.35 if run else 0.12) + (0.12 if run else 0.06) * s, 0, -0.06)
    pose["LowerArm.R"] = (1.05 if run else 0.65, 0, 0)
    pose["Prop.R"] = (-0.35 if run else -0.25, 0, 0)
    lean = 0.22 if run else 0.04
    pose["Spine"] = (lean * 0.5, -0.05 * s, 0)
    pose["Chest"] = (lean * 0.5, -(0.14 if run else 0.08) * s, 0)
    pose["Hips"] = (0, (0.14 if run else 0.09) * s, 0)
    pose["Neck"] = (-lean * 0.6, 0, 0)
    pose["Head"] = (0, 0.04 * s, 0)
    bob = 0.045 if run else 0.022
    pose["Hips@loc"] = (0, bob * math.cos(2 * p) - (0.05 if run else 0.01), 0)
    return pose


def idle_pose(t):
    p = 2 * math.pi * t
    breathe = math.sin(p)
    return {
        "Spine": (0.01 + 0.012 * breathe, 0, 0),
        "Chest": (-0.015 * breathe, 0, 0),
        "Neck": (0.01 * breathe, 0, 0),
        "Head": (0.03 * math.sin(p * 2 + 0.6), 0.12 * math.sin(p), 0),
        "Shoulder.L": (0, 0, 0.02 * breathe),
        "Shoulder.R": (0, 0, -0.02 * breathe),
        "UpperArm.L": (0.02, 0, 0.05),
        "LowerArm.L": (0.18, 0, 0),
        "UpperArm.R": (0.1, 0, -0.06),
        "LowerArm.R": (0.6, 0, 0),
        "Prop.R": (-0.5 + 0.03 * breathe, 0, 0),
        "UpperLeg.L": (0.02, 0, 0),
        "UpperLeg.R": (-0.02, 0, 0),
        "Hips@loc": (0, 0.004 * breathe, 0),
    }


def _smooth_keys(t, keys):
    """Piecewise smoothstep through (time, value) keys; t and times in [0, 1]."""
    for (t0, v0), (t1, v1) in zip(keys, keys[1:]):
        if t0 <= t <= t1:
            u = 0.0 if t1 == t0 else (t - t0) / (t1 - t0)
            u = u * u * (3 - 2 * u)
            return v0 + (v1 - v0) * u
    return keys[-1][1]


def alert_pose(t):
    # Crouch a little, raise the pole, look left, then right, then back.
    look = _smooth_keys(t, [(0, 0), (0.12, 0), (0.28, 0.85), (0.42, 0.85), (0.62, -0.85), (0.78, -0.85), (0.94, 0), (1, 0)])
    ready = _smooth_keys(t, [(0, 0.6), (0.1, 1.0), (0.9, 1.0), (1, 0.6)])
    jab = 0.05 * math.sin(2 * math.pi * t * 3)
    crouch = 0.35 * ready
    return {
        "Hips": (0, look * 0.15, 0),
        "Spine": (0.12 * ready, look * 0.12, 0),
        "Chest": (0.05 * ready, look * 0.18, 0),
        "Neck": (-0.12 * ready, look * 0.25, 0),
        "Head": (0.02, look * 0.45, 0),
        "UpperArm.L": (0.55 * ready, 0, 0.12),
        "LowerArm.L": (0.9 * ready, 0, 0),
        "UpperArm.R": (0.45 * ready + jab, 0, -0.08),
        "LowerArm.R": (0.75 + 0.2 * ready, 0, 0),
        "Prop.R": (-0.5 - 0.1 * ready, 0, 0),
        "UpperLeg.L": (crouch + 0.05, 0, 0.04),
        "UpperLeg.R": (crouch - 0.05, 0, -0.04),
        "LowerLeg.L": (-crouch * 1.6, 0, 0),
        "LowerLeg.R": (-crouch * 1.6, 0, 0),
        "Foot.L": (crouch * 0.6, 0, 0),
        "Foot.R": (crouch * 0.6, 0, 0),
        "Hips@loc": (0, -0.06 * ready, 0),
    }


ANIMS = [
    # name, frames per loop, pose function
    ("Idle", 72, idle_pose),
    ("Walk", 28, lambda t: walk_pose(t, run=False)),
    ("Run", 16, lambda t: walk_pose(t, run=True)),
    ("Alert", 96, alert_pose),
]


def apply_pose(arm, pose):
    for pb in arm.pose.bones:
        pb.rotation_mode = "XYZ"
        pb.rotation_euler = (0, 0, 0)
        pb.location = (0, 0, 0)
    for key, value in pose.items():
        if key.endswith("@loc"):
            arm.pose.bones[key[:-4]].location = value
        else:
            arm.pose.bones[key].rotation_euler = value


def build_animations(arm):
    arm.animation_data_create()
    actions = {}
    for name, frames, fn in ANIMS:
        act = bpy.data.actions.new(name)
        act.use_fake_user = True
        arm.animation_data.action = act
        for f in range(0, frames + 1, 2):
            apply_pose(arm, fn((f % frames) / frames))
            for pb in arm.pose.bones:
                pb.keyframe_insert("rotation_euler", frame=f + 1)
                pb.keyframe_insert("location", frame=f + 1)
        for fc in _fcurves(act):
            for kp in fc.keyframe_points:
                kp.interpolation = "BEZIER"
        arm.animation_data.action = None
        track = arm.animation_data.nla_tracks.new()
        track.name = name
        strip = track.strips.new(name, 1, act)
        strip.name = name
        track.mute = True
        actions[name] = act
    return actions


def _fcurves(act):
    """F-curves of an action, for both the legacy and the layered (4.4+) action API."""
    if hasattr(act, "layers") and len(act.layers):
        out = []
        for layer in act.layers:
            for strip in layer.strips:
                for bag in strip.channelbags:
                    out.extend(bag.fcurves)
        return out
    return list(act.fcurves)


# ---------------------------------------------------------------------------------------------------------------------
# Export and preview

def export(path):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    bpy.ops.export_scene.gltf(
        filepath=path,
        export_format="GLB",
        export_yup=True,
        export_texcoords=True,
        export_normals=True,
        export_materials="EXPORT",
        export_image_format="AUTO",
        export_skins=True,
        export_def_bones=False,
        export_animations=True,
        export_animation_mode="NLA_TRACKS",
        export_force_sampling=True,
        export_frame_step=1,
        export_optimize_animation_size=True,
        export_all_influences=False,
    )


def render_previews(arm, actions, out_dir):
    os.makedirs(out_dir, exist_ok=True)
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_WORKBENCH"
    shading = scene.display.shading
    shading.light = "STUDIO"
    shading.color_type = "TEXTURE"
    shading.show_object_outline = True
    shading.object_outline_color = (0.02, 0.02, 0.03)
    shading.show_cavity = False
    shading.show_shadows = True
    shading.shadow_intensity = 0.35
    scene.display.light_direction = (0.4, -0.6, 0.7)
    scene.render.film_transparent = False
    world = bpy.data.worlds.new("Preview") if not scene.world else scene.world
    scene.world = world
    world.color = (0.12, 0.14, 0.22)
    scene.render.resolution_x, scene.render.resolution_y = 420, 560
    scene.render.image_settings.file_format = "PNG"

    # Ground plate so the feet read
    bpy.ops.mesh.primitive_plane_add(size=3.0, location=(0, 0, 0))
    plate = bpy.context.active_object
    gm = bpy.data.materials.new("Ground")
    gm.diffuse_color = (0.22, 0.24, 0.3, 1)
    plate.data.materials.append(gm)

    cam_data = bpy.data.cameras.new("Cam")
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = 2.6
    cam = bpy.data.objects.new("Cam", cam_data)
    bpy.context.collection.objects.link(cam)
    scene.camera = cam

    def place(yaw_deg, pitch_deg=8):
        yaw, pitch = math.radians(yaw_deg), math.radians(pitch_deg)
        d = 6.0
        target = Vector((0, 0, 0.92))
        # yaw 0 = looking at the character's face (camera on -Y side)
        pos = target + Vector((math.sin(yaw) * math.cos(pitch), -math.cos(yaw) * math.cos(pitch), math.sin(pitch))) * d
        cam.location = pos
        cam.rotation_euler = (target - pos).to_track_quat("-Z", "Y").to_euler()

    shots = []

    def shot(name, action, frame, yaw):
        arm.animation_data.action = actions[action] if action else None
        if action is None:
            apply_pose(arm, {})
        scene.frame_set(frame)
        place(yaw)
        path = os.path.join(out_dir, f"{name}.png")
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        shots.append(path)

    for n, a in enumerate(arm.animation_data.nla_tracks):
        a.mute = True
    shot("rest_front", None, 1, 0)
    shot("rest_34", None, 1, 35)
    shot("rest_side", None, 1, 90)
    shot("rest_back", None, 1, 180)
    shot("idle", "Idle", 1, 30)
    shot("walk", "Walk", 1 + 7, 70)
    shot("run", "Run", 1 + 4, 70)
    shot("alert", "Alert", 1 + 30, 60)

    try:
        from PIL import Image, ImageDraw
    except ImportError:
        print("Pillow not installed: individual PNGs only")
        return
    labels = ["Rest (front)", "Rest (3/4)", "Rest (side)", "Rest (back)", "Idle", "Walk", "Run", "Alert (look around)"]
    ims = [Image.open(p).convert("RGB") for p in shots]
    w, h = ims[0].size
    sheet = Image.new("RGB", (w * 4, h * 2), (20, 22, 34))
    draw = ImageDraw.Draw(sheet)
    for i, (im, label) in enumerate(zip(ims, labels)):
        x, y = (i % 4) * w, (i // 4) * h
        sheet.paste(im, (x, y))
        draw.text((x + 10, y + 10), label, fill=(235, 235, 240))
    sheet.save(os.path.join(out_dir, "animal_control_sheet.png"))

    # Animated GIF: the four clips side by side, from a 3/4 view
    scene.render.resolution_x, scene.render.resolution_y = 260, 340
    frames = []
    for f in range(0, 96, 2):
        row = []
        for name, length, _ in ANIMS:
            arm.animation_data.action = actions[name]
            scene.frame_set(1 + f % length)
            place(40 if name != "Walk" and name != "Run" else 65)
            p = os.path.join(out_dir, "_gif.png")
            scene.render.filepath = p
            bpy.ops.render.render(write_still=True)
            row.append(Image.open(p).convert("RGB"))
        gw, gh = row[0].size
        fr = Image.new("RGB", (gw * 4, gh))
        d = ImageDraw.Draw(fr)
        for i, im in enumerate(row):
            fr.paste(im, (i * gw, 0))
            d.text((i * gw + 8, 8), ANIMS[i][0], fill=(235, 235, 240))
        frames.append(fr.quantize(colors=128))
    os.remove(os.path.join(out_dir, "_gif.png"))
    frames[0].save(os.path.join(out_dir, "animal_control_anims.gif"), save_all=True, append_images=frames[1:],
                   duration=int(2000 / FPS), loop=0)


def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.render.fps = FPS
    scene.frame_start, scene.frame_end = 1, max(f for _, f, _ in ANIMS) + 1
    mat = make_palette_material()
    arm = build_armature()
    body = build_body(arm, mat)
    actions = build_animations(arm)
    export(OUT)
    tris = sum(len(p.vertices) - 2 for p in body.data.polygons)
    print(f"Exported {OUT}: {tris} triangles, {len(arm.data.bones)} bones, "
          f"{len(actions)} animations, {os.path.getsize(OUT) / 1024:.0f} KB")
    if PREVIEW:
        render_previews(arm, actions, PREVIEW)


if __name__ == "__main__":
    main()
