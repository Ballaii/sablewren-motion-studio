# SPDX-License-Identifier: GPL-3.0-or-later
"""Known-answer test for scene mode (two actors + a prop). Run inside Blender:

  blender --background --factory-startup --python-exit-code 1 \
      --python blender/tests/test_scene_known_answer.py -- <rig_a0.fbx> <rig_a1.fbx>

Builds a scene from contracts/examples/motion_synthetic_v1.json:
  * a0: the synthetic clip (left arm lowers, walks 1 m forward) holding a 0.9 m prop
    whose origin is the left hand and whose axis points along canonical +Z (forward);
  * a1: the same clip offset 1.5 m to the subject's right (canonical -X).
Checks the actors keep their 1.5 m offset under one shared travel scale, the prop stays
in a0's left hand and points forward, and preview.glb holds both skins and an animation.
"""

import copy
import json
import math
import pathlib
import struct
import sys
import tempfile

HERE = pathlib.Path(__file__).resolve()
sys.path.insert(0, str(HERE.parents[1]))

import bpy  # noqa: E402
from mathutils import Vector  # noqa: E402

from sablewren_blender import scene as scene_mode  # noqa: E402

MOTION = HERE.parents[2] / "contracts" / "examples" / "motion_synthetic_v1.json"
RESULTS = {}


def check(name, ok):
    RESULTS[name] = bool(ok)
    print(("PASS " if ok else "FAIL ") + name)


def glb_json(path):
    data = pathlib.Path(path).read_bytes()
    length = struct.unpack_from("<I", data, 12)[0]
    return json.loads(data[20:20 + length])


def main():
    args = sys.argv[sys.argv.index("--") + 1:][:2]
    rig_a0, rig_a1 = (str(pathlib.Path(p).resolve()) for p in args)
    base = json.loads(MOTION.read_text(encoding="utf-8"))
    joints = base["skeleton"]["joints"]
    n = len(base["samples"]["time_s"])
    tmp = pathlib.Path(tempfile.mkdtemp(prefix="sablewren_scene_"))

    # a0 with a prop at the left hand pointing forward (+Z canonical), computed by FK.
    a0 = copy.deepcopy(base)
    a0["schema_version"] = "motion/1.1"
    a0["actor"] = {"actor_id": "a0", "track_id": 0}
    trans, rots = [], []
    s = a0["samples"]
    for f in range(n):
        pos, _ = scene_mode.canonical_fk(joints, s["rotations_xyzw"][f], s["root_translation_m"][f])
        hand = pos[[j["id"] for j in joints].index("left_hand")]
        trans.append(list(hand))
        # +Y (prop axis) -> +Z: rotate +90 deg about +X.
        rots.append([math.sin(math.pi / 4), 0.0, 0.0, math.cos(math.pi / 4)])
    a0["props"] = [{"prop_id": "prop0", "kind": "sword", "grip": "left_hand", "length_m": 0.9,
                    "samples": {"translation_m": trans, "rotation_xyzw": rots,
                                "confidence": [1.0] * n, "status": ["observed"] * n}}]
    a1 = copy.deepcopy(base)
    a1["schema_version"] = "motion/1.1"
    a1["actor"] = {"actor_id": "a1", "track_id": 1}
    for r in a1["samples"]["root_translation_m"]:
        r[0] -= 1.5
    (tmp / "a0.json").write_text(json.dumps(a0), encoding="utf-8")
    (tmp / "a1.json").write_text(json.dumps(a1), encoding="utf-8")
    scene = {"schema_version": "scene/1.0",
             "actors": [{"actor_id": "a0", "motion": "a0.json", "rig": rig_a0},
                        {"actor_id": "a1", "motion": "a1.json", "rig": rig_a1}],
             "props": [{"prop_id": "prop0", "actor_id": "a0"}]}
    (tmp / "scene.json").write_text(json.dumps(scene), encoding="utf-8")

    report = scene_mode.run_scene(tmp / "scene.json", tmp / "exports", fps=25)
    out = tmp / "exports"
    check("two actors baked", len(report["actors"]) == 2)
    check("shared travel scale",
          abs(report["actors"][0]["travel_scale"] - report["actors"][1]["travel_scale"]) < 1e-9)
    for aid in ("a0", "a1"):
        check(f"{aid} FBX written", (out / aid / "animation.fbx").exists()
              and (out / aid / "character.fbx").exists())
        check(f"{aid} BVH written", (out / aid / "animation.bvh").exists())
    check("prop FBX written", (out / "prop0.fbx").exists())

    rig0, rig1 = bpy.data.objects["a0_rig"], bpy.data.objects["a1_rig"]
    sc = bpy.context.scene
    travel = report["actors"][0]["travel_scale"]
    for frame in (1, sc.frame_end):
        sc.frame_set(frame)
        h0 = rig0.matrix_world @ rig0.pose.bones["mixamorig:Hips"].head
        h1 = rig1.matrix_world @ rig1.pose.bones["mixamorig:Hips"].head
        # Canonical -X (subject-right) = Blender -X.
        check(f"frame {frame}: a1 is 1.5 m x travel to a0's right ({h0.x - h1.x:.3f})",
              abs((h0.x - h1.x) - 1.5 * travel) < 0.02)
        prop = bpy.data.objects["prop0"]
        hand = rig0.matrix_world @ rig0.pose.bones["mixamorig:LeftHand"].head
        check(f"frame {frame}: prop origin in left hand ({(prop.location - hand).length:.3f} m)",
              (prop.location - hand).length < 0.02)
        axis = prop.matrix_world.to_3x3() @ Vector((0, 0, 1))
        check(f"frame {frame}: prop points forward (-Y) ({axis.y:.2f})", axis.y < -0.95)
    check("prop follows the hand down", report["props"][0]["hand"] == "left_hand")

    gltf = glb_json(out / "preview.glb")
    skins = len(gltf.get("skins", []))
    check(f"preview.glb has 2 skins ({skins})", skins == 2)
    anims = gltf.get("animations", [])
    check(f"preview.glb has one scene-wide animation ({len(anims)})", len(anims) == 1)
    if anims:
        start = min(gltf["accessors"][s["input"]]["min"][0] for s in anims[0]["samplers"])
        check(f"preview.glb animation starts at t=0 ({start:.3f})", abs(start) < 1e-6)
    check("bake report maps canonical to preview",
          set(report["canonical_to_preview"]) == {"a0", "a1"})

    # Clip mode: re-bake, export only the requested sub-ranges.
    clips = [{"name": "first_half", "start_s": 0.0, "end_s": 0.4},
             {"name": "late-bit", "start_s": 0.4, "end_s": 0.8}]
    (tmp / "clips.json").write_text(json.dumps({"clips": clips}), encoding="utf-8")
    clip_out = tmp / "clip_exports"
    clip_report = scene_mode.run_scene(tmp / "scene.json", clip_out, fps=25,
                                       clips=scene_mode.load_clips(tmp / "clips.json"))
    for clip in clip_report["clips"]:
        cdir = clip_out / "clips" / clip["name"]
        check(f"clip {clip['name']}: a0, a1, prop0 FBX",
              all((cdir / f).exists() for f in ("a0.fbx", "a1.fbx", "prop0.fbx")))
    first = clip_report["clips"][0]
    check(f"clip frames 1..11 at 25 fps ({first['frame_start']}..{first['frame_end']})",
          (first["frame_start"], first["frame_end"]) == (1, 11))
    check("clip mode skips the full take", not (clip_out / "preview.glb").exists()
          and not (clip_out / "a0" / "animation.fbx").exists())
    check("clips report written", (clip_out / "clips" / "clips_report.json").exists())
    check("full frame range restored", bpy.context.scene.frame_start == 1)
    try:
        bad = tmp / "bad.json"
        bad.write_text(json.dumps({"clips": [{"name": "a b", "start_s": 0, "end_s": 1}]}))
        scene_mode.load_clips(bad)
        check("bad clip name rejected", False)
    except RuntimeError:
        check("bad clip name rejected", True)

    if not all(RESULTS.values()):
        raise SystemExit(1)
    print("SABLEWREN_SCENE_TESTS_OK", tmp)


main()
