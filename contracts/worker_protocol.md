# Worker process protocol v1

## Job document v1.0

[job.schema.json](job.schema.json) defines `job/1.0`; see
[job_example.json](examples/job_example.json) for a job run with `python/` as the
working directory. This is a new document schema; event protocol `worker/1` and
motion schema `motion/1.0` are unchanged.

Required fields: `schema_version`, `job_id`, `source_path`, `output_dir`. For
compatibility with the initial worker, omitted `schema_version` defaults to
`job/1.0` when loading a job. New writers must include it. Unknown versions and
unknown fields are rejected.

Optional fields: `trim_start_s` (default 0), `trim_end_s` (omitted/null means source
end), `model_path` (default `python/models/pose_landmarker_full.task` in the
repository), `blender_path` (fallback `SABLEWREN_BLENDER`), and `rig_path` (required
at runtime when Blender is configured). Without Blender the worker completes a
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
