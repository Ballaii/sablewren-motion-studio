# SPDX-License-Identifier: GPL-3.0-or-later
"""Supported target-rig profiles (the "constrained rig" decision of 2026-12-03).

A profile maps canonical joint ids (contracts/skeleton_canonical_v1.json) to bone names.
Target bones that are not mapped keep an identity pose, so intermediate spine bones
pass their parent's rotation through unchanged.
"""

from dataclasses import dataclass


@dataclass(frozen=True)
class RigProfile:
    name: str
    bone_map: dict  # canonical joint id -> target bone name
    rest_pose: str  # "T" or "A"; v1 supports "T" only

    def required_bones(self):
        return set(self.bone_map.values())


def _mixamo(prefix):
    side = {"left": "Left", "right": "Right"}
    bones = {
        "hips": "Hips",
        "spine": "Spine",
        "chest": "Spine1",
        "neck": "Neck",
        "head": "Head",
    }
    for s, S in side.items():
        bones.update({
            f"{s}_shoulder": f"{S}Shoulder",
            f"{s}_upper_arm": f"{S}Arm",
            f"{s}_lower_arm": f"{S}ForeArm",
            f"{s}_hand": f"{S}Hand",
            f"{s}_upper_leg": f"{S}UpLeg",
            f"{s}_lower_leg": f"{S}Leg",
            f"{s}_foot": f"{S}Foot",
            f"{s}_toes": f"{S}ToeBase",
        })
    return {k: prefix + v for k, v in bones.items()}


PROFILES = {
    "mixamo": RigProfile("mixamo", _mixamo("mixamorig:"), "T"),
}


def detect_profile(bone_names):
    """Return (profile, missing_bones) for the best matching profile."""
    names = set(bone_names)
    best, best_missing = None, None
    for profile in PROFILES.values():
        missing = sorted(profile.required_bones() - names)
        if best is None or len(missing) < len(best_missing):
            best, best_missing = profile, missing
    return best, best_missing
