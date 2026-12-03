"""Synthetic fixtures contain no private media and require no tracker runtime."""

import copy
from typing import ClassVar

import numpy as np
import pytest
from scipy.spatial.transform import Rotation

from sablewren.media import Frame
from sablewren.motion import MEDIAPIPE_TO_CANONICAL, fk, load_skeleton
from sablewren.tracking import LANDMARK_NAMES


@pytest.fixture
def skeleton():
    return load_skeleton()


def synthetic_frame(index=0):
    skeleton = load_skeleton()
    rotations = np.tile([0.0, 0, 0, 1], (21, 1))
    rotations[6] = Rotation.from_euler("z", -25, degrees=True).as_quat()
    rotations[7] = Rotation.from_euler("y", 40, degrees=True).as_quat()
    rotations[13] = Rotation.from_euler("x", 15, degrees=True).as_quat()
    points, _ = fk(skeleton, rotations, np.zeros(3))
    world = np.zeros((33, 3))
    mapping = {
        11: 6,
        12: 10,
        13: 7,
        14: 11,
        15: 8,
        16: 12,
        23: 13,
        24: 17,
        25: 14,
        26: 18,
        27: 15,
        28: 19,
        31: 16,
        32: 20,
    }
    for landmark, joint in mapping.items():
        world[landmark] = points[joint]
    world[7] = points[4] + [0.04, 0, 0]
    world[8] = points[4] - [0.04, 0, 0]
    world -= points[0]
    world = world @ MEDIAPIPE_TO_CANONICAL.T
    image = world.copy() * 0.3 + [0.5, 0.5, 0]
    return {
        "frame_index": index,
        "pts": index * 40,
        "time_s": index * 0.04,
        "detected": True,
        "world_xyz_m": world.tolist(),
        "image_xyz": image.tolist(),
        "visibility": [1.0] * 33,
        "presence": [1.0] * 33,
    }


@pytest.fixture
def raw():
    return {
        "schema_version": "raw_landmarks/1.0",
        "source": {
            "path": "synthetic",
            "sha256": "a" * 64,
            "width": 1280,
            "height": 720,
            "time_base": "1/1000",
            "nominal_fps": 25.0,
        },
        "tracker": {
            "name": "fake",
            "version": "1",
            "model_sha256": "b" * 64,
            "coordinate_notes": "Synthetic MediaPipe-native landmarks",
        },
        "landmark_names": LANDMARK_NAMES,
        "frames": [synthetic_frame(index) for index in range(5)],
    }


@pytest.fixture
def timing():
    return {
        "source_time_base": "1/1000",
        "nominal_fps": 25.0,
        "trim_start_s": 0.0,
        "trim_end_s": 0.2,
        "duration_s": 0.16,
    }


class FakeVideo:
    def __init__(self, path, trim):
        self.fps = 25.0
        self.duration = 0.2
        self.dropped = []
        self.trim = trim

    def source(self):
        return {
            "path": "synthetic",
            "sha256": "a" * 64,
            "width": 1280,
            "height": 720,
            "time_base": "1/1000",
            "nominal_fps": 25.0,
        }

    def frames(self):
        for index in range(5):
            yield Frame(index, index * 40, index * 0.04, np.zeros((2, 2, 3), dtype=np.uint8))


class FakeTracker:
    metadata: ClassVar[dict] = {
        "name": "fake",
        "version": "1",
        "model_sha256": "b" * 64,
        "coordinate_notes": "Synthetic MediaPipe-native landmarks",
    }

    def __init__(self, path):
        self.closed = False

    def detect(self, frame):
        return copy.deepcopy(synthetic_frame(frame.index))

    def close(self):
        self.closed = True
