# Hollowlight: build the fox's Sleep (loop, 4 s) and WakeUp (3 s) actions on the existing rig,
# save the working .blend and export the armature + the two actions to Assets/Fox/fox_sleepwake.fbx.
# Run step1_inspect.py first (it imports fox_rigged.fbx into an empty scene).
import bpy, math
from mathutils import Quaternion, Vector, Matrix

PROJ = r"D:\AI tries\games\ai try 1"
arm = bpy.data.objects["FoxRig"]
scene = bpy.context.scene
scene.render.fps = 30
bpy.context.view_layer.objects.active = arm
for o in bpy.context.selected_objects: o.select_set(False)
arm.select_set(True)
bpy.ops.object.mode_set(mode='POSE')
for pb in arm.pose.bones: pb.rotation_mode = 'QUATERNION'

X, Y, Z = Vector((1,0,0)), Vector((0,1,0)), Vector((0,0,1))
def rest3(name): return arm.data.bones[name].matrix_local.to_3x3()

def local_quat(name, rots):
    """rots: list of (axis, degrees) in armature rest space, applied in order -> bone-local quaternion."""
    R = Matrix.Identity(3)
    for ax, deg in rots: R = Matrix.Rotation(math.radians(deg), 3, ax) @ R
    M = rest3(name)
    return (M.inverted() @ R @ M).to_quaternion()

def local_loc(name, delta):
    return rest3(name).inverted() @ Vector(delta)

# ---- capture Idle frame 1 so WakeUp can end on it ----
idle_act = next(a for a in bpy.data.actions if a.name.endswith("Idle"))
arm.animation_data_create(); arm.animation_data.action = idle_act
scene.frame_set(1)
IDLE = {pb.name: (pb.location.copy(), pb.rotation_quaternion.copy()) for pb in arm.pose.bones}

def clear_pose():
    for pb in arm.pose.bones:
        pb.location = (0,0,0); pb.rotation_quaternion = (1,0,0,0); pb.scale = (1,1,1)

# ---- poses: {bone: {"rot":[(axis,deg)...], "loc":(dx,dy,dz)}} in armature space ----
TAIL = ["Tail.%02d" % i for i in range(1, 10)]
def sleep_pose(breath=0.0, ear_twitch=0.0, flick=0.0):
    # Loaf pose that reads from the game camera (it sees the fox's right side, Blender -X):
    # legs folded, front paws forward, chin resting on the paws, ears relaxed, tail curled round the front on the camera side.
    p = {
        "Hips":  {"loc": (0, 0.02, -0.36 + 0.012*breath)},
        "Spine": {"rot": [(X, 3 + 2.5*breath)]},
        "Chest": {"rot": [(X, 3 + 2.5*breath)]},
        "Neck":  {"rot": [(X, 44 - 2*breath), (Z, 8)]},
        "Head":  {"rot": [(X, 20), (Z, 24), (Y, 6)]},   # turned a little away from the camera: hides the open eye
        "Ear.L": {"rot": [(X, -82)]},
        "Ear.R": {"rot": [(X, -82 + 30*ear_twitch)]},
        "FrontUpper.L": {"rot": [(X, -84), (Z, -3)]}, "FrontLower.L": {"rot": [(X, 4)]}, "FrontPaw.L": {"rot": [(X, 22)]},
        "FrontUpper.R": {"rot": [(X, -84), (Z, 3)]},  "FrontLower.R": {"rot": [(X, 4)]}, "FrontPaw.R": {"rot": [(X, 22)]},
        "HindUpper.L": {"rot": [(X, -72)]}, "HindLower.L": {"rot": [(X, 150)]}, "HindPaw.L": {"rot": [(X, -60)]},
        "HindUpper.R": {"rot": [(X, -72)]}, "HindLower.R": {"rot": [(X, 150)]}, "HindPaw.R": {"rot": [(X, -60)]},
    }
    p["Tail.01"] = {"rot": [(X, -30), (Z, 10)]}   # negative X lowers the tail onto the ground
    for i, t in enumerate(TAIL[1:], start=2):
        extra = 10*flick if i >= 7 else 0.0
        p[t] = {"rot": [(Z, 9 + extra), (X, -1.0)]}
    return p

def stretch_pose():   # play bow: chest low, hips high, front legs reaching forward, head up
    return {
        "Hips":  {"loc": (0, 0, -0.04)},
        "Spine": {"rot": [(X, 14)]}, "Chest": {"rot": [(X, 14)]},
        "Neck":  {"rot": [(X, -10)]}, "Head": {"rot": [(X, -14)]},
        "Ear.L": {"rot": [(X, 8)]}, "Ear.R": {"rot": [(X, 8)]},
        "FrontUpper.L": {"rot": [(X, -62)]}, "FrontLower.L": {"rot": [(X, 12)]}, "FrontPaw.L": {"rot": [(X, 10)]},
        "FrontUpper.R": {"rot": [(X, -58)]}, "FrontLower.R": {"rot": [(X, 12)]}, "FrontPaw.R": {"rot": [(X, 10)]},
        "Tail.01": {"rot": [(X, -25)]}, "Tail.02": {"rot": [(X, -8)]},
    }

def lift_head_pose():   # still lying, head up and looking around, ears up
    p = sleep_pose()
    p["Neck"] = {"rot": [(X, 4), (Z, -4)]}; p["Head"] = {"rot": [(X, -8), (Z, -10)]}
    p["Ear.L"] = {"rot": [(X, 6)]}; p["Ear.R"] = {"rot": [(X, 6)]}
    for t in TAIL[1:]: p[t] = {"rot": [(Z, 10)]}
    return p

def apply(pose):
    clear_pose()
    for name, d in pose.items():
        pb = arm.pose.bones[name]
        if "rot" in d: pb.rotation_quaternion = local_quat(name, d["rot"])
        if "loc" in d: pb.location = local_loc(name, d["loc"])

def apply_idle():
    for pb in arm.pose.bones:
        l, q = IDLE[pb.name]; pb.location = l; pb.rotation_quaternion = q

def key_all(frame):
    for pb in arm.pose.bones:
        pb.keyframe_insert("location", frame=frame, group=pb.name)
        pb.keyframe_insert("rotation_quaternion", frame=frame, group=pb.name)

def new_action(name):
    old = bpy.data.actions.get(name)
    if old: bpy.data.actions.remove(old)
    act = bpy.data.actions.new(name); act.use_fake_user = True
    arm.animation_data.action = act
    return act

# ---- Sleep: 121 frames, loops (frame 121 == frame 1) ----
sleep = new_action("Sleep")
apply(sleep_pose(0.0));            key_all(1)
apply(sleep_pose(1.0));            key_all(31)     # breathe in
apply(sleep_pose(0.0));            key_all(61)     # breathe out
apply(sleep_pose(0.0, 0.0, 1.0));  key_all(70)     # tail tip flicks
apply(sleep_pose(1.0, 1.0));       key_all(91)     # breathe in, ear twitch
apply(sleep_pose(0.0));            key_all(121)

# ---- WakeUp: 91 frames, ends on Idle frame 1 ----
wake = new_action("WakeUp")
apply(sleep_pose(0.0));            key_all(1)
apply(sleep_pose(0.0, 1.0));       key_all(8)      # ear flick
apply(sleep_pose(0.0));            key_all(13)
apply(lift_head_pose());           key_all(30)     # head lifts, looks around
apply(stretch_pose());             key_all(55)     # rises into a play-bow stretch
apply(stretch_pose());             key_all(64)
apply_idle();                      key_all(91)     # stands, first frame of Idle

for act in (sleep, wake):
    for fc in (act.fcurves if hasattr(act, "fcurves") else []):
        for kp in fc.keyframe_points: kp.interpolation = 'BEZIER'
sleep.frame_range = (1, 121); wake.frame_range = (1, 91)

# leave Sleep on the rig for viewing
arm.animation_data.action = sleep
scene.frame_start, scene.frame_end = 1, 121
scene.frame_set(1)

# ---- save the working file outside Assets ----
bpy.ops.object.mode_set(mode='OBJECT')
bpy.ops.wm.save_as_mainfile(filepath=PROJ + r"\Blender\fox_sleepwake.blend", copy=True)

# ---- export: armature + Sleep + WakeUp only ----
keep = {"Sleep", "WakeUp"}
stash = {}
for a in list(bpy.data.actions):
    if a.name not in keep:
        stash[a.name] = a; a.use_fake_user = True
# push the two actions to NLA tracks so the exporter writes one take each
ad = arm.animation_data
for tr in list(ad.nla_tracks): ad.nla_tracks.remove(tr)
for a in (sleep, wake):
    tr = ad.nla_tracks.new(); tr.name = a.name; tr.strips.new(a.name, 1, a)
ad.action = None
for o in bpy.context.selected_objects: o.select_set(False)
arm.select_set(True)
bpy.ops.export_scene.fbx(
    filepath=PROJ + r"\Assets\Fox\fox_sleepwake.fbx",
    use_selection=True, object_types={'ARMATURE'},
    add_leaf_bones=False, bake_anim=True,
    bake_anim_use_all_actions=False, bake_anim_use_nla_strips=True,
    bake_anim_force_startend_keying=True, bake_anim_simplify_factor=0.0,
    apply_unit_scale=True, axis_forward='-Z', axis_up='Y')
ad.action = sleep
print("DONE: Sleep", sleep.frame_range, "WakeUp", wake.frame_range)
