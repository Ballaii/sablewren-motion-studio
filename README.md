# Sablewren Motion Studio

Local-first monocular motion capture for game animation: ordinary video (and later a
webcam take) → body landmarks → canonical skeleton → retarget onto a rigged humanoid →
FBX for Unity Humanoid.

> **Status: phase 1 technical proof.** Nothing here claims production-quality animation.
> Monocular capture has depth, twist, occlusion and root-drift ambiguity; root travel is
> labelled *approximate* everywhere it appears.

## Pipeline

```
video ─► decode (PTS kept) ─► MediaPipe Pose ─► raw_landmarks.json   (immutable)
                                     │
                                     ▼
          canonical solve (fixed bone lengths, local quaternions, approx. root travel)
                                     │
                                     ▼
                     filter ─► motion.json  (contracts/motion.schema.json)
                                     │
                     Blender 5.x headless (GPL adapter, blender/)
                                     ▼
            animation.fbx · character.fbx · animation.bvh ─► Unity 6.3 Humanoid
```

## Repository layout

| Path | What | Owner |
|------|------|-------|
| `contracts/` | Motion, raw-landmark and worker-protocol contracts, canonical skeleton, fixtures | shared |
| `docs/conventions.md` | Units, axes, quaternion and FK rules (normative) | shared |
| `python/` | Decode, tracking, solve, filter, worker CLI, tests | Codex |
| `blender/` | Rig profile, retarget/bake, FBX/BVH export (**GPL-3.0**) | Claude Code |
| `validation/unity/` | Unity Humanoid import and playback check | Codex |
| `apps/desktop/` | WPF desktop app (.NET 10): run jobs, 3D skeleton preview, timeline, run history | Codex + Claude Code |
| `docs/` | Audit, ADRs, acceptance, original planning notes | Claude Code |
| `test_assets/` | Local-only media; only `MANIFEST.md` is tracked | — |

See [AGENTS.md](AGENTS.md) for how the two coding agents share the repo.

## Quick start (Windows)

Prerequisites: [uv](https://docs.astral.sh/uv/), Blender 5.x, Unity 6.3 LTS (for validation).

```powershell
cd python
uv sync
uv run pytest
```

Blender adapter known-answer test (uses a Mixamo-style rig you supply):

```powershell
& "C:\Program Files\Blender Foundation\Blender 5.2\blender.exe" --background --factory-startup --python-exit-code 1 --python blender/tests/test_bake_known_answer.py -- test_assets/models/mannequin.fbx
```

Desktop app:

```powershell
dotnet run --project apps/desktop/src/Sablewren.Desktop
```

Full run instructions live in [python/README.md](python/README.md) and [blender/README.md](blender/README.md).

## Licensing

- Everything outside `blender/` is MIT ([LICENSE](LICENSE)).
- `blender/` contains `bpy` scripts and is GPL-3.0-or-later ([blender/LICENSE](blender/LICENSE)),
  as Blender requires for scripts that use its API. The worker calls it as a separate process.
- Third-party models and media are not redistributed. MediaPipe model files are downloaded
  at setup; check each model's license before commercial use. See [docs/licensing.md](docs/licensing.md).
