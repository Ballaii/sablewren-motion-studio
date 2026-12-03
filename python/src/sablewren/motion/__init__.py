"""Canonical skeleton, explicit basis transforms, FK and strict file validation."""

import copy
import hashlib
import json
from pathlib import Path

import jsonschema
import numpy as np
from scipy.spatial.transform import Rotation

CONTRACTS = Path(__file__).resolve().parents[4] / "contracts"
MEDIAPIPE_TO_CANONICAL = np.diag([-1.0, -1.0, 1.0])
CANONICAL_TO_BLENDER = np.array([[1.0, 0, 0], [0, 0, -1], [0, 1, 0]])
CANONICAL_TO_UNITY = np.diag([-1.0, 1.0, 1.0])


def convert_rotation(quaternion: np.ndarray, basis: np.ndarray) -> np.ndarray:
    matrix = Rotation.from_quat(quaternion).as_matrix()
    return Rotation.from_matrix(basis @ matrix @ np.linalg.inv(basis)).as_quat()


def skeleton_hash(joints: list[dict]) -> str:
    payload = json.dumps(joints, sort_keys=True, separators=(",", ":"), allow_nan=False)
    return hashlib.sha256(payload.encode()).hexdigest()


def load_skeleton() -> dict:
    source = json.loads((CONTRACTS / "skeleton_canonical_v1.json").read_text())
    indices = {joint["id"]: index for index, joint in enumerate(source["joints"])}
    joints = [
        {
            "id": joint["id"],
            "parent_index": indices.get(joint["parent"], -1),
            "rest_translation_m": joint["rest_translation_m"],
            "rest_rotation_xyzw": [0.0, 0.0, 0.0, 1.0],
        }
        for joint in source["joints"]
    ]
    return {
        "skeleton_id": source["skeleton_id"],
        "skeleton_hash": skeleton_hash(joints),
        "joints": joints,
    }


def fk(skeleton: dict, rotations: np.ndarray, root_translation: np.ndarray) -> tuple:
    joints = skeleton["joints"]
    positions = np.zeros((len(joints), 3))
    matrices = np.zeros((len(joints), 3, 3))
    for index, joint in enumerate(joints):
        parent = joint["parent_index"]
        local = (
            Rotation.from_quat(joint["rest_rotation_xyzw"]).as_matrix()
            @ Rotation.from_quat(rotations[index]).as_matrix()
        )
        offset = np.array(joint["rest_translation_m"])
        if parent == -1:
            positions[index] = offset + root_translation
            matrices[index] = local
        else:
            positions[index] = positions[parent] + matrices[parent] @ offset
            matrices[index] = matrices[parent] @ local
    return positions, matrices


def continuous_quaternions(values: np.ndarray) -> np.ndarray:
    result = np.array(values, dtype=float, copy=True)
    norms = np.linalg.norm(result, axis=-1, keepdims=True)
    if not np.isfinite(result).all() or np.any(norms < 1e-12):
        raise ValueError("Invalid quaternion")
    result /= norms
    for index in range(1, len(result)):
        flip = np.sum(result[index] * result[index - 1], axis=-1) < 0
        result[index, flip] *= -1
    return result


def measured_skeleton(positions: np.ndarray, confidence: np.ndarray) -> dict:
    skeleton = copy.deepcopy(load_skeleton())
    for index, joint in enumerate(skeleton["joints"]):
        parent = joint["parent_index"]
        if parent < 0:
            continue
        valid = (confidence[:, index] >= 0.5) & (confidence[:, parent] >= 0.5)
        lengths = np.linalg.norm(positions[valid, index] - positions[valid, parent], axis=-1)
        lengths = lengths[np.isfinite(lengths) & (lengths > 1e-5)]
        if len(lengths):
            rest = np.array(joint["rest_translation_m"])
            joint["rest_translation_m"] = (
                rest / np.linalg.norm(rest) * np.median(lengths)
            ).tolist()
    skeleton["skeleton_hash"] = skeleton_hash(skeleton["joints"])
    return skeleton


def validate(document: dict, kind: str) -> None:
    json.dumps(document, allow_nan=False)
    schema = json.loads((CONTRACTS / f"{kind}.schema.json").read_text())
    jsonschema.Draft202012Validator(schema).validate(document)
    if kind == "scene":
        ids = [actor["actor_id"] for actor in document["actors"]]
        if len(set(ids)) != len(ids):
            raise ValueError("Duplicate scene actor")
        prop_ids = [prop["prop_id"] for prop in document["props"]]
        if len(set(prop_ids)) != len(prop_ids):
            raise ValueError("Duplicate scene prop")
        if any(prop["actor_id"] not in ids for prop in document["props"]):
            raise ValueError("Unknown prop actor")
        return
    if kind == "raw_landmarks":
        times = np.array([frame["time_s"] for frame in document["frames"]])
        count = len(document["landmark_names"])
        for frame in document["frames"]:
            if frame["detected"]:
                for key in ("image_xyz", "world_xyz_m", "visibility", "presence"):
                    if len(frame.get(key, [])) != count:
                        raise ValueError(f"Raw landmark dimension mismatch: {key}")
    else:
        samples = document["samples"]
        times = np.array(samples["time_s"])
        count = len(document["skeleton"]["joints"])
        if any(len(column) != len(times) for column in samples.values()):
            raise ValueError("Unequal sample columns")
        for key in ("rotations_xyzw", "confidence", "status"):
            if any(len(row) != count for row in samples[key]):
                raise ValueError("Unequal joint columns")
        quats = np.array(samples["rotations_xyzw"])
        if len(times):
            if np.any(np.abs(np.linalg.norm(quats, axis=-1) - 1) >= 1e-6):
                raise ValueError("Nonunit quaternion")
            if np.any(np.sum(quats[1:] * quats[:-1], axis=-1) < -1e-12):
                raise ValueError("Quaternion sign discontinuity")
        props = document.get("props", [])
        if len({prop["prop_id"] for prop in props}) != len(props):
            raise ValueError("Duplicate motion prop")
        for prop in props:
            columns = prop["samples"]
            if any(len(column) != len(times) for column in columns.values()):
                raise ValueError("Unequal prop sample columns")
            quaternions = np.asarray(columns["rotation_xyzw"])
            if len(times) and (
                np.any(np.abs(np.linalg.norm(quaternions, axis=-1) - 1) >= 1e-6)
                or np.any(np.sum(quaternions[1:] * quaternions[:-1], axis=-1) < -1e-12)
            ):
                raise ValueError("Invalid prop quaternion or sign continuity")
        joints = document["skeleton"]["joints"]
        for index, joint in enumerate(joints):
            if joint["parent_index"] >= index or (index > 0 and joint["parent_index"] < 0):
                raise ValueError("Invalid skeleton hierarchy")
        if document["skeleton"]["skeleton_hash"] != skeleton_hash(joints):
            raise ValueError("Skeleton hash mismatch")
    if len(times) and (times[0] != 0 or np.any(np.diff(times) <= 0)):
        raise ValueError("Timestamps must start at zero and strictly increase")


def write_json(path: Path, document: dict) -> None:
    temporary = path.with_suffix(path.suffix + ".tmp")
    temporary.write_text(json.dumps(document, allow_nan=False, indent=2), encoding="utf-8")
    temporary.replace(path)
