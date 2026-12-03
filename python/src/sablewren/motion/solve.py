"""Landmark reconstruction and constrained, fixed-length rotation solving."""

from dataclasses import dataclass

import numpy as np
from scipy.spatial.transform import Rotation

from sablewren import __version__
from sablewren.motion import (
    MEDIAPIPE_TO_CANONICAL,
    continuous_quaternions,
    fk,
    load_skeleton,
    measured_skeleton,
)

CONFIDENCE_THRESHOLD = 0.5
EPSILON = 1e-8
BEND_SINE_THRESHOLD = 0.25
SHIN_TWIST_LIMIT_RAD = np.deg2rad(25.0)
SHIN_TWIST_MAX_STEP_RAD = np.deg2rad(35.0)
ROOT_TRAVEL_TIME_CONSTANT_S = 0.015
FLOOR_ANCHOR_MAX_CORRECTION_M = 0.025
FOOT_CONTACT_VERTICAL_SPEED_M_S = 0.5
AIRBORNE_COHERENCE_RELATIVE_TOLERANCE = 0.25
AIRBORNE_COHERENCE_TOLERANCE_M = 0.01
ROOT_REACQUISITION_SPEED_M_S = 1.2
ROOT_REACQUISITION_MAX_STEP_M = 0.049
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


def _swing(source: np.ndarray, target: np.ndarray) -> np.ndarray:
    """Shortest rotation, with a deterministic axis for the antiparallel case."""
    source, target = _unit(source), _unit(target)
    axis = np.cross(source, target)
    sine = np.linalg.norm(axis)
    cosine = np.clip(np.dot(source, target), -1.0, 1.0)
    if sine < EPSILON:
        if cosine >= 0:
            return np.eye(3)
        reference = np.eye(3)[np.argmin(np.abs(source))]
        return Rotation.from_rotvec(_unit(np.cross(source, reference)) * np.pi).as_matrix()
    return Rotation.from_rotvec(axis / sine * np.arctan2(sine, cosine)).as_matrix()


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
        self.previous_local = self.previous_global.copy()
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
                rotation = parent_rotation @ self.previous_local[index]
                state = "held" if self.seen[index] else "missing"
            elif not children:
                rotation = parent_rotation
                state = "inferred"
                self.seen[index] = True
            else:
                rotation, state = self._orient(
                    index, valid_children, (positions, confidence, parent_rotation)
                )
                self.seen[index] = True
            # Status describes landmark support, not full observability of axial twist.
            if state == "inferred" and joint["id"] in DIRECT_LANDMARK_JOINTS:
                state = "observed"
            global_rotations[index] = rotation
            rest = Rotation.from_quat(joint["rest_rotation_xyzw"]).as_matrix()
            local.append(Rotation.from_matrix(rest.T @ parent_rotation.T @ rotation).as_quat())
            status.append(state)
        self.previous_global = global_rotations
        self.previous_local = np.array([
            (global_rotations[j["parent_index"]].T if j["parent_index"] >= 0 else np.eye(3))
            @ global_rotations[i]
            for i, j in enumerate(self.joints)
        ])
        return PoseSolution(np.array(local), status)

    def _orient(self, index, children, observation):
        positions, confidence, parent_rotation = observation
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
        swing_rotation = _swing(parent_rotation @ direction, primary) @ parent_rotation
        child = children[0]
        rest_descendants = self.children[child]
        joint_id = self.joints[index]["id"]
        if joint_id.endswith("upper_arm"):
            reference = np.array([0.0, 0.0, 1.0])
        elif joint_id.endswith("upper_leg"):
            reference = np.array([0.0, 0.0, -1.0])
        elif joint_id.endswith("lower_leg") and rest_descendants:
            reference = np.array(self.joints[rest_descendants[0]]["rest_translation_m"])
        else:
            return swing_rotation, "inferred"
        descendants = [
            descendant
            for descendant in self.children[child]
            if confidence[descendant] >= CONFIDENCE_THRESHOLD
        ]
        if descendants:
            bend = positions[descendants[0]] - positions[child]
            axis = _unit(primary)
            projected_bend = bend - axis * np.dot(axis, bend)
            inherited_reference = swing_rotation @ reference
            inherited_reference -= axis * np.dot(axis, inherited_reference)
            if (
                np.linalg.norm(bend) > EPSILON
                and np.linalg.norm(projected_bend) / np.linalg.norm(bend) > BEND_SINE_THRESHOLD
                and np.dot(projected_bend, inherited_reference) > 0
            ):
                rotation = _frame(primary, bend) @ _frame(direction, reference).T
                if joint_id.endswith("lower_leg"):
                    rotation = self._constrain_shin_twist(
                        index, (direction, parent_rotation), rotation
                    )
                return rotation, "inferred"
        if joint_id.endswith("lower_leg"):
            swing_rotation = self._constrain_shin_twist(
                index, (direction, parent_rotation), swing_rotation
            )
        return swing_rotation, "inferred"

    def _constrain_shin_twist(self, index, inherited, rotation):
        """Keep the toe-plane cue without letting noisy toes wring the shin."""
        direction, parent_rotation = inherited
        axis = _unit(direction)
        local = Rotation.from_matrix(parent_rotation.T @ rotation)
        quaternion = local.as_quat()
        angle = 2 * np.arctan2(np.dot(quaternion[:3], axis), quaternion[3])
        angle = (angle + np.pi) % (2 * np.pi) - np.pi
        previous = Rotation.from_matrix(self.previous_local[index]).as_quat()
        previous_angle = 2 * np.arctan2(np.dot(previous[:3], axis), previous[3])
        previous_angle = (previous_angle + np.pi) % (2 * np.pi) - np.pi
        bounded = np.clip(angle, -SHIN_TWIST_LIMIT_RAD, SHIN_TWIST_LIMIT_RAD)
        bounded = previous_angle + np.clip(
            bounded - previous_angle, -SHIN_TWIST_MAX_STEP_RAD, SHIN_TWIST_MAX_STEP_RAD
        )
        # A right-multiplied twist leaves the solved primary direction unchanged.
        return parent_rotation @ (
            local * Rotation.from_rotvec(axis * (bounded - angle))
        ).as_matrix()


class RootEstimator:
    """Hip XY travel anchored by untranslated fixed-length FK foot contacts."""

    def __init__(self, source: dict):
        self.aspect = source["width"] / source["height"]
        self.origin = None
        self.scale = None
        self.last = np.zeros(3)
        self.previous_feet = None
        self.previous_time = None
        self.target_height = 0.0
        self.previous_image_height = None
        self.recovering = False

    def estimate(self, frame: dict, points: np.ndarray, confidence: np.ndarray) -> np.ndarray:
        first_sample = self.previous_time is None
        dt = (
            frame["time_s"] - self.previous_time
            if self.previous_time is not None else 0.0
        )
        self.previous_time = frame["time_s"]
        if not frame["detected"] or confidence[0] < 0.5 or confidence[3] < 0.5:
            self.previous_feet = None
            self.recovering = True
            return self.last.copy()
        image = np.array(frame["image_xyz"])
        hip = np.mean(image[[23, 24], :2], axis=0)
        shoulder = np.mean(image[[11, 12], :2], axis=0)
        torso_pixels = np.linalg.norm((shoulder - hip) * [self.aspect, 1])
        if torso_pixels < 0.01:
            self.previous_feet = None
            self.recovering = True
            return self.last.copy()
        initializing = self.origin is None
        if initializing:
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
        contact = np.zeros(2, dtype=bool)
        if self.previous_feet is not None:
            speed = np.abs(feet[:, 1] - self.previous_feet[:, 1])
            speed = speed * self.scale / max(dt, 1e-6)
            contact = (speed < FOOT_CONTACT_VERTICAL_SPEED_M_S) & (confidence[[15, 19]] >= 0.7)
        elif initializing:
            contact = confidence[[15, 19]] >= 0.7
        image_height = root[1]
        if contact.any():
            support = [
                joint for side, touching in enumerate(contact) if touching
                for joint in ((15, 16), (19, 20))[side]
                if confidence[joint] >= 0.7
            ]
            floor_height = -np.min(points[support, 1])
            if initializing and first_sample:
                desired_height = floor_height
            else:
                # Correct the support-floor estimate without snapping when support changes.
                desired_height = self.last[1] + np.clip(
                    floor_height - self.last[1],
                    -FLOOR_ANCHOR_MAX_CORRECTION_M, FLOOR_ANCHOR_MAX_CORRECTION_M,
                )
        else:
            image_delta = (
                image_height - self.previous_image_height
                if self.previous_image_height is not None else 0.0
            )
            if self.previous_feet is not None:
                foot_delta = -(feet[:, 1] - self.previous_feet[:, 1]) * self.scale
                deltas = np.append(foot_delta, image_delta)
                # Crouching or a tracker torso re-fit is not an airborne translation.
                tolerance = max(
                    abs(image_delta) * AIRBORNE_COHERENCE_RELATIVE_TOLERANCE,
                    AIRBORNE_COHERENCE_TOLERANCE_M,
                )
                coherent = np.all(deltas * image_delta > 0) and np.all(
                    np.abs(foot_delta - image_delta) <= tolerance
                )
                image_delta = np.sign(image_delta) * np.min(np.abs(deltas)) if coherent else 0.0
            desired_height = self.target_height + image_delta
        self.target_height = desired_height
        recovering_height = False
        if initializing and first_sample:
            root[1] = desired_height
        else:
            step = (desired_height - self.last[1]) * -np.expm1(
                -max(dt, 0.0) / ROOT_TRAVEL_TIME_CONSTANT_S
            )
            limit = min(ROOT_REACQUISITION_SPEED_M_S * max(dt, 0.0), ROOT_REACQUISITION_MAX_STEP_M)
            recovering_height = abs(step) > limit
            root[1] = self.last[1] + (np.clip(step, -limit, limit) if self.recovering else step)
        if not initializing and self.recovering:
            limit = min(ROOT_REACQUISITION_SPEED_M_S * max(dt, 0.0), ROOT_REACQUISITION_MAX_STEP_M)
            delta = root[0] - self.last[0]
            root[0] = self.last[0] + np.clip(delta, -limit, limit)
            if abs(delta) <= limit and not recovering_height:
                self.recovering = False
        self.previous_image_height = image_height
        self.previous_feet = feet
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
    translations = []
    for frame, solution, (_, quality) in zip(
        raw["frames"], solutions, observations, strict=True
    ):
        checkpoint()
        solved_points, _ = fk(skeleton, solution.rotations, np.zeros(3))
        translations.append(root.estimate(frame, solved_points, quality).tolist())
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
            "estimator": "stationary-camera hip XY / fixed-length FK floor / smoothed height",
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
                        "twist": "parent-relative swing / supported hinge and torso / local hold",
                    },
                }
            ],
        },
    }
