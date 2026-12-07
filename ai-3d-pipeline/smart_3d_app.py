"""Smart Game-Ready 3D Generator (8 GB VRAM)

  turnaround sheet -> split into views -> Hunyuan3D-2mv (multi-view, so the back and sides
  are built from your drawings instead of guessed) -> paint every view onto the mesh ->
  Blender: watertight remesh, all-quad Quadriflow retopo, UVs, baked albedo + normal map,
  auto-rig (humanoid / four-legged / none), LODs -> GLB + FBX (+ .blend) for Unity.

Your previous version of this file is kept as smart_3d_app_old.py.
"""
import argparse
import glob
import json
import os
import shutil
import subprocess
import sys
import tempfile
import time
import traceback

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)  # ...\3Dmodel generator
OUT_DIR = os.path.join(ROOT, "outputs")
MODELS_DIR = os.path.join(ROOT, "models")
os.makedirs(OUT_DIR, exist_ok=True)
os.makedirs(MODELS_DIR, exist_ok=True)
os.environ.setdefault("HY3DGEN_MODELS", MODELS_DIR)

import gradio as gr  # noqa: E402
import numpy as np  # noqa: E402
import torch  # noqa: E402
import trimesh  # noqa: E402
from PIL import Image  # noqa: E402

from hy3dgen.rembg import BackgroundRemover  # noqa: E402
from hy3dgen.shapegen import DegenerateFaceRemover, FloaterRemover, Hunyuan3DDiTFlowMatchingPipeline  # noqa: E402
from smart3d import colorize, views as VW  # noqa: E402

BLENDER_SCRIPT = os.path.join(HERE, "smart3d", "blender_game_ready.py")

MV_REPO, MV_SUB = "tencent/Hunyuan3D-2mv", "hunyuan3d-dit-v2-mv-turbo"
VAE_REPO, VAE_SUB = "tencent/Hunyuan3D-2", "hunyuan3d-vae-v2-0-turbo"
MINI_REPO, MINI_SUB = "tencent/Hunyuan3D-2mini", "hunyuan3d-dit-v2-mini-turbo"

HUMANOID_WORDS = {
    "person", "man", "woman", "boy", "girl", "child", "kid", "lady", "guy", "human", "humanoid",
    "character", "figure", "warrior", "knight", "soldier", "robot", "android", "doll", "chibi",
    "wizard", "witch", "ninja", "samurai", "princess", "prince", "king", "queen", "hero", "zombie",
    "elf", "goblin", "orc", "skeleton", "pirate", "student", "player", "fighter", "mage", "monk",
    "superhero", "villain", "cyborg", "astronaut", "people", "he", "she",
}
QUADRUPED_WORDS = {
    "dog", "puppy", "cat", "kitten", "horse", "pony", "unicorn", "wolf", "fox", "lion", "tiger",
    "cow", "bull", "pig", "sheep", "goat", "deer", "elk", "moose", "dragon", "dinosaur", "lizard",
    "crocodile", "alligator", "animal", "creature", "beast", "quadruped", "rat", "mouse", "elephant",
    "rhino", "rhinoceros", "hippo", "giraffe", "cheetah", "leopard", "panther", "jaguar", "hyena",
    "bear", "camel", "donkey", "zebra", "rabbit", "bunny", "squirrel", "raccoon", "otter", "boar",
    "griffin", "salamander", "turtle", "tortoise", "panda", "koala", "monster",
}

rmbg = None
shape_pipe = None
PIPE_MODE = "none"  # 'multiview' | 'single'
florence = {"model": None, "proc": None}
floater = FloaterRemover()
degen = DegenerateFaceRemover()


# ----------------------------------------------------------------------------- setup
def find_blender():
    env = os.environ.get("BLENDER_EXE")
    if env and os.path.exists(env):
        return env
    cands = sorted(glob.glob(r"C:\Program Files\Blender Foundation\Blender *\blender.exe"),
                   key=lambda p: [int(x) if x.isdigit() else 0 for x in p.split("Blender ")[-1].split("\\")[0].split(".")])
    if cands:
        return cands[-1]
    return shutil.which("blender")


def ensure_models():
    """Download only the fp16 weights we use (about 5.3 GB) instead of whole repo folders."""
    from huggingface_hub import hf_hub_download
    for repo, sub in ((MV_REPO, MV_SUB), (VAE_REPO, VAE_SUB)):
        local = os.path.join(MODELS_DIR, *repo.split("/"))
        for fn in ("config.yaml", "model.fp16.safetensors"):
            if not os.path.exists(os.path.join(local, sub, fn)):
                print(f"Downloading {repo}/{sub}/{fn} (first run only) ...", flush=True)
                hf_hub_download(repo_id=repo, filename=f"{sub}/{fn}", local_dir=local)


def load_shape_pipeline():
    global shape_pipe, PIPE_MODE
    try:
        ensure_models()
        shape_pipe = Hunyuan3DDiTFlowMatchingPipeline.from_pretrained(
            MV_REPO, subfolder=MV_SUB, variant="fp16", use_safetensors=True, device="cuda")
        try:
            shape_pipe.enable_flashvdm(mc_algo="mc")
        except Exception as e:  # noqa: BLE001
            print(f"FlashVDM not enabled ({e}); continuing with the standard decoder.")
        PIPE_MODE = "multiview"
    except Exception as e:  # noqa: BLE001
        print(f"!! Could not load Hunyuan3D-2mv ({e}).\n!! Falling back to single-view Hunyuan3D-2mini "
              f"(the back of models will be guessed).")
        traceback.print_exc()
        shape_pipe = Hunyuan3DDiTFlowMatchingPipeline.from_pretrained(
            MINI_REPO, subfolder=MINI_SUB, use_safetensors=True, device="cuda")
        PIPE_MODE = "single"
    torch.cuda.empty_cache()


# ----------------------------------------------------------------------------- vision model
def _florence():
    if florence["model"] is None:
        from transformers import AutoModelForCausalLM, AutoProcessor
        mid = "microsoft/Florence-2-base"
        florence["proc"] = AutoProcessor.from_pretrained(mid, trust_remote_code=True)
        florence["model"] = AutoModelForCausalLM.from_pretrained(
            mid, trust_remote_code=True, torch_dtype=torch.float32).to("cpu").eval()
    return florence["model"], florence["proc"]


def _rgb_on_white(img):
    img = img.convert("RGBA")
    bg = Image.new("RGBA", img.size, (255, 255, 255, 255))
    bg.alpha_composite(img)
    return bg.convert("RGB")


def florence_run(img, task, text=""):
    model, proc = _florence()
    rgb = _rgb_on_white(img)
    inputs = proc(text=task + text, images=rgb, return_tensors="pt")
    with torch.no_grad():
        ids = model.generate(input_ids=inputs["input_ids"], pixel_values=inputs["pixel_values"],
                             max_new_tokens=160, num_beams=3)
    raw = proc.batch_decode(ids, skip_special_tokens=False)[0]
    return proc.post_process_generation(raw, task=task, image_size=rgb.size).get(task)


def florence_caption(img):
    try:
        return str(florence_run(img, "<MORE_DETAILED_CAPTION>")).strip()
    except Exception as e:  # noqa: BLE001
        return f"(vision model unavailable: {e})"


def florence_ground(img, phrase):
    out = florence_run(img, "<CAPTION_TO_PHRASE_GROUNDING>", phrase)
    boxes = (out or {}).get("bboxes") or []
    return boxes[0] if boxes else None


def classify_subject(caption: str) -> str:
    words = {w.strip(".,;:!?()\"'").lower() for w in caption.split()}
    q = len(words & QUADRUPED_WORDS)
    h = len(words & HUMANOID_WORDS)
    if "standing on two legs" in caption.lower() or "bipedal" in words:
        return "humanoid"
    if q > h:
        return "quadruped"
    if h > 0:
        return "humanoid"
    return "prop"


# ----------------------------------------------------------------------------- views
def collect_views(sheet, front, left, back, right, subject, override, use_vision):
    """Returns (list[View], subject, caption)."""
    singles = {"front": front, "left": left, "back": back, "right": right}
    if any(v is not None for v in singles.values()):
        views = []
        for role, img in singles.items():
            if img is None:
                continue
            v = VW.view_from_image(img, rmbg)
            v.role = role
            v.facing = role if role in ("left", "right") else ""
            v.notes.append("uploaded separately")
            views.append(v)
        if not any(v.role == "front" for v in views):
            views[0].notes.append("no front given: using this one as front")
            views[0].role = "front"
        source = "separate"
    elif sheet is not None:
        views = VW.split_sheet(sheet, rmbg)
        if not views:
            raise gr.Error("Couldn't find any figure in the image.")
        source = "sheet"
    else:
        raise gr.Error("Upload a turnaround sheet (or at least a front view).")

    caption = "Vision model disabled."
    if use_vision:
        caption = florence_caption(views[0].image)
    if subject == "auto":
        subject = classify_subject(caption) if use_vision else "humanoid"

    if source == "sheet":
        grounding = florence_ground if use_vision else None
        VW.assign_roles(views, subject, override or "", grounding)
    return views, subject, caption


def gallery_items(views):
    items = []
    for i, v in enumerate(views):
        label = f"#{i + 1}: {v.role.upper()}"
        if v.notes:
            label += " — " + "; ".join(v.notes)
        items.append((_rgb_on_white(v.image), label))
    return items


def preview_views(sheet, front, left, back, right, subject, override, use_vision):
    views, subject_found, caption = collect_views(sheet, front, left, back, right, subject, override, use_vision)
    return gallery_items(views), describe(views, subject_found, caption, None)


def describe(views, subject, caption, sym, mv=None):
    used = [v.role for v in views if v.role in VW.ROLES]
    for r in (mv or {}):
        if r not in used:
            used.append(f"{r} (mirrored)")
    lines = [f"**Subject:** {subject}  ", f"**Views used:** {', '.join(used) or 'none'}  "]
    if sym is not None:
        lines.append(f"**Symmetry:** {'on' if sym else 'off'}  ")
    if PIPE_MODE == "single":
        lines.append("⚠️ Multi-view model not loaded: only the front view shapes the model.  ")
    elif len(used) == 1:
        lines.append("⚠️ Only one view found: the back and sides will be partly guessed.  ")
    lines.append(f"**Vision model:** {caption}")
    return "\n".join(lines)


# ----------------------------------------------------------------------------- generation
def run_shape(mv, steps, octree, seed):
    gen = torch.Generator(device="cuda").manual_seed(int(seed))
    image = mv if PIPE_MODE == "multiview" else mv["front"]
    try:
        return shape_pipe(image=image, num_inference_steps=int(steps), guidance_scale=5.0,
                          octree_resolution=int(octree), num_chunks=8000, generator=gen,
                          output_type="trimesh")[0]
    except torch.cuda.OutOfMemoryError:
        torch.cuda.empty_cache()
        gr.Warning("Out of GPU memory: retrying with mesh detail 256.")
        gen = torch.Generator(device="cuda").manual_seed(int(seed))
        return shape_pipe(image=image, num_inference_steps=int(steps), guidance_scale=5.0,
                          octree_resolution=256, num_chunks=4000, generator=gen, output_type="trimesh")[0]


def clean_mesh(mesh):
    parts = mesh.split(only_watertight=False)
    if len(parts) > 1:  # keep the body and any real accessories, drop specks
        biggest = max(len(p.faces) for p in parts)
        mesh = trimesh.util.concatenate([p for p in parts if len(p.faces) >= 0.03 * biggest])
    mesh = floater(mesh)
    mesh = degen(mesh)
    return mesh


def run_blender(job):
    blender = find_blender()
    if not blender:
        raise gr.Error("Blender not found. Install Blender (4.2+) or set the BLENDER_EXE environment variable.")
    with tempfile.NamedTemporaryFile("w", suffix=".json", delete=False, encoding="utf-8") as f:
        json.dump(job, f)
        job_path = f.name
    try:
        res = subprocess.run([blender, "--background", "--factory-startup", "--python", BLENDER_SCRIPT, "--", job_path],
                             capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=1800)
    finally:
        os.remove(job_path)
    report = None
    for line in res.stdout.splitlines():
        if line.startswith("GAME_READY_REPORT "):
            report = json.loads(line[len("GAME_READY_REPORT "):])
    with open(os.path.join(job["out_dir"], "blender_log.txt"), "w", encoding="utf-8") as f:
        f.write(res.stdout[-20000:] + "\n--- stderr ---\n" + res.stderr[-5000:])
    if not report:
        raise gr.Error(f"Blender stopped without a report. Last output:\n{(res.stderr or res.stdout)[-600:]}")
    if not report.get("ok"):
        raise gr.Error(f"Blender step failed: {report.get('error')}")
    return report


def generate(sheet, front, left, back, right, subject, symmetry, override, mirror_side, use_vision,
             steps, octree, target_quads, height, tex_size, bake_normal, make_lods, add_rig, seed,
             progress=gr.Progress()):
    t0 = time.time()
    progress(0.02, desc="Finding views")
    views, subject, caption = collect_views(sheet, front, left, back, right, subject, override, use_vision)
    front_view = next(v for v in views if v.role == "front")

    sym_score = VW.symmetry_score(front_view.mask)
    sym = {"on": True, "off": False}.get(symmetry, sym_score > 0.90 and subject != "prop")
    mv = VW.build_mv_dict(views, mirror_missing_side=bool(mirror_side) and (sym or sym_score > 0.85))

    progress(0.15, desc=f"Building 3D shape from {len(mv)} view(s)")
    raw = run_shape(mv, steps, octree, seed)
    torch.cuda.empty_cache()
    raw = clean_mesh(raw)

    progress(0.45, desc="Painting your drawings onto the mesh")
    raw, paint_stats = colorize.paint_mesh(raw, mv)

    stamp = time.strftime("%Y%m%d_%H%M%S")
    name = f"model_{stamp}"
    out_dir = os.path.join(OUT_DIR, name)
    os.makedirs(out_dir, exist_ok=True)
    raw_glb = os.path.join(out_dir, f"{name}_raw.glb")
    raw.export(raw_glb)
    for role, img in mv.items():
        img.save(os.path.join(out_dir, f"view_{role}.png"))

    progress(0.55, desc="Blender: quads, UVs, textures, rig, LODs")
    report = run_blender({
        "raw_glb": raw_glb, "out_dir": out_dir, "name": name, "height": float(height),
        "symmetry": bool(sym), "target_quads": int(target_quads), "subject": subject,
        "rig": bool(add_rig), "texture_size": int(tex_size), "bake_normal": bool(bake_normal),
        "lod_ratios": [0.5, 0.25] if make_lods else [], "gpu_bake": False, "save_blend": True,
    })
    os.remove(raw_glb)

    files = [p for p in (report.get("glb"), report.get("fbx"), *report.get("textures", []),
                         os.path.join(out_dir, f"{name}.blend")) if p and os.path.exists(p)]
    q = report.get("quads", 0)
    f = max(1, report.get("faces", 1))
    rig = report.get("rig", "none")
    status = (
        f"Done in {time.time() - t0:.0f}s  |  {f} faces, {100 * q / f:.0f}% quads, {report.get('verts')} verts  |  "
        f"LOD tris: {report.get('lod_tris')}  |  rig: {rig} ({report.get('bones', 0)} bones)  |  "
        f"surface seen by your views: {100 * paint_stats['seen_by_a_view']:.0f}%  |  saved to {out_dir}"
    )
    if report.get("quadriflow") == "failed":
        status += "  |  ⚠️ Quadriflow failed, mesh was decimated instead (see blender_log.txt)"
    return gallery_items(views), describe(views, subject, caption, sym, mv), report["glb"], files, status


# ----------------------------------------------------------------------------- UI
def build_ui():
    with gr.Blocks(title="Smart Game-Ready 3D Generator") as demo:
        gr.Markdown(
            "## Smart Game-Ready 3D Generator\n"
            "Upload a **turnaround sheet** (front / side / back). Each view is cut out and used, so the back and "
            "sides are built from your drawing instead of guessed. Output: clean all-quad mesh, baked texture + "
            "normal map, LODs and an auto-rig (humanoid or four-legged), as GLB + FBX for Unity."
        )
        with gr.Row():
            with gr.Column(scale=1):
                with gr.Tab("Turnaround sheet"):
                    sheet = gr.Image(type="pil", image_mode="RGBA", label="Turnaround sheet (or a single picture)")
                with gr.Tab("Separate views"):
                    gr.Markdown("Use these instead of a sheet. **Left** = character faces the left edge of the picture.")
                    with gr.Row():
                        front = gr.Image(type="pil", image_mode="RGBA", label="Front")
                        back = gr.Image(type="pil", image_mode="RGBA", label="Back")
                    with gr.Row():
                        left = gr.Image(type="pil", image_mode="RGBA", label="Left (faces left)")
                        right = gr.Image(type="pil", image_mode="RGBA", label="Right (faces right)")
                with gr.Row():
                    subject = gr.Dropdown([("Auto-detect", "auto"), ("Humanoid", "humanoid"),
                                           ("Creature (4 legs)", "quadruped"), ("Prop / object (no rig)", "prop")],
                                          value="auto", label="What is it?")
                    symmetry = gr.Dropdown([("Auto", "auto"), ("On", "on"), ("Off", "off")], value="auto",
                                           label="Left/right symmetry")
                with gr.Accordion("Views", open=False):
                    override = gr.Textbox(label="Override view order (optional)",
                                          placeholder="e.g.  front, ignore, side, back   (sheet order, left to right)")
                    mirror_side = gr.Checkbox(value=True, label="Mirror a single side view to make the other side")
                    use_vision = gr.Checkbox(value=True, label="Use vision model (detects subject type & head direction)")
                with gr.Accordion("Quality & game settings", open=True):
                    steps = gr.Slider(5, 30, value=10, step=1, label="Shape steps (more = cleaner, slower)")
                    octree = gr.Slider(256, 384, value=320, step=32, label="Shape detail (octree resolution)")
                    target_quads = gr.Slider(2000, 30000, value=10000, step=500, label="Target quads (LOD0)")
                    height = gr.Slider(0.1, 5.0, value=1.0, step=0.05, label="Height in metres")
                    tex_size = gr.Dropdown([1024, 2048, 4096], value=2048, label="Texture size")
                    with gr.Row():
                        bake_normal = gr.Checkbox(value=True, label="Bake normal map")
                        make_lods = gr.Checkbox(value=True, label="Make LOD1 / LOD2")
                        add_rig = gr.Checkbox(value=True, label="Auto-rig")
                    seed = gr.Number(value=42, precision=0, label="Seed")
                with gr.Row():
                    check_btn = gr.Button("1. Check views")
                    gen_btn = gr.Button("2. Generate game-ready model", variant="primary")
            with gr.Column(scale=1):
                gallery = gr.Gallery(label="Views found (role shown under each)", columns=4, height=260)
                analysis = gr.Markdown()
                model3d = gr.Model3D(label="Result (LOD0, textured)")
                files = gr.File(label="Downloads: GLB, FBX (with LODs + rig), textures, .blend", file_count="multiple")
                status = gr.Textbox(label="Report", interactive=False, lines=2)

        view_inputs = [sheet, front, left, back, right, subject, override, use_vision]
        check_btn.click(preview_views, inputs=view_inputs, outputs=[gallery, analysis])
        gen_btn.click(
            generate,
            inputs=[sheet, front, left, back, right, subject, symmetry, override, mirror_side, use_vision,
                    steps, octree, target_quads, height, tex_size, bake_normal, make_lods, add_rig, seed],
            outputs=[gallery, analysis, model3d, files, status],
        )
    return demo


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("--host", default="127.0.0.1")
    ap.add_argument("--port", type=int, default=8080)
    args = ap.parse_args()
    print(f"Blender: {find_blender() or 'NOT FOUND'}")
    rmbg = BackgroundRemover()
    load_shape_pipeline()
    print(f"Shape model mode: {PIPE_MODE}")
    build_ui().launch(server_name=args.host, server_port=args.port, allowed_paths=[OUT_DIR])
