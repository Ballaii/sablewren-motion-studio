# Milestone 2: character models, object mode, two actors (spec)

Decided with the owner on 2026-12-03:

| Topic | Decision |
|-------|----------|
| Character models in the app | Blender bakes and writes `preview.glb`; the app loads it (SharpGLTF) and skins it on the CPU in the Helix viewport. Y Bot mannequin is the default rig; any Mixamo-profile T-pose rig (e.g. Rook) can be chosen per actor. |
| Object mode | "Prop from hands": a held prop (sword, rifle) is derived from the hand landmarks plus a grip setting and exported as a separate animated object. No object detector. |
| Two rigs | Two people in one video: multi-person tracking with stable identities; each person is an actor with their own motion, rig and exports, aligned in one world. |
| README | Skeleton-only GIFs (no video frames, no characters) and workflow diagrams. |
| Test media | `test_02_sword.mp4` (147 s; use 10–20 s segments), `test_03_two_people.mp4` (12.7 s), `models/rook/` (local only). |

## Contracts (shared)

### job/1.1 (additive to job/1.0)

| Field | Type | Default | Meaning |
|-------|------|---------|---------|
| `max_people` | 1–2 | 1 | People to track. |
| `actor_rigs` | string[] | `[rig_path]` | Rig for actor *i*; missing entries fall back to `rig_path`. |
| `prop` | object | `{"mode":"off"}` | `mode`: `off` \| `from_hands`; `grip`: `auto` \| `two_hand` \| `right_hand` \| `left_hand`; `length_m` (default 0.9); `actor_id` (default `a0`). |

### motion/1.1 (additive to motion/1.0)

- `actor`: `{ "actor_id": "a0", "track_id": int }`. Actors are numbered left-to-right in the
  first frame where both are detected; ids are stable for the clip.
- `props`: list of
  ```json
  { "prop_id": "prop0", "kind": "sword", "grip": "two_hand", "length_m": 0.9,
    "samples": { "translation_m": [[x,y,z]...], "rotation_xyzw": [[x,y,z,w]...],
                 "confidence": [c...], "status": ["observed"|"inferred"|"held"|"missing"...] } }
  ```
  Samples share the clip's `samples.time_s`. Pose is in **canonical world space** (same frame
  as the FK result, not hip-relative): origin at the grip (the hand nearer the pommel for two
  hands), local **+Y** runs grip → tip, local **+Z** is the blade's edge/face normal reference
  (best effort, `inferred`). Two-hand: axis = rear hand → front hand. One-hand: axis continues
  the forearm direction (elbow → wrist) rotated by a fixed grip angle; twist inferred.
- Readers of motion/1.0 ignore both fields; `samples.*` is unchanged.

### Multiple actors in one world

All actors of a clip share one canonical world: actor *i*'s `root_translation_m` already
contains its offset from the scene origin (first actor's start hips projected on the floor).
Exports keep that placement so paired animations line up in Unity.

### scene/1.0 (`scene.json`, written by the worker)

```json
{ "schema_version": "scene/1.0",
  "actors": [ { "actor_id": "a0", "motion": "a0/motion.json", "rig": "<abs path>",
                "exports": { "animation_fbx": "exports/a0/animation.fbx",
                             "character_fbx": "exports/a0/character.fbx" } } ],
  "props": [ { "prop_id": "prop0", "actor_id": "a0", "fbx": "exports/prop0.fbx" } ],
  "preview_glb": "exports/preview.glb" }
```

Single-person runs keep the milestone-1 layout (`motion.json`, `exports/*.fbx`) and also write
`scene.json` with one actor, so old readers keep working.

### Manifest

Artifacts may carry `"actor_id"`. New kinds: `scene`, `preview_glb`, `prop_fbx`.

### Blender CLI

```
cli.py -- --scene <scene.json> --out <dir>      # multi-actor + props + preview.glb
cli.py -- --motion m.json --rig r.fbx --out d   # milestone-1 form, unchanged
```

`preview.glb`: all actor armatures + skinned meshes + props, baked at the export fps, one
animation per actor named after `actor_id`, textures embedded, Y-up glTF (= canonical axes).

## Ownership

| Area | Owner |
|------|-------|
| `python/` multi-person tracking + identity, prop solver, worker scene/manifest | Codex |
| `apps/desktop` Core contracts, shell (actors list, rig per actor, object-mode settings) | Codex |
| `blender/` scene bake, prop export, `preview.glb` | Claude Code |
| `Viewport/` skinned GLB rendering, multi-actor skeletons, prop display; README, GIFs, CI | Claude Code |
| `contracts/` job/1.1, motion/1.1, scene/1.0 schemas | shared (Codex writes schemas from this spec; Claude reviews) |
