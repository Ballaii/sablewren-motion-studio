# Audit of the Obsidian planning notes (2026-12-03)

Source: `Ballaii/ObsidianNotes` → `Sablewren Motion Studio/` (6 notes, copied to
[`docs/notes/`](../notes/)). Audited independently by Claude Code and Codex; Codex's full
report is [codex-audit-2026-12-03.md](codex-audit-2026-12-03.md).

## Findings both auditors agreed on

| # | Finding | Resolution in this repo |
|---|---------|-------------------------|
| 1 | The motion format listed fields but fixed no units, axes, handedness, quaternion order or FK rule. | [`docs/conventions.md`](../conventions.md) + [`contracts/motion.schema.json`](../../contracts/motion.schema.json) (`motion/1.0`). |
| 2 | Fixed bone lengths are an acceptance criterion (note 04) but scheduled for phase 4 (note 01). | Fixed segment lengths, invalid-data flags and minimal filtering move into phase 1. |
| 3 | Skeleton/mannequin preview is required for acceptance, but the viewport arrives in phase 3. | Phase 1 "preview" = Blender bake + known-answer checks; WPF viewport stays phase 3. |
| 4 | FBX export sat between the two agents' responsibilities. | `blender/` (Claude Code) owns retarget/bake/export; `validation/unity/` (Codex) owns the Unity check. |
| 5 | "Imported character" support had no limits. | Constrained rig profile: Mixamo-style T-pose humanoid only in v1; others rejected with diagnostics. |
| 6 | "Visibly follows source", jitter and drift had no definitions. | Baseline metrics first; thresholds set after the first measured run ([acceptance](../acceptance.md)). |
| 7 | Renderer choice ("Helix or embedded") was too broad. | Deferred to phase 3 behind an interface; spike WPF.SharpDX + Assimp with the real rig first. |
| 8 | No packaging, process, cache or licensing plan. | Worker protocol in [`contracts/worker_protocol.md`](../../contracts/worker_protocol.md); [licensing](../licensing.md); packaging is a later milestone. |
| 9 | Blender `bpy` scripts must be GPL-compatible. | `blender/` is GPL-3.0; rest of repo MIT; process boundary between them. |

## Owner answers

| Question | Answer |
|----------|--------|
| Visibility / license | Public; MIT, with `blender/` under GPL-3.0 |
| First milestone | The 5-second proof only (no WPF yet) |
| Toolchain | Blender 5.x (5.2.2 LTS installed) + Unity 6.3 LTS (6000.3.13f1 installed) |
| Motion / rig scope | **Approximate root travel** from the start + constrained rig profile |
| Repo name | `sablewren-motion-studio` |
| Test clip | `video capture test #1.mp4` is the test clip; kept local, manifest only |
| Hardware | CPU baseline, GPU optional |
| Agent split | Per note 05 + Codex's proposal (see [AGENTS.md](../../AGENTS.md)) |

## Still open (ask before phase 2)

1. Which acceptance thresholds (jitter, foot slide, drift) justify continuing after the baseline run?
2. Must preview and FBX export match exactly, including cleanup/contact correction?
3. Offline install required? Is Blender acceptable as a separately installed prerequisite for end users?
4. Project format: keep source video by default? Cache location and deletion controls?
5. Can capture require a short calibration pose (helps scale and root travel)?
6. Minimum Windows version and hardware to support beyond the owner's machine?
