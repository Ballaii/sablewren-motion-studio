# Agent guide (Codex and Claude Code)

Two coding agents work in this repo. Read this before changing anything.

## Ownership

| Area | Owner | Notes |
|------|-------|-------|
| `python/` (decode, tracking, solve, filter, worker CLI, tests) | Codex | |
| `validation/unity/` | Codex | Unity 6.3 LTS (6000.3.x) import + Animator playback check |
| `apps/desktop/` (Core library, worker host, shell, view models, tests) | Codex | See `docs/desktop-ui.md` |
| `apps/desktop/src/Sablewren.Desktop/{Viewport,Timeline,Themes}/` | Claude Code | 3D preview, timeline, dark theme |
| `blender/` (rig profile, retarget, bake, FBX/BVH export) | Claude Code | GPL-3.0, see `blender/LICENSE` |
| `docs/`, `.github/`, `packaging/` | Claude Code | |
| `contracts/`, `docs/conventions.md` | **Shared** | Change only with both agents agreeing; bump schema version |

Do not edit another owner's area. If you need a change there, write it in
`docs/handoff.md` under a dated heading.

## Rules

- `docs/conventions.md` is normative: units, axes, quaternion order, FK formula.
- Python: 3.12 (MediaPipe wheels), managed with `uv`. Run `uv run pytest` in `python/`
  before every handoff. CI must stay green without private media or Blender.
- Never commit anything under `test_assets/` except `MANIFEST.md`. The local test clip and
  mannequin (a Mixamo character) are not redistributable.
- Tests that need real media, Blender or Unity are marked (`@pytest.mark.media`,
  `blender`, `unity`) and skipped when the dependency is absent.
- No cloud services in the baseline pipeline.

## Local toolchain (owner's machine)

- Blender 5.2: `C:\Program Files\Blender Foundation\Blender 5.2\blender.exe`
- Unity 6000.3.13f1 via Unity Hub
- Python via `uv` (system Python is 3.14; pin 3.12 for the worker)
