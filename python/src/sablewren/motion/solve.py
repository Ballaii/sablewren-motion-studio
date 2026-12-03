"""Landmark reconstruction and constrained, fixed-length rotation solving."""

from dataclasses import dataclass

import numpy as np
from scipy.spatial.transform import Rotation

from sablewren import __version__
from sablewren.motion import (
    MEDIAPIPE_TO_CANONICAL,
    continuous_quaternions,
    load_skeleton,
    measured_skeleton,
)

CONFIDENCE_THRESHOLD = 0.5
EPSILON = 1e-8
DIRECT_LANDMARK_JOINTS = frozenset(
    f"{side}_{joint}"
    for side in ("left", "right")
    for joint in ("upper_arm", "lower_arm", "hand", "upper_leg", "lower_leg", "foot", "toes")
)


def landmark_positions(frame: dict) -> tuple[np.ndarray, np.ndarray]:
    """Infer spine/clavicles; retain anatomical left/right from tracker indices."""
    rest = load_skeleton()
    count = len(rest["joints"])
    if not frame["detected"]:
        return np.zeros((count, 3)), np.zeros(count)
    world = np.array(frame["world_xyz_m"]) @ MEDIAPIPE_TO_CANONICAL.T
    confidence = np.minimum(frame["visibility"], frame["presence"])
    points = np.zeros((count, 3))
    quality = np.zeros(count)

    def assign(index, source_indices, weights=None):
        points[index] = np.average(world[source_indices], axis=0, weights=weights)
        quality[index] = np.min(confidence[source_indices])

    assign(0, [23, 24])
    hip = points[0].copy()
    shoulder_mid = (world[11] + world[12]) / 2
    for index, fraction in ((1, 0.2), (2, 0.6), (3, 1.0)):
        points[index] = hip + fraction * (shoulder_mid - hip)
        quality[index] = np.min(confidence[[11, 12, 23, 24]])
    assign(4, [7, 8])
    for shoulder, arm, elbow, hand, ids in (
        (5, 6, 7, 8, [11, 13, 15]),
        (9, 10, 11, 12, [12, 14, 16]),
    ):
        for target, source in zip((arm, elbow, hand), ids, strict=True):
            assign(target, [source])
        # The unobserved clavicle split is explicitly a rest-profile prior.
        points[shoulder] = points[arm] + 0.13 * (shoulder_mid - points[arm]) / 0.18
        quality[shoulder] = min(quality[arm], quality[3])
    for target, source in zip(range(13, 21), [23, 25, 27, 31, 24, 26, 28, 32], strict=True):
        assign(target, [source])
    valid = np.isfinite(points).all(axis=1) & np.isfinite(quality)
    points[~valid] = 0
    quality[~valid] = 0
    return points, np.clip(quality, 0, 1)


def _unit(vector: np.ndarray) -> np.ndarray:
    return vector / max(np.linalg.norm(vector), EPSILON)


def _frame(primary: np.ndarray, secondary: np.ndarray) -> np.ndarray | None:
    first = _unit(primary)
    second = secondary - first * np.dot(first, secondary)
    if np.linalg.norm(primary) < EPSILON or np.linalg.norm(second) < 1e-5:
        return None
    second = _unit(second)
    return np.column_stack((first, second, np.cross(first, second)))


@dataclass
class PoseSolution:
    rotations: np.ndarray
    status: list[str]


class RotationSolver:
    def __init__(self, skeleton: dict):
        self.joints = skeleton["joints"]
        self.children = [
            [j for j, joint in enumerate(self.joints) if joint["parent_index"] == i]
            for i in range(len(self.joints))
        ]
        self.previous_global = np.tile(np.eye(3), (len(self.joints), 1, 1))
        self.seen = np.zeros(len(self.joints), dtype=bool)

    def solve(self, positions: np.ndarray, confidence: np.ndarray) -> PoseSolution:
        global_rotations = np.zeros_like(self.previous_global)
        local = []
        status = []
        for index, joint in enumerate(self.joints):
            parent = joint["parent_index"]
            parent_rotation = global_rotations[parent] if parent >= 0 else np.eye(3)
            children = self.children[index]
            valid_children = [
                child
                for child in children
                if confidence[child] >= CONFIDENCE_THRESHOLD
                and np.linalg.norm(positions[child] - positions[index]) > EPSILON
            ]
            if confidence[index] < CONFIDENCE_THRESHOLD or (children and not valid_children):
                rotation = self.previous_global[index]
                state = "held" if self.seen[index] else "missing"
            elif not children:
                rotation = parent_rotation
                state = "inferred"
                self.seen[index] = True
            else:
                rotation, state = self._orient(index, valid_children, (positions, confidence))
                self.seen[index] = True
            # Status describes landmark support, not full observability of axial twist.
            if state == "inferred" and joint["id"] in DIRECT_LANDMARK_JOINTS:
                state = "observed"
            global_rotations[index] = rotation
            rest = Rotation.from_quat(joint["rest_rotation_xyzw"]).as_matrix()
            local.append(Rotation.from_matrix(rest.T @ parent_rotation.T @ rotation).as_quat())
            status.append(state)
        self.previous_global = global_rotations
        return PoseSolution(np.array(local), status)

    def _orient(self, index, children, observation):
        positions, confidence = observation
        rest = np.array([self.joints[c]["rest_translation_m"] for c in children])
        target = positions[children] - positions[index]
        if (
            len(children) > 1
            and np.linalg.matrix_rank(rest, tol=1e-5) >= 2
            and np.linalg.matrix_rank(target, tol=1e-4) >= 2
        ):
            # A torso frame / branching joint constrains all three orientation axes.
            u, _, vt = np.linalg.svd(target.T @ rest)
            correction = np.diag([1.0, 1.0, np.linalg.det(u @ vt)])
            return u @ correction @ vt, "inferred"
        direction = rest[0]
        primary = target[0]
        reference = np.eye(3)[np.argmin(np.abs(_unit(direction)))]
        child = children[0]
        rest_descendants = self.children[child]
        if rest_descendants:
            rest_bend = np.array(self.joints[rest_descendants[0]]["rest_translation_m"])
            if np.linalg.norm(np.cross(_unit(direction), _unit(rest_bend))) > 0.05:
                # The observed bend must be measured against the same bend at rest.
                reference = rest_bend
        rest_frame = _frame(direction, reference)
        descendants = [
            descendant
            for descendant in self.children[child]
            if confidence[descendant] >= CONFIDENCE_THRESHOLD
        ]
        secondary = self.previous_global[index] @ reference
        state = "inferred"
        if descendants:
            bend = positions[descendants[0]] - positions[child]
            if (
                np.linalg.norm(bend) > EPSILON
                and np.linalg.norm(np.cross(_unit(primary), _unit(bend))) > 0.05
            ):
                secondary = bend
        target_frame = _frame(primary, secondary)
        if target_frame is None:
            secondary = np.eye(3)[np.argmin(np.abs(_unit(primary)))]
            target_frame = _frame(primary, secondary)
        return target_frame @ rest_frame.T, state


class RootEstimator:
    """Weak-perspective XY travel; depth is unobservable and fixed at zero."""

    def __init__(self, source: dict):
        self.aspect = source["width"] / source["height"]
        self.origin = None
        self.scale = None
        self.last = np.zeros(3)
        self.previous_feet = None
        self.previous_time = None

    def estimate(self, frame: dict, points: np.ndarray, confidence: np.ndarray) -> np.ndarray:
        if not frame["detected"] or confidence[0] < 0.5 or confidence[3] < 0.5:
            return self.last.copy()
        image = np.array(frame["image_xyz"])
        hip = np.mean(image[[23, 24], :2], axis=0)
        shoulder = np.mean(image[[11, 12], :2], axis=0)
        torso_pixels = np.linalg.norm((shoulder - hip) * [self.aspect, 1])
        if torso_pixels < 0.01:
            return self.last.copy()
        if self.origin is None:
            self.origin = hip
            self.scale = np.linalg.norm(points[3] - points[0]) / torso_pixels
        root = np.array(
            [
                -(hip[0] - self.origin[0]) * self.aspect * self.scale,
                -(hip[1] - self.origin[1]) * self.scale,
                0.0,
            ]
        )
        feet = image[[27, 28], :2]
        if self.previous_feet is not None:
            dt = frame["time_s"] - self.previous_time
            speed = np.linalg.norm((feet - self.previous_feet) * [self.aspect, 1], axis=1)
            speed = speed * self.scale / max(dt, 1e-6)
            contact = (speed < 0.15) & (confidence[[15, 19]] >= 0.7)
            if contact.any():
                root[1] = -np.min(points[[15, 19]][contact, 1] - points[0, 1]) - 0.95
        self.previous_feet = feet
        self.previous_time = frame["time_s"]
        self.last = root
        return root.copy()


def solve_clip(raw: dict, timing: dict, checkpoint=lambda: None) -> dict:
    if not raw["frames"]:
        raise ValueError("Trim contains no timestamped frames")
    observations = []
    for frame in raw["frames"]:
        checkpoint()
        observations.append(landmark_positions(frame))
    positions = np.array([item[0] for item in observations])
    confidence = np.array([item[1] for item in observations])
    if not np.any(confidence >= 0.5):
        raise ValueError("No sufficiently confident pose detected")
    skeleton = measured_skeleton(positions, confidence)
    solver = RotationSolver(skeleton)
    root = RootEstimator(raw["source"])
    solutions = []
    for p, c in observations:
        checkpoint()
        solutions.append(solver.solve(p, c))
    translations = [
        root.estimate(frame, p, c).tolist()
        for frame, (p, c) in zip(raw["frames"], observations, strict=True)
    ]
    statuses = [solution.status for solution in solutions]
    # All torso/clavicle positions and twist are inferred, even with high visibility.
    warnings = [
        {
            "code": "APPROXIMATE_ROOT",
            "message": "Stationary-camera weak-perspective XY root travel; depth fixed to zero.",
        },
        {
            "code": "INFERRED_JOINTS",
            "message": "Spine, clavicles, head orientation and twist use geometric priors.",
        },
    ]
    if any("held" in row or "missing" in row for row in statuses):
        warnings.append({"code": "LOW_CONFIDENCE", "message": "Unreliable joints held or missing."})
    return {
        "schema_version": "motion/1.0",
        "clip_id": raw["source"]["sha256"][:16],
        "producer": {"name": "sablewren", "version": __version__},
        "skeleton": skeleton,
        "timing": timing,
        "root_motion": {
            "mode": "approximate",
            "floor_height_m": 0.0,
            "estimator": "stationary-camera hip XY / initial torso scale / slow ankle floor",
        },
        "samples": {
            "time_s": [f["time_s"] for f in raw["frames"]],
            "source_frame_index": [f["frame_index"] for f in raw["frames"]],
            "root_translation_m": translations,
            "rotations_xyzw": continuous_quaternions(
                np.array([s.rotations for s in solutions])
            ).tolist(),
            "confidence": confidence.tolist(),
            "status": statuses,
        },
        "warnings": warnings,
        "provenance": {
            "source_sha256": raw["source"]["sha256"],
            "raw_landmarks_path": "raw_landmarks.json",
            "tracker": raw["tracker"],
            "solver_version": __version__,
            "processing": [
                {
                    "stage": "solve",
                    "params": {
                        "basis": MEDIAPIPE_TO_CANONICAL.tolist(),
                        "lengths": "median confidence >= 0.5",
                        "twist": "bend/torso/held",
                    },
                }
            ],
        },
    }
