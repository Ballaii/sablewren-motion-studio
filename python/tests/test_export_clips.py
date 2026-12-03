"""Clip export uses the run's Blender and the existing cancellable protocol."""

import io
import json
import subprocess
import sys
import threading

import pytest

from sablewren.worker import cli


def clip_run(tmp_path):
    cli.write_json(tmp_path / "job.json", {"job_id": "clips-test", "blender_path": "fake-blender"})
    cli.write_json(tmp_path / "scene.json", {"actors": [{"actor_id": "a0"}]})
    path = tmp_path / "clips.json"
    cli.write_json(path, {"clips": [{"name": "run", "start_s": 0.2, "end_s": 0.8}]})
    return path


@pytest.mark.parametrize("mode,exit_code,terminal", [
    ("success", 0, "completed"), ("failure", 1, "error"),
    ("no-marker", 1, "error"), ("cancel", 2, "cancelled"),
])
def test_clip_export_fake_blender(tmp_path, monkeypatch, mode, exit_code, terminal):
    clips = clip_run(tmp_path)
    cancelled = threading.Event()
    output = io.StringIO()
    captured = []
    real_popen = subprocess.Popen
    script = (
        "import json,sys,time; "
        "print('Blender diagnostic',flush=True); "
        + ("time.sleep(30); " if mode == "cancel" else "")
        + ("print('SABLEWREN_CLIPS_OK '+json.dumps({'clips': ['run']})); "
           if mode == "success" else "")
        + ("sys.exit(17)" if mode == "failure" else "sys.exit(0)")
    )

    def launch(command, **kwargs):
        captured.extend(command)
        assert kwargs["stdin"] == subprocess.DEVNULL
        return real_popen([sys.executable, "-c", script], **kwargs)

    monkeypatch.setattr(cli.subprocess, "Popen", launch)
    timer = threading.Timer(0.2, cancelled.set)
    if mode == "cancel":
        timer.start()
    try:
        runtime = cli.Runtime(cli.Events("clips-test", output), cancelled)
        assert cli.export_clips(tmp_path, clips, runtime) == exit_code
    finally:
        timer.cancel()
    events = [json.loads(line) for line in output.getvalue().splitlines()]
    assert [event["seq"] for event in events] == list(range(len(events)))
    assert all(event["protocol"] == "worker/1" for event in events)
    assert all(event["job_id"] == "clips-test" for event in events)
    assert events[0]["type"] == "started"
    assert events[-1]["type"] == terminal
    assert captured == [
        "fake-blender", "--background", "--factory-startup", "--python-exit-code", "1",
        "--python", str(cli.REPOSITORY / "blender/sablewren_blender/cli.py"), "--",
        "--scene", str((tmp_path / "scene.json").resolve()),
        "--clips", str(clips.resolve()), "--out", str((tmp_path / "exports").resolve()),
    ]
    if mode == "failure":
        assert events[-1]["data"]["blender_exit_code"] == 17


@pytest.mark.parametrize("clips", [[], [{"name": "../bad", "start_s": 0, "end_s": 1}],
                                  [{"name": "run", "start_s": 1, "end_s": 0}],
                                  [{"name": "run", "start_s": True, "end_s": 1}],
                                  [{"name": "run", "start_s": 0, "end_s": float("nan")}],
                                  [{"name": "Run", "start_s": 0, "end_s": 1},
                                   {"name": "run", "start_s": 1, "end_s": 2}]])
def test_invalid_clips_are_rejected(clips):
    with pytest.raises(ValueError):
        cli.validate_clips({"clips": clips})
