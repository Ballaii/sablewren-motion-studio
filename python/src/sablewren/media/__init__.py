"""PTS-preserving decoding with PyAV; trimming uses a half-open source interval."""

import hashlib
from collections.abc import Iterator
from dataclasses import dataclass
from pathlib import Path

import av
import numpy as np


def sha256(path: str | Path) -> str:
    with Path(path).open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


@dataclass(frozen=True)
class Trim:
    start_s: float = 0.0
    end_s: float | None = None

    def __post_init__(self):
        if not np.isfinite(self.start_s) or self.start_s < 0:
            raise ValueError("trim_start_s must be finite and nonnegative")
        if self.end_s is not None and (not np.isfinite(self.end_s) or self.end_s <= self.start_s):
            raise ValueError("trim_end_s must be finite and greater than start")


@dataclass(frozen=True)
class Frame:
    index: int
    pts: int
    time_s: float
    rgb: np.ndarray


class Video:
    def __init__(self, path: str | Path, trim: Trim = Trim()):
        self.path = Path(path)
        self.trim = trim
        self.dropped: list[dict] = []
        self.last_duration_s = 0.0
        with av.open(str(self.path)) as container:
            stream = container.streams.video[0]
            self.time_base = stream.time_base
            self.width, self.height = stream.width, stream.height
            self.fps = float(stream.average_rate) if stream.average_rate else None
            self.duration = float(stream.duration * stream.time_base) if stream.duration else None

    def source(self) -> dict:
        return {
            "path": str(self.path.resolve()),
            "sha256": sha256(self.path),
            "width": self.width,
            "height": self.height,
            "time_base": f"{self.time_base.numerator}/{self.time_base.denominator}",
            "nominal_fps": self.fps,
        }

    def frames(self) -> Iterator[Frame]:
        self.dropped.clear()
        first = None
        previous = -float("inf")
        with av.open(str(self.path)) as container:
            for index, frame in enumerate(container.decode(video=0)):
                if frame.pts is None:
                    self.dropped.append({"frame_index": index, "reason": "missing_pts"})
                    continue
                if frame.time_base != self.time_base:
                    raise ValueError("Decoded time base changed")
                source_time = float(frame.pts * frame.time_base)
                if source_time < self.trim.start_s:
                    continue
                if self.trim.end_s is not None and source_time >= self.trim.end_s:
                    break
                if source_time <= previous:
                    self.dropped.append({"frame_index": index, "reason": "nonincreasing_pts"})
                    continue
                previous = source_time
                if first is None:
                    first = source_time
                self.last_duration_s = (
                    float(frame.duration * frame.time_base)
                    if frame.duration
                    else (1 / self.fps if self.fps else 0)
                )
                yield Frame(index, frame.pts, source_time - first, frame.to_ndarray(format="rgb24"))
