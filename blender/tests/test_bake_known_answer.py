# SPDX-License-Identifier: GPL-3.0-or-later
"""Known-answer bake tests. Run inside Blender:

  blender --background --factory-startup --python-exit-code 1 \
      --python blender/tests/test_bake_known_answer.py -- <rig.fbx>

Uses contracts/examples/motion_synthetic_v1.json: the LEFT arm lowers to the side and
the root moves 1 m forward. Checks:
  * the subject's left (not right) arm moves down, the right arm stays level;
  * hips travel 1 m x (target hip height / source hip height), where the expected
    scale is computed here from mesh vertices, independently of the bake;
  * the same travel results when the rig is placed 1 m higher and 2 m sideways;
  * an A-pose rig is rejected, as is a motion with a non-identity rest rotation.
"""

import copy
import json
import math
import pathlib
import sys

HERE = pathlib.Path(__file__).resolve()
sys.path.insert(0, str(HERE.parents[1]))

import bpy  # noqa: E402
from mathutils import Euler  # noqa: E402

from sablewren_blender import retarget  # noqa: E402
from sablewren_blender.cli import import_rig  # noqa: E402
from sablewren_blender.motion_io import MotionError, load_motion  # noqa: E402
from sablewren_blender.rig_profiles import detect_profile  # noqa: E402

MOTION = HERE.parents[2] / "contracts" / "examples" / "motion_synthetic_v1.json"
SOURCE_HIP_HEIGHT = 0.95
RESULTS = {}


def check(name, ok):
    RESULTS[name] = bool(ok)
    print(("PASS " if ok else "FAIL ") + name)


def world_head(arm, name):
    return arm.matrix_world @ arm.pose.bones[name].head


def lowest_vertex_z(arm):
    bpy.context.view_layer.update()
    zs = [(o.matrix_world @ v.co).z for o in bpy.data.objects
          if o.type == "MESH" and o.find_armature() == arm for v in o.data.vertices]
    return min(zs)


def load_rig(rig, offset=(0, 0, 0)):
    arm = import_rig(rig)
    arm.location = arm.location + type(arm.location)(offset)
    bpy.context.view_layer.update()
    profile, missing = detect_profile(b.name for b in arm.data.bones)
    assert not missing, missing
    return arm, profile


def bake_and_measure(rig, offset=(0, 0, 0)):
    arm, profile = load_rig(rig, offset)
    retarget.check_target_rest_pose(arm, profile)
    bm = profile.bone_map
    hip_rest_z = (arm.matrix_world @ arm.data.bones[bm["hips"]].head_local).z
    expected_scale = (hip_rest_z - lowest_vertex_z(arm)) / SOURCE_HIP_HEIGHT
    retarget.bake(load_motion(MOTION), arm, profile, fps=25)
    scene = bpy.context.scene
    scene.frame_set(1)
    first = {j: world_head(arm, bm[j]) for j in ("left_hand", "right_hand", "hips",
                                                  "left_upper_arm")}
    scene.frame_set(scene.frame_end)
    last = {j: world_head(arm, bm[j]) for j in ("left_hand", "right_hand", "hips")}
    return first, last, expected_scale


def main():
    rig = sys.argv[sys.argv.index("--") + 1]

    first, last, expected = bake_and_measure(rig)
    sh = first["left_upper_arm"]
    check("left hand starts level with shoulder", abs(first["left_hand"].z - sh.z) < 0.05)
    check("left hand ends well below shoulder", sh.z - last["left_hand"].z > 0.4)
    check("left hand ends near body", abs(last["left_hand"].x - last["hips"].x) < 0.35)
    check("right hand stays level", abs(last["right_hand"].z - first["right_hand"].z) < 0.05)
    travel = first["hips"].y - last["hips"].y
    check(f"hips travel forward (-Y) {travel:.3f} m == expected {expected:.3f} m",
          abs(travel - expected) < 0.03)
    check("hips height preserved", abs(last["hips"].z - first["hips"].z) < 0.02)

    first2, last2, _ = bake_and_measure(rig, offset=(2.0, 0.0, 1.0))
    travel2 = first2["hips"].y - last2["hips"].y
    check(f"travel independent of rig placement ({travel2:.3f} m)", abs(travel2 - travel) < 1e-3)

    arm, profile = load_rig(rig)
    for side in ("Left", "Right"):
        # Lower the upper arms 45 degrees in edit mode to make an A-pose rest.
        bpy.context.view_layer.objects.active = arm
        bpy.ops.object.mode_set(mode="EDIT")
        eb = arm.data.edit_bones[f"mixamorig:{side}Arm"]
        vec = eb.tail - eb.head
        vec.rotate(Euler((0, math.radians(45 if side == "Left" else -45), 0)))
        eb.tail = eb.head + vec
        bpy.ops.object.mode_set(mode="OBJECT")
    try:
        retarget.check_target_rest_pose(arm, profile)
        check("A-pose rig rejected", False)
    except ValueError as exc:
        check(f"A-pose rig rejected ({str(exc)[:60]}...)", True)

    bad = copy.deepcopy(json.loads(MOTION.read_text(encoding="utf-8")))
    bad["skeleton"]["joints"][6]["rest_rotation_xyzw"] = [0.0, 0.0, 0.3826834, 0.9238795]
    bad_path = pathlib.Path(bpy.app.tempdir) / "bad_rest_motion.json"
    bad_path.write_text(json.dumps(bad), encoding="utf-8")
    try:
        load_motion(bad_path)
        check("non-identity rest rotation rejected", False)
    except MotionError:
        check("non-identity rest rotation rejected", True)

    if not all(RESULTS.values()):
        raise SystemExit(1)
    print("SABLEWREN_BLENDER_TESTS_OK")


main()
