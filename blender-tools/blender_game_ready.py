"""Game-ready pass, run inside Blender:

    blender --background --factory-startup --python blender_game_ready.py -- job.json

Steps: import raw mesh -> normalize -> (symmetry) -> voxel remesh (watertight) ->
Quadriflow all-quad retopo -> shrinkwrap back onto the source -> UV unwrap + pack ->
bake albedo (from projected vertex colors) and tangent normal map -> auto-rig
(humanoid / quadruped / none) with automatic weights -> LOD1/LOD2 -> export GLB + FBX.

Prints one line starting with GAME_READY_REPORT followed by JSON.
"""
import json
import math
import os
import sys
import time
import traceback

import bmesh
import bpy
import numpy as np
from mathutils import Vector

T0 = time.time()


def log(msg):
    print(f"[game_ready {time.time() - T0:6.1f}s] {msg}", flush=True)


# ----------------------------------------------------------------------------- helpers
def deselect_all():
    for o in bpy.context.view_layer.objects:
        o.select_set(False)


def make_active(obj, also_select=()):
    if bpy.context.object and bpy.context.object.mode != "OBJECT":
        bpy.ops.object.mode_set(mode="OBJECT")
    deselect_all()
    for o in also_select:
        o.select_set(True)
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj


def get_verts(obj):
    n = len(obj.data.vertices)
    co = np.empty(n * 3, dtype=np.float64)
    obj.data.vertices.foreach_get("co", co)
    return co.reshape(-1, 3)


def set_verts(obj, arr):
    obj.data.vertices.foreach_set("co", arr.astype(np.float64).ravel())
    obj.data.update()


def apply_modifier(obj, mod):
    make_active(obj)
    bpy.ops.object.modifier_apply(modifier=mod.name)


def duplicate_mesh(obj, name):
    dup = obj.copy()
    dup.data = obj.data.copy()
    dup.name = name
    dup.data.name = name
    bpy.context.collection.objects.link(dup)
    return dup


def remove_small_islands(obj, keep_ratio=0.01):
    """Delete loose parts smaller than keep_ratio of the biggest part."""
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.verts.ensure_lookup_table()
    seen = set()
    islands = []
    for v in bm.verts:
        if v.index in seen:
            continue
        stack, isl = [v], []
        seen.add(v.index)
        while stack:
            cur = stack.pop()
            isl.append(cur)
            for e in cur.link_edges:
                o = e.other_vert(cur)
                if o.index not in seen:
                    seen.add(o.index)
                    stack.append(o)
        islands.append(isl)
    if len(islands) > 1:
        biggest = max(len(i) for i in islands)
        doomed = [v for isl in islands if len(isl) < biggest * keep_ratio for v in isl]
        if doomed:
            bmesh.ops.delete(bm, geom=doomed, context="VERTS")
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()
    return len(islands)


def make_manifold(obj, voxel):
    """OpenVDB leaves a few coincident-but-unmerged verts; Quadriflow rejects those."""
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=voxel * 0.05)
    for _ in range(3):
        bad = [v for v in bm.verts if not v.is_manifold]
        if not bad:
            break
        bmesh.ops.delete(bm, geom=bad, context="VERTS")
        edges = [e for e in bm.edges if e.is_boundary]
        if edges:
            bmesh.ops.holes_fill(bm, edges=edges, sides=0)
            bmesh.ops.triangulate(bm, faces=[f for f in bm.faces if len(f.verts) > 4])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()


def fill_bake_misses(img, iters=40):
    """Texels where the bake ray missed come out pure black (vertex colours are clamped
    to >= 2/255 upstream, so real black is never exactly 0). Grow neighbour colours into them."""
    w, h = img.size
    px = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(px)
    px = px.reshape(h, w, 4)
    rgb = px[:, :, :3]
    miss = rgb.max(axis=2) < 1e-4
    n_miss = int(miss.sum())
    if n_miss == 0:
        return 0
    known = ~miss
    sentinel = (rgb[:, :, 0] > 0.999) & (rgb[:, :, 1] < 1e-3) & (rgb[:, :, 2] > 0.999)
    known &= ~sentinel
    for _ in range(iters):
        if not miss.any():
            break
        acc = np.zeros_like(rgb)
        cnt = np.zeros(miss.shape, dtype=np.float32)
        for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            k = np.roll(known, (dy, dx), axis=(0, 1))
            acc += np.roll(rgb, (dy, dx), axis=(0, 1)) * k[:, :, None]
            cnt += k
        grow = miss & (cnt > 0)
        rgb[grow] = acc[grow] / cnt[grow][:, None]
        known |= grow
        miss &= ~grow
    px[:, :, :3] = rgb
    img.pixels.foreach_set(px.ravel())
    img.update()
    return n_miss


def fix_backfacing_normals(img):
    """A tangent-space normal can't point away from the surface (blue < 0.5). Those texels come
    from inside-out faces in the AI mesh; replace them with flat normals."""
    w, h = img.size
    px = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(px)
    px = px.reshape(h, w, 4)
    bad = px[:, :, 2] < 0.55
    n = int(bad.sum())
    if n:
        px[bad, 0] = 0.5
        px[bad, 1] = 0.5
        px[bad, 2] = 1.0
        img.pixels.foreach_set(px.ravel())
        img.update()
    return n


def new_material(name):
    mat = bpy.data.materials.new(name)
    if mat.node_tree is None:
        mat.use_nodes = True
    nt = mat.node_tree
    for n in list(nt.nodes):
        nt.nodes.remove(n)
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    out.location = (400, 0)
    return mat, nt, out


# ----------------------------------------------------------------------------- rig placement
def occupancy(points2d, lo, hi, res, dilate=1):
    """Rasterize 2D points into a boolean grid (row 0 = low end of axis 1)."""
    span = np.maximum(hi - lo, 1e-6)
    ij = ((points2d - lo) / span * (res - 1)).round().astype(int)
    ij = np.clip(ij, 0, res - 1)
    g = np.zeros((res, res), dtype=bool)
    g[ij[:, 1], ij[:, 0]] = True
    for _ in range(dilate):
        g2 = g.copy()
        g2[1:, :] |= g[:-1, :]
        g2[:-1, :] |= g[1:, :]
        g2[:, 1:] |= g[:, :-1]
        g2[:, :-1] |= g[:, 1:]
        g = g2
    return g


def runs(row):
    """(start, end) index pairs of True runs in a 1D bool array."""
    d = np.diff(np.concatenate([[0], row.astype(np.int8), [0]]))
    starts = np.where(d == 1)[0]
    ends = np.where(d == -1)[0] - 1
    return list(zip(starts, ends))


def humanoid_joints(V):
    """Joint positions for a standing humanoid. Blender coords: Z up, faces -Y, its left = +X."""
    h = float(V[:, 2].max())
    xmin, xmax = float(V[:, 0].min()), float(V[:, 0].max())
    yc = float(np.median(V[:, 1]))
    R = 160
    side = max(xmax - xmin, h)
    lo = np.array([-side / 2, 0.0])
    hi = np.array([side / 2, side])
    g = occupancy(V[:, [0, 2]], lo, hi, R, dilate=1)  # g[z_row, x_col]
    px = side / (R - 1)
    cx = int(round((0 - lo[0]) / px))

    def z_of(r):
        return r * px

    # crotch: first filled cell from the bottom in the centre column band
    band = g[:, max(0, cx - 1):cx + 2].any(axis=1)
    filled = np.where(band)[0]
    crotch = z_of(filled[0]) if len(filled) else 0.42 * h
    if not (0.12 * h < crotch < 0.62 * h):
        crotch = 0.42 * h

    # neck: narrowest central run in the upper body
    best_w, neck = 1e9, 0.80 * h
    r0 = int((crotch + 0.35 * (h - crotch)) / px)
    r1 = int(0.93 * h / px)
    for r in range(max(r0, 0), min(r1, R)):
        for a, b in runs(g[r]):
            if a <= cx <= b:
                w = b - a
                if w < best_w:
                    best_w, neck = w, z_of(r)
    neck = float(np.clip(neck, crotch + 0.35 * (h - crotch), 0.93 * h))

    def slab(z0, z1):
        return V[(V[:, 2] >= z0) & (V[:, 2] <= z1)]

    def depth_center(z, dz):
        s = slab(z - dz, z + dz)
        return float(np.median(s[:, 1])) if len(s) else yc

    # legs: innermost run on each side at knee height
    knee_z = crotch * 0.5
    rr = int(knee_z / px)
    leg_x = {}
    for sgn in (1, -1):
        cand = []
        for a, b in runs(g[min(rr, R - 1)]):
            mid = ((a + b) / 2) * px + lo[0]
            if mid * sgn > 0:
                cand.append(abs(mid))
        leg_x[sgn] = sgn * (min(cand) if cand else 0.08 * h)
    hip_half = max(abs(leg_x[1]), abs(leg_x[-1]))

    J = {}
    J["Hips"] = (0.0, depth_center(crotch + 0.05 * h, 0.03 * h), crotch + 0.04 * h)
    spine_top = neck - 0.04 * (h - crotch)
    for name, t in (("Spine", 0.30), ("Chest", 0.62)):
        z = J["Hips"][2] + t * (spine_top - J["Hips"][2])
        J[name] = (0.0, depth_center(z, 0.02 * h), z)
    J["Neck"] = (0.0, depth_center(neck, 0.02 * h), neck)
    J["HeadTop"] = (0.0, J["Neck"][1], h * 0.995)
    J["Head"] = (0.0, J["Neck"][1], neck + 0.25 * (h - neck))

    shoulder_z = neck - 0.10 * (neck - crotch)
    torso_half = float(np.clip(hip_half * 2.0, 0.07 * h, 0.45 * (xmax - xmin)))
    for sgn, side_name in ((1, "Left"), (-1, "Right")):
        # legs
        lx = leg_x[sgn]
        legs = V[(V[:, 0] * sgn > 0) & (V[:, 2] < 0.07 * h)]
        foot_x = float(np.median(legs[:, 0])) if len(legs) else lx
        toe_y = float(np.percentile(legs[:, 1], 3)) if len(legs) else yc - 0.08 * h
        heel_y = float(np.percentile(legs[:, 1], 90)) if len(legs) else yc
        ankle_z = max(0.035 * h, 0.12 * crotch)
        J[f"{side_name}UpperLeg"] = (lx, J["Hips"][1], crotch)
        J[f"{side_name}LowerLeg"] = ((lx + foot_x) / 2, depth_center(knee_z, 0.02 * h) - 0.01 * h, knee_z)
        J[f"{side_name}Foot"] = (foot_x, heel_y - 0.25 * (heel_y - toe_y), ankle_z)
        J[f"{side_name}Toes"] = (foot_x, toe_y + 0.35 * (heel_y - toe_y), 0.012 * h)
        J[f"{side_name}ToeEnd"] = (foot_x, toe_y, 0.012 * h)

        # arms: verts outside the torso, between thigh and neck height
        shoulder = np.array([sgn * torso_half * 0.85, J["Chest"][1], shoulder_z])
        arm = V[(V[:, 0] * sgn > torso_half * 1.05) & (V[:, 2] > crotch * 0.45) & (V[:, 2] < neck)]
        if len(arm) > 0.004 * len(V):
            d = np.linalg.norm(arm - shoulder, axis=1)
            tip = arm[np.argsort(d)[-max(5, len(arm) // 100):]].mean(axis=0)
        else:  # arms fused with the body: assume hanging down
            tip = np.array([sgn * torso_half * 1.05, J["Chest"][1], crotch])
        direction = tip - shoulder
        length = np.linalg.norm(direction) + 1e-9
        hand = shoulder + direction * (1.0 - min(0.35, 0.09 * h / length))
        elbow = (shoulder + hand) / 2 + np.array([0, 0.015 * h, 0])  # elbows bend slightly back
        J[f"{side_name}Shoulder"] = (sgn * 0.03 * h, J["Chest"][1], shoulder_z)
        J[f"{side_name}UpperArm"] = tuple(shoulder)
        J[f"{side_name}LowerArm"] = tuple(elbow)
        J[f"{side_name}Hand"] = tuple(hand)
        J[f"{side_name}HandEnd"] = tuple(tip)
    return J


def humanoid_bones(J):
    """(name, head, tail, parent) — names match Unity's Humanoid auto-mapping."""
    B = [
        ("Hips", J["Hips"], J["Spine"], None),
        ("Spine", J["Spine"], J["Chest"], "Hips"),
        ("Chest", J["Chest"], J["Neck"], "Spine"),
        ("Neck", J["Neck"], J["Head"], "Chest"),
        ("Head", J["Head"], J["HeadTop"], "Neck"),
    ]
    for s in ("Left", "Right"):
        B += [
            (f"{s}UpperLeg", J[f"{s}UpperLeg"], J[f"{s}LowerLeg"], "Hips"),
            (f"{s}LowerLeg", J[f"{s}LowerLeg"], J[f"{s}Foot"], f"{s}UpperLeg"),
            (f"{s}Foot", J[f"{s}Foot"], J[f"{s}Toes"], f"{s}LowerLeg"),
            (f"{s}Toes", J[f"{s}Toes"], J[f"{s}ToeEnd"], f"{s}Foot"),
            (f"{s}Shoulder", J[f"{s}Shoulder"], J[f"{s}UpperArm"], "Chest"),
            (f"{s}UpperArm", J[f"{s}UpperArm"], J[f"{s}LowerArm"], f"{s}Shoulder"),
            (f"{s}LowerArm", J[f"{s}LowerArm"], J[f"{s}Hand"], f"{s}UpperArm"),
            (f"{s}Hand", J[f"{s}Hand"], J[f"{s}HandEnd"], f"{s}LowerArm"),
        ]
    return B


def quadruped_bones(V):
    """Bones for a four-legged creature. Blender coords: Z up, head toward -Y."""
    h = float(V[:, 2].max())
    ymin, ymax = float(V[:, 1].min()), float(V[:, 1].max())
    L = ymax - ymin
    ymid = (ymin + ymax) / 2

    feet = V[V[:, 2] < 0.10 * h]
    clusters = {}
    for fb, ysel in (("Front", feet[:, 1] < ymid), ("Back", feet[:, 1] >= ymid)):
        for sgn, side in ((1, "L"), (-1, "R")):
            pts = feet[ysel & (feet[:, 0] * sgn > 0)]
            if len(pts) >= 10:
                clusters[(fb, side)] = np.median(pts, axis=0)
    if len(clusters) < 4:  # fallback proportions
        w = float(V[:, 0].max() - V[:, 0].min())
        for fb, yy in (("Front", ymin + 0.25 * L), ("Back", ymin + 0.78 * L)):
            for sgn, side in ((1, "L"), (-1, "R")):
                clusters.setdefault((fb, side), np.array([sgn * 0.25 * w, yy, 0.0]))
    sh_y = (clusters[("Front", "L")][1] + clusters[("Front", "R")][1]) / 2
    hip_y = (clusters[("Back", "L")][1] + clusters[("Back", "R")][1]) / 2

    band = V[np.abs(V[:, 1] - (sh_y + hip_y) / 2) < 0.12 * L]
    belly = float(np.percentile(band[:, 2], 3)) if len(band) else 0.45 * h
    back = float(np.percentile(band[:, 2], 99)) if len(band) else 0.8 * h
    if belly < 0.12 * h:  # legs leaked into the band
        belly = 0.45 * back
    spine_z = belly + 0.6 * (back - belly)

    B = []
    pelvis = (0.0, hip_y + 0.04 * L, spine_z)
    s1 = (0.0, hip_y + (sh_y - hip_y) * 0.33, spine_z)
    s2 = (0.0, hip_y + (sh_y - hip_y) * 0.66, spine_z)
    chest = (0.0, sh_y, spine_z)
    B += [("Pelvis", pelvis, s1, None), ("Spine1", s1, s2, "Pelvis"),
          ("Spine2", s2, chest, "Spine1")]

    front = V[(V[:, 1] < sh_y - 0.04 * L) & (V[:, 2] > belly)]
    if len(front) > 30:
        tipzone = front[front[:, 1] < ymin + 0.12 * (sh_y - ymin) + 1e-6]
        head_tip = np.median(tipzone, axis=0) if len(tipzone) else front.mean(axis=0)
        mid = front[np.abs(front[:, 1] - (sh_y + head_tip[1]) / 2) < 0.08 * L]
        neck_end = np.median(mid, axis=0) if len(mid) else (np.array(chest) + head_tip) / 2
        neck_end[0] = 0.0
        head_tip[0] = 0.0
        B += [("Neck", chest, tuple(neck_end), "Spine2"),
              ("Head", tuple(neck_end), tuple(head_tip), "Neck")]
    else:
        B += [("Head", chest, (0.0, ymin, spine_z + 0.15 * h), "Spine2")]

    tail = V[(V[:, 1] > hip_y + 0.08 * L) & (V[:, 2] > 0.12 * h)]
    if len(tail) > 0.004 * len(V):
        ys = np.linspace(pelvis[1], float(tail[:, 1].max()), 5)
        pts = [np.array(pelvis)]
        for a, b in zip(ys[:-1], ys[1:]):
            sl = tail[(tail[:, 1] >= a) & (tail[:, 1] <= b)]
            if len(sl):
                p = np.median(sl, axis=0)
                p[0] = 0.0
                pts.append(p)
        parent = "Pelvis"
        for i in range(1, len(pts)):
            if np.linalg.norm(pts[i] - pts[i - 1]) < 1e-3:
                continue
            name = f"Tail{i}"
            B.append((name, tuple(pts[i - 1]), tuple(pts[i]), parent))
            parent = name

    for (fb, side), foot in clusters.items():
        root_y = sh_y if fb == "Front" else hip_y
        parent = "Spine2" if fb == "Front" else "Pelvis"
        x = float(foot[0])
        top = (x * 0.8, root_y, spine_z - 0.15 * (spine_z - belly))
        knee_z = belly * 0.55
        bend = -0.03 * L if fb == "Front" else 0.03 * L  # elbows forward-ish, hocks back
        knee = (x, (root_y + foot[1]) / 2 + bend, knee_z)
        ankle = (x, float(foot[1]), 0.10 * belly)
        toe = (x, float(foot[1]) - 0.04 * L, 0.01 * h)
        pre = f"{fb}Leg.{side}"
        B += [(f"{pre}.Upper", top, knee, parent), (f"{pre}.Lower", knee, ankle, f"{pre}.Upper"),
              (f"{pre}.Foot", ankle, toe, f"{pre}.Lower")]
    return B


def build_armature(bones, name="Rig"):
    arm_data = bpy.data.armatures.new(name)
    arm = bpy.data.objects.new(name, arm_data)
    bpy.context.collection.objects.link(arm)
    make_active(arm)
    bpy.ops.object.mode_set(mode="EDIT")
    eb = arm_data.edit_bones
    for bname, head, tail, parent in bones:
        b = eb.new(bname)
        b.head = Vector(head)
        t = Vector(tail)
        if (t - b.head).length < 1e-3:
            t = b.head + Vector((0, 0, 0.01))
        b.tail = t
    for bname, head, tail, parent in bones:
        if parent:
            eb[bname].parent = eb[parent]
            if (eb[bname].head - eb[parent].tail).length < 1e-4:
                eb[bname].use_connect = True
    bpy.ops.object.mode_set(mode="OBJECT")
    return arm


def skin_mesh(mesh_obj, arm):
    make_active(arm, also_select=[mesh_obj])
    try:
        bpy.ops.object.parent_set(type="ARMATURE_AUTO")
    except Exception as e:  # noqa: BLE001
        log(f"auto weights failed ({e}); using envelope")
        bpy.ops.object.parent_set(type="ARMATURE_ENVELOPE")
    fix_unweighted(mesh_obj, arm)


def fix_unweighted(mesh_obj, arm):
    """Bone-heat sometimes leaves verts with no weight: give them to the nearest bone."""
    me = mesh_obj.data
    unweighted = [v.index for v in me.vertices if sum(g.weight for g in v.groups) < 1e-4]
    if not unweighted:
        return 0
    segs = []
    for b in arm.data.bones:
        if not b.use_deform:
            continue
        segs.append((b.name, np.array(b.head_local), np.array(b.tail_local)))
    V = get_verts(mesh_obj)[unweighted]
    best = np.full(len(V), 1e9)
    best_name = np.empty(len(V), dtype=object)
    for name, a, b in segs:
        ab = b - a
        t = np.clip(((V - a) @ ab) / max(ab @ ab, 1e-9), 0, 1)
        d = np.linalg.norm(V - (a + t[:, None] * ab), axis=1)
        m = d < best
        best[m] = d[m]
        best_name[m] = name
    for name in set(best_name):
        vg = mesh_obj.vertex_groups.get(name) or mesh_obj.vertex_groups.new(name=name)
        idx = [unweighted[i] for i in np.where(best_name == name)[0]]
        vg.add(idx, 1.0, "REPLACE")
    log(f"assigned {len(unweighted)} unweighted verts to nearest bones")
    return len(unweighted)


# ----------------------------------------------------------------------------- main
def run(cfg):
    report = {"ok": False}
    H = float(cfg.get("height", 1.0))
    name = cfg.get("name", "Model")
    out_dir = cfg["out_dir"]
    os.makedirs(out_dir, exist_ok=True)

    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=cfg["raw_glb"])
    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    if not meshes:
        raise RuntimeError("No mesh imported")
    make_active(meshes[0], also_select=meshes)
    if len(meshes) > 1:
        bpy.ops.object.join()
    src = bpy.context.active_object
    for o in list(bpy.context.scene.objects):
        if o is not src:
            bpy.data.objects.remove(o, do_unlink=True)
    src.parent = None
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    src.name = "HighResSource"

    # normalize: height = H, centred on X/Y, feet at z=0
    V = get_verts(src)
    s = H / max(1e-6, V[:, 2].max() - V[:, 2].min())
    V *= s
    V[:, 0] -= (V[:, 0].max() + V[:, 0].min()) / 2
    V[:, 1] -= (V[:, 1].max() + V[:, 1].min()) / 2
    V[:, 2] -= V[:, 2].min()
    # If the AI generated a flat ground-plane slab on the underside, gently arch the inner belly
    # upward while keeping the outer legs/contact edge at z=0 so it still stands cleanly.
    flat = V[:, 2] < 0.025 * H
    if flat.mean() > 0.10 and flat.sum() > 20:
        rx = max(1e-4, float(np.percentile(np.abs(V[flat, 0]), 95)))
        ry = max(1e-4, float(np.percentile(np.abs(V[flat, 1]), 95)))
        r = np.sqrt((V[:, 0] / rx) ** 2 + (V[:, 1] / ry) ** 2)
        z_fade = np.clip(1.0 - V[:, 2] / (0.14 * H), 0.0, 1.0)
        arch = np.clip(1.0 - (r / 0.76) ** 2, 0.0, 1.0) ** 1.4
        V[:, 2] += 0.085 * H * arch * z_fade
        log("rounded flat underside belly")
    set_verts(src, V)
    src.data.shade_smooth()
    has_color = len(src.data.color_attributes) > 0
    log(f"imported {len(V)} verts, color={has_color}")

    work = duplicate_mesh(src, f"{name}_LOD0")
    make_active(work)
    work.data.materials.clear()
    for ca in list(work.data.color_attributes):
        work.data.color_attributes.remove(ca)

    sym = bool(cfg.get("symmetry", False))
    if sym:
        bm = bmesh.new()
        bm.from_mesh(work.data)
        geom = bm.verts[:] + bm.edges[:] + bm.faces[:]
        bmesh.ops.bisect_plane(bm, geom=geom, plane_co=(0, 0, 0), plane_no=(1, 0, 0), clear_inner=True)
        bm.to_mesh(work.data)
        bm.free()
        mir = work.modifiers.new("Mirror", "MIRROR")
        mir.use_axis[0] = True
        mir.use_clip = True
        mir.use_mirror_merge = True
        mir.merge_threshold = 0.002 * H
        apply_modifier(work, mir)

    # watertight voxel shell (makes Quadriflow reliable, closes the mirror seam)
    rem = work.modifiers.new("Voxel", "REMESH")
    rem.mode = "VOXEL"
    voxel = H / float(cfg.get("voxel_res", 260))
    rem.voxel_size = voxel
    rem.adaptivity = 0.0
    apply_modifier(work, rem)
    islands = remove_small_islands(work, 0.02)
    make_manifold(work, voxel)
    log(f"voxel shell: {len(work.data.vertices)} verts, {islands} parts")

    target = int(cfg.get("target_quads", 10000))
    make_active(work)
    before = len(work.data.polygons)
    try:
        bpy.ops.object.quadriflow_remesh(
            use_mesh_symmetry=sym, use_preserve_sharp=False, use_preserve_boundary=False,
            preserve_attributes=False, smooth_normals=False, mode="FACES",
            target_faces=target, seed=0,
        )
    except Exception as e:  # noqa: BLE001
        log(f"quadriflow raised: {e}")
    if len(work.data.polygons) == before or len(work.data.polygons) < target * 0.3:
        log("quadriflow failed -> decimate fallback")
        dec = work.modifiers.new("Dec", "DECIMATE")
        dec.ratio = min(1.0, target * 2 / max(1, len(work.data.polygons)))
        apply_modifier(work, dec)
        report["quadriflow"] = "failed"
    remove_small_islands(work, 0.02)

    sw = work.modifiers.new("Wrap", "SHRINKWRAP")
    sw.target = src
    sw.wrap_method = "PROJECT"
    sw.use_project_z = False
    sw.use_negative_direction = True
    sw.use_positive_direction = True
    sw.project_limit = 0.03 * H
    apply_modifier(work, sw)
    # relax the quad flow a little, then snap back onto the surface
    make_active(work)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.vertices_smooth(factor=0.5, repeat=2)
    bpy.ops.object.mode_set(mode="OBJECT")
    sw2 = work.modifiers.new("Snap", "SHRINKWRAP")
    sw2.target = src
    sw2.wrap_method = "NEAREST_SURFACEPOINT"
    apply_modifier(work, sw2)
    work.data.shade_smooth()
    polys = work.data.polygons
    report["faces"] = len(polys)
    report["quads"] = sum(1 for p in polys if len(p.vertices) == 4)
    report["verts"] = len(work.data.vertices)
    log(f"quad mesh: {report['faces']} faces, {report['quads']} quads")

    # UVs
    make_active(work)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=math.radians(66), island_margin=0.003, area_weight=0.0,
                             correct_aspect=True, scale_to_bounds=False)
    bpy.ops.uv.pack_islands(rotate=True, margin=0.003)
    bpy.ops.object.mode_set(mode="OBJECT")

    # ---------------------------------------------------------------- bake
    tex = int(cfg.get("texture_size", 2048))
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    if cfg.get("gpu_bake", True):
        try:
            prefs = bpy.context.preferences.addons["cycles"].preferences
            for dev_type in ("OPTIX", "CUDA"):
                try:
                    prefs.compute_device_type = dev_type
                    prefs.get_devices()
                    gpus = [d for d in prefs.devices if d.type == dev_type]
                    if gpus:
                        for d in prefs.devices:
                            d.use = d.type == dev_type
                        scene.cycles.device = "GPU"
                        log(f"baking on GPU ({dev_type})")
                        break
                except Exception:  # noqa: BLE001
                    continue
        except Exception as e:  # noqa: BLE001
            log(f"GPU bake unavailable: {e}")
    scene.cycles.samples = 1
    scene.render.bake.margin = 16
    scene.render.bake.use_selected_to_active = True
    scene.render.bake.cage_extrusion = 0.025 * H
    scene.render.bake.max_ray_distance = 0.08 * H

    albedo = bpy.data.images.new(f"{name}_albedo", tex, tex, alpha=False)
    normal = bpy.data.images.new(f"{name}_normal", tex, tex, alpha=False, float_buffer=False)
    normal.colorspace_settings.name = "Non-Color"
    normal.generated_color = (0.5, 0.5, 1.0, 1.0)

    # source material: emission = projected vertex colour
    smat, snt, sout = new_material("BakeSource")
    emi = snt.nodes.new("ShaderNodeEmission")
    if has_color:
        vc = snt.nodes.new("ShaderNodeVertexColor")
        vc.layer_name = src.data.color_attributes[0].name
        # glTF treats COLOR_0 as linear, but our values are sRGB picture colours; the bake into an
        # sRGB texture would brighten them, so undo that here.
        gam = snt.nodes.new("ShaderNodeGamma")
        gam.inputs["Gamma"].default_value = 2.2
        snt.links.new(vc.outputs["Color"], gam.inputs["Color"])
        snt.links.new(gam.outputs["Color"], emi.inputs["Color"])
    else:
        emi.inputs["Color"].default_value = (0.7, 0.7, 0.7, 1)
    snt.links.new(emi.outputs["Emission"], sout.inputs["Surface"])
    src.data.materials.clear()
    src.data.materials.append(smat)

    mat, nt, out = new_material(f"{name}_Mat")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.location = (100, 0)
    bsdf.inputs["Roughness"].default_value = 0.6
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    t_alb = nt.nodes.new("ShaderNodeTexImage")
    t_alb.image = albedo
    t_alb.location = (-400, 200)
    t_nrm = nt.nodes.new("ShaderNodeTexImage")
    t_nrm.image = normal
    t_nrm.location = (-400, -200)
    nmap = nt.nodes.new("ShaderNodeNormalMap")
    nmap.location = (-150, -200)
    work.data.materials.clear()
    work.data.materials.append(mat)

    def bake(node, kind):
        for n in nt.nodes:
            n.select = False
        node.select = True
        nt.nodes.active = node
        make_active(work, also_select=[src])
        # colour: reach further (misses get filled); normals: stay tight so rays never
        # hit a neighbouring surface (wrong normals show up as dark smudges)
        reach = (0.02, 0.06) if kind == "EMIT" else (0.01, 0.03)
        kw = dict(type=kind, use_selected_to_active=True, cage_extrusion=reach[0] * H,
                  max_ray_distance=reach[1] * H, margin=16)
        if kind == "NORMAL":
            kw["normal_space"] = "TANGENT"
        bpy.ops.object.bake(**kw)

    try:
        albedo.generated_color = (1.0, 0.0, 1.0, 1.0)  # sentinel for "outside UV islands"
        bake(t_alb, "EMIT")
        fixed = fill_bake_misses(albedo)
        log(f"albedo baked ({fixed} missed texels filled)")
        if cfg.get("bake_normal", True):
            bake(t_nrm, "NORMAL")
            log(f"normal baked ({fill_bake_misses(normal)} missed, {fix_backfacing_normals(normal)} flipped texels fixed)")
        report["baked"] = True
    except Exception as e:  # noqa: BLE001
        log(f"bake failed: {e}")
        report["baked"] = False

    alb_path = os.path.join(out_dir, f"{name}_albedo.png")
    nrm_path = os.path.join(out_dir, f"{name}_normal.png")
    for img, path in ((albedo, alb_path), (normal, nrm_path)):
        img.filepath_raw = path
        img.file_format = "PNG"
        img.save()
    nt.links.new(t_alb.outputs["Color"], bsdf.inputs["Base Color"])
    if cfg.get("bake_normal", True) and report.get("baked"):
        nt.links.new(t_nrm.outputs["Color"], nmap.inputs["Color"])
        nt.links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])
    report["textures"] = [alb_path, nrm_path]

    # ---------------------------------------------------------------- rig
    subject = cfg.get("subject", "prop")
    arm = None
    if cfg.get("rig", True) and subject in ("humanoid", "quadruped"):
        Vsrc = get_verts(src)  # dense source = better joint estimates
        try:
            bones = humanoid_bones(humanoid_joints(Vsrc)) if subject == "humanoid" else quadruped_bones(Vsrc)
            arm = build_armature(bones)
            skin_mesh(work, arm)
            report["bones"] = len(bones)
            report["rig"] = subject
            log(f"rigged as {subject}: {len(bones)} bones")
        except Exception as e:  # noqa: BLE001
            log(f"rig failed: {e}\n{traceback.format_exc()}")
            report["rig"] = f"failed: {e}"
            if arm:
                bpy.data.objects.remove(arm, do_unlink=True)
                arm = None
            work.parent = None
            work.modifiers.clear()
    bpy.data.objects.remove(src, do_unlink=True)

    # ---------------------------------------------------------------- LODs
    lods = [work]
    for i, ratio in enumerate(cfg.get("lod_ratios", [0.5, 0.25]), start=1):
        lod = duplicate_mesh(work, f"{name}_LOD{i}")
        for m in list(lod.modifiers):
            lod.modifiers.remove(m)
        dec = lod.modifiers.new("Dec", "DECIMATE")
        dec.ratio = ratio
        apply_modifier(lod, dec)
        if arm:
            lod.parent = arm
            am = lod.modifiers.new("Armature", "ARMATURE")
            am.object = arm
        lods.append(lod)
    report["lod_tris"] = [sum(len(p.vertices) - 2 for p in o.data.polygons) for o in lods]

    # ---------------------------------------------------------------- export
    glb_path = os.path.join(out_dir, f"{name}.glb")
    fbx_path = os.path.join(out_dir, f"{name}.fbx")
    make_active(work, also_select=[arm] if arm else [])
    bpy.ops.export_scene.gltf(filepath=glb_path, use_selection=True, export_format="GLB",
                              export_animations=False)
    make_active(work, also_select=lods + ([arm] if arm else []))
    bpy.ops.export_scene.fbx(
        filepath=fbx_path, use_selection=True,
        object_types={"ARMATURE", "MESH"}, add_leaf_bones=False,
        apply_unit_scale=True, apply_scale_options="FBX_SCALE_UNITS",
        axis_forward="-Z", axis_up="Y", mesh_smooth_type="FACE",
        use_armature_deform_only=True, bake_anim=False,
        path_mode="COPY", embed_textures=True,
    )
    if cfg.get("save_blend", True):
        bpy.ops.wm.save_as_mainfile(filepath=os.path.join(out_dir, f"{name}.blend"))
    report.update(ok=True, glb=glb_path, fbx=fbx_path, seconds=round(time.time() - T0, 1))
    return report


if __name__ == "__main__":
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    job = json.load(open(argv[0], encoding="utf-8"))
    try:
        rep = run(job)
    except Exception as exc:  # noqa: BLE001
        rep = {"ok": False, "error": str(exc), "trace": traceback.format_exc()[-1500:]}
    print("GAME_READY_REPORT " + json.dumps(rep), flush=True)
