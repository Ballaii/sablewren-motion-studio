"""UTF-8 NDJSON worker; stdout belongs exclusively to protocol events."""

import argparse
import json
import os
import subprocess
import sys
import threading
import time
from dataclasses import dataclass
from pathlib import Path
from typing import TextIO

import jsonschema

from sablewren import __version__
from sablewren.media import Trim, Video, sha256
from sablewren.motion import validate, write_json
from sablewren.motion.props import prop_from_hands
from sablewren.motion.scene import make_scene, place_actors, record_exports
from sablewren.motion.solve import solve_clip
from sablewren.processing import filter_motion
from sablewren.tracking import LANDMARK_NAMES
from sablewren.tracking.identity import assign_actors

REPOSITORY = Path(__file__).resolve().parents[4]
DEFAULT_MODEL = REPOSITORY / "python/models/pose_landmarker_full.task"


class Cancelled(Exception):
    pass


class BlenderError(Exception):
    def __init__(self, returncode: int):
        super().__init__(f"Blender exited with code {returncode}")
        self.returncode = returncode


class Events:
    def __init__(self, job_id: str, stream: TextIO):
        self.job_id = job_id
        self.stream = stream
        self.sequence = 0
        self.stage = "decode"

    def emit(self, event_type: str, data: dict) -> None:
        event = {
            "protocol": "worker/1",
            "job_id": self.job_id,
            "seq": self.sequence,
            "type": event_type,
            "stage": self.stage,
            "data": data,
        }
        self.stream.write(json.dumps(event, allow_nan=False) + "\n")
        self.stream.flush()
        self.sequence += 1

    def progress(self, stage: str, fraction: float) -> None:
        self.stage = stage
        self.emit("progress", {"fraction": fraction, "message": stage})


def listen_for_cancel(stream: TextIO, cancelled: threading.Event) -> None:
    try:
        for line in stream:
            try:
                if json.loads(line).get("type") == "cancel":
                    cancelled.set()
                    return
            except (ValueError, AttributeError):
                continue
    finally:
        cancelled.set()


def checkpoint(cancelled: threading.Event) -> None:
    if cancelled.is_set():
        raise Cancelled()


def load_job(path: Path) -> dict:
    job = json.loads(path.read_text(encoding="utf-8-sig"))
    if not isinstance(job, dict):
        raise TypeError("Job must be an object")
    job.setdefault("schema_version", "job/1.0")
    schema = json.loads((REPOSITORY / "contracts/job.schema.json").read_text(encoding="utf-8"))
    try:
        json.dumps(job, allow_nan=False)
        jsonschema.Draft202012Validator(schema).validate(job)
    except jsonschema.ValidationError as error:
        raise ValueError(error.message) from error
    if not Path(job["source_path"]).is_file():
        raise ValueError("source_path does not exist")
    Trim(job.get("trim_start_s", 0), job.get("trim_end_s"))
    if job.get("prop", {}).get("actor_id", "a0") == "a1" and job.get("max_people", 1) < 2:
        raise ValueError("prop.actor_id a1 requires max_people=2")
    return job


def bake(job: dict, events: Events, cancelled: threading.Event) -> list[dict]:
    executable = job.get("blender_path") or os.environ.get("SABLEWREN_BLENDER")
    if not executable:
        events.stage = "bake"
        events.emit(
            "warning",
            {"code": "BLENDER_SKIPPED", "message": "No Blender configured; bake/export skipped."},
        )
        return []
    output = Path(job["output_dir"])
    scene = json.loads((output / "scene.json").read_text(encoding="utf-8"))
    if any(not actor.get("rig") or not Path(actor["rig"]).is_file() for actor in scene["actors"]):
        raise ValueError("Configured Blender requires an existing rig for every actor")
    export_dir = output / "exports"
    export_dir.mkdir(exist_ok=True)
    command = [
        executable,
        "--background",
        "--factory-startup",
        "--python-exit-code",
        "1",
        "--python",
        str(REPOSITORY / "blender/sablewren_blender/cli.py"),
        "--",
        "--scene",
        str((output / "scene.json").resolve()),
        "--out",
        str(export_dir.resolve()),
    ]
    events.progress("bake", 0)
    # Only the worker may read protocol stdin. Isolate Blender from console Ctrl+C too.
    creationflags = subprocess.CREATE_NEW_PROCESS_GROUP if os.name == "nt" else 0
    process = subprocess.Popen(
        command,
        stdin=subprocess.DEVNULL,
        stdout=sys.stderr,
        stderr=sys.stderr,
        creationflags=creationflags,
    )
    wait_for_blender(process, cancelled)
    events.progress("bake", 1)
    events.progress("export", 1)
    if job.get("max_people", 1) == 1:
        actor_dir = export_dir / "a0"
        if actor_dir.is_dir():
            for path in actor_dir.iterdir():
                if path.is_file():
                    path.replace(export_dir / path.name)
            if not any(actor_dir.iterdir()):
                actor_dir.rmdir()
    files = sorted(path for path in export_dir.rglob("*") if path.is_file())
    if not files:
        raise ValueError("Blender returned success without export artifacts")
    artifacts = []
    for path in files:
        relative = path.relative_to(output).as_posix()
        kind = (
            "preview_glb"
            if path.name == "preview.glb"
            else (
                "prop_fbx" if path.stem.startswith("prop") and path.suffix == ".fbx" else "export"
            )
        )
        artifact = {"kind": kind, "path": relative, "sha256": sha256(path)}
        if path.parent.name in ("a0", "a1"):
            artifact["actor_id"] = path.parent.name
        elif kind == "prop_fbx":
            artifact["actor_id"] = job.get("prop", {}).get("actor_id", "a0")
        elif kind == "export" and job.get("max_people", 1) == 1:
            artifact["actor_id"] = "a0"
        artifacts.append(artifact)
    return artifacts


def wait_for_blender(process: subprocess.Popen, cancelled: threading.Event) -> None:
    try:
        while process.poll() is None:
            checkpoint(cancelled)
            cancelled.wait(0.05)
        checkpoint(cancelled)
        if process.returncode:
            raise BlenderError(process.returncode)
    finally:
        if process.poll() is None:
            process.terminate()
            try:
                process.wait(timeout=2)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()


@dataclass
class Runtime:
    events: Events
    cancelled: threading.Event
    tracker_factory: object = None


def pipeline(job: dict, runtime: Runtime) -> dict:
    events, cancelled = runtime.events, runtime.cancelled
    tracker_factory = runtime.tracker_factory
    checkpoint(cancelled)
    output = Path(job["output_dir"])
    output.mkdir(parents=True, exist_ok=True)
    if (output / "manifest.json").exists():
        raise ValueError("Output already has a manifest; choose a fresh output_dir")
    trim = Trim(job.get("trim_start_s", 0), job.get("trim_end_s"))
    events.progress("decode", 0)
    video = Video(job["source_path"], trim)
    source = video.source()
    events.progress("decode", 1)
    count = job.get("max_people", 1)
    tracker = (
        tracker_factory(job.get("model_path", DEFAULT_MODEL), max_people=count)
        if count > 1
        else tracker_factory(job.get("model_path", DEFAULT_MODEL))
    )
    frames = []
    started = time.perf_counter()
    events.progress("track", 0)
    try:
        for frame in video.frames():
            checkpoint(cancelled)
            if count > 1:
                frames.append(tracker.detect_many(frame))
            else:
                frames.append(tracker.detect(frame))
            if len(frames) % 25 == 0:
                end = trim.end_s or video.duration or (frame.time_s + trim.start_s + 1)
                fraction = min(0.99, frame.time_s / max(end - trim.start_s, 0.001))
                events.progress("track", fraction)
    finally:
        tracker.close()
    tracking_seconds = time.perf_counter() - started
    checkpoint(cancelled)
    if not frames:
        raise ValueError("Trim contains no timestamped frames")
    identity_stats = {"left_right_disagreement_frames": 0, "ordering_change_frames": 0}
    if count > 1:
        actor_frames, identity_stats = assign_actors(frames, count, lambda: checkpoint(cancelled))
    else:
        actor_frames = [frames]
    events.progress("track", 1)
    events.progress("solve", 0)
    duration = frames[-1]["time_s"] + getattr(video, "last_duration_s", 0)
    timing = {
        "source_time_base": source["time_base"],
        "nominal_fps": video.fps,
        "trim_start_s": trim.start_s,
        "trim_end_s": trim.end_s if trim.end_s is not None else (video.duration or duration),
        "duration_s": duration,
    }
    raws, motions = [], []
    for index, person_frames in enumerate(actor_frames):
        checkpoint(cancelled)
        raw = {
            "schema_version": "raw_landmarks/1.0",
            "source": source,
            "tracker": tracker.metadata,
            "landmark_names": LANDMARK_NAMES,
            "frames": person_frames,
            "dropped_frames": video.dropped,
        }
        validate(raw, "raw_landmarks")
        motion = solve_clip(raw, timing, lambda: checkpoint(cancelled))
        motion["schema_version"] = "motion/1.1"
        motion["actor"] = {"actor_id": f"a{index}", "track_id": index}
        motion["clip_id"] += f"-a{index}"
        raws.append(raw)
        motions.append(motion)
    if count > 1:
        place_actors(raws, motions)
    events.progress("solve", 1)
    events.progress("filter", 0)
    for motion in motions:
        filter_motion(motion, checkpoint=lambda: checkpoint(cancelled))
    prop = job.get("prop", {})
    if prop.get("mode") == "from_hands":
        actor_index = int(prop.get("actor_id", "a0")[1:])
        if actor_index >= len(motions):
            raise ValueError("Prop actor does not exist")
        motions[actor_index]["props"] = [
            prop_from_hands(motions[actor_index], prop, lambda: checkpoint(cancelled))
        ]
    checkpoint(cancelled)
    events.progress("filter", 1)
    events.progress("write", 0)
    artifacts = []
    for index, (raw, motion) in enumerate(zip(raws, motions, strict=True)):
        validate(motion, "motion")
        directory = output / f"a{index}" if count > 1 else output
        directory.mkdir(exist_ok=True)
        for kind, document in (("raw_landmarks", raw), ("motion", motion)):
            path = directory / f"{kind}.json"
            write_json(path, document)
            artifacts.append(
                {
                    "kind": kind,
                    "path": path.relative_to(output).as_posix(),
                    "schema": document["schema_version"],
                    "sha256": sha256(path),
                    "actor_id": f"a{index}",
                }
            )
        for warning in motion.get("warnings", []):
            events.emit("warning", {"code": warning["code"], "message": warning["message"]})
    scene = make_scene(job, count)
    validate(scene, "scene")
    write_json(output / "scene.json", scene)
    events.progress("write", 1)
    checkpoint(cancelled)
    artifacts.extend(bake(job, events, cancelled))
    checkpoint(cancelled)
    record_exports(scene, output)
    validate(scene, "scene")
    write_json(output / "scene.json", scene)
    artifacts.append(
        {
            "kind": "scene",
            "path": "scene.json",
            "schema": "scene/1.0",
            "sha256": sha256(output / "scene.json"),
        }
    )
    stats = {
        "frames": len(frames),
        "detected_frames": sum(f["detected"] for f in actor_frames[0]),
        "tracking_decode_seconds": tracking_seconds,
        "duration_s": duration,
        "dropped_frames": len(video.dropped),
        **identity_stats,
        "actors": {
            f"a{i}": {
                "detected_frames": sum(f["detected"] for f in af),
                "detection_rate": sum(f["detected"] for f in af) / len(frames),
            }
            for i, af in enumerate(actor_frames)
        },
        "prop_confidence_mean": {
            m["actor"]["actor_id"]: sum(p["samples"]["confidence"]) / len(frames)
            for m in motions
            for p in m.get("props", [])
        },
    }
    manifest = {
        "protocol": "worker/1",
        "job_id": job["job_id"],
        "artifacts": artifacts,
        "root_motion": "approximate",
        "stats": stats,
    }
    write_json(output / "manifest.json", manifest)
    return manifest


def run_job(job: dict, runtime: Runtime) -> int:
    events = runtime.events
    if runtime.tracker_factory is None:
        from sablewren.tracking.mediapipe import MediaPipeTracker

        runtime.tracker_factory = MediaPipeTracker
    events.emit("started", {"worker_version": __version__})
    try:
        pipeline(job, runtime)
        events.emit(
            "completed",
            {"manifest_path": str((Path(job["output_dir"]) / "manifest.json").resolve())},
        )
        return 0
    except Cancelled:
        events.emit("cancelled", {})
        return 2
    except Exception as error:  # noqa: BLE001 - protocol boundary must emit a terminal event
        data = {"code": "PIPELINE_ERROR", "message": str(error), "recoverable": False}
        if isinstance(error, BlenderError):
            data["blender_exit_code"] = error.returncode
        events.emit("error", data)
        return 1


def export_clips(run: Path, clips_path: Path, runtime: Runtime) -> int:
    events, cancelled = runtime.events, runtime.cancelled
    events.emit("started", {"worker_version": __version__})
    try:
        checkpoint(cancelled)
        job = json.loads((run / "job.json").read_text(encoding="utf-8-sig"))
        clips = json.loads(clips_path.read_text(encoding="utf-8-sig"))
        validate_clips(clips)
        if not (run / "scene.json").is_file():
            raise ValueError("Run has no scene.json")
        executable = job.get("blender_path") or os.environ.get("SABLEWREN_BLENDER")
        if not executable:
            raise ValueError("Configure Blender before exporting clips")
        command = [
            executable, "--background", "--factory-startup", "--python-exit-code", "1",
            "--python", str(REPOSITORY / "blender/sablewren_blender/cli.py"), "--",
            "--scene", str((run / "scene.json").resolve()),
            "--clips", str(clips_path.resolve()), "--out", str((run / "exports").resolve()),
        ]
        events.progress("export", 0)
        result = run_clip_blender(command, cancelled)
        events.progress("export", 1)
        report_path = run / "exports/clips/clips_report.json"
        events.emit("completed", {"manifest_path": str(report_path.resolve()), "clips": result})
        return 0
    except Cancelled:
        events.emit("cancelled", {})
        return 2
    except Exception as error:  # noqa: BLE001 - protocol boundary
        data = {"code": "CLIP_EXPORT_ERROR", "message": str(error), "recoverable": False}
        if isinstance(error, BlenderError):
            data["blender_exit_code"] = error.returncode
        events.emit("error", data)
        return 1


def validate_clips(document: dict) -> None:
    import math
    import re

    clips = document.get("clips")
    if not isinstance(clips, list) or not clips:
        raise ValueError("At least one clip is required")
    names = set()
    for clip in clips:
        name = clip.get("name", "")
        start, end = clip.get("start_s"), clip.get("end_s")
        if not isinstance(name, str) or not re.fullmatch(r"[A-Za-z0-9_-]+", name):
            raise ValueError("Clip names must use A-Z, a-z, 0-9, underscore or hyphen")
        if name.casefold() in names:
            raise ValueError("Clip names must be unique")
        names.add(name.casefold())
        if any(isinstance(v, bool) or not isinstance(v, (int, float)) or not math.isfinite(v)
               for v in (start, end)) or start < 0 or end <= start:
            raise ValueError("Invalid clip range")


def run_clip_blender(command: list[str], cancelled: threading.Event) -> dict:
    process = subprocess.Popen(
        command, stdin=subprocess.DEVNULL, stdout=subprocess.PIPE, stderr=sys.stderr,
        text=True, encoding="utf-8", errors="replace",
        creationflags=subprocess.CREATE_NEW_PROCESS_GROUP if os.name == "nt" else 0,
    )
    success_lines = []

    def read_output():
        for line in process.stdout:
            if line.startswith("SABLEWREN_CLIPS_OK "):
                success_lines.append(line.removeprefix("SABLEWREN_CLIPS_OK "))
            else:
                sys.stderr.write(line)

    reader = threading.Thread(target=read_output, daemon=True)
    reader.start()
    try:
        wait_for_blender(process, cancelled)
    finally:
        reader.join()
        process.stdout.close()
    if len(success_lines) != 1:
        raise ValueError("Blender did not report SABLEWREN_CLIPS_OK")
    result = json.loads(success_lines[0])
    if not isinstance(result, dict):
        raise ValueError("Invalid Blender clips success report")
    return result


def main() -> int:
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
        sys.stdin.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser()
    sub = parser.add_subparsers(dest="command", required=True)
    run = sub.add_parser("run")
    run.add_argument("--job", type=Path, required=True)
    export = sub.add_parser("export-clips")
    export.add_argument("--run", type=Path, required=True)
    export.add_argument("--clips", type=Path, required=True)
    arguments = parser.parse_args()
    if arguments.command == "export-clips":
        cancelled = threading.Event()
        threading.Thread(target=listen_for_cancel, args=(sys.stdin, cancelled), daemon=True).start()
        job_id = "unknown"
        try:
            job_path = arguments.run / "job.json"
            job_id = json.loads(job_path.read_text(encoding="utf-8-sig"))["job_id"]
        except (OSError, ValueError, KeyError, TypeError):
            pass
        return export_clips(arguments.run, arguments.clips,
                            Runtime(Events(job_id, sys.stdout), cancelled))
    try:
        job = load_job(arguments.job)
    except (OSError, ValueError, TypeError) as error:
        Events("unknown", sys.stdout).emit(
            "error", {"code": "BAD_JOB", "message": str(error), "recoverable": False}
        )
        return 3
    cancelled = threading.Event()
    threading.Thread(target=listen_for_cancel, args=(sys.stdin, cancelled), daemon=True).start()
    return run_job(job, Runtime(Events(job["job_id"], sys.stdout), cancelled))


if __name__ == "__main__":
    raise SystemExit(main())
