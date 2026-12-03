"""Held prop poses in solved canonical world space; axial twist is inferred."""

import numpy as np
from scipy.spatial.transform import Rotation

from sablewren.motion import continuous_quaternions, fk

HAND_DISTANCE_M = 0.45
MIN_AXIS_M = 0.04
GRIP_ANGLE_DEG = 20.0


def prop_from_hands(motion: dict, settings: dict, checkpoint=lambda: None) -> dict:
    samples = motion["samples"]
    joints = {joint["id"]: i for i, joint in enumerate(motion["skeleton"]["joints"])}
    left, right = joints["left_hand"], joints["right_hand"]
    rear = None
    previous = None
    translations, rotations, confidence, statuses = [], [], [], []
    grip = settings.get("grip", "auto")
    for index, deltas in enumerate(samples["rotations_xyzw"]):
        checkpoint()
        points, matrices = fk(
            motion["skeleton"], deltas, np.asarray(samples["root_translation_m"][index])
        )
        quality = np.asarray(samples["confidence"][index])
        states = samples["status"][index]
        distance = np.linalg.norm(points[left] - points[right])
        two_hand = grip == "two_hand" or (
            grip == "auto"
            and MIN_AXIS_M < distance < HAND_DISTANCE_M
            and min(quality[[left, right]]) >= 0.5
        )
        hand = left if grip == "left_hand" else right
        support = [hand, joints["left_lower_arm" if hand == left else "right_lower_arm"]]
        if two_hand:
            if rear is None:
                # Forearm continuation votes which hand is nearer the pommel.
                axis = points[left] - points[right]
                forearm = points[right] - points[joints["right_lower_arm"]]
                rear = right if np.dot(axis, forearm) >= 0 else left
            hand = rear
            support = [left, right]
            axis = points[left if hand == right else right] - points[hand]
        else:
            axis = points[hand] - points[support[1]]
            axis = Rotation.from_rotvec(matrices[hand][:, 0] * np.deg2rad(GRIP_ANGLE_DEG)).apply(
                axis
            )
        usable = (
            min(quality[support]) >= 0.5
            and all(states[j] not in ("held", "missing") for j in support)
            and np.linalg.norm(axis) > MIN_AXIS_M
        )
        if usable:
            y = axis / np.linalg.norm(axis)
            reference = matrices[0][:, 2]
            z = reference - y * np.dot(y, reference)
            if np.linalg.norm(z) < 1e-5:
                reference = np.eye(3)[np.argmin(np.abs(y))]
                z = reference - y * np.dot(y, reference)
            z /= np.linalg.norm(z)
            rotation = Rotation.from_matrix(np.column_stack((np.cross(y, z), y, z)))
            previous = (points[hand].tolist(), rotation.as_quat().tolist())
            state = "inferred"
            score = float(min(quality[support]) * (0.85 if two_hand else 0.65))
        else:
            state = "held" if previous is not None else "missing"
            score = 0.0
        position, quaternion = previous or ([0.0, 0.0, 0.0], [0.0, 0.0, 0.0, 1.0])
        translations.append(position)
        rotations.append(quaternion)
        confidence.append(score)
        statuses.append(state)
    return {
        "prop_id": "prop0",
        "kind": "sword",
        "grip": grip,
        "length_m": settings.get("length_m", 0.9),
        "samples": {
            "translation_m": translations,
            "rotation_xyzw": continuous_quaternions(np.asarray(rotations)).tolist(),
            "confidence": confidence,
            "status": statuses,
        },
    }
