"""Phase-one causal confidence-aware geodesic smoothing."""

import numpy as np
from scipy.spatial.transform import Rotation

from sablewren.motion import continuous_quaternions


def filter_motion(motion: dict, cutoff_hz: float = 6.0, checkpoint=lambda: None) -> dict:
    if not np.isfinite(cutoff_hz) or cutoff_hz <= 0:
        raise ValueError("cutoff_hz must be positive")
    samples = motion["samples"]
    quaternions = np.array(samples["rotations_xyzw"])
    roots = np.array(samples["root_translation_m"])
    confidence = np.array(samples["confidence"])
    times = samples["time_s"]
    for index in range(1, len(times)):
        checkpoint()
        alpha = 1 - np.exp(-2 * np.pi * cutoff_hz * (times[index] - times[index - 1]))
        previous = Rotation.from_quat(quaternions[index - 1])
        current = Rotation.from_quat(quaternions[index])
        weights = alpha * confidence[index]
        weights[confidence[index] < 0.5] = 0
        quaternions[index] = (
            previous
            * Rotation.from_rotvec((previous.inv() * current).as_rotvec() * weights[:, None])
        ).as_quat()
        roots[index] = roots[index - 1] + alpha * (roots[index] - roots[index - 1])
    samples["rotations_xyzw"] = continuous_quaternions(quaternions).tolist()
    samples["root_translation_m"] = roots.tolist()
    motion["provenance"]["processing"].append(
        {
            "stage": "filter",
            "params": {
                "method": "confidence-weighted causal quaternion SLERP",
                "cutoff_hz": cutoff_hz,
            },
        }
    )
    return motion
