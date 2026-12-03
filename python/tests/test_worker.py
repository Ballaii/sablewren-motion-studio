import io
import json
import os
import subprocess
import sys
import threading
from pathlib import Path

import pytest
from conftest import FakeTracker, FakeVideo

from sablewren.media import sha256
from sablewren.worker import cli


def execute(tmp_path, monkeypatch, tracker=FakeTracker):
    monkeypatch.setattr(cli, "Video", FakeVideo)
    monkeypatch.delenv("SABLEWREN_BLENDER", raising=False)
    job = {"job_id": "test", "source_path": "fake", "output_dir": str(tmp_path / "result")}
    output = io.StringIO()
    code = cli.run_job(
        job, cli.Runtime(cli.Events(job["job_id"], output), threading.Event(), tracker)
    )
    return code, [json.loads(line) for line in output.getvalue().splitlines()], job


def assert_protocol(events):
    assert [event["seq"] for event in events] == list(range(len(events)))
    assert all(event["protocol"] == "worker/1" for event in events)
    terminals = [
        event
        for event in events
        if event["type"] in ("completed", "cancelled")
        or (event["type"] == "error" and not event["data"]["recoverable"])
    ]
    assert terminals == [events[-1]]


def test_completed_manifest_and_hashes(tmp_path, monkeypatch):
    code, events, job = execute(tmp_path, monkeypatch)
    assert code == 0
    assert_protocol(events)
    assert events[0]["type"] == "started"
    assert events[-1]["type"] == "completed"
    assert any(e["data"].get("code") == "BLENDER_SKIPPED" for e in events)
    output = Path(job["output_dir"])
    manifest = json.loads((output / "manifest.json").read_text())
    for artifact in manifest["artifacts"]:
        assert sha256(output / artifact["path"]) == artifact["sha256"]
    assert not list(output.glob("*.tmp"))


def test_tracker_error(tmp_path, monkeypatch):
    class BrokenTracker(FakeTracker):
        def detect(self, frame):
            raise RuntimeError("tracker failure")

    code, events, job = execute(tmp_path, monkeypatch, BrokenTracker)
    assert code == 1
    assert_protocol(events)
    assert events[-1]["data"]["message"] == "tracker failure"
    assert not (Path(job["output_dir"]) / "manifest.json").exists()


def test_cancelled(tmp_path):
    output = io.StringIO()
    cancelled = threading.Event()
    cancelled.set()
    job = {"job_id": "cancel", "output_dir": str(tmp_path)}
    assert cli.run_job(job, cli.Runtime(cli.Events("cancel", output), cancelled, FakeTracker)) == 2
    events = [json.loads(line) for line in output.getvalue().splitlines()]
    assert_protocol(events)
    assert events[-1]["type"] == "cancelled"
    assert not (tmp_path / "manifest.json").exists()


@pytest.mark.parametrize("text", ["", '{"type":"cancel"}\n', 'invalid\n{"type":"cancel"}\n'])
def test_stdin_cancel_and_eof(text):
    cancelled = threading.Event()
    cli.listen_for_cancel(io.StringIO(text), cancelled)
    assert cancelled.is_set()


def test_bad_job_exit_code(tmp_path):
    job = tmp_path / "bad.json"
    job.write_text("{}")
    process = subprocess.run(
        [sys.executable, "-m", "sablewren.worker.cli", "run", "--job", str(job)],
        check=False,
        capture_output=True,
        text=True,
    )
    assert process.returncode == 3
    events = [json.loads(line) for line in process.stdout.splitlines()]
    assert_protocol(events)
    assert events[-1]["data"]["code"] == "BAD_JOB"


def test_job_contract_example():
    import jsonschema

    contracts = cli.REPOSITORY / "contracts"
    schema = json.loads((contracts / "job.schema.json").read_text())
    example = json.loads((contracts / "examples/job_example.json").read_text())
    jsonschema.Draft202012Validator.check_schema(schema)
    jsonschema.Draft202012Validator(schema).validate(example)


@pytest.mark.parametrize("version", [None, "job/1.0"])
def test_load_versioned_and_legacy_job(tmp_path, version):
    source = tmp_path / "source.mp4"
    source.touch()
    job = {"job_id": "test", "source_path": str(source), "output_dir": "unused"}
    if version is not None:
        job["schema_version"] = version
    path = tmp_path / "job.json"
    path.write_text(json.dumps(job))
    assert cli.load_job(path)["schema_version"] == "job/1.0"


@pytest.mark.parametrize(
    "override",
    [
        {"schema_version": "job/2.0"},
        {"typo_path": "unused"},
        {"trim_start_s": True},
        {"trim_start_s": float("nan")},
        {"trim_start_s": 2, "trim_end_s": 1},
        {"rig_path": "  "},
    ],
)
def test_load_job_rejects_contract_errors(tmp_path, override):
    source = tmp_path / "source.mp4"
    source.touch()
    job = {"job_id": "test", "source_path": str(source), "output_dir": "unused", **override}
    path = tmp_path / "job.json"
    path.write_text(json.dumps(job))
    with pytest.raises(ValueError):
        cli.load_job(path)


def test_blender_command_exit_code_and_no_manifest(tmp_path, monkeypatch):
    monkeypatch.setattr(cli, "Video", FakeVideo)
    rig = tmp_path / "rig.fbx"
    rig.write_bytes(b"synthetic")
    captured = []

    class FailedProcess:
        returncode = 17

        def __init__(self, command, **kwargs):
            captured.extend(command)
            assert kwargs["stdout"] is sys.stderr
            assert kwargs["stderr"] is sys.stderr
            assert kwargs["stdin"] == subprocess.DEVNULL
            expected_flags = subprocess.CREATE_NEW_PROCESS_GROUP if os.name == "nt" else 0
            assert kwargs["creationflags"] == expected_flags

        def poll(self):
            return self.returncode

    monkeypatch.setattr(cli.subprocess, "Popen", FailedProcess)
    job = {
        "job_id": "bake",
        "source_path": "fake",
        "output_dir": str(tmp_path / "result"),
        "blender_path": "blender-test",
        "rig_path": str(rig),
    }
    output = io.StringIO()
    runtime = cli.Runtime(cli.Events("bake", output), threading.Event(), FakeTracker)
    assert cli.run_job(job, runtime) == 1
    events = [json.loads(line) for line in output.getvalue().splitlines()]
    assert_protocol(events)
    assert events[-1]["data"]["blender_exit_code"] == 17
    assert captured[:6] == [
        "blender-test",
        "--background",
        "--factory-startup",
        "--python-exit-code",
        "1",
        "--python",
    ]
    assert captured[7:9] == ["--", "--scene"]
    assert not (Path(job["output_dir"]) / "manifest.json").exists()


def test_cancel_between_tracker_frames(tmp_path, monkeypatch):
    monkeypatch.setattr(cli, "Video", FakeVideo)
    cancelled = threading.Event()
    trackers = []

    class CancelTracker(FakeTracker):
        def __init__(self, path):
            super().__init__(path)
            trackers.append(self)

        def detect(self, frame):
            cancelled.set()
            return super().detect(frame)

    output = io.StringIO()
    job = {"job_id": "cancel", "source_path": "fake", "output_dir": str(tmp_path / "result")}
    runtime = cli.Runtime(cli.Events("cancel", output), cancelled, CancelTracker)
    assert cli.run_job(job, runtime) == 2
    events = [json.loads(line) for line in output.getvalue().splitlines()]
    assert_protocol(events)
    assert events[-1]["type"] == "cancelled"
    assert trackers[0].closed
    assert not (Path(job["output_dir"]) / "manifest.json").exists()


def test_blender_stdin_eof_with_caller_pipe_held_open(tmp_path, monkeypatch):
    rig = tmp_path / "rig.fbx"
    rig.write_bytes(b"synthetic")
    job = {"output_dir": str(tmp_path), "rig_path": str(rig), "blender_path": "fake"}
    cli.write_json(tmp_path / "scene.json", {"actors": [{"rig": str(rig)}]})
    real_popen = subprocess.Popen
    read_fd, write_fd = os.pipe()
    cancelled = threading.Event()
    timer = threading.Timer(5, cancelled.set)
    script = (
        "import pathlib, sys; "
        "data = sys.stdin.read(); "
        "pathlib.Path(sys.argv[1]).write_text(repr(data))"
    )

    def launch_reader(command, **kwargs):
        # Model the worker's inherited pipe if bake forgets to isolate stdin.
        kwargs.setdefault("stdin", read_fd)
        return real_popen(
            [sys.executable, "-c", script, str(tmp_path / "exports" / "stdin.txt")], **kwargs
        )

    monkeypatch.setattr(cli.subprocess, "Popen", launch_reader)
    timer.start()
    try:
        artifacts = cli.bake(job, cli.Events("stdin", io.StringIO()), cancelled)
        assert not cancelled.is_set()
        assert (tmp_path / "exports" / "stdin.txt").read_text() == "''"
        assert [artifact["path"] for artifact in artifacts] == ["exports/stdin.txt"]
    finally:
        timer.cancel()
        os.close(read_fd)
        os.close(write_fd)
