"""Download the official versioned full Pose Landmarker bundle and record its hash."""

import json
from pathlib import Path
from urllib.request import urlopen

from sablewren.media import sha256

URL = (
    "https://storage.googleapis.com/mediapipe-models/pose_landmarker/"
    "pose_landmarker_full/float16/1/pose_landmarker_full.task"
)


def main() -> None:
    directory = Path(__file__).resolve().parents[1] / "models"
    directory.mkdir(exist_ok=True)
    target = directory / "pose_landmarker_full.task"
    temporary = target.with_suffix(".download")
    with urlopen(URL, timeout=120) as response, temporary.open("wb") as stream:
        while chunk := response.read(1024 * 1024):
            stream.write(chunk)
    temporary.replace(target)
    metadata = {"url": URL, "sha256": sha256(target)}
    target.with_suffix(".json").write_text(json.dumps(metadata, indent=2), encoding="utf-8")
    print(json.dumps(metadata))


if __name__ == "__main__":
    main()
