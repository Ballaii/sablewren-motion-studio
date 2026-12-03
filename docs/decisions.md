# Decision log

Earlier entries come from the planning notes ([note 05](notes/05%20-%20Development%20Workflow%20and%20Risks.md)).

| Date | Decision | Why |
|------|----------|-----|
| 2026-12-02 | Video import and live webcam recording are core modes. | Notes |
| 2026-12-02 | Preview supports plain rig and imported model; neutral mannequin is the default. | Notes |
| 2026-12-02 | First test uses short owner footage and a rigged mannequin. | Notes |
| 2026-12-03 | Public repo; MIT root, GPL-3.0 `blender/`. | Blender requires GPL-compatible `bpy` scripts; core stays permissive. |
| 2026-12-03 | Milestone 1 = 5-second proof: CLI only, no WPF. | De-risk the motion contract and the FBX→Unity round trip first. |
| 2026-12-03 | Pin Blender 5.x (5.2 LTS) and Unity 6.3 LTS; Blender is an external prerequisite. | Matches installed toolchain; avoids redistributing Blender. |
| 2026-12-03 | Approximate root travel from the start; always labelled approximate. | Owner choice; MediaPipe world landmarks are hip-relative. |
| 2026-12-03 | Constrained rig profile: Mixamo-style T-pose humanoid. | Predictable retarget; arbitrary rigs later with manual mapping. |
| 2026-12-03 | Canonical frame = glTF style (+Y up, +Z forward, +X subject-left), identity rest rotations, T-pose. | Lets the Blender bake compute each bone's pose locally (see `blender/sablewren_blender/retarget.py`). |
| 2026-12-03 | CPU inference baseline; GPU optional. | Runs anywhere; benchmark on owner's NVIDIA machine later. |
| 2026-12-03 | Python 3.12 for the worker, managed by uv. | MediaPipe wheel availability; system Python is 3.14. |
| 2026-12-03 | Test media is local-only; CI uses synthetic fixtures. | Mixamo and owner footage are not redistributable. |
| 2026-12-03 | Desktop UI v0.1: WPF on .NET 10, MVVM (CommunityToolkit.Mvvm), dark tool theme, run + preview scope. | Owner choice; see `docs/desktop-ui.md`. |
| 2026-12-03 | Skeleton-first viewport with HelixToolkit.Wpf 3.1.2; skinned mannequin preview later behind `IMotionPreview`. | Lowest-risk path to a useful preview. |
| 2026-12-03 | Viewport camera presets follow the subject's measured facing; a separate "Camera" view matches the source video. | Real clips face any direction (camera-facing subjects face -Z in canonical space). |
| 2026-12-03 | Milestone 2: up to two actors per video, numbered left to right, one shared world and one travel scale (a0's). | Paired animations need both actors in the same space; see `docs/milestone-2.md`. |
| 2026-12-03 | Object mode = prop solved from the hands (grip + length), exported as its own animated FBX. | Works from body landmarks alone; no object detector needed for a first pass. |
| 2026-12-03 | Model preview = Blender-baked `preview.glb` (one scene-wide clip from t = 0), CPU-skinned in the WPF viewport with SharpGLTF.Runtime. | The app shows exactly what Blender exports; no second retarget implementation in C#. |
| 2026-12-03 | README media are skeleton-only GIFs rendered from `motion.json` (`scripts/render_skeleton_gif.py`). | Test footage and characters are private; skeletons are not. |

## 2026-12-03 v1 scope

- **v1 is the first finished version.** The app is focused on one flow: video → rigs →
  solve and bake → preview → cut clips → export. Spec: [v1.md](v1.md).
- **Projects instead of run history.** A `*.sablewren` project (project/1) stores the
  source, trim, people, rigs, object settings, the result run and the clip list. The app
  reopens the last project. The run history panel is gone.
- **Trimming happens on the timeline.** In/Out (I, O, X) sets the source trim before a
  solve and the clip range after one. Clips export one FBX per actor and prop through a
  Blender `--clips` re-bake. The full take is not re-exported.
- **Root travel follows fast motion.** Rate limits apply only when a track is
  reacquired; continuous tracking gets light smoothing only.
- **Raven icon** from the owner's artwork. The app is installed per user to
  `%LOCALAPPDATA%\Programs\Sablewren` with a desktop shortcut
  (`packaging/windows/publish.ps1`).
