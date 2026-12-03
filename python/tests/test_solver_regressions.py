"""Regressions for unobservable twist and contact-driven root discontinuities."""

import copy

import numpy as np
import pytest
from scipy.spatial.transform import Rotation

from sablewren.motion import fk
from sablewren.motion.solve import RootEstimator, RotationSolver, landmark_positions, solve_clip


def signed_twist(rotations, axis):
    axis = np.asarray(axis, dtype=float)
    axis /= np.linalg.norm(axis)
    angle = 2 * np.arctan2(np.asarray(rotations)[..., :3] @ axis,
                          np.asarray(rotations)[..., 3])
    return np.degrees((angle + np.pi) % (2 * np.pi) - np.pi)


@pytest.mark.parametrize("side", ["left", "right"])
def test_bent_elbow_and_knee_fk_roundtrip_with_bounded_twist(skeleton, side):
    joints = {joint["id"]: i for i, joint in enumerate(skeleton["joints"])}
    rotations = np.tile([0., 0, 0, 1], (21, 1))
    rotations[0] = Rotation.from_euler("y", 35, degrees=True).as_quat()
    rotations[joints[f"{side}_upper_arm"]] = Rotation.from_euler(
        "z", -25 if side == "left" else 25, degrees=True
    ).as_quat()
    rotations[joints[f"{side}_lower_arm"]] = Rotation.from_euler(
        "y", -65 if side == "left" else 65, degrees=True
    ).as_quat()
    rotations[joints[f"{side}_upper_leg"]] = Rotation.from_euler(
        "x", -20, degrees=True
    ).as_quat()
    rotations[joints[f"{side}_lower_leg"]] = Rotation.from_euler(
        "x", 55, degrees=True
    ).as_quat()
    points, _ = fk(skeleton, rotations, np.zeros(3))
    solution = RotationSolver(skeleton).solve(points, np.ones(21))
    actual, _ = fk(skeleton, solution.rotations, np.zeros(3))
    assert np.max(np.linalg.norm(actual - points, axis=1)) <= 0.01
    for name in ("upper_arm", "lower_arm", "upper_leg", "lower_leg"):
        index = joints[f"{side}_{name}"]
        child = next(j for j in skeleton["joints"] if j["parent_index"] == index)
        assert abs(signed_twist(solution.rotations[index], child["rest_translation_m"])) < 25


def test_straight_noisy_limbs_do_not_accumulate_twist_or_follow_opposite_bend(skeleton):
    solver = RotationSolver(skeleton)
    for frame in range(24):
        rotations = np.tile([0., 0, 0, 1], (21, 1))
        rotations[0] = Rotation.from_euler("y", frame * 7, degrees=True).as_quat()
        # Noise below the hinge threshold, then a clearly backward elbow bend.
        rotations[7] = Rotation.from_euler(
            "y", (-1)**frame * 3 if frame < 20 else 55, degrees=True
        ).as_quat()
        points, _ = fk(skeleton, rotations, np.zeros(3))
        quality = np.ones(21)
        if frame % 3 == 0:
            quality[[1, 3, 5, 9]] = 0
        solution = solver.solve(points, quality)
        for index, axis in ((1, [0, 1, 0]), (3, [0, 1, 0]),
                            (5, [1, 0, 0]), (9, [-1, 0, 0]), (6, [1, 0, 0])):
            assert abs(signed_twist(solution.rotations[index], axis)) < 1e-8


def test_toes_still_constrain_shin_frame(skeleton):
    rotations = np.tile([0., 0, 0, 1], (21, 1))
    rotations[14] = Rotation.from_euler("y", 20, degrees=True).as_quat()
    points, _ = fk(skeleton, rotations, np.zeros(3))
    solution = RotationSolver(skeleton).solve(points, np.ones(21))
    np.testing.assert_allclose(solution.rotations[14], rotations[14], atol=1e-12)


def test_noisy_toe_plane_has_bounded_shin_twist_and_steps(skeleton):
    solver = RotationSolver(skeleton)
    angles = []
    for angle in [0, 80, -80, 60, -60, 10, 0]:
        rotations = np.tile([0., 0, 0, 1], (21, 1))
        rotations[14] = Rotation.from_euler("y", angle, degrees=True).as_quat()
        points, _ = fk(skeleton, rotations, np.zeros(3))
        solution = solver.solve(points, np.ones(21))
        reconstructed, _ = fk(skeleton, solution.rotations, np.zeros(3))
        np.testing.assert_allclose(reconstructed, points, atol=1e-12)
        angles.append(signed_twist(solution.rotations[14], [0, -1, 0]))
    assert np.max(np.abs(angles)) <= 25 + 1e-8
    assert np.max(np.abs(np.diff(angles))) <= 35 + 1e-8


def test_missing_joint_holds_local_rotation_as_parent_turns(skeleton):
    solver = RotationSolver(skeleton)
    rotations = np.tile([0., 0, 0, 1], (21, 1))
    rotations[3] = Rotation.from_euler("x", 15, degrees=True).as_quat()
    points, _ = fk(skeleton, rotations, np.zeros(3))
    initial = solver.solve(points, np.ones(21))
    rotations[0] = Rotation.from_euler("y", 70, degrees=True).as_quat()
    points, _ = fk(skeleton, rotations, np.zeros(3))
    quality = np.ones(21)
    quality[3] = 0
    held = solver.solve(points, quality)
    assert held.status[3] == "held"
    np.testing.assert_allclose(
        Rotation.from_quat(held.rotations[3]).as_matrix(),
        Rotation.from_quat(initial.rotations[3]).as_matrix(), atol=1e-12
    )


def test_antiparallel_swing_is_finite_and_reconstructs(skeleton):
    rotations = np.tile([0., 0, 0, 1], (21, 1))
    rotations[3] = Rotation.from_euler("x", 180, degrees=True).as_quat()
    points, _ = fk(skeleton, rotations, np.zeros(3))
    result = RotationSolver(skeleton).solve(points, np.ones(21))
    actual, _ = fk(skeleton, result.rotations, np.zeros(3))
    np.testing.assert_allclose(actual, points, atol=1e-12)


def test_root_contact_toggle_uses_fixed_lengths(raw, timing):
    # World scale noise must not become root height changes when contacts toggle.
    template = raw["frames"][0]
    raw["frames"] = []
    for i in range(50):
        frame = copy.deepcopy(template)
        frame.update(frame_index=i, pts=i * 40, time_s=i * 0.04)
        frame["world_xyz_m"] = (
            np.asarray(frame["world_xyz_m"]) * (0.65 if i % 2 else 1.35)
        ).tolist()
        image = np.array(frame["image_xyz"])
        image[[27, 28], 0] += 0.1 if i % 4 == 0 else 0
        frame["image_xyz"] = image.tolist()
        raw["frames"].append(frame)
    motion = solve_clip(raw, timing)
    heights = np.array(motion["samples"]["root_translation_m"])[:, 1]
    assert np.max(np.abs(np.diff(heights))) < 1e-8


def test_root_contacts_dropout_reacquisition_and_airborne_delta(raw, skeleton):
    estimator = RootEstimator(raw["source"])
    rotations = np.tile([0., 0, 0, 1], (21, 1))
    points, _ = fk(skeleton, rotations, np.zeros(3))
    template = raw["frames"][0]
    heights = []
    for i in range(40):
        frame = copy.deepcopy(template)
        frame["time_s"] = i * 0.04
        image = np.array(frame["image_xyz"])
        if 5 <= i < 15:
            # Hip/shoulder rise while feet move fast: carry image-space travel.
            image[:, 1] -= (i - 4) * 0.015
        if i >= 15:
            image[:, 1] -= 0.15
        frame["image_xyz"] = image.tolist()
        if 20 <= i < 24:
            frame["detected"] = False
        estimate = estimator.estimate(frame, points, np.ones(21))
        heights.append(estimate[1])
    assert heights[14] > heights[4] + 0.1
    assert np.max(np.abs(np.diff(heights))) < 0.05
    np.testing.assert_allclose(heights[20:24], heights[19])
    assert abs(points[0, 1] + heights[-1] - 0.95) < 0.05


def test_root_first_detection_after_gap_still_respects_height_step(raw, skeleton):
    estimator = RootEstimator(raw["source"])
    points, _ = fk(skeleton, np.tile([0., 0, 0, 1], (21, 1)), np.zeros(3))
    frame = copy.deepcopy(raw["frames"][0])
    frame["detected"] = False
    estimator.estimate(frame, points, np.zeros(21))
    frame.update(detected=True, time_s=1.0)
    # A crouched first detection requires a large correction despite the long gap.
    points[[15, 16, 19, 20], 1] += 0.4
    root = estimator.estimate(frame, points, np.ones(21))
    assert 0 < abs(root[1]) < 0.05


@pytest.mark.parametrize("axis", [0, 1])
@pytest.mark.parametrize("fps", [30, 60])
def test_continuous_five_meter_per_second_travel_has_no_running_lag(raw, axis, fps):
    from sablewren.motion.scene import place_actors

    estimator = RootEstimator(raw["source"])
    template = raw["frames"][0]
    points, _ = landmark_positions(template)
    first = estimator.estimate(template, points, np.ones(21))
    scale = estimator.scale * (estimator.aspect if axis == 0 else 1)
    frames, roots = [], []
    for i in range(fps + 1):
        frame = copy.deepcopy(template)
        frame["time_s"] = i / fps
        image = np.array(frame["image_xyz"])
        image[:, axis] -= (5 * frame["time_s"]) / scale
        frame["image_xyz"] = image.tolist()
        root = estimator.estimate(frame, points, np.ones(21))
        if frame["time_s"] >= 0.2:
            assert abs(root[axis] - first[axis] - 5 * frame["time_s"]) < 0.05
        frames.append(frame)
        roots.append(root.tolist())
    from sablewren.processing import filter_motion

    motion = {
        "samples": {"root_translation_m": roots, "time_s": [f["time_s"] for f in frames],
                    "rotations_xyzw": np.tile([0., 0, 0, 1], (len(frames), 21, 1)).tolist(),
                    "confidence": np.ones((len(frames), 21)).tolist()},
        "root_motion": {}, "provenance": {"processing": []},
    }
    if axis == 0:
        raw["frames"] = frames
        place_actors([raw], [motion])
    filter_motion(motion)
    for frame, root in zip(frames, motion["samples"]["root_translation_m"], strict=True):
        if frame["time_s"] >= 0.2:
            assert abs(root[axis] - first[axis] - 5 * frame["time_s"]) < 0.05



@pytest.mark.media
def test_sword_full_take_floor_bounce_acceptance():
    import json
    from pathlib import Path

    directory = Path(__file__).resolve().parents[2] / "out/m2-runs/m2c-sword-full"
    if not (directory / "raw_landmarks.json").is_file():
        pytest.skip("Local sword take is unavailable")
    raw = json.loads((directory / "raw_landmarks.json").read_text())
    timing = json.loads((directory / "motion.json").read_text())["timing"]
    motion = solve_clip(raw, timing)
    heights = np.array(motion["samples"]["root_translation_m"])[:, 1]
    assert np.max(np.abs(np.diff(heights))) <= 0.05
