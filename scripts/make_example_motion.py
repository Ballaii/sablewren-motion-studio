"""Generate contracts/examples/motion_synthetic_v1.json (stdlib only).

A 2 s, 25 fps clip on sablewren.canonical.v1: the LEFT arm lowers from T-pose to the
side (rotation of -90 deg about +Z on left_upper_arm) while the root travels 1 m forward
(+Z). Used as a known-answer fixture by Python and Blender tests.
"""

import hashlib
import json
import math
import pathlib

ROOT = pathlib.Path(__file__).resolve().parents[1]
SKELETON = ROOT / "contracts" / "skeleton_canonical_v1.json"
OUT = ROOT / "contracts" / "examples" / "motion_synthetic_v1.json"
FPS, SECONDS = 25, 2.0


def skeleton_joints():
    src = json.loads(SKELETON.read_text(encoding="utf-8"))["joints"]
    index = {j["id"]: i for i, j in enumerate(src)}
    return [{
        "id": j["id"],
        "parent_index": -1 if j["parent"] is None else index[j["parent"]],
        "rest_translation_m": j["rest_translation_m"],
        "rest_rotation_xyzw": [0.0, 0.0, 0.0, 1.0],
    } for j in src]


def skeleton_hash(joints):
    canon = json.dumps(joints, sort_keys=True, separators=(",", ":"))
    return hashlib.sha256(canon.encode()).hexdigest()


def main():
    joints = skeleton_joints()
    arm = next(i for i, j in enumerate(joints) if j["id"] == "left_upper_arm")
    n = int(FPS * SECONDS) + 1
    times, frames, rots, roots, conf, status = [], [], [], [], [], []
    for f in range(n):
        u = f / (n - 1)
        angle = -math.pi / 2 * u
        row = [[0.0, 0.0, 0.0, 1.0] for _ in joints]
        # Round so libm differences across platforms cannot change the fixture bytes.
        row[arm] = [0.0, 0.0, round(math.sin(angle / 2), 12), round(math.cos(angle / 2), 12)]
        times.append(round(f / FPS, 6))
        frames.append(f)
        rots.append(row)
        roots.append([0.0, 0.0, round(u, 12)])
        conf.append([1.0] * len(joints))
        status.append(["observed"] * len(joints))
    motion = {
        "schema_version": "motion/1.0",
        "clip_id": "synthetic-left-arm-lower-walk-forward",
        "producer": {"name": "scripts/make_example_motion.py", "version": "1"},
        "skeleton": {"skeleton_id": "sablewren.canonical.v1",
                     "skeleton_hash": skeleton_hash(joints), "joints": joints},
        "timing": {"source_time_base": f"1/{FPS}", "nominal_fps": FPS,
                   "trim_start_s": 0.0, "trim_end_s": SECONDS, "duration_s": SECONDS},
        "root_motion": {"mode": "approximate", "floor_height_m": 0.0, "estimator": "synthetic"},
        "samples": {"time_s": times, "source_frame_index": frames, "root_translation_m": roots,
                    "rotations_xyzw": rots, "confidence": conf, "status": status},
        "warnings": [],
        "provenance": {"source_sha256": "synthetic", "raw_landmarks_path": "",
                       "tracker": {"name": "synthetic", "version": "1", "model_sha256": "none"},
                       "solver_version": "synthetic", "calibration_id": None, "processing": []},
    }
    OUT.write_text(json.dumps(motion, separators=(",", ":")) + "\n", encoding="utf-8")
    print(f"wrote {OUT.relative_to(ROOT)} ({n} frames)")


if __name__ == "__main__":
    main()
