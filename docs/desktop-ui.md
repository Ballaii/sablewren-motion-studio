# Desktop UI v0.1 spec (run + preview)

Decided 2026-12-03: WPF on .NET 10 (`net10.0-windows`), MVVM with CommunityToolkit.Mvvm,
dark tool UI, skeleton-first 3D preview (skinned mannequin later, behind an interface).

## What the user can do

1. Pick a source video and a rig FBX; set trim in/out (seconds, source PTS, half-open).
2. Run the worker; watch stage progress; cancel; read the live log.
3. When the run completes: preview the solved canonical skeleton in 3D, scrub/play it on a
   timeline synced with the source video, and open the exported files / output folder.
4. Re-open any earlier run from a run list (reads `manifest.json`).

## Solution layout

```
apps/desktop/
  Sablewren.Desktop.slnx
  Directory.Build.props            nullable, warnings-as-errors, LangVersion latest
  src/Sablewren.Core/              net10.0 (no WPF)            — Codex
    Contracts/                     records for job/1.0, worker/1 events, manifest, motion/1.x
    Worker/                        WorkerClient, WorkerLocator, JobObject (P/Invoke)
    Motion/                        MotionClip loader, sampling (SLERP), FK -> global positions
    Settings/                      AppSettings (+ JSON persistence)
  src/Sablewren.Desktop/           net10.0-windows WPF app
    App.xaml, MainWindow.xaml      shell + layout                — Codex
    ViewModels/                    MainViewModel, JobViewModel, RunListViewModel, LogViewModel — Codex
    Services/                      file dialogs, shell open      — Codex
    Viewport/                      SkeletonViewport (HelixToolkit.Wpf), IMotionPreview — Claude
    Timeline/                      TimelineControl, PlaybackViewModel — Claude
    Themes/                        Dark.xaml resource dictionary — Claude
  tests/Sablewren.Core.Tests/      xUnit                         — Codex
```

Until Claude's parts land, Codex uses a placeholder `Viewport` panel and a minimal theme.

## Layout (dark tool UI)

```
┌ toolbar: Run ▶ · Cancel ■ · Open output · Settings ⚙ ──────────────────────────┐
├ left panel (300px) ─┬ center: 3D viewport ─────────────┬ right (380px) ────────┤
│ Source video [...]  │  skeleton, floor grid, root path │ source video panel     │
│ Rig FBX [...]       │  orbit/pan/zoom, front/side/top  │ (MediaElement, synced) │
│ Trim in / out       │  joint colours by status         │                        │
│ Root: approximate   │  "Root travel is approximate"    │ run list (history)     │
│ [Run]               │  badge always visible            │                        │
├─────────────────────┴──────────────────────────────────┴────────────────────────┤
│ timeline: play/pause · frame step · loop · time 00:02.48 / 00:04.96 · scrubber   │
│ stage progress bar (decode › track › solve › filter › write › bake › export)     │
├ log drawer (collapsible): NDJSON events + stderr, warnings highlighted ─────────┤
└──────────────────────────────────────────────────────────────────────────────────┘
```

## Worker hosting (Sablewren.Core, must follow contracts/worker_protocol.md)

- Start: `<python>/.venv/Scripts/sablewren-worker.exe run --job <abs job.json>` with working
  directory `python/`; fall back to `uv run sablewren-worker` if the exe is missing.
  `WorkerLocator` finds the repo root (walk up for `contracts/`) or uses settings.
- Write job files with `schema_version: "job/1.0"` and **absolute** paths.
  Output dir default: `%LOCALAPPDATA%\Sablewren\runs\<yyyyMMdd-HHmmss>-<slug>`.
- Assign the worker to a Windows Job Object with `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`
  before it can spawn Blender.
- stdin stays open for the run; cancel = write `{"type":"cancel"}` line, then close stdin;
  kill the job object after 10 s without a terminal event.
- stdout: parse NDJSON line by line into typed events (unknown types are logged, not fatal);
  check `seq` increases by 1. stderr: append to log. Exit codes 0/1/2/3 per protocol.
- Expose `IAsyncEnumerable<WorkerEvent>` or `IObservable`, plus a `Task<WorkerResult>`.

## Motion preview (Sablewren.Core.Motion + Viewport)

- Load `motion.json` (reject unknown major versions). Sample at time t: SLERP rotations,
  lerp root; FK exactly as `docs/conventions.md`; returns global joint positions (meters).
- Canonical frame is Y-up, +Z forward, +X subject-left. The viewport uses
  `ModelUpDirection = (0,1,0)` so canonical coordinates are drawn without conversion.
  Default camera looks at the subject's front (camera on +Z looking toward −Z).
- Joint colours: observed = white, inferred = amber, held = orange, missing = red.

## Settings (`%LOCALAPPDATA%\Sablewren\settings.json`)

Repo/worker path, Blender path (default `C:\Program Files\Blender Foundation\Blender 5.2\blender.exe`
if present), model path, default rig, last video, export fps (30).

## Out of scope for v0.1

Webcam capture, skinned mannequin rendering, character profiles/mapping UI, installer.
