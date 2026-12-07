"""Turnaround-sheet handling: cut the sheet into separate views, decide which is the
front / side / back, work out which way a side view faces, and build the view dict that
Hunyuan3D-2mv expects ({'front','left','back','right'}).

Hunyuan3D-2mv conventions (checked against its example images):
  front = subject faces the camera
  left  = subject faces the LEFT edge of the image
  back  = seen from behind
  right = subject faces the RIGHT edge of the image
"""
from __future__ import annotations

from dataclasses import dataclass, field

import cv2
import numpy as np
from PIL import Image

ROLES = ("front", "left", "back", "right")


@dataclass
class View:
    image: Image.Image          # RGBA crop, background transparent
    mask: np.ndarray            # bool, same size as image
    bbox: tuple                 # (x0, y0, x1, y1) in the sheet
    role: str = "ignore"
    facing: str = ""            # for side views: 'left' / 'right' (direction the subject faces)
    notes: list = field(default_factory=list)


# ----------------------------------------------------------------------------- masks
def _fill_small_holes(mask: np.ndarray, max_frac: float = 0.02) -> np.ndarray:
    """Fill enclosed holes (e.g. white shirt on white paper) but not big gaps like an arm loop."""
    inv = (~mask).astype(np.uint8)
    n, lab, stats, _ = cv2.connectedComponentsWithStats(inv, connectivity=4)
    h, w = mask.shape
    out = mask.copy()
    limit = max_frac * h * w
    for i in range(1, n):
        x, y, bw, bh, area = stats[i]
        touches_border = x == 0 or y == 0 or x + bw >= w or y + bh >= h
        if not touches_border and area < limit:
            out[lab == i] = True
    return out


def foreground_alpha(img: Image.Image, remover) -> np.ndarray:
    """uint8 alpha for the whole sheet. Uses the image's own transparency if it has any,
    otherwise rembg, unioned with a plain-background colour key when the paper is uniform."""
    if img.mode in ("RGBA", "LA") or (img.mode == "P" and "transparency" in img.info):
        a = np.array(img.convert("RGBA"))[:, :, 3]
        if (a < 250).mean() > 0.05:  # real transparency present
            return a
    rgb = np.array(img.convert("RGB")).astype(np.int16)
    alpha = np.array(remover(img.convert("RGB")))[:, :, 3].astype(np.uint8)

    border = np.concatenate([rgb[0], rgb[-1], rgb[:, 0], rgb[:, -1]])
    bg = np.median(border, axis=0)
    noise = np.abs(border - bg).max(axis=1).mean()
    if noise < 12:  # uniform paper colour
        key = (np.abs(rgb - bg).max(axis=2) > max(8.0, 4.0 * noise + 6.0)).astype(np.uint8)
        key = cv2.morphologyEx(key, cv2.MORPH_OPEN, np.ones((3, 3), np.uint8))
        alpha = np.maximum(alpha, key * 255)
    m = _fill_small_holes(alpha > 25)
    alpha[m & (alpha < 128)] = 255
    return alpha


# ----------------------------------------------------------------------------- splitting
def _split_tall_column(m: np.ndarray, x0: int, y0: int, x1: int, y1: int):
    """If stacked views (e.g. FRONT / SIDE / BACK) got merged vertically, split at horizontal empty valleys."""
    sub = m[y0:y1, x0:x1]
    bh, bw = sub.shape
    if bh <= 1.35 * bw:
        return [(m, int(sub.sum()), (x0, y0, x1, y1))]
    row_counts = sub.sum(axis=1)
    empty = row_counts <= max(2, int(0.02 * bw))
    # Find contiguous non-empty vertical bands
    bands, in_band, s = [], False, 0
    for r in range(bh):
        if not empty[r] and not in_band:
            in_band, s = True, r
        elif empty[r] and in_band:
            in_band = False
            if r - s >= 12:
                bands.append((s, r))
    if in_band and bh - s >= 12:
        bands.append((s, bh))
    if len(bands) <= 1:
        return [(m, int(sub.sum()), (x0, y0, x1, y1))]
    out = []
    for r0, r1 in bands:
        bm = np.zeros_like(m)
        bm[y0 + r0:y0 + r1, x0:x1] = m[y0 + r0:y0 + r1, x0:x1]
        ys, xs = np.where(bm)
        if len(xs) > 0:
            out.append((bm, int(bm.sum()), (int(xs.min()), int(ys.min()), int(xs.max()) + 1, int(ys.max()) + 1)))
    return out


def split_sheet(img: Image.Image, remover, min_area_frac=0.055, min_height_frac=0.24) -> list[View]:
    """Cut a sheet into one View per figure. Small things (labels, arrows, colour swatches,
    detail callouts) are dropped by size relative to the biggest figure."""
    rgba = np.array(img.convert("RGBA"))
    alpha = foreground_alpha(img, remover)
    mask = alpha > 25
    H, W = mask.shape
    k = max(2, int(0.004 * min(H, W)))
    merged = cv2.dilate(mask.astype(np.uint8), np.ones((k, k), np.uint8))
    n, lab, stats, _ = cv2.connectedComponentsWithStats(merged, connectivity=8)
    comps = []
    for i in range(1, n):
        m = (lab == i) & mask
        area = int(m.sum())
        if area == 0:
            continue
        ys, xs = np.where(m)
        comps.extend(_split_tall_column(m, int(xs.min()), int(ys.min()), int(xs.max()) + 1, int(ys.max()) + 1))
    if not comps:
        return []
    max_area = max(c[1] for c in comps)
    max_h = max(c[2][3] - c[2][1] for c in comps)
    comps = [c for c in comps if c[1] >= min_area_frac * max_area and (c[2][3] - c[2][1]) >= min_height_frac * max_h]

    # reading order: rows top-to-bottom, then left-to-right
    comps.sort(key=lambda c: (c[2][1] + c[2][3]) / 2)
    rows, cur = [], []
    for c in comps:
        cy = (c[2][1] + c[2][3]) / 2
        if cur and abs(cy - np.mean([(d[2][1] + d[2][3]) / 2 for d in cur])) > 0.5 * max_h:
            rows.append(cur)
            cur = []
        cur.append(c)
    if cur:
        rows.append(cur)
    ordered = [c for row in rows for c in sorted(row, key=lambda c: c[2][0])]

    views = []
    for m, _, (x0, y0, x1, y1) in ordered:
        pad = int(0.04 * max(x1 - x0, y1 - y0))
        X0, Y0, X1, Y1 = max(0, x0 - pad), max(0, y0 - pad), min(W, x1 + pad), min(H, y1 + pad)
        crop = rgba[Y0:Y1, X0:X1].copy()
        cm = m[Y0:Y1, X0:X1]
        crop[:, :, 3] = np.where(cm, np.maximum(alpha[Y0:Y1, X0:X1], 1), 0).astype(np.uint8)
        views.append(View(Image.fromarray(crop, "RGBA"), cm, (X0, Y0, X1, Y1)))
    return views


def view_from_image(img: Image.Image, remover) -> View:
    """A single picture (not a sheet): keep the biggest figure only."""
    views = split_sheet(img, remover, min_area_frac=0.0, min_height_frac=0.0)
    if not views:
        rgba = img.convert("RGBA")
        return View(rgba, np.array(rgba)[:, :, 3] > 25, (0, 0, rgba.width, rgba.height))
    return max(views, key=lambda v: v.mask.sum())


# ----------------------------------------------------------------------------- analysis
def _norm_mask(m: np.ndarray, H=128) -> np.ndarray:
    ys, xs = np.where(m)
    if len(xs) == 0:
        return np.zeros((H, 2 * H), bool)
    c = m[ys.min():ys.max() + 1, xs.min():xs.max() + 1].astype(np.uint8) * 255
    w = max(1, min(2 * H, int(round(c.shape[1] * H / c.shape[0]))))
    c = cv2.resize(c, (w, H), interpolation=cv2.INTER_AREA) > 127
    out = np.zeros((H, 2 * H), bool)
    x0 = (2 * H - w) // 2
    out[:, x0:x0 + w] = c
    return out


def _iou(a, b):
    u = (a | b).sum()
    return float((a & b).sum() / u) if u else 0.0


def symmetry_score(mask: np.ndarray) -> float:
    """1.0 = perfectly left/right symmetric silhouette."""
    n = _norm_mask(mask)
    return _iou(n, n[:, ::-1])


def side_facing(mask: np.ndarray, subject: str, grounding=None, image=None) -> tuple[str, str]:
    """Which way a side view faces ('left'/'right') and why."""
    if grounding is not None and image is not None and subject == "quadruped":
        try:
            box = grounding(image, "head")
            if box is not None:
                ys, xs = np.where(mask)
                hx = (box[0] + box[2]) / 2
                return ("left" if hx < (xs.min() + xs.max()) / 2 else "right"), "head found by vision model"
        except Exception:  # noqa: BLE001
            pass
    ys, xs = np.where(mask)
    if len(xs) == 0:
        return "left", "default"
    y0, y1 = ys.min(), ys.max()
    h = max(1, y1 - y0)
    cx = (xs.min() + xs.max()) / 2

    def row_cx(a, b):  # a,b = fractions of height measured from the top
        sel = (ys >= y0 + a * h) & (ys <= y0 + b * h)
        return float(xs[sel].mean()) if sel.any() else cx

    if subject == "quadruped":
        top = row_cx(0.0, 0.40)  # head/neck usually rise at the front
        return ("left" if top < cx else "right"), "head mass"
    # humanoid / prop: toes stick out in front of the ankles
    d = row_cx(0.95, 1.0) - row_cx(0.65, 0.85)
    if abs(d) > 0.012 * h:
        return ("left" if d < 0 else "right"), "feet direction"
    nose = row_cx(0.10, 0.30)  # faces/hair: weak fallback
    return ("left" if nose < cx else "right"), "weak guess (check)"


def assign_roles(views: list[View], subject: str = "humanoid", override: str = "", grounding=None) -> list[View]:
    """Decide front/left/back/right/ignore for each view.

    override: optional comma list in sheet order, e.g. "front, left, back" or
              "front, ignore, side, back" ('side' = work out left/right automatically).
    """
    for v in views:
        v.role, v.facing, v.notes = "ignore", "", []
    if not views:
        return views

    if override.strip():
        tags = [t.strip().lower() for t in override.split(",")]
        for v, t in zip(views, tags):
            if t in ("side", "profile"):
                v.facing, why = side_facing(v.mask, subject, grounding, v.image)
                v.role = v.facing
                v.notes.append(f"side view facing {v.facing} ({why})")
            elif t in ROLES or t == "ignore":
                v.role = t
                if t in ("left", "right"):
                    v.facing = t
        return views

    # If views[0] is an asymmetric 3/4 hero view while a symmetric orthographic front+back pair exists, prefer the orthographic front
    front_idx = 0
    if len(views) >= 3 and symmetry_score(views[0].mask) < 0.78:
        sym_cands = [i for i in range(1, len(views)) if symmetry_score(views[i].mask) >= 0.84]
        if sym_cands:
            front_idx = sym_cands[0]

    views[front_idx].role = "front"
    if len(views) == 1:
        return views

    nf = _norm_mask(views[front_idx].mask)
    rest = [i for i in range(len(views)) if i != front_idx]
    back_score = {i: _iou(nf[:, ::-1], _norm_mask(views[i].mask)) for i in rest}
    same_score = {i: _iou(nf, _norm_mask(views[i].mask)) for i in rest}
    similarity = {i: max(back_score[i], same_score[i]) for i in rest}

    back = None
    if len(rest) == 1:
        if back_score[rest[0]] > 0.80:
            back = rest[0]
    else:
        cand = max(rest, key=lambda i: back_score[i])
        if back_score[cand] > 0.65:
            back = cand
    if back is not None:
        views[back].role = "back"
        views[back].notes.append(f"silhouette matches mirrored front ({back_score[back]:.2f})")
        rest.remove(back)

    # side views = the silhouettes least like the front
    rest.sort(key=lambda i: similarity[i])
    sides = [i for i in rest if similarity[i] < 0.72][:2] or rest[:1]
    for i in sides:
        v = views[i]
        v.facing, why = side_facing(v.mask, subject, grounding, v.image)
        if any(views[j].role == v.facing for j in range(len(views))):
            continue  # already have that side
        v.role = v.facing
        v.notes.append(f"side view facing {v.facing} ({why})")
    for v in views:
        if v.role == "ignore":
            v.notes.append("not used (3/4 view or duplicate)")
    return views


def build_mv_dict(views: list[View], mirror_missing_side: bool = True) -> dict:
    """{'front': img, 'left': img, ...} in the order Hunyuan expects."""
    out = {v.role: v.image for v in views if v.role in ROLES}
    if mirror_missing_side:
        if "left" in out and "right" not in out:
            out["right"] = out["left"].transpose(Image.FLIP_LEFT_RIGHT)
        elif "right" in out and "left" not in out:
            out["left"] = out["right"].transpose(Image.FLIP_LEFT_RIGHT)
    return {r: out[r] for r in ROLES if r in out}
