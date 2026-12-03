# SPDX-License-Identifier: GPL-3.0-or-later
"""Read motion/1.x files (contracts/motion.schema.json) without third-party packages.

Blender's bundled Python has no jsonschema, so this module checks only what the bake
needs; full schema validation happens in the Python worker before Blender runs.
"""

import json
import math

SUPPORTED_MAJOR = 1
SUPPORTED_SKELETONS = {"sablewren.canonical.v1"}


class MotionError(ValueError):
    pass


def load_motion(path):
    with open(path, encoding="utf-8") as f:
        data = json.load(f)
    version = data.get("schema_version", "")
    if not version.startswith("motion/"):
        raise MotionError(f"not a motion file: schema_version={version!r}")
    major = int(version.split("/")[1].split(".")[0])
    if major != SUPPORTED_MAJOR:
        raise MotionError(f"unsupported motion major version {major}")

    skeleton = data["skeleton"]
    if skeleton.get("skeleton_id") not in SUPPORTED_SKELETONS:
        raise MotionError(f"unsupported skeleton {skeleton.get('skeleton_id')!r}; "
                          f"supported: {sorted(SUPPORTED_SKELETONS)}")
    joints = skeleton["joints"]
    for j in joints:
        x, y, z, w = j["rest_rotation_xyzw"]
        if abs(x) > 1e-6 or abs(y) > 1e-6 or abs(z) > 1e-6 or abs(abs(w) - 1) > 1e-6:
            raise MotionError(f"joint {j['id']!r}: the bake requires identity rest rotations")
    samples = data["samples"]
    n = len(samples["time_s"])
    for key in ("root_translation_m", "rotations_xyzw"):
        if len(samples[key]) != n:
            raise MotionError(f"samples.{key} has {len(samples[key])} rows, expected {n}")
    for i, row in enumerate(samples["rotations_xyzw"]):
        if len(row) != len(joints):
            raise MotionError(f"frame {i}: {len(row)} rotations for {len(joints)} joints")
        for q in row:
            norm = math.sqrt(sum(c * c for c in q))
            if not math.isfinite(norm) or abs(norm - 1.0) > 1e-3:
                raise MotionError(f"frame {i}: non-unit quaternion {q}")
    times = samples["time_s"]
    if any(b <= a for a, b in zip(times, times[1:], strict=False)):
        raise MotionError("samples.time_s is not strictly increasing")
    return data
