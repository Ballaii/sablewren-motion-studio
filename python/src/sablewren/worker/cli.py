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
from sablewren.motion.solve import solve_clip
from sablewren.processing import filter_motion
from sablewren.tracking import LANDMARK_NAMES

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
    rig = job.get("rig_path")
    if not rig or not Path(rig).is_file():
        raise ValueError("Configured Blender requires an existing rig_path")
    output = Path(job["output_dir"])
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
        "--motion",
        str((output / "motion.json").resolve()),
        "--rig",
        str(Path(rig).resolve()),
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
    events.progress("bake", 1)
    events.progress("export", 1)
    files = sorted(path for path in export_dir.rglob("*") if path.is_file())
    if not files:
        raise ValueError("Blender returned success without export artifacts")
    return [
        {"kind": "export", "path": path.relative_to(output).as_posix(), "sha256": sha256(path)}
        for path in files
    ]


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
    tracker = tracker_factory(job.get("model_path", DEFAULT_MODEL))
    frames = []
    started = time.perf_counter()
    events.progress("track", 0)
    try:
        for frame in video.frames():
            checkpoint(cancelled)
            frames.append(tracker.detect(frame))
            if len(frames) % 25 == 0:
                end = trim.end_s or video.duration or (frame.time_s + trim.start_s + 1)
                fraction = min(0.99, frame.time_s / max(end - trim.start_s, 0.001))
                events.progress("track", fraction)
    finally:
        tracker.close()
    tracking_seconds = time.perf_counter() - started
    checkpoint(cancelled)
    raw = {
        "schema_version": "raw_landmarks/1.0",
        "source": source,
        "tracker": tracker.metadata,
        "landmark_names": LANDMARK_NAMES,
        "frames": frames,
        "dropped_frames": video.dropped,
    }
    validate(raw, "raw_landmarks")
    events.progress("track", 1)
    events.progress("solve", 0)
    duration = frames[-1]["time_s"] + getattr(video, "last_duration_s", 0) if frames else 0
    timing = {
        "source_time_base": source["time_base"],
        "nominal_fps": video.fps,
        "trim_start_s": trim.start_s,
        "trim_end_s": trim.end_s if trim.end_s is not None else (video.duration or duration),
        "duration_s": duration,
    }
    motion = solve_clip(raw, timing, lambda: checkpoint(cancelled))
    checkpoint(cancelled)
    events.progress("solve", 1)
    events.progress("filter", 0)
    filter_motion(motion, checkpoint=lambda: checkpoint(cancelled))
    checkpoint(cancelled)
    events.progress("filter", 1)
    events.progress("write", 0)
    validate(motion, "motion")
    artifacts = []
    for kind, document in (("raw_landmarks", raw), ("motion", motion)):
        path = output / f"{kind}.json"
        write_json(path, document)
        artifacts.append(
            {
                "kind": kind,
                "path": path.name,
                "schema": document["schema_version"],
                "sha256": sha256(path),
            }
        )
    events.progress("write", 1)
    for warning in motion.get("warnings", []):
        events.emit("warning", {"code": warning["code"], "message": warning["message"]})
    checkpoint(cancelled)
    artifacts.extend(bake(job, events, cancelled))
    checkpoint(cancelled)
    stats = {
        "frames": len(frames),
        "detected_frames": sum(f["detected"] for f in frames),
        "tracking_decode_seconds": tracking_seconds,
        "duration_s": duration,
        "dropped_frames": len(video.dropped),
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


def main() -> int:
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
        sys.stdin.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser()
    sub = parser.add_subparsers(dest="command", required=True)
    run = sub.add_parser("run")
    run.add_argument("--job", type=Path, required=True)
    arguments = parser.parse_args()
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
