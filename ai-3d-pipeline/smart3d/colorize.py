"""Paint the reference views onto the generated mesh.

Each view is projected orthographically onto the vertices it can actually see (depth test),
weighted by how squarely the surface faces that camera. Vertices no view can see get colour
grown in from their neighbours over the mesh surface, so there are no grey/median patches.

Hunyuan3D mesh frame: Y up, the subject faces +Z, the subject's left is +X.
"""
from __future__ import annotations

import cv2
import numpy as np
import scipy.sparse as sp
import trimesh
from PIL import Image

# role -> (image-right axis, direction from subject toward the camera)
VIEW_AXES = {
    "front": (np.array([1.0, 0, 0]), np.array([0, 0, 1.0])),
    "left": (np.array([0, 0, -1.0]), np.array([1.0, 0, 0])),
    "back": (np.array([-1.0, 0, 0]), np.array([0, 0, -1.0])),
    "right": (np.array([0, 0, 1.0]), np.array([-1.0, 0, 0])),
}
VIEW_TRUST = {"front": 1.4, "back": 1.0, "left": 0.9, "right": 0.9}


def _project_one(V, N, img: Image.Image, role: str, extent: float):
    arr = np.array(img.convert("RGBA"))
    H, W = arr.shape[:2]
    fg_raw = arr[:, :, 3] > 200
    ek = max(3, int(0.012 * max(1, min(H, W))))
    fg = cv2.erode(fg_raw.astype(np.uint8), np.ones((ek, ek), np.uint8)) > 0
    if not fg.any():
        fg = fg_raw
    ys, xs = np.where(fg)
    if len(xs) < 50:
        return None
    ix0, ix1, iy0, iy1 = xs.min(), xs.max(), ys.min(), ys.max()

    u_ax, d_ax = VIEW_AXES[role]
    U = V @ u_ax
    Y = V[:, 1]
    D = V @ d_ax  # bigger = closer to that camera
    s = (iy1 - iy0) / max(1e-6, Y.max() - Y.min())  # match heights, keep proportions
    px = (ix0 + ix1) / 2 + (U - (U.max() + U.min()) / 2) * s
    py = iy0 + (Y.max() - Y) * s
    pxi = np.clip(np.round(px).astype(int), 0, W - 1)
    pyi = np.clip(np.round(py).astype(int), 0, H - 1)

    # depth buffer on a coarser grid so the vertex splats close up
    cell = max(1, int(round((iy1 - iy0) / 320)))
    gx, gy = pxi // cell, pyi // cell
    zb = np.full((H // cell + 1, W // cell + 1), -np.inf, dtype=np.float32)
    np.maximum.at(zb, (gy, gx), D.astype(np.float32))
    zb = cv2.dilate(zb, np.ones((3, 3), np.uint8))
    visible = D >= zb[gy, gx] - 0.012 * extent

    facing = np.clip(N @ d_ax, 0.0, 1.0)
    facing[facing < 0.22] = 0.0
    w = (facing ** 3) * visible * fg[pyi, pxi] * VIEW_TRUST.get(role, 1.0)
    col = arr[pyi, pxi, :3].astype(np.float32)
    return w, col


def _grow_colors(mesh: trimesh.Trimesh, col: np.ndarray, known: np.ndarray, iters: int = 400):
    """Fill unknown vertices with the average of known neighbours, ring by ring."""
    e = mesh.edges_unique
    n = len(mesh.vertices)
    A = sp.coo_matrix((np.ones(len(e) * 2), (np.r_[e[:, 0], e[:, 1]], np.r_[e[:, 1], e[:, 0]])), shape=(n, n)).tocsr()
    col = col.copy()
    known = known.copy()
    for _ in range(iters):
        if known.all():
            break
        k = known.astype(np.float32)
        cnt = A @ k
        grow = (~known) & (cnt > 0)
        if not grow.any():
            break
        summed = A @ (col * k[:, None])
        col[grow] = summed[grow] / cnt[grow, None]
        known |= grow
    if not known.all():
        col[~known] = np.median(col[known], axis=0) if known.any() else 180
    return col


def paint_mesh(mesh: trimesh.Trimesh, views: dict, subdivide_below: int = 350_000) -> tuple[trimesh.Trimesh, dict]:
    """Returns (mesh with vertex colours, stats). views = {'front': RGBA image, ...}."""
    if len(mesh.vertices) < subdivide_below:
        mesh = mesh.subdivide()  # more vertices = sharper colour detail after baking
    V = mesh.vertices.astype(np.float64)
    N = mesh.vertex_normals.astype(np.float64)
    extent = float(np.ptp(V, axis=0).max())
    acc = np.zeros((len(V), 3))
    wsum = np.zeros(len(V))
    for role, img in views.items():
        if role not in VIEW_AXES or img is None:
            continue
        r = _project_one(V, N, img, role, extent)
        if r is None:
            continue
        w, col = r
        acc += w[:, None] * col
        wsum += w
    known = wsum > 0.02
    col = np.zeros((len(V), 3), np.float32)
    col[known] = acc[known] / wsum[known, None]
    # Keep downward-facing underside clean (median body colour) instead of streaking perimeter stripes
    bottom = N[:, 1] < -0.55
    known &= ~bottom
    col = _grow_colors(mesh, col, known)
    if known.any():
        body_med = np.median(col[known], axis=0)
        if bottom.any():
            b_w = np.clip((-N[:, 1] - 0.55) / 0.35, 0.0, 1.0)[:, None]
            col = col * (1.0 - b_w) + body_med[None, :] * b_w
        # Prevent grazing top-of-head areas between spikes from flooding with red spike Voronoi patches
        top_grazing = (N[:, 1] > 0.62) & (wsum < 0.08)
        if top_grazing.any():
            col[top_grazing] = col[top_grazing] * 0.25 + body_med * 0.75
    col = np.clip(col, 10, 255).astype(np.uint8)  # never pure black: the baker treats 0 as "ray missed"
    mesh.visual = trimesh.visual.ColorVisuals(mesh=mesh, vertex_colors=np.c_[col, np.full(len(col), 255, np.uint8)])
    stats = {"seen_by_a_view": float(known.mean()), "verts": len(V)}
    return mesh, stats
