"""Offline two-person assignment with constant-velocity prediction and gap retention."""

from dataclasses import dataclass

import numpy as np
from scipy.optimize import linear_sum_assignment

MAX_PREDICTION_S = 0.5


def descriptor(pose: dict) -> np.ndarray:
    image = np.asarray(pose["image_xyz"])
    hip = image[[23, 24], :2].mean(axis=0)
    shoulder = image[[11, 12], :2].mean(axis=0)
    scale = max(float(np.linalg.norm(shoulder - hip)), 0.02)
    return np.r_[hip, np.log(scale)]


@dataclass
class Track:
    feature: np.ndarray
    time: float
    velocity: np.ndarray

    def cost(self, feature: np.ndarray, time: float) -> float:
        elapsed = min(abs(time - self.time), MAX_PREDICTION_S)
        predicted = self.feature[:2] + self.velocity * elapsed
        distance = np.linalg.norm(feature[:2] - predicted)
        return float(distance + 0.08 * abs(feature[2] - self.feature[2]))

    def update(self, feature: np.ndarray, time: float) -> None:
        elapsed = abs(time - self.time)
        if elapsed > 0:
            measured = (feature[:2] - self.feature[:2]) / elapsed
            self.velocity = 0.5 * self.velocity + 0.5 * measured
        self.feature = feature
        self.time = time


def assign_actors(
    frames: list[dict], count: int, checkpoint=lambda: None
) -> tuple[list[list[dict]], dict]:
    """Seed at first joint detection; process earlier frames backwards from that seed."""
    actors = [
        [{k: f[k] for k in ("frame_index", "pts", "time_s")} for f in frames] for _ in range(count)
    ]
    for actor in actors:
        for frame in actor:
            frame["detected"] = False
    seed = next((i for i, f in enumerate(frames) if len(f["poses"]) >= count), None)
    if seed is None:
        seed = next((i for i, f in enumerate(frames) if f["poses"]), None)
    if seed is None:
        return actors, {"left_right_disagreement_frames": 0, "ordering_change_frames": 0}
    seeds = sorted(frames[seed]["poses"], key=lambda p: descriptor(p)[0])[:count]
    assignments = {}
    for indices in (range(seed, len(frames)), range(seed - 1, -1, -1)):
        tracks = [Track(descriptor(p), frames[seed]["time_s"], np.zeros(2)) for p in seeds]
        for index in indices:
            checkpoint()
            frame = frames[index]
            poses = frame["poses"]
            if not poses:
                continue
            features = [descriptor(p) for p in poses]
            costs = [[t.cost(p, frame["time_s"]) for p in features] for t in tracks]
            rows, columns = linear_sum_assignment(costs)
            assigned = []
            for actor, detection in zip(rows, columns, strict=True):
                # Large teleports are more safely left missing than silently reassigned.
                gap = abs(frame["time_s"] - tracks[actor].time)
                if costs[actor][detection] > max(0.25, 0.12 + 0.25 * gap):
                    continue
                tracks[actor].update(features[detection], frame["time_s"])
                actors[actor][index].update(poses[detection], detected=True)
                assigned.append((int(actor), features[detection][0]))
            if len(assigned) == count:
                assignments[index] = tuple(a for a, _ in sorted(assigned, key=lambda a: a[1]))
    ordered = [assignments[i] for i in sorted(assignments)]
    return actors, {
        "left_right_disagreement_frames": sum(a != tuple(range(count)) for a in ordered),
        "ordering_change_frames": sum(a != b for a, b in zip(ordered, ordered[1:], strict=False)),
    }
