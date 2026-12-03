"""Run the private proof with stdin held open, preserving protocol/log files locally."""

import argparse
import json
import subprocess
import sys
import time
from datetime import datetime
from pathlib import Path


def main() -> int:
    root = Path(__file__).resolve().parents[2]
    parser = argparse.ArgumentParser()
    parser.add_argument("--source", type=Path, default=root / "test_assets/video/test_01.mp4")
    parser.add_argument("--start", type=float, default=0)
    parser.add_argument("--end", type=float, default=5)
    parser.add_argument(
        "--out",
        type=Path,
        default=root / "python/outputs" / datetime.now().strftime("proof-%Y%m%d-%H%M%S"),
    )
    arguments = parser.parse_args()
    output = arguments.out.resolve()
    output.mkdir(parents=True, exist_ok=True)
    job = {
        "job_id": output.name,
        "source_path": str(arguments.source.resolve()),
        "output_dir": str(output / "artifacts"),
        "trim_start_s": arguments.start,
        "trim_end_s": arguments.end,
    }
    path = output / "job.json"
    path.write_text(json.dumps(job), encoding="utf-8")
    start = time.perf_counter()
    with (
        (output / "events.ndjson").open("w", encoding="utf-8") as events,
        (output / "stderr.log").open("w", encoding="utf-8") as logs,
    ):
        process = subprocess.Popen(
            [sys.executable, "-m", "sablewren.worker.cli", "run", "--job", str(path)],
            stdin=subprocess.PIPE,
            stdout=events,
            stderr=logs,
        )
        try:
            code = process.wait()
        except KeyboardInterrupt:
            process.stdin.write(b'{"type":"cancel"}\n')
            process.stdin.flush()
            try:
                code = process.wait(timeout=10)
            except subprocess.TimeoutExpired:
                process.kill()
                code = process.wait()
        finally:
            process.stdin.close()
    summary = {
        "exit_code": code,
        "elapsed_s": time.perf_counter() - start,
        "output_dir": str(output),
    }
    if code == 0:
        summary.update(json.loads((output / "artifacts/manifest.json").read_text())["stats"])
    print(json.dumps(summary, indent=2))
    return code


if __name__ == "__main__":
    raise SystemExit(main())
