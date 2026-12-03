"""Render skeleton-only GIFs of motion.json clips for the README.

No video frames, no characters: just the solved canonical skeleton(s), held props, the
floor and the approximate root path, so the GIFs never contain private media.

  uv run --with pillow --with numpy python scripts/render_skeleton_gif.py \
      run/a0/motion.json [run/a1/motion.json] --out docs/media/two_actors.gif \
      --start 2 --end 8 --title "Two actors"

Axes follow docs/conventions.md: meters, +Y up, +Z forward, +X subject-left.
"""

import argparse
import json
import math
import pathlib

import numpy as np
from PIL import Image, ImageDraw, ImageFont

BG = (22, 24, 28)
GRID = (44, 48, 56)
GRID_MAJOR = (60, 65, 75)
PATH = (224, 164, 74)
TEXT = (150, 156, 168)
PROP = (216, 111, 208)
STATUS = {
    "observed": (230, 231, 234),
    "inferred": (224, 164, 74),
    "held": (224, 123, 57),
    "missing": (229, 83, 75),
}
ACTOR_COLORS = [((154, 163, 178), (111, 179, 232)), ((194, 168, 134), (127, 209, 168))]
SUPERSAMPLE = 2


def quat_rotate(q, v):
    """Rotate vectors v[..., 3] by unit quaternions q[..., 4] (x, y, z, w)."""
    u, w = q[..., :3], q[..., 3:4]
    t = 2.0 * np.cross(u, v)
    return v + w * t + np.cross(u, t)


def quat_mul(a, b):
    ax, ay, az, aw = np.moveaxis(a, -1, 0)
    bx, by, bz, bw = np.moveaxis(b, -1, 0)
    return np.stack(
        [
            aw * bx + ax * bw + ay * bz - az * by,
            aw * by - ax * bz + ay * bw + az * bx,
            aw * bz + ax * by - ay * bx + az * bw,
            aw * bw - ax * bx - ay * by - az * bz,
        ],
        axis=-1,
    )


class Clip:
    def __init__(self, path):
        data = json.loads(pathlib.Path(path).read_text(encoding="utf-8"))
        joints = data["skeleton"]["joints"]
        s = data["samples"]
        self.ids = [j["id"] for j in joints]
        self.parents = [j["parent_index"] for j in joints]
        self.times = np.asarray(s["time_s"], dtype=float)
        rest_t = np.asarray([j["rest_translation_m"] for j in joints], dtype=float)
        rest_r = np.asarray([j["rest_rotation_xyzw"] for j in joints], dtype=float)
        rots = np.asarray(s["rotations_xyzw"], dtype=float)
        root = np.asarray(s["root_translation_m"], dtype=float)
        self.status = s["status"]
        # FK for every frame at once (docs/conventions.md).
        n, j = rots.shape[:2]
        pos = np.zeros((n, j, 3))
        glob = np.zeros((n, j, 4))
        for i, p in enumerate(self.parents):
            local = quat_mul(np.broadcast_to(rest_r[i], (n, 4)), rots[:, i])
            if p < 0:
                pos[:, i] = rest_t[i] + root
                glob[:, i] = local
            else:
                pos[:, i] = pos[:, p] + quat_rotate(glob[:, p], np.broadcast_to(rest_t[i], (n, 3)))
                glob[:, i] = quat_mul(glob[:, p], local)
        self.positions = pos
        self.props = []
        for prop in data.get("props") or []:
            ps = prop["samples"]
            grip = np.asarray(ps["translation_m"], dtype=float)
            rot = np.asarray(ps["rotation_xyzw"], dtype=float)
            axis = quat_rotate(rot, np.broadcast_to([0.0, 1.0, 0.0], grip.shape))
            self.props.append((grip, grip + axis * prop.get("length_m", 0.9), ps["status"]))

    def frame(self, t):
        return int(
            np.clip(np.searchsorted(self.times, t, side="right") - 1, 0, len(self.times) - 1)
        )


class Camera:
    """Perspective camera looking at `target` from `azimuth` around the subject's heading."""

    def __init__(self, target, forward, distance, azimuth_deg, elevation_deg, size, fov_deg=38):
        az = math.radians(azimuth_deg)
        el = math.radians(elevation_deg)
        fwd = np.array([forward[0], 0.0, forward[2]])
        fwd /= np.linalg.norm(fwd) or 1.0
        left = np.cross([0.0, 1.0, 0.0], fwd)
        direction = (math.cos(az) * fwd + math.sin(az) * left) * math.cos(el) + np.array(
            [0, math.sin(el), 0]
        )
        self.eye = np.asarray(target) + direction * distance
        self.z = np.asarray(target) - self.eye
        self.z /= np.linalg.norm(self.z)
        self.x = np.cross(self.z, [0.0, 1.0, 0.0])
        self.x /= np.linalg.norm(self.x)
        self.y = np.cross(self.x, self.z)
        self.w, self.h = size
        self.f = (self.h / 2) / math.tan(math.radians(fov_deg) / 2)

    def project(self, p):
        d = np.asarray(p) - self.eye
        depth = d @ self.z
        x = d @ self.x
        y = d @ self.y
        depth = np.maximum(depth, 1e-3)
        return np.stack(
            [self.w / 2 + self.f * x / depth, self.h / 2 - self.f * y / depth], -1
        ), depth


def heading(clip):
    ids = clip.ids
    try:
        p = clip.positions[0]
        left = p[ids.index("left_upper_arm")] - p[ids.index("right_upper_arm")]
        up = p[ids.index("neck")] - p[0]
        f = np.cross(left, up)
        if np.hypot(f[0], f[2]) > 1e-4:
            return f
    except ValueError:
        pass
    return np.array([0.0, 0.0, 1.0])


def render(clips, out, start, end, fps, size, title, azimuth, elevation):
    w, h = size[0] * SUPERSAMPLE, size[1] * SUPERSAMPLE
    duration = max(c.times[-1] for c in clips)
    end = duration if end is None else min(end, duration)
    times = np.arange(start, end + 1e-9, 1.0 / fps)
    frames_idx = [[c.frame(t) for c in clips] for t in times]

    # Frame everything the clip visits in this window.
    pts = np.concatenate(
        [c.positions[[fi[k] for fi in frames_idx]].reshape(-1, 3) for k, c in enumerate(clips)]
    )
    lo, hi = pts.min(0), pts.max(0)
    target = (lo + hi) / 2
    target[1] = (hi[1] + max(lo[1], 0)) * 0.45
    radius = max(np.linalg.norm(hi - lo) / 2, 0.9)
    cam = Camera(target, heading(clips[0]), radius * 2.9, azimuth, elevation, (w, h))

    font = ImageFont.load_default(size=11 * SUPERSAMPLE)
    floor_y = min(0.0, lo[1])
    images = []
    for t, fi in zip(times, frames_idx, strict=True):
        img = Image.new("RGB", (w, h), BG)
        d = ImageDraw.Draw(img)
        # Floor grid around the target.
        cx, cz = round(target[0]), round(target[2])
        for k in range(-4, 5):
            for a, b in (
                ((cx + k, cz - 4), (cx + k, cz + 4)),
                ((cx - 4, cz + k), (cx + 4, cz + k)),
            ):
                (p0, p1), _ = cam.project(np.array([[a[0], floor_y, a[1]], [b[0], floor_y, b[1]]]))
                d.line(
                    [tuple(p0), tuple(p1)], fill=GRID_MAJOR if k == 0 else GRID, width=SUPERSAMPLE
                )
        # Root path so far.
        for k, c in enumerate(clips):
            hips = c.positions[: fi[k] + 1, 0].copy()
            hips[:, 1] = floor_y
            if len(hips) > 1:
                uv, _ = cam.project(hips)
                d.line([tuple(p) for p in uv], fill=PATH, width=SUPERSAMPLE)

        # Bones, props and joints, painter-sorted by depth.
        items = []
        for k, c in enumerate(clips):
            pos = c.positions[fi[k]]
            uv, depth = cam.project(pos)
            bone, left = ACTOR_COLORS[k % len(ACTOR_COLORS)]
            status = c.status[fi[k]]
            for i, p in enumerate(c.parents):
                if p >= 0:
                    color = left if c.ids[i].startswith("left_") else bone
                    items.append(((depth[i] + depth[p]) / 2, "line", (uv[p], uv[i]), color, 5))
            for i in range(len(pos)):
                r = 11 if c.ids[i] == "head" else 4
                items.append((depth[i] - 0.01, "dot", uv[i], STATUS.get(status[i], bone), r))
            for grip, tip, pstatus in c.props:
                g = min(fi[k], len(grip) - 1)
                puv, pdepth = cam.project(np.stack([grip[g], tip[g]]))
                items.append((pdepth.mean(), "line", (puv[0], puv[1]), PROP, 4))
                items.append((pdepth[0] - 0.01, "dot", puv[0], STATUS.get(pstatus[g], PROP), 4))
        for _, kind, geo, color, size_px in sorted(items, key=lambda it: -it[0]):
            s = size_px * SUPERSAMPLE
            if kind == "line":
                d.line([tuple(geo[0]), tuple(geo[1])], fill=color, width=s)
            else:
                x, y = geo
                d.ellipse([x - s, y - s, x + s, y + s], fill=color)

        label = f"{title}   t {t:5.2f} s" if title else f"t {t:5.2f} s"
        d.text((12 * SUPERSAMPLE, h - 22 * SUPERSAMPLE), label, fill=TEXT, font=font)
        images.append(img.resize(size, Image.LANCZOS).quantize(colors=64, dither=Image.NONE))

    out = pathlib.Path(out)
    out.parent.mkdir(parents=True, exist_ok=True)
    images[0].save(
        out,
        save_all=True,
        append_images=images[1:],
        duration=round(1000 / fps),
        loop=0,
        optimize=True,
        disposal=1,
    )
    return out, len(images)


def main():
    ap = argparse.ArgumentParser(
        description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter
    )
    ap.add_argument("motion", nargs="+", help="motion.json per actor (1 or 2)")
    ap.add_argument("--out", required=True)
    ap.add_argument("--start", type=float, default=0.0)
    ap.add_argument("--end", type=float)
    ap.add_argument("--fps", type=float, default=15.0)
    ap.add_argument("--size", default="480x320")
    ap.add_argument("--title", default="")
    ap.add_argument(
        "--azimuth", type=float, default=35.0, help="degrees around the subject from its front"
    )
    ap.add_argument("--elevation", type=float, default=12.0)
    args = ap.parse_args()
    size = tuple(int(v) for v in args.size.lower().split("x"))
    clips = [Clip(p) for p in args.motion]
    out, n = render(
        clips,
        args.out,
        args.start,
        args.end,
        args.fps,
        size,
        args.title,
        args.azimuth,
        args.elevation,
    )
    print(f"wrote {out} ({n} frames, {out.stat().st_size // 1024} KiB)")


if __name__ == "__main__":
    main()
