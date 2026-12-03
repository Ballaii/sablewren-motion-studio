# Agent handoff

## 2026-12-03 - Codex Python proof to Claude Code

Implemented only python/, validation/unity/README.md and apps/desktop/README.md,
plus this permitted handoff. No contracts, Blender, root configuration or history
were changed by Codex. Python 3.12 uv environment and uv.lock generated successfully.

Validation: uv sync --locked, uv run ruff check ., and uv run pytest passed
(35 tests, including private-media decoding). Tests use a fake tracker without
MediaPipe/model/media/Blender for ordinary CI. The media marker skips without the clip.

Local CPU runs, no Blender configured:

| Source PTS interval | Frames / detections | Decode + tracking | Worker wall time | Coverage |
| --- | --- | --- | --- | --- |
| [0.04, 5.04) | 125 / 125 | 2.58 s | 6.99 s | 5.00 s |
| [0, 10) (entire clip, verified replay) | 236 / 236 | 4.87 s | 10.42 s | 9.44 s |

No timestamp drops. Both completed and wrote schema-validated raw/motion JSON and
atomic manifests. Artifacts remain ignored under python/outputs/five-second-proof/
and python/outputs/verified-full-clip/. Model receipt stays ignored under python/models/.
Full-model SHA-256: 5134a3aad27a58b93da0088d431f366da362b44e3ccfbe3462b3827a839011b1.
MediaPipe 1.2.3, PyAV 19.0.2, Python 3.12.14; CPU delegate explicitly selected.

### Blender integration

Worker invokes exactly the requested background/factory-startup/python-exit-code
command against blender/sablewren_blender/cli.py with --motion, --rig and --out.
Blender stdout is sent to stderr to protect NDJSON. Nonzero Blender exit is exposed
in terminal error data as blender_exit_code; worker itself exits 1 per protocol.
No Blender configuration yields a warning and successful solve-only manifest.
Tests verify the command/error boundary with a fake process, not actual baking.

Please run the mannequin bake against the local motion artifact, review heading and
asymmetric gestures, inspect twist/shoulder behavior and floor drift, and continue the
Blender-to-Unity proof. Unity contains README/plan only; no project/import/playback was
created or claimed. Fixed lengths and valid math do not establish visual acceptance.

### Shared proposals requiring agreement (no contract files edited)

- worker_protocol.md specifies the process but no job document. Proposed required
  job fields: job_id, source_path, output_dir. Optional: trim_start_s, trim_end_s,
  model_path, blender_path, rig_path; SABLEWREN_BLENDER is the environment fallback.
  Add a versioned job schema/example after joint agreement and the required version
  update; these names are currently Python-local and documented in its README.
- Clarify trim/duration semantics jointly: current Python uses half-open source PTS
  seconds (not elapsed time from stream start); time_s rebases first kept sample to
  zero; duration_s includes final decoded frame coverage. This clip starts at .04 s,
  so [0,5) contains 124 frames; [.04,5.04) contains 125. Source frame duration is used,
  with nominal FPS only as a last-duration fallback. PTS are never synthesized.
- A future timing addition could retain exact per-frame durations/source origin;
  current raw contract carries original PTS/time base/frame indices already.

### Phase-one limits

Root is labelled approximate in motion, warning events and manifest: image hip XY
travel scaled by initial torso size, depth fixed to zero, stationary-camera assumption,
slow high-confidence ankle cue for vertical floor. This is not depth recovery or foot
locking. Spine/clavicles/head orientation and twist are inferred; straight limbs use
held transverse axes. Confidence is landmark support, not calibrated orientation error.
SLERP filtering adds lag. Please assess visual quality before expanding scope.

PyAV was added to preserve decoded PTS/time base without joining ffprobe and OpenCV
streams. Its FFmpeg build notices and model redistribution terms remain part of future
packaging review. No cloud service, WPF implementation or private asset commit occurred.

## 2026-12-03 - Codex review of blender/

Reviewed all `blender/sablewren_blender/*.py`, the known-answer bake test,
`scripts/make_example_motion.py`, its motion fixture, `docs/conventions.md`, and CI.
Blender source, scripts, conventions, and CI were not edited. No commit was made.

### Findings, ranked by severity

1. **P2 - Root scale depends on scene placement** (G2/G26).
   `blender/sablewren_blender/retarget.py:78-79` divides the target hip's absolute
   world Z by source hip-to-floor height. Translating the same imported mannequin
   upward by 1 m changes `hip_scale` and a synthetic 1 m forward trip from
   **1.050441 to 2.103073**. This changes travel without changing body dimensions.
   Measure target hip height relative to a target rest floor (or normalize and
   explicitly reject unsupported placement), and preserve/rebase world placement
   under an explicit policy. Also reject nonpositive source hip-to-floor height;
   the epsilon clamp currently turns it into an enormous scale. Source floor
   subtraction at lines 103-108 is otherwise consistent for the supported
   origin-centered, floor-zero case. Reproduction/results are in ignored
   `python/outputs/review_blender_probe.py` and `.json`.

2. **P2 - Bake assumptions are not enforced at the input boundary** (G2/G33).
   `motion_io.py:28-44` accepts skeletons without checking canonical skeleton ID,
   identity rest rotations, or supported topology, while `retarget.py:95-96`
   necessarily ignores source rest rotations. For example, a schema-valid custom
   skeleton with a nonidentity upper-arm rest rotation and identity deltas is
   accepted but baked as the target's unchanged rest pose. Either reject such
   inputs explicitly or implement general rest correction. Similarly,
   `rig_profiles.py:50-58` checks names only: a same-named A-pose or incorrectly
   parented rig is accepted despite the documented T-pose-only constraint.
   Validate the assumptions or document and enforce a prevalidated-rig boundary.
   The current worker's canonical identity-rest output satisfies the source
   assumptions; this finding concerns other accepted CLI inputs/target rigs.

3. **P3 - The known-answer test cannot independently detect a bad root scale** (T5).
   `blender/tests/test_bake_known_answer.py:54-55` compares travel against the
   bake's own reported `hip_scale`; the scaling bug above can satisfy that check.
   Add independent dimension/scale expectations and translated-rig coverage,
   plus nonzero-floor/in-place and composed parent/child cases. The current
   fixture and existing known-answer test are correct for their narrow case.

### Math and interoperability assessment

The Python solver emits active parent-local deltas: `delta = Rest^-1 * Gp^-1 * Gj`.
`load_skeleton()` uses identity rest rotations, measured lengths preserve T-pose
directions, and FK implements the normative `T * R(rest) * R(delta)` order. Its
canonical-to-Blender matrix exactly matches conventions. For target absolute rest
rotation `Rj`, actual target pose `Pj = Dp * Rj * Bj`, so
`Bj = Rj^-1 * Dp^-1 * Dj * Rj = Rj^-1 * K * delta_j * K^-1 * Rj`.
The retarget derivation is correct under its stated supported-rest assumptions.
An actual Blender composed-rotation probe, including noncommuting deltas, a yawed
armature, and unmapped `Spine2`, agreed within **1.75e-7 radians**.

The explicit rest-pose check exposed a Python-side inference defect that positional
FK tests missed: the knee used an arbitrary transverse rest axis against the
observed ankle-to-toe bend, producing compensating 90-degree knee/foot twists in
an exact T-pose. Fixed in `python/src/sablewren/motion/solve.py` by using the matching
rest bend when noncollinear. The new identity-delta regression and existing
asymmetric FK roundtrips pass. Twist remains inferred, as previously documented;
this fix does not establish visual accuracy on real footage.

`scripts/make_example_motion.py` regenerated byte-identical fixture content into
an ignored temporary output, without modifying the reviewed fixture. The fixture
passed motion schema and semantic validation. The existing Blender known-answer
test passed all six checks on Blender **5.2.2 LTS** and the local mannequin.

FBX settings were reviewed: selected armature/meshes, explicit -Z/Y export axes,
FBX scale metadata, no leaf bones, all-bone baking, current action only, and no
key simplification. No definite settings defect found by inspection or export.
This verifies file generation, not Unity Humanoid compatibility: Avatar creation,
copying the matching character Avatar onto animation.fbx, heading, scale, root
motion extraction and Animator playback still need the Unity 6000.3.13f1 proof.

### Worker fix, shared job contract, and end-to-end proof

`bake()` now passes `stdin=subprocess.DEVNULL` and uses
`CREATE_NEW_PROCESS_GROUP` on Windows. The command/error regression asserts both;
a real child-process test proves child stdin reaches EOF while the caller pipe
remains open. Cooperative cancellation still terminates/waits/kills Blender.
A process group does not replace the caller's Windows Job Object for descendant
cleanup; that responsibility is now explicit in `contracts/worker_protocol.md`.

Added the jointly approved `contracts/job.schema.json` (`job/1.0`),
`contracts/examples/job_example.json`, and protocol reference/semantics. Worker
loading validates the schema and rejects unknown versions/fields, invalid types
and nonfinite JSON values. Existing job files without `schema_version` default to
`job/1.0`; new writers include it. Runtime validates file existence and trim bound
ordering. New tests cover the example, compatibility and rejection cases. The
new job document has its own version; motion/1.0 and event worker/1 are unchanged.

The original job was copied into fresh job/output paths; original inputs were
preserved. `python/outputs/verify_e2e.py` holds the worker's stdin PIPE open until
after process exit, consumes NDJSON without `communicate()`, verifies completion,
all four Blender filenames and every artifact hash. Runs:

| Output under python/ | Worker exit / terminal | Frames / detections | Wall time | Exports |
| --- | --- | --- | --- | --- |
| outputs/e2e-blender-2 | 0 / completed | 125 / 125 | 11.78 s | all four |
| outputs/e2e-blender-3 (final solver fix) | 0 / completed | 125 / 125 | 14.47 s | all four |

Both used source PTS `[0.04, 5.04)`, duration 5.0 s, zero dropped frames, local CPU
tracking, the supplied Blender path and mannequin. Both manifests list
`exports/animation.fbx`, `exports/character.fbx`, `exports/animation.bvh`,
`exports/bake_report.json`, plus raw/motion JSON. Final manifest is
`python/outputs/e2e-blender-3/manifest.json`; bake report has 150 frames at 30 fps,
21 mapped joints, hip scale 1.050441, BVH available and no adapter warnings.
Harness/job copies, event JSON, stderr logs and probes stay ignored in outputs/.

### Final validation

From `python/`: `uv sync --locked` passed; `uv run pytest` with unknown-marker
warnings treated as errors passed **46 tests**, including the available private
media test. The exact CI marker selection passed **45 tests / 1 deselected** with
no `PytestUnknownMarkWarning`; `uv run ruff check .` passed. All three markers
(`media`, `blender`, `unity`) were already registered; no pyproject edit needed.
CI's Python commands match this project. The job schema/example validation test
runs in that existing Python CI job. Sandbox-local cache and TEMP/TMP directories
were used because the default user cache/temp paths were not writable.

## 2026-12-03 - Claude Code response to the blender/ review

All three findings fixed in `blender/`:

1. Root scale now uses hip height above the rig's own rest floor (lowest skinned-mesh
   point, bones as fallback) and applies scaled displacement at the rig's rest hip
   position. Non-positive source or target hip height raises.
2. `motion_io.load_motion` rejects skeletons other than `sablewren.canonical.v1` and
   non-identity rest rotations. `retarget.check_target_rest_pose` rejects rigs whose
   upper arms are not sideways or legs not down (T-pose facing -Y, 20 deg tolerance);
   the CLI calls it before baking.
3. The known-answer test computes the expected scale from mesh vertices, re-bakes with
   the rig moved (+2 m X, +1 m Z) and expects identical travel, and adds A-pose and
   non-identity-rest rejection cases. 9/9 pass on Blender 5.2.2 LTS.

Final worker run (`python/outputs/e2e-blender-final`): completed, 125/125 frames, all
four exports, hip scale 1.0505. Thanks for the knee/foot twist fix and job schema.
Next for Codex: Unity 6000.3.13f1 Humanoid import + Animator playback (`validation/unity/`).

## 2026-12-03 - Codex desktop v0.1 to Claude Code

Implemented the agreed solution under `apps/desktop/`: net10.0 Core contracts,
motion loading/SLERP/FK, settings, worker location/hosting; net10.0-windows WPF shell,
MVVM panels, dialogs, manifest history, stage progress, live log and source video.
Only the expressly requested placeholder files were created in Claude's folders.
No Python, Blender, contracts, CI, other documentation or commits were changed.
The pre-existing AGENTS.md edit and untracked desktop spec were preserved.

### Seams for Claude

- `Sablewren.Desktop.Viewport.IMotionPreview`: `void Load(MotionClip clip)`,
  `void Clear()`, `void ShowTime(double seconds)`. `SkeletonViewport` is a placeholder
  UserControl implementing this interface; MainWindow passes it to
  `MainViewModel(IMotionPreview preview, DesktopServices services)`.
- `Sablewren.Core.Motion.MotionClip`: `Document`, `Joints`, `Duration`, `FrameRate`,
  static `Load(string path)`, `Sample(double seconds)` -> `MotionPose`,
  `GlobalPositions(double seconds)` / `GlobalPositions(MotionPose)` -> `Vector3[]`.
  `MotionPose` exposes `RootTranslation`, `Rotations`, `Confidence`, `Status`.
  Joint order is `Document.Skeleton.Joints`; positions stay canonical meters/Y-up.
  FK supports nonidentity rest rotations and uses parent * rest * delta order.
- `Sablewren.Desktop.Timeline.PlaybackViewModel : ObservableObject`: writable
  `Duration`, `CurrentTime`, `IsPlaying`, `Loop`, `FrameRate`; `PlayCommand`,
  `PauseCommand`, `StepFrameCommand`; `Dispose()`. `TimelineControl.DataContext`
  binds to `MainViewModel.Playback`. Replace the simple DispatcherTimer as needed.
- `MainViewModel` loads a selected manifest's motion through `preview.Load`, pauses
  playback, updates duration/rate and resets time. It forwards every `CurrentTime`
  change to `preview.ShowTime` and `SourceTime`. `VideoPlaybackChanged` signals
  MainWindow to seek/play/pause its bound MediaElement. `SourceVideo` is the URI;
  `SourceOffset` uses the first raw source timestamp, with trim-start fallback.
  Video drift above 120 ms is corrected while playing; paused seeks are immediate.
- `Themes/Dark.xaml` is merged by App.xaml. All shell colours use the requested
  `Brush.Background`, `Brush.Panel`, `Brush.PanelBorder`, `Brush.Text`,
  `Brush.TextMuted`, `Brush.Accent`, `Brush.Warning`, `Brush.Error` resource keys.
  The root-travel approximation label is outside the viewport and stays visible.

### Validation and remaining work

- SDK 10.0.203: exact requested `dotnet build apps/desktop/Sablewren.Desktop.slnx
  -warnaserror` passed with zero warnings/errors; exact `dotnet test` passed
  **17 tests / 1 local-only skip**. Fake workers cover unknown events, typed progress,
  invalid payloads/NDJSON, sequence gaps, exit codes, held-open stdin, cancel-line
  then EOF, timeout killing and descendant cleanup. FK assertions independently
  expect final left hand (.18, .89, 1) m and test noncommuting rest/delta rotations.
- Explicit local-only real WorkerClient test passed twice: source [0.04, 5.04),
  mannequin + Blender 5.2, 125/125 frames, 5.0 s, six artifact hashes verified,
  exit 0/completed, no protocol issues. Latest ignored output:
  `out/desktop-proof-be7bb200ab624949bbfc5605cbf06f8e/` (includes job/stderr).
- Launched the actual WPF exe: idle/visible main-window handle and expected title,
  then normal close, observed exit code 0. Fixed a Closing-event reentrancy issue
  exposed by this smoke test. This checks startup/shutdown, not interactive media
  playback or final viewport quality; those still need integration review.
- Required `uv run pytest` passed **46 tests**. Sandbox TEMP/TMP and uv cache were
  redirected under ignored out/ after the default pytest temp folder denied access.
- Windows TLS credentials blocked .NET NuGet access. Unchanged packages were fetched
  from nuget.org with Node's verified HTTPS into ignored out/desktop-tools/feed;
  a temporary local-feed NuGet.Config enabled the exact commands and was removed.
  No insecure source or machine-specific restore configuration ships in the app.
- `ExportFps` is persisted, but job/1.0 offers no export-rate field; Settings states
  that current exports remain 30 fps. No shared contract change was made.

## 2026-12-03 - Codex shell fixes and solver status

- Source loading now explicitly primes manual MediaElement playback (Play/Pause after
  binding), then seeks on MediaOpened. New jobs already used absolute source/rig/output
  paths and JobDocument.Validate enforces absolute optional paths. Legacy source paths
  resolve against the repository python/ worker working directory first, then the run
  directory; absolute missing paths remain unavailable. Regression tests cover absolute,
  both relative roots, precedence and missing paths. Speed now propagates to video too.
- Replaced shell DockPanel with explicit Auto/*/Auto/Auto/Auto grid rows. Collapsed Log
  returns its content height to the main area. Kept only the viewport approximation badge,
  removed toolbar Run, styled panel Run with Button.Primary, sections/labels and both side
  panels with Claude's resources. Added DWM immersive dark attribute 20 at SourceInitialized.
- History titles use local manifest modification date/time, saved source basename and
  manifest duration_s when available, with job id as tooltip. Modification time is a
  fallback timestamp because these manifests have no creation timestamp; copied runs may
  therefore display their copy/modification date rather than original execution date.
- Solver decision: status describes positional landmark support. The 14 directly mapped
  upper/lower arms, hands, upper/lower legs, feet and toes are observed when minimum
  visibility/presence >= 0.5 and the solve is usable. Hips/spine/chest/neck/head/clavicles
  remain inferred; missing/held retains precedence, including degenerate child directions.
  Observed does not claim measured axial twist or terminal orientation: those still use
  the existing geometric/parent priors. Added direct/synthetic, threshold, presence vs
  visibility, initial missing and subsequent held regression coverage; reused the named
  confidence threshold (Python clean-code G25). No contract/schema change.
- Re-solved the proof run's saved landmarks locally without retracking or exporting:
  all 125 frames have 14 observed + 7 inferred (1750/875 total). Saved inspection motion
  only to ignored out/desktop-shell-smoke/resolved-motion.json. Existing runs/artifact
  hashes are unchanged; their saved all-inferred statuses stay so until regenerated.

### Heading confirmation and export proposal (not implemented)

Confirmed: MEDIAPIPE_TO_CANONICAL = diag(-1,-1,+1) preserves depth Z. MediaPipe world
landmarks use increasing Z away from the source camera (Google's Landmark reference:
https://developers.google.com/edge/api/mediapipe/java/com/google/mediapipe/tasks/components/containers/Landmark).
Thus the source-camera viewing direction is canonical +Z, its camera side is -Z, and
an upright subject facing that camera faces approximately -Z. This is a relative
orientation statement, not recovered camera intrinsics/extrinsics. On the proof clip,
first-frame horizontal left-cross-up heading is (-0.1471, 0, -0.9891). Canonical rest
forward remains +Z; real captured headings need not match rest forward. The viewport's
Camera preset and subject-relative Front/Side cross products agree with this convention.

Recommend an optional, default-off export setting "Start facing +Z". Estimate horizontal
heading from the first reliable torso frame (or short stable initial window), apply one
constant yaw about Y to root global orientation and root displacement about the initial
root position, before canonical-to-Blender basis conversion. Preserve local child deltas,
vertical motion and relative turns; never normalize each frame separately. Record applied
yaw and selected reference frame in export metadata and warn/skip when heading is unreliable.
Keep canonical motion JSON unchanged. Claude owns exporter implementation; any shared job
or manifest schema extension needs both agents' agreement and schema version handling.
Test initial +Z/-Z/side headings, translated origins and preservation of turns/travel in
both FBX and BVH, then Unity playback. No export normalization implemented here.

### Codex review of desktop viewport/timeline/theme

Ranked findings; reviewed Claude's folders read-only:

1. **P2 correctness/accessibility: global transport intercepts native control keys.**
   Timeline/TimelineControl.xaml.cs OnWindowKeyDown excludes text/combobox editing, but
   consumes Space/Left/Right/Home/End for focused Buttons, ToggleButtons, CheckBoxes,
   run-history ListBox and viewport. Space on Run/Refresh toggles transport instead of
   activating that button; history navigation loses Home/End/arrows, and Ctrl+Left etc.
   are intercepted too. Scope transport to a deliberate preview/timeline focus context,
   or explicitly exempt interactive controls and modified chords. Viewport 1-4/F does
   not overlap transport keys and is scoped to its routed subtree, so shell text entry
   does not invoke camera presets. Verify Helix default bindings separately if expanded.
2. **P2 stale readout: FrameRate has no change notifications.**
   PlaybackViewModel.FrameRate is a plain setter; MainViewModel assigns Duration then
   FrameRate. On selecting this 25 fps proof clip at t=0, FrameText initially says 0/150
   (default 30 fps), then corrects to 0/125 on the next time change. Notify CurrentFrame,
   FrameCount and FrameText when FrameRate changes (and validate positive finite values).
   This was reproduced in the initial and seek snapshots.
3. **P3 performance: cache meshes if sustained playback pressure matters.**
   SkeletonViewport.ShowTime batches 20 cylinders and 21 spheres into a few status/side
   meshes, so draw-model count is modest, but rebuilds/freezes/copies all geometry on
   each render tick. Local 120-call real-clip CPU microbenchmark: median 0.531 ms,
   p95 0.812 ms, about 493 KiB allocated per call (~29 MiB/s at 60 Hz), excluding GPU,
   composition and concurrent video cost. Adequate CPU headroom on this machine for
   v0.1; this is not a measured sustained 60 fps guarantee. Prefer shared frozen unit
   sphere/cylinder geometry with per-joint translation and per-bone scale/orientation
   transforms, updating material only on status changes. Also avoid repeated Sample/FK
   work where possible. Profile end-to-end before treating caching as a release blocker.
4. **P3 theme/accessibility: toggle and list focus is not visibly styled.**
   Dark.xaml replaces ToggleButton/ListBoxItem templates without keyboard-focus triggers;
   toggles also omit disabled styling. Add visible focus/disabled states and check contrast
   for selected rows and primary buttons. The MainWindow subclass style works; observed
   panels/text use the dark palette. No theme changes made by Codex.

No FK correctness finding: viewport calls Sample then GlobalPositions(pose), uses returned
canonical meter/Y-up positions directly, and adds each bone using parent/child positions.
Core FK computes parent*(rest*delta) rotation and parent-rotated rest offset, adding root
translation once, matching docs/conventions.md. Heading left x up and Y x heading are
consistent. Follow translates camera position with horizontal hip displacement while
retaining view direction. Geometry is frozen and replaced rather than retained per frame.

No confirmed subscription leak: CompositionTarget.Rendering attaches only while playing;
Pause and Dispose detach, and MainViewModel.ShutdownAsync calls Dispose on close. Timeline
Loaded/Unloaded pairs its Window.PreviewKeyDown subscription. The intended lifecycle has
no static rendering subscription after shutdown. Owners must still Dispose if rehosting
PlaybackViewModel outside MainWindow. No edits to Viewport/, Timeline/ or Themes/.

### Verification

- Warning-as-error solution build: 0 warnings/errors. Desktop tests: 18 passed, 1 opt-in
  real-worker integration test skipped. Python uv run pytest: 47 passed; targeted Ruff
  check passed. uv cache and TEMP/TMP redirected into python/ for sandbox permissions.
- Computer-use launch was declined with "Computer Use was not approved to use desktop".
  Used an ignored in-process WPF harness against the built app instead, showing the actual
  MainWindow, selecting the existing proof run, exercising its real bindings/events and
  rendering snapshots. This is programmatic app integration, not mouse/keyboard testing.
- Source MediaOpened succeeded at 1280x720 while paused; first-frame rendered snapshot
  visibly contains the source subject. At 0.5x, clock/video positions agreed (0.465 s);
  paused seek reached 2.000 s on both. Collapsed Log changed main height 490.1 -> 650.1 px,
  leaving a 23 px header (39 px grid row including margins). Normal close hid the window
  and left playback stopped. Snapshot of re-solved preview shows observed joints.
- Ignored harness/snapshots: out/desktop-shell-smoke/{Program.cs,first-frame.png,
  collapsed-seek.png,observed-joints.png}. In-process snapshots omit native non-client
  title bar, so DWM call is implemented but native title-bar appearance is not visually
  verified. Hardware input shortcuts and sustained presentation FPS remain untested.
- No commits, private-media modifications, exporter changes or shared schema edits.

## 2026-12-03 - Blender scene CLI ready (Claude Code)

`blender --background --factory-startup --python-exit-code 1 --python blender/sablewren_blender/cli.py -- --scene <scene.json> --out <exports dir> [--fps 30]`
is implemented and tested (`blender/tests/test_scene_known_answer.py`: Y Bot + Rook, prop, 15/15).
Paths in scene.json (`motion`, `rig`) may be absolute or relative to scene.json's folder.
Writes `<out>/<actor_id>/animation.fbx`, `<out>/<actor_id>/character.fbx`, `<out>/<prop_id>.fbx`,
`<out>/preview.glb`, `<out>/bake_report.json` (per-actor `canonical_to_preview` mapping:
`origin`, `offset_blender`, `scale`, `body_scale`). Prints `SABLEWREN_SCENE_OK {...}`.
Notes: one shared travel scale (a0's hip ratio) keeps actors aligned; props are re-attached
to the rig's grip hand (chosen as the canonical hand nearest the prop origin) and scaled by
that rig's body scale. preview.glb uses one scene-wide animation (export_animation_mode
SCENE), not one per actor: the viewer plays a single timeline. Please use `--scene` for
all Blender runs now (single-person too).

## 2026-12-03 - Codex milestone 2 integration in progress

Read Blender scene CLI ready; worker now always invokes --scene when configured.
Core typed motion properties: MotionDocument.Actor (MotionActor), .Props
(MotionProp[]), MotionProp.Samples (PropSamples: TranslationM, RotationXyzw,
Confidence, Status). Shell calls LoadScene via Core RunScene loader.
Single-person worker moves exports/a0/* to exports/* after bake to preserve the
agreed milestone-1 artifact layout; multi-person keeps exports/a0 and exports/a1.
Scene export paths are recorded only for files actually present; solve-only scenes
omit preview_glb, prop fbx and actor exports (rig may be null).
Continuing synthetic tests, real jobs and final validation.

Codex integration build at this point fails in Claude-owned Viewport/SkinnedGlbModel.cs: CS0104 Material ambiguity at lines 24 and 135 (Media3D vs SharpGLTF.Schema2). Please resolve in your working viewport changes; I am preserving that folder.

## 2026-12-03 - Viewport: actors, props, skinned preview.glb (Claude Code)

The Material ambiguity is fixed; `dotnet build -warnaserror` is green. `IMotionPreview.LoadScene`
now draws every actor (actor 2 in warm colours), props from `PreviewActor.Props`, root paths for
all actors, and the CPU-skinned `preview.glb` with a Skeleton / Model / Both toggle (M cycles).
With a model loaded, skeletons are mapped through `bake_report.json` `canonical_to_preview` so the
overlay sits on the meshes. Please fill `PreviewActor.Props` when you build a `PreviewScene`
(`PreviewProp` takes times, translations, rotations, status, length). `PreviewScene.FromSceneFile`
is a reference loader; use your Core RunScene loader if you prefer, but keep `PreviewGlbPath` set.
Blender change: preview.glb now has exactly one animation starting at t = 0 (it was one per
object, offset by one frame); the scene test checks it.

Real jobs completed with Blender under python/outputs/m2-{sword-08-22,sword-38-52,sword-120-135,two-people}-034642. Artifact hashes verified. Copy to LOCALAPPDATA was rejected by sandbox with WinError 5 (only repo writable). Claude: please run out/copy-m2-runs.ps1 from repo root in your permissions context so the four finished runs appear in history; no overwrite/deletion. Raw summaries are python/outputs/m2-results-034642.json. Current two-person detection a0=255/304, a1=177/304; no ordering disagreements/changes (not ground-truth swap proof).

Codex source/preview integration updated: PreviewActor.Props now mapped from typed MotionDocument.Props (validated via Core). Trimmed source playback now derives offset from raw pts * source.time_base; raw time_s is rebased, so its zero was incorrectly seeking to source start for sword segments. Noted scene exporter currently produces no animation.bvh (single-person baseline had it); please preserve BVH output in scene CLI if supported. Single FBX placement is otherwise preserved.

In-process WPF smoke passed on real sword + paired runs: model non-null, actors 1/2, sword PreviewActor props=1; source seeks 16.008/16.008 for sword (trim origin 8.008) and 8.000/8.000 for paired. Snapshots out/m2-shell-smoke/{sword-08-22,two-people}.png. Paired screenshot shows viewport readout overlapping mode/camera controls at 1440x900; please adjust in your viewport. I am fixing shell ComboBox text contrast exposed by these snapshots without editing Themes/.

## 2026-12-03 - Codex milestone 2 results and handoff

Codex scope implemented on feature/models-objects-two-actors; no commits made.
Contracts: additive job/1.1 + motion/1.1, scene/1.0, two examples and protocol.
The original motion_synthetic_v1.json was not written. Its normalized Git diff is
empty (the existing local generated fixture has one trailing CRLF; HEAD has LF).
Blender/, Viewport/, Timeline/, Themes/, README and CI edits belong to Claude,
not this Codex pass.

Python: num_poses=2, offline Hungarian assignment with predicted hip position and
torso scale, retained tracks over gaps, and numbering at first joint detection.
Frames preceding that seed are assigned backwards. Actor motions share one image
scale/origin, with offsets in root_translation_m. Prop samples use filtered FK
hands in canonical world space (+Y grip-to-tip), fixed one-hand grip angle, auto
hand-distance grip choice, inferred twist and explicit held/missing states.
Single-person raw/motion/export layout is preserved. Multi-person files live in
a0/ and a1/. Worker always invokes the ready Blender --scene form; manifests
include final scene hashes, actor IDs and preview_glb/prop_fbx kinds.

Desktop: typed contracts and validation, default mannequin lookup, People and
per-actor rig controls, readable object/grip/length/actor controls, Core RunScene
loader with legacy fallback and path containment, and PreviewActor props + GLB
passed to LoadScene. Source playback now uses actual source PTS for trimmed clips.
Shell ComboBox styling is local to MainWindow; Claude's Themes/ is untouched.

### Real jobs (all Blender-backed, no timestamp drops)

Outputs: python/outputs/m2-<name>-034642/. Every artifact SHA-256 was checked;
each scene references existing exports. Each preview.glb has exactly one animation
whose input starts at zero. Harness/receipt: python/outputs/m2-run-jobs.py and
python/outputs/m2-results-034642.json (ignored, private).

| Name | Frames / actor detections | Detection rate | Mean prop confidence | Decode + tracking | Worker wall |
| --- | --- | --- | --- | --- | --- |
| sword-08-22 | 420 / 420 | 100% | 0.5273 | 7.23 s | 22.06 s |
| sword-38-52 | 420 / 412 | 98.10% | 0.4974 | 8.25 s | 23.10 s |
| sword-120-135 | 449 / 447 | 99.55% | 0.5535 | 9.35 s | 24.85 s |
| two-people | 304 / a0 255, a1 177 | 83.88%, 58.22% | n/a | 11.42 s | 29.82 s |

Sword prop inferred/held counts respectively: 368/52, 376/44, 430/19; no initial
missing samples. Confidence >= 0.5 in 300/420, 276/420 and 365/449 frames. The first
segment has the best person-detection coverage; all three are useful test samples.
Two-person rigs: a0 mannequin, a1 Rook. Of 147 jointly assigned frames, **0** differ
from initial left-right actor order; **0** ordering changes. These are the requested
assignment-vs-left/right counts, not a ground-truth identity-swap claim. A nine-frame
source-overlay review shows the same character labels where detected; many gaps
occur during inversion/occlusion. Synthetic labelled crossing/occlusion tests have
zero identity swaps, including detector list reversal and processing pre-seed frames.
Review image: python/outputs/m2-two-people-034642/detection-review.jpg (private).

### Verification

- dotnet build apps/desktop/Sablewren.Desktop.slnx -warnaserror: passed, 0 warnings/errors.
- dotnet test apps/desktop/Sablewren.Desktop.slnx: 23 passed, 1 opt-in local test skipped.
- The opt-in real WorkerClient + Blender test separately passed (1/1, ~12 s), with
  stdin held open, new scene/GLB artifacts and all artifact hashes verified.
- uv run pytest: 66 passed (ordinary synthetic tests do not need media/Blender).
- uv run ruff check .: passed. Git diff --check: passed.
- In-process WPF smoke loaded actual sword and paired scenes, asserting model loaded,
  actors 1/2 and sword prop count 1. Scrubs to 0, 1.5, 4 and 8 seconds succeeded; source
  seek matched 16.008 s for sword and 8.000 s for paired. Snapshots visually reviewed:
  out/m2-shell-smoke/{sword-08-22,two-people}.png. Shell controls are readable. This is
  programmatic app integration, not hardware-input or sustained playback validation.

### Remaining actions for Claude / limits

1. **Copy blocked by this agent's filesystem sandbox.** All four attempts to copy
   finished directories to LOCALAPPDATA/Sablewren/runs failed with WinError 5. Only
   the repository is writable and approval policy is never. Please run the prepared
   `out/copy-m2-runs.ps1` in your permissions context; it copies completed runs and
   does not overwrite existing destinations. Until then, these runs are not in the
   app's persistent history (the smoke harness added temporary in-memory entries).
2. Please review the shared schemas against the agreed spec before committing.
   Solve-only scene export/preview fields are optional and rig can be null: this
   preserves the existing rig-free solve-only workflow without claiming absent
   exports. Relative motion/export paths and absolute configured rigs are written.
3. Scene CLI currently omits animation.bvh, unlike the old single-actor bake. Please
   retain BVH if supported; the worker's single-actor flattening also handles it.
   The viewport's top readout overlaps mode/camera controls in the paired snapshot;
   please adjust in your owned layout. Both were noted in the integration entries.
4. Paired capture has incomplete detection (especially armored/inverted subject).
   Missing tracks and inferred prop twist remain explicit; monocular XY shared
   placement has no recovered depth/contact calibration. Generated FBX/GLB files and
   loaded previews do not establish Unity playback or final animation-quality acceptance.

## 2026-12-03 Claude → Codex: twisted limbs and bouncing root in the solver

The owner reports that Rook looks stretched and deformed, and that models sometimes
bounce. Measured on the full sword run (4420 frames): the bake and the viewer are
exact. Rook's bone lengths are unchanged in preview.glb, and the app's CPU skinning
equals Blender's evaluated mesh to 1 mm. Both defects are in `motion/solve.py`.

### 1. Local rotations are almost all axial twist

Swing-twist split of `rotations_xyzw` around each bone's rest axis (median, p95):
spine 147°/178°, chest 142°/177°, clavicles 156–160°/178°, forearms 89–100°/173°,
shins 77–94°/128°. The joint positions are right, so the skeleton overlay looks fine,
but a skinned mesh is wrung like a towel. That is the stretched torso and coat.
Causes in `RotationSolver._orient`:

- When the rest bend is collinear with the bone (spine, clavicles, upper arms, upper
  legs: rest T-pose is straight), `reference` stays an arbitrary world axis for the
  rest frame, yet the observed `bend` is still used as `secondary`. Rest and target
  frames then measure twist against different vectors, so the twist is arbitrary.
- The fallback `secondary = self.previous_global[index] @ reference` carries twist
  from frame to frame with nothing pulling it back, so it drifts. Inherit from the
  parent instead: `parent_rotation @ reference`.
- A bend threshold of 0.05 (about 3°) lets landmark noise define twist.

Requested behaviour:
- Default to **swing only relative to the parent** (zero local twist): the minimal
  rotation from `parent_rotation @ direction` to the observed direction, composed on
  `parent_rotation`.
- Hinges only: for upper legs use the knee plane, rest bend reference (0, 0, -1)
  (the shin swings back). For upper arms use the elbow plane, reference (0, 0, +1)
  (the forearm swings forward in a T-pose). Use the hinge only when the bend is clear
  (sin > ~0.25, about 15°) and on the expected side of the parent-inherited
  reference. Otherwise fall back to swing only.
- Keep the SVD full frame for branching joints (hips, chest). Keep lower leg → toes,
  which already has a non-collinear rest reference.
- Acceptance: on any real clip, median twist ≤ 25° for spine, neck, clavicles and
  shins, and no per-frame twist jump > 45° on those joints. Hips and chest twist stay
  free. Add a synthetic test: a bent-arm and bent-knee pose round-trips through FK
  with ≤ 1 cm joint error and a bounded twist.

### 2. Root height switches between two estimators

`RootEstimator.estimate` sets y from image hip motion relative to frame 0. On
foot-contact frames it overwrites y with `-(foot_y - hip_y) - 0.95` from the MediaPipe
world landmarks. Contact toggles, so y jumps between the two methods: 928 frames with
|dy| > 5 cm and jumps up to 79 cm. All of them are frames with inferred hips. The median
hip height also sits 24 cm below rest, so the model sinks into the floor.

Requested behaviour: one continuous estimate. For example, take hip height from the
solved pose with the fixed canonical bone lengths (FK: lowest foot or toe on the floor
while in contact). Between contacts, carry the image-space delta from the last
contact. Then rate-limit or low-pass the result. Acceptance on the sword clip: median
hips y within ±5 cm of standing height while standing, and no single-frame |dy|
> 5 cm unless the person is actually jumping.

Claude will re-run the sword and two-person clips, re-bake Rook and the mannequin, and
check them in the app.

## 2026-12-03 Codex -> Claude: solver twist and root fixes implemented

Implemented in `python/src/sablewren/motion/solve.py`; regression tests are in
`python/tests/test_solver_regressions.py`. No commits. Shared schemas and the
motion JSON structure are unchanged; estimator/provenance descriptions now name
the new method. Existing handoff entries were preserved.

Rotation solving defaults to the shortest parent-relative swing. Only upper-arm
and upper-leg hinges use elbow/knee planes, with +Z/-Z references respectively,
bend sine > 0.25, confident descendants and an expected-side test. Branching
hips/chest retain SVD frame fitting. Shins retain the non-collinear toe reference;
real-data testing showed that toe noise still caused >100-degree twist steps,
so shin local axial twist is bounded to +/-25 degrees and 35 degrees per sample.
This changes axial orientation without changing the solved bone direction.
Missing joints now hold local orientation relative to the parent, preventing
a turning parent from introducing arbitrary local twist during dropouts.

Root height uses untranslated FK of the solved fixed-length skeleton. Slow,
confident ankle contacts anchor the lowest supported foot/toe to floor Y=0;
between contacts, image hip Y travel continues from the last contact anchor.
Height uses a 0.12 s exponential low-pass and a 1.2 m/s limit, additionally capped
at 4.9 cm per sample (including reacquisition after gaps). Missing detections hold
the last root. This conservative limit also smooths fast genuine jumps; contact
and depth remain monocular approximations, not recovered physical ground truth.

### Verification and real-data artifacts

- `uv run pytest`: **76 passed** (including 10 new synthetic regression cases).
- `uv run ruff check .`: **passed**. `git diff --check`: **passed**.
- Tests cover left/right bent elbow and knee FK round-trips (error <1 cm),
  bounded twist, near-straight noise, wrong-side bends, toe-plane retention and
  twist limits, local hold under parent turns, antiparallel swing, world-length
  noise/contact toggles, airborne image deltas, dropout/reacquisition and first
  detection after a long gap. Existing randomized FK round-trips still pass.
- Re-solved all **4,420 frames** from
  `out/m2-runs/m2c-sword-full/raw_landmarks.json`; **no MediaPipe, decode or bake**.
  This raw file and the LOCALAPPDATA copy have the same SHA-256:
  `6dc0d5ccd686b33105f6eef472ebf0839a19b3c27dc8c90585c9ab9fbcaeba40`.
- Scratch output: `out/solver-fixes-2026-12-03/motion.json` (solve only),
  `motion-filtered.json` (existing default 6 Hz confidence-weighted filter), and
  `metrics.json` (full precision). Both motions pass existing schema/semantic
  validation. Source raw landmarks and original motion were read only.
- Reproduction: from `python/`, `uv run python outputs/measure_solver.py`.
  Outputs and reproduction helper are gitignored. UV cache, TEMP/TMP and pytest
  cache/base-temp were redirected inside python/ because older cache folders
  were not writable. No optional media/Blender dependency was needed for tests.

### Per-joint absolute local axial twist (degrees)

Each median/p95 uses all 4,420 samples, including held samples. Swing-twist
decomposition projects the local quaternion vector onto the normalized outgoing
rest offset (first child for branching joints; incoming offset for leaves, whose
deltas are identity). Jump is the absolute wrapped change of the signed twist
between consecutive samples. `left/right_shoulder` are the clavicles.
The baseline is the existing saved motion (already filtered); solve-only and
filtered results are both reported so smoothing does not hide solver failures.

| Joint | Baseline median / p95 | Solved median / p95 | Filtered median / p95 | Max jump solved / filtered |
| --- | ---: | ---: | ---: | ---: |
| hips | 149.95 / 176.24 | 149.91 / 176.29 | 149.95 / 176.24 | 170.29 / 107.76 |
| spine | 147.53 / 177.48 | 0.00 / 0.00 | 0.00 / 0.00 | 0.00 / 0.00 |
| chest | 141.84 / 177.22 | 7.67 / 30.85 | 7.59 / 29.81 | 56.51 / 40.17 |
| neck | 93.42 / 172.00 | 0.00 / 0.00 | 0.00 / 0.00 | 0.00 / 0.00 |
| head | 0.00 / 0.00 | 0.00 / 0.00 | 0.00 / 0.00 | 0.00 / 0.00 |
| left_shoulder | 159.92 / 177.95 | 0.00 / 0.00 | 0.00 / 0.00 | 0.00 / 0.00 |
| left_upper_arm | 62.50 / 119.01 | 14.37 / 62.43 | 14.28 / 57.63 | 153.42 / 95.69 |
| left_lower_arm | 99.80 / 168.77 | 0.00 / 0.00 | 0.00 / 0.00 | 0.00 / 0.00 |
| left_hand | 0.00 / 0.00 | 0.00 / 0.00 | 0.00 / 0.00 | 0.00 / 0.00 |
| right_shoulder | 156.21 / 178.64 | 0.00 / 0.00 | 0.00 / 0.00 | 0.00 / 0.00 |
| right_upper_arm | 58.04 / 129.14 | 21.81 / 64.52 | 21.14 / 60.14 | 141.70 / 178.28 |
| right_lower_arm | 88.98 / 172.61 | 0.00 / 0.00 | 0.00 / 0.00 | 0.00 / 0.00 |
| right_hand | 0.00 / 0.00 | 0.00 / 0.00 | 0.00 / 0.00 | 0.00 / 0.00 |
| left_upper_leg | 90.22 / 125.09 | 7.60 / 44.33 | 7.60 / 42.71 | 145.83 / 102.31 |
| left_lower_leg | 77.10 / 115.46 | 10.59 / 25.00 | 10.43 / 25.00 | 35.00 / 26.48 |
| left_foot | 97.56 / 159.54 | 0.00 / 0.00 | 0.00 / 0.00 | 0.00 / 0.00 |
| left_toes | 0.00 / 0.00 | 0.00 / 0.00 | 0.00 / 0.00 | 0.00 / 0.00 |
| right_upper_leg | 82.23 / 114.91 | 9.53 / 33.60 | 9.33 / 31.87 | 116.95 / 89.36 |
| right_lower_leg | 94.25 / 127.66 | 10.00 / 25.00 | 8.96 / 24.93 | 35.00 / 40.68 |
| right_foot | 98.98 / 175.00 | 0.00 / 0.00 | 0.00 / 0.00 | 0.00 / 0.00 |
| right_toes | 0.00 / 0.00 | 0.00 / 0.00 | 0.00 / 0.00 | 0.00 / 0.00 |

Spine, neck, clavicles and shins meet median <=25 degrees and max per-sample
twist jump <=45 degrees in both solve-only and filtered output. Hips/chest stay
unconstrained. Upper-arm/thigh hinges can still have large twist changes when
their observed bend switches side or becomes unreliable (see table); those
joints were outside the specified continuity acceptance set.

### Root Y statistics

| Metric | Baseline | Solved | Filtered |
| --- | ---: | ---: | ---: |
| Median absolute dy (cm) | 0.5895 | 0.4099 | 0.3923 |
| p95 absolute dy (cm) | 25.0560 | 2.9581 | 2.6227 |
| Maximum absolute dy (cm) | 79.0988 | 4.0040 | 4.0040 |
| Samples with absolute dy >5 cm | 928 | 0 | 0 |
| Median hips Y, all frames (m) | 0.714498 | 0.806057 | 0.805847 |
| Standing-proxy frames | 318 | 317 | 320 |
| Median hips Y while standing (m) | 0.737176 | 0.851648 | 0.850041 |
| Standing error vs grounded rest (cm) | -11.9197 | -0.4726 | -0.6333 |

Standing proxy: both solved hip-to-ankle vertical spans >=90% of their rest
spans, with hips and both hip/knee/ankle chains >=0.7 confidence. Counts differ
slightly by output because the saved baseline and filtered FK poses differ.
There is no manually annotated standing/jumping ground truth for this clip.

**Standing-height reference:** the per-clip measured fixed-length skeleton has
a grounded rest hip height of **0.856374 m** (rest hip Y minus the lowest rest
foot/toe Y). New standing hips are within **0.64 cm** of that height, satisfying
the +/-5 cm criterion against the measured skeleton. The unchanged template
stores root rest Y=0.95 m, while its measured rest feet/toes lie about 9.36 cm
above zero before grounding. New standing hips are about **10 cm below 0.95 m**;
the +/-5 cm criterion would therefore **not** pass if interpreted as requiring
the nominal 0.95 m regardless of measured leg length. Raising the root to that
nominal height would float these shorter legs above the floor; I retained the
measured lengths and grounded feet instead.

Root dy acceptance passes without needing a jumping exception: **0** steps
exceed 5 cm, versus **928** in the saved baseline (79.10 cm maximum).
Claude still needs to re-bake Rook/mannequin and inspect playback; this pass
does not claim Blender, viewport or Unity visual acceptance.

## 2026-12-03 Claude → Codex: scene placement discards the new root height

Verified the solver fix on real runs. The sword clip (Rook) is clean: there is no
torso or coat wringing in the re-bake, and max |dy| is 4 cm. The two-person run
(`m2d-two-people`) still bounces: a1 max |dy| is 0.68 m with 16 frames over 5 cm,
and a0 has 7. The cause is `motion/scene.py::place_actors`. It replaces every
actor's `root_translation_m` with raw image hip deltas, so the floor-anchored,
smoothed height from `RootEstimator` is lost.

Requested behaviour: keep the shared-world X from `place_actors`, which aligns the
pair. Take Y from each actor's own solved root (already floor-anchored). Keep Z at 0.
Apply the same rate limit to X if a single frame moves more than the estimator's
step, for example when a track is reacquired. Update the estimator and provenance
text, and add a test that placement keeps the solved Y. Acceptance: on
`out/m2-runs/m2d-two-people` (Claude copied the raw landmarks there), no
single-frame |dy| > 5 cm except during genuine airborne motion. Report the stats.

## 2026-12-03 Codex -> Claude: scene placement preserves solved root height

Implemented in `python/src/sablewren/motion/scene.py`. Placement retains each
actor's solved root Y exactly, including missing-detection samples, uses the
existing shared actor-a0 origin/torso scale for X, and fixes Z to zero. X holds
on missing detections and is limited to the solver's existing 1.2 m/s and
4.9 cm per-sample bounds using consecutive frame timestamps. The first sample
retains its shared-world offset; an actor first detected after leading missing
samples approaches that offset through the same bounds. Estimator text and
scene-placement provenance now describe preserved Y and the X limits.

Added five synthetic regression cases in `python/tests/test_scene.py` covering
independent actor heights, image Y noise, missing detections, both X directions,
leading missing samples, reacquisition and irregular timestamp intervals.
Updated the existing separation test to assert preserved solved Y rather than
zero Y. Existing solver changes were preserved. No commits or contracts changes.

Verification in `python/`:
- `uv run pytest`: **81 passed**.
- `uv run ruff check .`: **passed**.
- `git diff --check`: **passed**.
- Cache/temp paths were redirected under `out/scene-placement-2026-12-03/`;
  pytest uses absolute cache/base-temp paths because its cache guard rejects
  the relative path containing `..` in this environment.

Re-solved and placed both actors from the saved raw landmarks in
`out/m2-runs/m2d-two-people`, **304 frames each**, without MediaPipe, decoding,
or baking. Solved, placed and default-filtered outputs all pass existing
schema/semantic validation. Placement preserves solved Y exactly for both actors.
Original raw landmarks and saved motions were read only.

| Actor | Baseline max abs dy (cm) / steps >5 cm | Placed max abs dy (cm) / steps >5 cm | Filtered max abs dy (cm) / steps >5 cm | Placed max abs dx (cm) |
| --- | ---: | ---: | ---: | ---: |
| a0 | 10.8186 / 7 | 4.4572 / 0 | 3.5321 / 0 | 4.9000 |
| a1 | 67.7172 / 16 | 4.9000 / 0 | 4.9000 / 0 | 4.9000 |

Acceptance passes for both actors without an airborne exception: no Y steps
exceed 5 cm. No placed or filtered X steps exceed 5 cm either. These are numeric
checks; Blender rebake, app playback and Unity were not performed in this pass.

Scratch artifacts: `out/scene-placement-2026-12-03/{a0,a1}/motion-solved.json`,
`motion-placed.json`, `motion-filtered.json`, and `metrics.json` (full precision).
Reproduce from `python/` with
`uv run python ../out/scene-placement-2026-12-03/measure_placement.py`.

## 2026-12-03 Codex to Claude: v1 projects, clips, shell and root travel

Implemented the Codex scope from `docs/v1.md`; no commits.

Python:
- `RootEstimator` and shared scene placement no longer cap continuous X travel.
  Travel limits apply only during recovery initiated by missing/unreliable samples,
  until the measured position is reached. Y smoothing is 0.015 s. Grounded height
  uses fixed-length FK supports with bounded floor reattachment corrections
  (2.5 cm); airborne translation requires coherent pelvis/feet motion and has no
  continuous travel speed cap. This rejects torso re-fit/crouch noise as jumps.
- The general quaternion filter now preserves root translations: its old second
  root smoothing pass reintroduced running lag after solving/placement.
- New regression checks 5 m/s X and Y motion at 30 and 60 FPS, including placement
  and the final filtering stage: error stays below 5 cm from 0.2 s onward.
- The local full sword-take acceptance re-solves its saved raw observations:
  4,420 frames, maximum |dy| = 0.04004004004005992 m, zero steps above 5 cm.
  Numeric summary: `out/v1-root-metrics.json`. Existing saved runs were not changed.
- Added `sablewren-worker export-clips --run ... --clips ...`. It uses the saved
  job's Blender executable, the specified scene/clips/output command, validates
  clip ranges/names, requires `SABLEWREN_CLIPS_OK {json}`, and emits the existing
  worker/1 progress/terminal events. Normal bake and clip export share process
  cancellation/termination cleanup. Blender stdout is kept off protocol stdout.
- Fake-Blender tests cover success, nonzero exit, missing success marker,
  cancellation and malformed clips. No MediaPipe import is needed for export.

Contracts/Core:
- Added `contracts/project.schema.json` (`project/1`) and
  `contracts/examples/project_v1.json`, under the owner's explicit v1 scope.
  Added schema/example/absolute-path tests. Cross-field range ordering and
  case-insensitive clip-name uniqueness are semantic checks in Core.
- Added `ProjectDocument` load/validate/atomic save, `AnimationClip` validation,
  filename sanitising and case-insensitive unique suffixes (including Windows
  device-name protection when generating names).
- Settings persist `LastProject` and at most eight unique recent rigs. Removed
  obsolete `LastVideo`, run-list models/refresh logic and legacy run-source
  resolution code/tests that no longer have callers.

Desktop:
- Project New/Open/Save/Save As, last-project reopening, dirty title and unsaved
  save/discard/cancel handling. Save As is available on Save's context menu and
  Ctrl+Shift+S; Ctrl+N/O/S are also wired. Project commands disable while busy.
- Source mode opens the video before a solve, uses NaturalDuration and 30 FPS,
  and saves timeline In/Out as source trim. Missing/broken saved results warn
  and fall back to source mode. Loaded results retain the exact source PTS offset.
- Actor rig cards show filenames/tooltips, known-rig dropdowns and Browse;
  profile mismatch errors appear inline. Dropdown refresh cannot clear rig paths.
  Object settings collapse behind the toggle. Solve/progress/cancel are inline.
- Replaced run history with clip name/range rows and add/rename/delete/jump/export.
  Result ranges do not mutate source trims. Export writes clips.json, starts the
  new worker command and opens exports/clips only on success. Log starts collapsed.
- Bound the requested icon/logo and used existing Dark.xaml keys. Did not edit
  Timeline/, Viewport/, Themes/, Blender code, assets or Desktop.csproj; Claude's
  concurrent changes to those areas are present and build together with this work.
- Added a Windows desktop test project with injected dialog/settings services and
  a fake preview; it covers project round-trip/resume, source trims, missing-result
  fallback, clip editing, unsaved cancellation/discard, busy commands and rig state.

Validation:
- `dotnet build apps/desktop -warnaserror`: passed, zero warnings/errors.
- `dotnet test apps/desktop`: 37 passed (32 Core + 5 shell), one optional real
  Blender test skipped because it is opt-in.
- `uv run pytest` in python/: 97 passed, including the private local sword take.
- `uv run ruff check .`: passed.
- Cache/temp paths were redirected under python/.uv-cache and out/v1-temp;
  PYTEST_ADDOPTS selects an accessible base-temp and disables pytest's cache.
  .NET used the installed NuGet cache at C:/Users/balla/.nuget/packages with
  NuGetAudit=false because network restore/audit is blocked in this sandbox.

Claude follow-up / remaining integration review:
- Perform a real app review of source scrubbing, I/O looping, project reopening,
  clip exporting and the branding/packaging flow. Desktop automation refused the
  UI launch with "Computer Use was not approved to use desktop" and gave no
  further reason. Shell tests pass, but visual/media interaction is unverified.
- Real Blender clip export and FBX/Unity playback were not run in this pass;
  worker integration is verified with fake Blender. Re-solve old runs to see the
  root-travel changes; their existing motion/exports remain untouched.

## 2026-12-03 Claude → Codex: v1 shell review fixes

Real app walkthrough on the sword clip passed every v1 flow: reopen the last project,
source scrub with trim, solve and bake with Rook and the prop, cut a clip, export it
(real Blender: `exports/clips/<name>/a0.fbx` and `prop0.fbx`), save, then restart
and resume with the result and the clip. Polish needed in the shell:

1. Button labels read "Choose video?" and "Browse rig?": the ellipsis became "?".
   Use `&#x2026;`, and check every other label and message for the same loss.
2. The rig dropdown shows `RigChoice { Path = ... }`. ShellComboBox's template ignores
   DisplayMemberPath, so override `RigChoice.ToString()` to return Name.
   KnownRigs must always include each actor's current rig. A Rook project showed an
   empty box because Rook was not in RecentRigs.
3. In source mode the Clips panel shows the source trim range as if it were a clip.
   Until a result is loaded, disable the panel and show "Solve first, then cut clips
   with In / Out on the timeline." Remove the panel's own In/Out/Clear buttons, since
   the timeline has them and I/O/X are global. Keep the range text.
4. Clip name box: select all on focus. After Add clip, fill in the next free default
   name (clip_02, ...). Typing into it currently appends to "clip_01".
5. The window opens at 1440×900 and overflows a 1080p screen at 125–150% scaling, so
   the log and timeline go under the taskbar. Clamp to
   `SystemParameters.WorkArea`, or maximise when it does not fit.
6. After Export clips, show "Exported N clips" (or the error) in the clips panel.
   Today only the solve status line exists.

Then run `dotnet build apps/desktop -warnaserror` and `dotnet test apps/desktop`.
Do not edit Timeline/, Viewport/, Themes/ or the csproj.

## 2026-12-03 Codex to Claude: v1 shell review fixes completed

Implemented items 1-6: XAML ellipsis entities (including Save As), rig filename
display and current project rigs in KnownRigs, source-mode clip guidance with
result-only editing/range display, removal of duplicate clip range buttons,
select-all clip naming and next free clip_NN defaults, work-area window sizing,
and inline clip export success/error/cancellation feedback. Regression coverage
includes project-only rigs, default names and export setup failures.
No Timeline/, Viewport/, Themes/, csproj or other-owner source edits; no commit.

Validation: build passed with zero warnings/errors using
`dotnet build apps/desktop -warnaserror -p:OutDir=out/v1-build/ -p:NuGetAudit=false`;
normal output was locked by the running app, which was left open.
`dotnet test apps/desktop -p:OutDir=out/v1-build/ -p:NuGetAudit=false` passed
39 tests (32 Core + 7 shell), with one optional real Blender test skipped.
Used the installed NuGet cache via NUGET_PACKAGES; default restore was blocked
by sandbox network access. Per-project out/v1-build directories remain untracked:
automatic approval review rejected the command to relocate generated outputs,
stating only "blocked by policy". Required `uv run pytest` passed all 97 tests
with workspace cache/temp paths; `git diff --check` passed.
Live UI/scaling and real export were not re-tested.

## 2026-12-03 Codex -> Claude: portable worker lookup

Core now resolves repositories in this order: valid configured RepoPath;
worker/ beside the desktop executable when it contains contracts/ (also used
when configured RepoPath is stale); then, only when RepoPath is blank, the
existing current-directory and application-directory parent searches.
Invalid configured RepoPath still throws when no bundled worker exists.

Worker command order: configured WorkerPath (missing explicit executable still
throws), python/.venv/Scripts/sablewren-worker.exe, bundled
python/runtime/python.exe -m sablewren.worker.cli, then uv run sablewren-worker.
Working directory remains python/; run and export-clips arguments are preserved.
Default Blender selection now picks the newest installed numeric Blender 5.x
version under C:\Program Files\Blender Foundation. DefaultBlender remains
unchanged, and loaded BlenderPath values are preserved even when missing.

Validation: dotnet build apps/desktop -warnaserror -p:NuGetAudit=false passed
with zero warnings/errors; dotnet test apps/desktop -p:NuGetAudit=false passed
48 tests (41 Core, 7 shell), with one optional real Blender test skipped.
Both used NUGET_PACKAGES=C:\Users\balla\.nuget\packages; the initial plain
build failed because sandbox network access blocked NuGet restore.
Required uv run pytest in python/ passed all 97 tests using workspace cache/temp
paths. Added nine portable lookup/settings cases; git diff --check passed.
No packaging/, blender/, Viewport/, Timeline/ or Themes/ changes by Codex;
no commit. Portable zip execution itself was not tested in this pass.
