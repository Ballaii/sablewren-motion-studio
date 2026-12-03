import copy
import io
import json
import threading

import jsonschema
import numpy as np
import pytest
from conftest import FakeTracker, FakeVideo, synthetic_frame
from scipy.spatial.transform import Rotation

from sablewren.media import sha256
from sablewren.motion import CONTRACTS, fk, validate
from sablewren.motion.props import prop_from_hands
from sablewren.motion.scene import place_actors
from sablewren.motion.solve import solve_clip
from sablewren.tracking.identity import assign_actors
from sablewren.worker import cli


def person(x, index, label):
    pose = synthetic_frame(index)
    image = np.asarray(pose["image_xyz"])
    image[:, 0] += x - image[[23, 24], 0].mean()
    pose["image_xyz"] = image.tolist()
    pose["label"] = label
    return pose


def observations(index, poses):
    return {"frame_index": index, "pts": index * 40, "time_s": index * 0.04, "poses": poses}


def test_crossing_detector_order_and_occlusion_retain_identity():
    frames = []
    for i in range(17):
        poses = [person(0.15 + 0.045 * i, i, "A"), person(0.85 - 0.045 * i, i, "B")]
        if i in (5, 6, 7):
            poses = poses[1:]
        if i in (12, 13):
            poses = []
        frames.append(observations(i, list(reversed(poses)) if i % 2 else poses))
    actors, stats = assign_actors(frames, 2)
    assert all(f["label"] == "A" for f in actors[0] if f["detected"])
    assert all(f["label"] == "B" for f in actors[1] if f["detected"])
    assert not actors[0][6]["detected"]
    assert stats["left_right_disagreement_frames"] > 0
    assert stats["ordering_change_frames"] == 1


def test_seed_is_first_joint_detection_even_when_right_actor_appears_first():
    frames = [
        observations(0, [person(0.8, 0, "B")]),
        observations(1, [person(0.79, 1, "B"), person(0.2, 1, "A")]),
    ]
    actors, _ = assign_actors(frames, 2)
    assert not actors[0][0]["detected"]
    assert actors[1][0]["label"] == "B"
    assert actors[0][1]["label"] == "A"


def test_large_teleport_remains_missing():
    frames = [
        observations(0, [person(0.1, 0, "A"), person(0.9, 0, "B")]),
        observations(1, [person(0.5, 1, "intruder")]),
    ]
    actors, _ = assign_actors(frames, 2)
    assert not any(a[1]["detected"] for a in actors)


def test_shared_placement_preserves_separation(raw, timing):
    right = copy.deepcopy(raw)
    for frame in right["frames"]:
        for point in frame["image_xyz"]:
            point[0] += 0.2
    motions = [solve_clip(r, timing) for r in (raw, right)]
    solved_y = [m["samples"]["root_translation_m"][0][1] for m in motions]
    place_actors([raw, right], motions)
    assert motions[0]["samples"]["root_translation_m"][0] == [0, solved_y[0], 0]
    assert motions[1]["samples"]["root_translation_m"][0][1] == solved_y[1]
    assert motions[1]["samples"]["root_translation_m"][0][0] < -0.2
    assert motions[1]["samples"]["root_translation_m"][0][2] == 0


@pytest.mark.parametrize("grip", ["two_hand", "right_hand", "left_hand", "auto"])
def test_prop_grip_world_pose_and_missing_hold(raw, timing, grip):
    motion = solve_clip(raw, timing)
    motion["samples"]["root_translation_m"] = [[2, 0, 3]] * 5
    motion["samples"]["confidence"][3] = [0] * 21
    motion["samples"]["status"][3] = ["held"] * 21
    prop = prop_from_hands(motion, {"grip": grip})
    samples = prop["samples"]
    assert samples["status"][3] == "held"
    assert samples["confidence"][3] == 0
    assert samples["translation_m"][3] == samples["translation_m"][2]
    points, _ = fk(motion["skeleton"], motion["samples"]["rotations_xyzw"][0], np.array([2, 0, 3]))
    origin = np.array(samples["translation_m"][0])
    assert min(np.linalg.norm(origin - points[i]) for i in (8, 12)) < 1e-8
    if grip == "two_hand":
        other = points[8] if np.linalg.norm(origin - points[12]) < 1e-8 else points[12]
        expected = (other - origin) / np.linalg.norm(other - origin)
        actual = Rotation.from_quat(samples["rotation_xyzw"][0]).apply([0, 1, 0])
        np.testing.assert_allclose(actual, expected, atol=1e-8)
    motion["schema_version"] = "motion/1.1"
    motion["props"] = [prop]
    validate(motion, "motion")
    prop["samples"]["rotation_xyzw"].pop()
    with pytest.raises(ValueError, match="prop sample"):
        validate(motion, "motion")


def test_prop_initial_missing_has_identity_and_zero_confidence(raw, timing):
    motion = solve_clip(raw, timing)
    motion["samples"]["confidence"][0] = [0] * 21
    prop = prop_from_hands(motion, {"grip": "two_hand"})
    assert prop["samples"]["status"][0] == "missing"
    assert prop["samples"]["confidence"][0] == 0
    assert prop["samples"]["rotation_xyzw"][0] == [0, 0, 0, 1]


@pytest.mark.parametrize(
    "name,kind", [("scene_two_actors", "scene"), ("motion_with_prop", "motion")]
)
def test_examples_validate(name, kind):
    validate(json.loads((CONTRACTS / f"examples/{name}.json").read_text()), kind)


@pytest.mark.parametrize(
    "override",
    [
        {"max_people": 3},
        {"max_people": True},
        {"prop": {"length_m": 0}},
        {"prop": {"grip": "typo"}},
        {"actor_rigs": [""]},
    ],
)
def test_job_11_rejects_bad_options(override):
    schema = json.loads((CONTRACTS / "job.schema.json").read_text())
    job = {
        "schema_version": "job/1.1",
        "job_id": "test",
        "source_path": "v",
        "output_dir": "o",
        **override,
    }
    with pytest.raises(jsonschema.ValidationError):
        jsonschema.validate(job, schema)


def test_multi_worker_scene_artifacts_and_prop(tmp_path, monkeypatch):
    class MultiTracker(FakeTracker):
        def __init__(self, path, max_people):
            assert max_people == 2
            super().__init__(path)

        def detect_many(self, frame):
            return observations(
                frame.index, [person(0.3, frame.index, "A"), person(0.7, frame.index, "B")]
            )

    monkeypatch.setattr(cli, "Video", FakeVideo)
    monkeypatch.delenv("SABLEWREN_BLENDER", raising=False)
    job = {
        "job_id": "two",
        "source_path": "fake",
        "output_dir": str(tmp_path),
        "max_people": 2,
        "actor_rigs": ["one.fbx", "two.fbx"],
        "prop": {"mode": "from_hands", "actor_id": "a1"},
    }
    manifest = cli.pipeline(
        job, cli.Runtime(cli.Events("two", io.StringIO()), threading.Event(), MultiTracker)
    )
    scene = json.loads((tmp_path / "scene.json").read_text())
    validate(scene, "scene")
    assert [a["motion"] for a in scene["actors"]] == ["a0/motion.json", "a1/motion.json"]
    assert "preview_glb" not in scene
    assert scene["props"] == [{"prop_id": "prop0", "actor_id": "a1"}]
    assert json.loads((tmp_path / "a1/motion.json").read_text())["props"]
    for artifact in manifest["artifacts"]:
        assert sha256(tmp_path / artifact["path"]) == artifact["sha256"]
    assert manifest["stats"]["actors"]["a1"]["detection_rate"] == 1


def test_single_worker_preserves_layout(tmp_path, monkeypatch):
    monkeypatch.setattr(cli, "Video", FakeVideo)
    monkeypatch.delenv("SABLEWREN_BLENDER", raising=False)
    job = {"job_id": "one", "source_path": "fake", "output_dir": str(tmp_path)}
    cli.pipeline(job, cli.Runtime(cli.Events("one", io.StringIO()), threading.Event(), FakeTracker))
    scene = json.loads((tmp_path / "scene.json").read_text())
    assert scene["actors"][0]["motion"] == "motion.json"
    assert (tmp_path / "raw_landmarks.json").is_file()
    assert not (tmp_path / "a0").exists()


def test_scene_blender_success_preserves_single_exports_and_manifest_kinds(tmp_path, monkeypatch):
    monkeypatch.setattr(cli, "Video", FakeVideo)
    rig = tmp_path / "rig.fbx"
    rig.write_text("fake rig")

    class SuccessfulBlender:
        returncode = 0

        def __init__(self, command, **kwargs):
            assert "--scene" in command
            assert "--motion" not in command
            scene = json.loads((tmp_path / "scene.json").read_text())
            assert scene["actors"][0]["rig"] == str(rig)
            assert scene["props"] == [{"prop_id": "prop0", "actor_id": "a0"}]
            directory = tmp_path / "exports"
            (directory / "a0").mkdir()
            for name in ("a0/animation.fbx", "a0/character.fbx", "preview.glb", "prop0.fbx"):
                (directory / name).write_bytes(b"fake export")

        def poll(self):
            return self.returncode

    monkeypatch.setattr(cli.subprocess, "Popen", SuccessfulBlender)
    job = {
        "job_id": "bake-scene",
        "source_path": "fake",
        "output_dir": str(tmp_path),
        "rig_path": str(rig),
        "blender_path": "fake-blender",
        "prop": {"mode": "from_hands"},
    }
    manifest = cli.pipeline(
        job, cli.Runtime(cli.Events("bake-scene", io.StringIO()), threading.Event(), FakeTracker)
    )
    scene = json.loads((tmp_path / "scene.json").read_text())
    assert scene["actors"][0]["exports"]["animation_fbx"] == "exports/animation.fbx"
    assert scene["props"][0]["fbx"] == "exports/prop0.fbx"
    assert scene["preview_glb"] == "exports/preview.glb"
    assert not (tmp_path / "exports/a0").exists()
    assert {a["kind"] for a in manifest["artifacts"]} >= {"scene", "preview_glb", "prop_fbx"}
    assert next(a for a in manifest["artifacts"] if a["kind"] == "prop_fbx")["actor_id"] == "a0"
    for artifact in manifest["artifacts"]:
        assert sha256(tmp_path / artifact["path"]) == artifact["sha256"]
