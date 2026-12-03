"""Shared weak-perspective placement and worker scene documents."""

from pathlib import Path

import numpy as np

from sablewren.motion.solve import landmark_positions


def place_actors(raws: list[dict], motions: list[dict]) -> None:
    first = next(f for f in raws[0]["frames"] if f["detected"])
    image = np.asarray(first["image_xyz"])
    origin = image[[23, 24], :2].mean(axis=0)
    shoulder = image[[11, 12], :2].mean(axis=0)
    aspect = raws[0]["source"]["width"] / raws[0]["source"]["height"]
    points, _ = landmark_positions(first)
    scale = np.linalg.norm(points[3] - points[0]) / max(
        np.linalg.norm((shoulder - origin) * [aspect, 1]), 0.01
    )
    for raw, motion in zip(raws, motions, strict=True):
        last = np.zeros(3)
        roots = []
        for frame in raw["frames"]:
            if frame["detected"]:
                hip = np.asarray(frame["image_xyz"])[[23, 24], :2].mean(axis=0)
                delta = -(hip - origin) * [aspect, 1] * scale
                last = np.r_[delta, 0.0]
            roots.append(last.tolist())
        motion["samples"]["root_translation_m"] = roots
        motion["root_motion"]["estimator"] = (
            "shared stationary-camera hip XY / actor a0 torso scale"
        )
        motion["provenance"]["processing"].append(
            {
                "stage": "scene_placement",
                "params": {
                    "origin_image_xy": origin.tolist(),
                    "meters_per_image_height": float(scale),
                    "depth": "unobserved, fixed zero",
                },
            }
        )


def make_scene(job: dict, actor_count: int) -> dict:
    multi = job.get("max_people", 1) > 1
    rigs = job.get("actor_rigs", [])
    actors = []
    for index in range(actor_count):
        rig = rigs[index] if index < len(rigs) else job.get("rig_path")
        actors.append(
            {
                "actor_id": f"a{index}",
                "motion": f"a{index}/motion.json" if multi else "motion.json",
                "rig": str(Path(rig).resolve()) if rig else None,
            }
        )
    props = []
    if job.get("prop", {}).get("mode") == "from_hands":
        props.append({"prop_id": "prop0", "actor_id": job["prop"].get("actor_id", "a0")})
    return {"schema_version": "scene/1.0", "actors": actors, "props": props}


def record_exports(scene: dict, output: Path) -> None:
    multi = len(scene["actors"]) > 1
    for actor in scene["actors"]:
        directory = f"exports/{actor['actor_id']}" if multi else "exports"
        exports = {
            kind: f"{directory}/{kind.removesuffix('_fbx')}.fbx"
            for kind in ("animation_fbx", "character_fbx")
        }
        actor["exports"] = {
            key: value for key, value in exports.items() if (output / value).is_file()
        }
    for prop in scene["props"]:
        path = f"exports/{prop['prop_id']}.fbx"
        if (output / path).is_file():
            prop["fbx"] = path
    if (output / "exports/preview.glb").is_file():
        scene["preview_glb"] = "exports/preview.glb"
