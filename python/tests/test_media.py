from fractions import Fraction
from itertools import pairwise
from pathlib import Path

import av
import numpy as np
import pytest

from sablewren.media import Trim, Video, sha256


def test_vfr_pts_trim_and_hash(tmp_path):
    path = tmp_path / "vfr.mkv"
    with av.open(str(path), "w") as output:
        stream = output.add_stream("ffv1", rate=25)
        stream.width, stream.height = 16, 16
        stream.pix_fmt = "yuv420p"
        stream.time_base = Fraction(1, 1000)
        stream.codec_context.time_base = Fraction(1, 1000)
        for pts in [0, 40, 100, 140, 230]:
            frame = av.VideoFrame.from_ndarray(
                np.zeros((16, 16, 3), dtype=np.uint8), format="rgb24"
            )
            frame.pts = pts
            frame.time_base = Fraction(1, 1000)
            for packet in stream.encode(frame):
                output.mux(packet)
        for packet in stream.encode():
            output.mux(packet)
    video = Video(path, Trim(0.05, 0.23))
    frames = list(video.frames())
    assert [frame.index for frame in frames] == [2, 3]
    assert [frame.pts for frame in frames] == [100, 140]
    np.testing.assert_allclose([frame.time_s for frame in frames], [0, 0.04])
    assert video.time_base == Fraction(1, 1000)
    assert len(sha256(path)) == 64
    assert not video.dropped


@pytest.mark.parametrize("start,end", [(-1, None), (1, 1), (2, 1), (float("nan"), 2)])
def test_invalid_trim(start, end):
    with pytest.raises(ValueError):
        Trim(start, end)


@pytest.mark.media
def test_private_video_timestamps():
    path = Path(__file__).resolve().parents[2] / "test_assets/video/test_01.mp4"
    if not path.exists():
        pytest.skip("Private media absent")
    video = Video(path, Trim(0, 5))
    frames = list(video.frames())
    assert 120 <= len(frames) <= 125
    assert all(b.time_s > a.time_s for a, b in pairwise(frames))
    assert (video.width, video.height) == (1280, 720)


def test_missing_duplicate_and_backward_pts_are_reported(monkeypatch, tmp_path):
    from types import SimpleNamespace

    stream = SimpleNamespace(
        time_base=Fraction(1, 1000), width=16, height=16, average_rate=25, duration=160
    )
    frames = [
        SimpleNamespace(
            pts=pts,
            time_base=Fraction(1, 1000),
            duration=40,
            to_ndarray=lambda **kwargs: np.zeros((16, 16, 3), dtype=np.uint8),
        )
        for pts in [None, 0, 40, 40, 20, 120]
    ]

    class Container:
        streams = SimpleNamespace(video=[stream])

        def __enter__(self):
            return self

        def __exit__(self, *args):
            pass

        def decode(self, **kwargs):
            return iter(frames)

    monkeypatch.setattr(av, "open", lambda *args: Container())
    video = Video(tmp_path / "unused")
    decoded = list(video.frames())
    assert [frame.pts for frame in decoded] == [0, 40, 120]
    assert [frame.index for frame in decoded] == [1, 2, 5]
    assert [item["reason"] for item in video.dropped] == [
        "missing_pts",
        "nonincreasing_pts",
        "nonincreasing_pts",
    ]
    np.testing.assert_allclose([frame.time_s for frame in decoded], [0, 0.04, 0.12])
