# Game-Helper01

**An open-source indie game dev toolkit** containing reusable Blender rigging/retopology scripts, a local 8 GB-VRAM multi-view AI-to-game-ready 3D pipeline, and Unity cutscene/UI/VFX utilities.

> **Project Status (Upfront Note):**  
> This repository is **brand new** and was just extracted from an in-development indie game (the game itself, its story, art, and levels remain closed-source). **It currently has no external users, downloads, or community contributors yet.** It is published under the MIT License so other solo/indie developers can reuse and adapt these tools as they mature.

---

## What's Inside

### 1. `blender-tools/` — Blender Rigging, Retopology & Unity FBX Export
- **`blender_game_ready.py`**: Headless Blender script (`blender --background --python blender_game_ready.py -- job.json`) that takes a raw mesh and automates:
  - Normalization (height scaling, `X/Y` centering, grounding `Z = 0`, optional underside belly rounding)
  - Watertight voxel remesh + **Quadriflow** all-quad retopology
  - Shrinkwrap back to source + UV unwrap & pack
  - Albedo & tangent-space normal map baking
  - Auto-rigging (humanoid / quadruped / none) with automatic weights, LOD1/LOD2 generation, and Unity-ready `.glb` + `.fbx` export
- **`pose_and_export_fbx.py`**: Armature rest-space quaternion/location pose helper and multi-action NLA-strip FBX exporter (`axis_forward='-Z', axis_up='Y'`) for Unity.

### 2. `ai-3d-pipeline/` — Local 8 GB VRAM Multi-View 3D Asset Pipeline
- **`smart_3d_app.py`** + **`smart3d/views.py`** + **`smart3d/colorize.py`**:
  - Splits character turnaround sheets (`FRONT`, `SIDE`, `BACK`) cleanly into individual views and detects facing direction.
  - Feeds multi-view inputs into `Hunyuan3D-2mv` (with fallback to `Hunyuan3D-2mini`) sized for 8 GB GPUs.
  - Projects multi-view colors cleanly onto the mesh (with edge-halo erosion and underside fill) and hands off to `blender_game_ready.py` for quad retopology, baking, and rigging.

### 3. `unity-tools/` — Unity Cutscene, Runtime HUD & Stylized FX
- **`Cutscene/IntroCutscene.cs`**: Single-clock, instantly skippable 2D-painted-panel (Ken Burns motion, mist, motes) + 3D in-engine cutscene sequencer with voice, caption, and letterbox sync.
- **`UI/PrologueHUD.cs`**: Runtime-built storybook ink-and-paint overlay HUD (health petals, counter, captions, key hints, toasts, fades, title cards) with zero scene Canvas prefab setup.
- **`FX/HollowFX.cs`**, **`FX/TailWhipTrail.cs`**, **`FX/GlowPulseRing.cs`**: Procedural painted-atlas particle bursts, 2-layer additive slash trails, and expanding light rings.
- **`Audio/HollowAudio.cs`**: Lightweight randomized-pitch/variant SFX helper for 2D/2.5D games.

---

## Requirements
- **Blender Tools:** Blender 4.x / 5.x (tested on Blender 5.1.2)
- **AI 3D Pipeline:** Python 3.12, PyTorch (CUDA), `Hunyuan3D-2`, `gradio`, `trimesh`, `opencv-python`, `scipy`
- **Unity Tools:** Unity 6 (URP) with New Input System

## License
[MIT License](LICENSE)
