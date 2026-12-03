# Sablewren Python worker

Phase-one local CPU pipeline: video -> immutable MediaPipe landmarks -> fixed-length
canonical motion -> optional external Blender bake/export. Python uses the root MIT
license; the Blender adapter has its separate GPL-3.0 license.

## Setup

Install uv, then run in `python/`:

```powershell
uv sync --locked
uv run python scripts/download_model.py
uv run pytest
uv run ruff check .
```

Python is pinned to 3.12; `uv.lock` records dependencies. The download script fetches
Google's versioned full Pose Landmarker bundle over HTTPS and records its URL and
SHA-256 in ignored `models/`. Tracking is local afterward. Runtime provenance hashes
the bundle actually loaded. Review upstream model terms and dependency notices before
binary redistribution. Private media and model binaries are never packaged here.

If user cache/temp directories are inaccessible in a restricted workspace:

```powershell
$env:UV_CACHE_DIR = "$PWD/.uv-cache"
$env:UV_PYTHON_INSTALL_DIR = "$PWD/.uv-python"
New-Item -ItemType Directory -Force .tmp | Out-Null
$env:TEMP = "$PWD/.tmp"
$env:TMP = $env:TEMP
```

## Run the private proof

```powershell
uv run python scripts/run_local_proof.py --start 0.04 --end 5.04
```

This processes `../test_assets/video/test_01.mp4`, holds worker stdin open, and saves
job, NDJSON events, stderr log and artifacts beneath a dated ignored `outputs/`
directory. This explicit interval selects 125 frames from this particular 25 fps
clip, whose first PTS is 0.04 seconds. Use `--end 10` for the whole clip. The script
defaults to `[0,5)` and also accepts `--source` and a fresh `--out` directory.
Ctrl+C requests cancellation. Blender is skipped unless configured.

Direct callers can supply this UTF-8 job (paths relative to worker working directory):

```json
{
  "job_id": "proof-01",
  "source_path": "../test_assets/video/test_01.mp4",
  "output_dir": "outputs/proof-01",
  "trim_start_s": 0.04,
  "trim_end_s": 5.04,
  "model_path": "models/pose_landmarker_full.task"
}
```

```powershell
uv run sablewren-worker run --job job.json
```

Required fields: `job_id`, `source_path`, `output_dir`. Optional: `trim_start_s`
(default 0), `trim_end_s` (default source duration), `model_path`, `blender_path`,
`rig_path`. No shared job schema exists yet; field names are proposed in the handoff.
Choose a fresh output directory: existing manifests are protected. Raw/motion files
are validated and written atomically, followed by the success manifest. Failed or
cancelled runs may leave diagnostic files but never publish a success manifest.

Keep stdin open while working. Per the protocol, EOF or `{"type":"cancel"}` requests
cancellation. Shell pipelines that close stdin immediately cancel the job. stdout is
exclusively UTF-8 NDJSON; stderr contains logs. Exit codes: 0 completed, 1 pipeline
error, 2 cancelled, 3 bad job. Sequence numbers start at zero; one terminal event ends
the stream. Native inference/decoding finishes its current call before cancellation;
the caller still owns timed process-tree termination if native code stalls.

Set `SABLEWREN_BLENDER` or `blender_path` and supply `rig_path` for baking:

```text
blender --background --factory-startup --python-exit-code 1 --python blender/sablewren_blender/cli.py -- --motion <motion.json> --rig <fbx> --out <output_dir>/exports
```

Blender stdout is redirected to stderr. Its nonzero exit is exposed as
`blender_exit_code` in terminal error data; the worker exits 1 per its protocol.
Export files are hashed into the manifest. Cancellation terminates the Blender child.

## Timing and raw data

PyAV is added because decoded frames carry their integer PTS and rational time base
together. This avoids joining ffprobe and OpenCV streams or reconstructing timestamps
from FPS. See [PyAV time documentation](https://pyav.org/docs/stable/api/time.html).
OpenCV remains a dependency for later capture; it does not supply these timestamps.

Trims are half-open intervals on source PTS seconds, not frame indices or offsets
from the first visible frame. Original PTS and source frame indices survive trimming;
`time_s` is rebased to the first kept frame. Missing/nonincreasing PTS are dropped and
recorded, never replaced. Duration includes the last decoded frame's duration, with
nominal FPS used only if that duration is absent. MediaPipe receives rounded
milliseconds; collisions raise an error instead of adjusting source time. Python
does not resample for export.

The [Tasks VIDEO adapter](https://developers.google.com/edge/api/mediapipe/python/mp/tasks/vision/PoseLandmarker)
is lazy-loaded behind `Tracker.detect(Frame) -> dict`, `close()` and `metadata`.
It preserves all 33 native image/world coordinates, visibility and presence; missing
detections retain timestamped entries. Solver tests do not import MediaPipe.

## Motion method and limits

- Explicit basis `C = diag(-1,-1,1)` maps MediaPipe camera-world axes
  (image right/down/away) to canonical camera axes (left/up/away), determinant +1.
  Rotations convert through `C R C^-1`. Anatomical landmark identities never change;
  heading is a rotation relative to the canonical +Z rest pose.
- Hip midpoint anchors the skeleton. Shoulder/hip midpoints infer spine/chest/neck at
  20/60/100 percent of the torso. Ear midpoint estimates head position; clavicles use
  the constrained profile split. These joints are explicitly inferred.
- Rest offsets keep canonical directions and use median lengths from confidence
  >= 0.5 observations. Branches fit a proper rotation with SVD; limb swing follows
  segment directions and twist uses bend planes/torso frames. Near-straight limbs
  retain a previous transverse axis, with deterministic initialization. Unreliable
  joints hold previous orientations, marked held/missing. Leaves are inferred.
- FK implements `T(rest) R(rest) R(delta)` exactly. Quaternions are normalized with
  sign continuity. Fixed rest offsets ensure constant bone lengths after filtering.
- Root travel is **approximate**: initial torso image/world height estimates metric
  scale with a stationary-camera weak-perspective assumption. Image hip movement
  produces XY travel; depth is fixed at zero. High-confidence ankles moving below
  0.15 m/s in image projection can anchor vertical floor height. This is a rough
  contact cue, not foot locking or calibration. Camera motion, perspective changes,
  jumps and occlusion can cause errors.
- Minimal causal quaternion SLERP (6 Hz, confidence-weighted) and root low-pass
  filtering reduce jitter. Low-confidence rotations are held. Filtering adds lag and
  can soften quick gestures. Twist remains ambiguous and feet can slide.
- Confidence describes supporting landmark visibility/presence, not a calibrated
  rotation probability. Inferred/held/missing status is separate. Raw data stays
  immutable throughout processing.

Validation also checks finite values, parallel array dimensions, strict timestamps,
hierarchy, skeleton hash, unit quaternions and sign continuity. Tests cover asymmetric
FK, basis transforms including Unity handedness, median lengths, missing detection,
VFR trimming, protocol cancellation/errors and fake Blender failure. Private-media
tests are marked `media` and skip when the clip is absent. CI can run:

```powershell
uv run pytest -m "not media and not blender and not unity"
```

A successful solve is not visual acceptance of Blender/Unity animation. The remaining
playback proof is planned in `validation/unity/README.md`.
