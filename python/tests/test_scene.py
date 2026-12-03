"""Placement preserves solved height while bounding shared-world horizontal travel."""

import copy

import numpy as np
import pytest

from sablewren.motion.scene import place_actors
from sablewren.motion.solve import solve_clip


def test_placement_preserves_each_actors_solved_height_including_dropouts(raw, timing):
    other = copy.deepcopy(raw)
    for frame in other["frames"]:
        for point in frame["image_xyz"]:
            point[0] += 0.2
            point[1] += frame["frame_index"] * 0.1
    raws = [raw, other]
    motions = [solve_clip(actor, timing) for actor in raws]
    heights = [[-0.1, -0.08, -0.06, -0.05, -0.04], [0.2, 0.21, 0.22, 0.23, 0.24]]
    for actor, motion, ys in zip(raws, motions, heights, strict=True):
        actor["frames"][2]["detected"] = False
        actor["frames"][2]["image_xyz"] = None
        motion["samples"]["root_translation_m"] = [[3, y, 4] for y in ys]

    place_actors(raws, motions)

    for motion, ys in zip(motions, heights, strict=True):
        roots = np.asarray(motion["samples"]["root_translation_m"])
        np.testing.assert_array_equal(roots[:, 1], ys)
        np.testing.assert_array_equal(roots[:, 2], 0)
        assert roots[2, 0] == roots[1, 0]
        assert "preserved solved floor-anchored Y" in motion["root_motion"]["estimator"]


@pytest.mark.parametrize("direction", [-1, 1])
@pytest.mark.parametrize("leading_missing", [False, True])
def test_placement_limits_x_on_reacquisition_using_frame_time_and_step_cap(
    raw, timing, direction, leading_missing
):
    anchor = copy.deepcopy(raw)
    anchor_motion = solve_clip(anchor, timing)
    motion = solve_clip(raw, timing)
    times = [0.0, 0.01, 0.05, 0.55, 0.56]
    for index, frame in enumerate(raw["frames"]):
        frame["time_s"] = times[index]
        for point in frame["image_xyz"]:
            point[0] += direction * (0.2 if index < 2 else 1.0)
    raw["frames"][0]["detected"] = not leading_missing
    raw["frames"][1]["detected"] = False

    place_actors([anchor, raw], [anchor_motion, motion])

    xs = np.asarray(motion["samples"]["root_translation_m"])[:, 0]
    assert xs[1] == xs[0]
    expected_steps = -direction * np.array([0.048, 0.049, 0.012])
    np.testing.assert_allclose(np.diff(xs)[1:], expected_steps, atol=1e-12)
