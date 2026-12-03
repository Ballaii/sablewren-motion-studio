import numpy as np
import pytest
from scipy.spatial.transform import Rotation

from sablewren.motion import (
    CANONICAL_TO_BLENDER,
    CANONICAL_TO_UNITY,
    MEDIAPIPE_TO_CANONICAL,
    continuous_quaternions,
    convert_rotation,
    fk,
    measured_skeleton,
    validate,
)
from sablewren.motion.solve import RotationSolver, landmark_positions, solve_clip
from sablewren.processing import filter_motion


@pytest.mark.parametrize(
    "basis", [MEDIAPIPE_TO_CANONICAL, CANONICAL_TO_BLENDER, CANONICAL_TO_UNITY]
)
def test_basis_conjugation(basis):
    vector = np.array([0.3, -0.7, 1.2])
    quaternion = Rotation.from_euler("xyz", [23, -57, 91], degrees=True).as_quat()
    converted = convert_rotation(quaternion, basis)
    np.testing.assert_allclose(
        Rotation.from_quat(converted).apply(basis @ vector),
        basis @ Rotation.from_quat(quaternion).apply(vector),
        atol=1e-12,
    )
    np.testing.assert_allclose(basis.T @ basis, np.eye(3))


def test_explicit_mediapipe_axes():
    np.testing.assert_array_equal(MEDIAPIPE_TO_CANONICAL @ [1, 2, -3], [-1, -2, -3])
    assert np.linalg.det(MEDIAPIPE_TO_CANONICAL) == 1
    assert np.linalg.det(CANONICAL_TO_UNITY) == -1


def test_fk_rest_and_asymmetric_roundtrip(skeleton):
    identity = np.tile([0.0, 0, 0, 1], (21, 1))
    rest, _ = fk(skeleton, identity, np.zeros(3))
    np.testing.assert_allclose(rest[8], [0.71, 1.42, 0])
    rng = np.random.default_rng(42)
    for _ in range(20):
        quaternions = Rotation.from_rotvec(rng.normal(size=(21, 3)) * 0.4).as_quat()
        original, _ = fk(skeleton, quaternions, [0.1, -0.2, 0.3])
        result = RotationSolver(skeleton).solve(original, np.ones(21))
        reconstructed, _ = fk(skeleton, result.rotations, [0.1, -0.2, 0.3])
        np.testing.assert_allclose(reconstructed, original, atol=1e-8)


def test_solver_t_pose_emits_identity_rest_deltas(skeleton):
    identity = np.tile([0.0, 0, 0, 1], (21, 1))
    points, _ = fk(skeleton, identity, np.zeros(3))
    solution = RotationSolver(skeleton).solve(points, np.ones(21))
    np.testing.assert_allclose(
        Rotation.from_quat(solution.rotations).as_matrix(), np.tile(np.eye(3), (21, 1, 1)),
        atol=1e-12,
    )


def test_landmarks_solve_fk_roundtrip(raw):
    points, confidence = landmark_positions(raw["frames"][0])
    skeleton = measured_skeleton(points[None], confidence[None])
    solution = RotationSolver(skeleton).solve(points, confidence)
    reconstructed, _ = fk(skeleton, solution.rotations, points[0] - [0, 0.95, 0])
    # Synthetic MP landmarks do not observe canonical spine/clavicle positions directly.
    np.testing.assert_allclose(reconstructed, points, atol=0.045)


def test_direct_landmark_status_threshold_and_dropout(raw):
    frame = raw["frames"][0]
    points, confidence = landmark_positions(frame)
    skeleton = measured_skeleton(points[None], confidence[None])
    solver = RotationSolver(skeleton)
    result = solver.solve(points, confidence)
    direct = [6, 7, 8, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20]
    assert all(result.status[j] == "observed" for j in direct)
    assert all(result.status[j] == "inferred" for j in [0, 1, 2, 3, 4, 5, 9])
    # Wrist is directly supported, but either presence or visibility can invalidate it.
    frame["presence"][15] = 0.499
    _, quality = landmark_positions(frame)
    assert solver.solve(points, quality).status[8] == "held"
    fresh = RotationSolver(skeleton)
    assert fresh.solve(points, quality).status[8] == "missing"
    frame["presence"][15] = 1.0
    frame["visibility"][15] = 0.5
    _, quality = landmark_positions(frame)
    assert fresh.solve(points, quality).status[8] == "observed"
    frame["visibility"][15] = 0.499
    _, quality = landmark_positions(frame)
    assert RotationSolver(skeleton).solve(points, quality).status[8] == "missing"


def test_continuity_and_normalization():
    values = np.tile([0.1, 0.2, 0.3, 0.9], (4, 21, 1))
    values[1::2] *= -2
    result = continuous_quaternions(values)
    np.testing.assert_allclose(np.linalg.norm(result, axis=-1), 1)
    assert (np.sum(result[1:] * result[:-1], axis=-1) >= 0).all()
    with pytest.raises(ValueError):
        continuous_quaternions(np.zeros((1, 21, 4)))


def test_missing_held_and_degenerate(skeleton):
    points, _ = fk(skeleton, np.tile([0.0, 0, 0, 1], (21, 1)), np.zeros(3))
    solver = RotationSolver(skeleton)
    assert set(solver.solve(points, np.zeros(21)).status) == {"missing"}
    initial = solver.solve(points, np.ones(21))
    held = solver.solve(points, np.zeros(21))
    assert "held" in held.status
    np.testing.assert_allclose(held.rotations, initial.rotations, atol=1e-12)
    points[7] = points[6]
    result = solver.solve(points, np.ones(21))
    assert np.isfinite(result.rotations).all()


def test_schema_and_filter(raw, timing):
    validate(raw, "raw_landmarks")
    motion = solve_clip(raw, timing)
    filter_motion(motion)
    validate(motion, "motion")
    assert motion["root_motion"]["mode"] == "approximate"
    assert motion["provenance"]["processing"][-1]["stage"] == "filter"
    for index in range(len(raw["frames"])):
        samples = motion["samples"]
        points, _ = fk(
            motion["skeleton"],
            samples["rotations_xyzw"][index],
            samples["root_translation_m"][index],
        )
        for joint_index, joint in enumerate(motion["skeleton"]["joints"]):
            if joint["parent_index"] >= 0:
                np.testing.assert_allclose(
                    np.linalg.norm(points[joint_index] - points[joint["parent_index"]]),
                    np.linalg.norm(joint["rest_translation_m"]),
                    atol=1e-12,
                )


@pytest.mark.parametrize("mutation", ["time", "columns", "norm", "sign", "hash", "nan"])
def test_semantic_validation_rejects(raw, timing, mutation):
    motion = solve_clip(raw, timing)
    if mutation == "time":
        motion["samples"]["time_s"][1] = 0
    elif mutation == "columns":
        motion["samples"]["status"].pop()
    elif mutation == "norm":
        motion["samples"]["rotations_xyzw"][0][0] = [0, 0, 0, 0.5]
    elif mutation == "sign":
        q = motion["samples"]["rotations_xyzw"][1][0]
        motion["samples"]["rotations_xyzw"][1][0] = [-v for v in q]
    elif mutation == "hash":
        motion["skeleton"]["skeleton_hash"] = "wrong"
    else:
        motion["samples"]["root_translation_m"][0][0] = float("nan")
    with pytest.raises(ValueError):
        validate(motion, "motion")


def test_no_detection_is_error(raw, timing):
    for frame in raw["frames"]:
        frame["detected"] = False
    with pytest.raises(ValueError, match="No sufficiently"):
        solve_clip(raw, timing)


def test_median_lengths_reject_outlier(skeleton):
    points, _ = fk(skeleton, np.tile([0.0, 0, 0, 1], (21, 1)), np.zeros(3))
    frames = np.tile(points, (5, 1, 1))
    frames[-1, 8] += 10
    measured = measured_skeleton(frames, np.ones((5, 21)))
    np.testing.assert_allclose(measured["joints"][8]["rest_translation_m"], [0.25, 0, 0])


def test_tracker_timestamp_collision_rejected_before_inference():
    from sablewren.media import Frame
    from sablewren.tracking.mediapipe import MediaPipeTracker

    tracker = MediaPipeTracker.__new__(MediaPipeTracker)
    tracker.last_ms = 40
    frame = Frame(1, 40, 0.0401, np.zeros((2, 2, 3), dtype=np.uint8))
    with pytest.raises(ValueError, match="millisecond precision"):
        tracker.detect(frame)


def test_collapsed_torso_retains_transverse_frame(skeleton):
    identity = np.tile([0.0, 0, 0, 1], (21, 1))
    points, _ = fk(skeleton, identity, np.zeros(3))
    solver = RotationSolver(skeleton)
    solver.solve(points, np.ones(21))
    points[13] = points[0] + [0, 0.2, 0]
    points[17] = points[0] + [0, 0.3, 0]
    collapsed = solver.solve(points, np.ones(21))
    np.testing.assert_allclose(
        Rotation.from_quat(collapsed.rotations[0]).as_matrix(), np.eye(3), atol=1e-12
    )
    assert np.isfinite(collapsed.rotations).all()
