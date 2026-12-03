# Worker process protocol v1

## Job documents v1.0 and v1.1

[job.schema.json](job.schema.json) accepts `job/1.0` and additive `job/1.1`; see
[job_example.json](examples/job_example.json) for a job run with `python/` as the
working directory. The event envelope remains `worker/1`. New worker output is `motion/1.1`;
`motion/1.0` remains readable.

Required fields: `schema_version`, `job_id`, `source_path`, `output_dir`. For
compatibility with the initial worker, omitted `schema_version` defaults to
`job/1.0` when loading a job. New writers include `job/1.1`. Unknown versions and
unknown fields are rejected.

Optional fields: `trim_start_s` (default 0), `trim_end_s` (omitted/null means source
end), `model_path` (default `python/models/pose_landmarker_full.task` in the
repository), `blender_path` (fallback `SABLEWREN_BLENDER`), and `rig_path` (fallback rig for each actor
when Blender is configured). Without Blender the worker completes a
solve-only job with a warning. Trim bounds are half-open source PTS seconds;
`trim_end_s` must exceed `trim_start_s`. All provided paths resolve against the
worker's working directory, not the job file's directory. Use a fresh output
directory; an existing manifest is rejected.

Blender receives null stdin; protocol stdin belongs only to the worker. On Windows
Blender starts in a new process group to isolate console control signals. A process
group is not process-tree lifetime management: the caller must still assign the
worker to a Windows Job Object (without breakaway) and kill the tree after the
cancellation timeout. Cooperative bake cancellation terminates Blender, waits
2 seconds, then kills it if needed; it does not guarantee cleanup of descendants.

## Invocation

The desktop app (or any caller) starts the Python worker as a child process:

```
sablewren-worker run --job <job.json>
```

- **stdout:** UTF-8 NDJSON, one event per line. Nothing else is written to stdout.
- **stderr:** free-form logs, never parsed.
- **stdin:** closing stdin, or writing the line `{"type":"cancel"}`, requests cooperative
  cancellation. The caller kills the process tree (Windows Job Object) if no `cancelled`
  event arrives within 10 s.
- Large data travels through files named in the manifest, never through stdout.

## Event envelope

```json
{"protocol":"worker/1","job_id":"...","seq":0,"type":"progress","stage":"decode","data":{}}
```

`seq` starts at 0 and increases by 1. `type` is one of:

| type | data |
|------|------|
| `started` | `{ "worker_version": str }` |
| `progress` | `{ "fraction": 0..1, "message": str }` |
| `warning` | `{ "code": str, "message": str }` |
| `error` | `{ "code": str, "message": str, "recoverable": bool }` |
| `completed` | `{ "manifest_path": str }` |
| `cancelled` | `{}` |

Exactly one terminal event (`completed`, `error` with `recoverable:false`, or `cancelled`)
ends the stream. Exit codes: 0 completed, 1 error, 2 cancelled, 3 bad job file.

Stages for the phase 1 proof: `decode`, `track`, `solve`, `filter`, `write`, `bake`, `export`.

## Manifest

Written atomically (temp file + rename) to `<output_dir>/manifest.json`:

```json
{
  "protocol": "worker/1",
  "job_id": "...",
  "artifacts": [
    {"kind": "raw_landmarks", "path": "raw_landmarks.json", "schema": "raw_landmarks/1.0", "sha256": "..."},
    {"kind": "motion", "path": "motion.json", "schema": "motion/1.0", "sha256": "..."}
  ]
}
```

## Milestone 2 additions

`job/1.1` adds `max_people` (integer 1 or 2, default 1), `actor_rigs` (rig paths
in actor order; missing entries use `rig_path`), and `prop`:

```json
{"mode":"from_hands","grip":"auto","length_m":0.9,"actor_id":"a0"}
```

`mode` defaults to `off`; grips are `auto`, `two_hand`, `right_hand`, `left_hand`.
Length must be positive. Actor defaults to `a0`; `a1` requires two people. A
configured Blender requires an existing rig for every actor. No Blender means a
successful solve-only scene. All path-resolution and cancellation rules above apply.

The tracker requests two MediaPipe poses for two-person jobs. Stable actors are
numbered left-to-right at the first frame with both detections; earlier frames
are assigned backwards from that seed. Hip position/torso scale and predicted
velocity drive a Hungarian assignment, with unmatched frames held as missing.
If the clip never contains two detections, the second motion cannot be solved
and the job reports an error, rather than fabricating a second person.

Each actor gets its own raw and motion files under `a0/`, `a1/` for two-person
jobs. A single-person job keeps `raw_landmarks.json`, `motion.json`, and
`exports/*.fbx`. Every successful job also writes a schema-validated
[scene.json](scene.schema.json). Motion paths and export paths in a scene are
relative to that scene; rigs are absolute. Solve-only scenes omit export/preview
fields, and may have null rigs. Export fields name existing files only.

`motion/1.1` adds optional `actor: {actor_id, track_id}` and `props`. Prop sample
columns have exactly the motion's sample count/timebase. Translation and xyzw
rotation are canonical **world** poses, including the actor's root translation:
origin at the grip, local +Y toward the tip, +Z the inferred blade-face normal.
Two hands define rear-to-front direction; the rear hand is chosen by initial
forearm alignment and retained. Auto grip uses two supported hands within 0.45 m
(and at least 0.04 m apart), otherwise one hand. One-hand direction continues the
forearm with a fixed 20-degree grip angle about the hand's local X. Twist is
inferred, so usable prop poses have `inferred` status; unreliable samples have
zero confidence and are `held` after acquisition or `missing` before it.

Two actors use a shared weak-perspective image XY estimate, one scale from a0's
initial torso, and one origin at a0's starting hips projected onto the floor.
`root_translation_m` includes actor separation. Depth stays zero and placement
is approximate; this is not calibrated 3D interaction recovery. Prop positions
are solved from the filtered skeleton FK so grips agree with preview hands.

When configured, Blender is invoked with `--scene <scene.json> --out <exports>`.
A scene-wide baked glTF animation supports one shared playback timeline. The
worker preserves the single-person export layout after scene baking.

Manifest artifacts add optional `actor_id` (raw/motion and per-actor exports),
and kinds `scene`, `preview_glb`, `prop_fbx`. Hashes include the final scene after
export discovery. Scene files and motion files are authoritative for preview;
old manifests without a scene load their single motion as actor a0.

Stats include per-actor detection counts/rates, mean prop confidence, tracking
and decoding duration, `left_right_disagreement_frames` (jointly assigned frames
where stable IDs differ from image order) and `ordering_change_frames` (changes
in that order across jointly assigned frames). These measure crossing/order,
not ground-truth identity swaps; synthetic labelled crossing/occlusion tests
verify identity preservation. Real swap counts require labelled footage.

Examples: [two-actor scene](examples/scene_two_actors.json),
[motion with a prop](examples/motion_with_prop.json).
