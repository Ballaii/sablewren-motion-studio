# Sablewren Motion Studio

Local-first monocular motion capture for game animation: ordinary video (and later a
webcam take) → body landmarks → canonical skeleton → retarget onto a rigged humanoid →
FBX for Unity Humanoid.

> **Status: v1.0.** Video in, trimmed Unity-ready FBX clips out. Nothing here claims
> production-quality animation.
> Monocular capture has depth, twist, occlusion and root-drift ambiguity; root travel is
> labelled *approximate* everywhere it appears.

<p align="center">
  <img src="docs/media/single_actor.gif" width="32%" alt="Solved skeleton from a single-person clip" />
  <img src="docs/media/sword_prop.gif" width="32%" alt="Sword swing with the prop solved from the hands" />
  <img src="docs/media/two_actors.gif" width="32%" alt="Two people tracked in one video" />
</p>
<p align="center"><sub>Solved skeletons only (no video frames, no characters). Joint colour = solver status:
white observed, amber inferred, orange held, red missing. Magenta = prop solved from the hands.</sub></p>

## What it does

- **One or two actors per video.** People are tracked with stable identities (numbered
  left to right) and solved into one shared world, ready for paired animations.
- **Props from the hands.** A sword or stick held in one or both hands is exported as its
  own animated object that stays in the rig's grip.
- **Your own characters.** Retarget onto the bundled mannequin or any Mixamo-style FBX
  (for example a Meshy character rigged in Mixamo); one rig per actor.
- **Cut clips from one take.** Mark In/Out on the timeline, name the clip, and export
  each clip as its own FBX per actor and prop. Projects save the whole session.
- **Preview before Unity.** The desktop app plays the solved skeletons and the
  Blender-baked characters (CPU-skinned `preview.glb`) side by side with the source video.

## Workflow

```mermaid
flowchart LR
    V[/"video.mp4"/] --> D["decode<br/>(PTS kept)"]
    D --> P["MediaPipe Pose<br/>up to 2 people"]
    P --> I["identity tracking<br/>a0 · a1"]
    I --> R[("raw_landmarks.json<br/>immutable")]
    R --> S["canonical solve<br/>fixed bone lengths"]
    S --> F["filter"]
    F --> M[("motion.json per actor<br/>+ props[]")]
    M --> SC[("scene.json")]
    SC --> B["Blender 5.x headless<br/>retarget + bake"]
    RIG[/"rig FBX per actor<br/>mannequin or custom"/] --> B
    B --> X["animation.fbx · character.fbx<br/>prop.fbx · preview.glb"]
    X --> U["Unity 6.3 Humanoid"]
    X --> APP["desktop preview"]
```

### In the desktop app

```mermaid
flowchart TD
    P["Open or create a project<br/>(*.sablewren, reopens on start)"] --> A["Choose a video<br/>trim with In / Out on the timeline"]
    A --> B["People (1 or 2)<br/>a rig per actor"]
    B --> C{"Object in hands?"}
    C -- yes --> D["Grip + length"]
    C -- no --> E["Solve and bake"]
    D --> E
    E --> G["Preview: skeleton · model · both<br/>synced with the source video"]
    G --> K["Cut clips: In / Out → Add clip"]
    K --> H["Export clips<br/>one FBX per actor and prop"]
    H --> U["Drop into Unity"]
```

Keys: <kbd>Space</kbd> play, <kbd>←</kbd>/<kbd>→</kbd> step, <kbd>I</kbd>/<kbd>O</kbd> set
In/Out, <kbd>X</kbd> clear the range, <kbd>M</kbd> skeleton/model view,
<kbd>Ctrl</kbd>+<kbd>S</kbd> save project.

### Two actors and a prop, one world

```mermaid
flowchart LR
    subgraph Video
        L["person on the left"] --- Rt["person on the right"]
    end
    L --> A0["a0 motion.json<br/>+ prop0 (from a0's hands)"]
    Rt --> A1["a1 motion.json"]
    A0 & A1 --> W["shared world:<br/>offsets kept in root travel,<br/>one travel scale (a0's)"]
    W --> G["preview.glb · one clip,<br/>both skins + prop"]
```

## Repository layout

```
contracts/        motion, raw-landmark, job, scene and worker-protocol contracts + fixtures
python/           decode, tracking, identity, solve, props, filter, worker CLI, tests
blender/          rig profile, retarget/bake, scene mode, FBX/BVH/GLB export (GPL-3.0)
apps/desktop/     WPF app (.NET 10): run jobs, 3D preview, timeline, run history
validation/unity/ Unity Humanoid import and playback check
scripts/          fixture and README GIF generators
docs/             conventions, ADRs, acceptance, milestone specs, audit
test_assets/      local-only media; only MANIFEST.md is tracked
```

Units, axes and quaternion rules: [docs/conventions.md](docs/conventions.md).
How the repo is worked on: [AGENTS.md](AGENTS.md).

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

Scene mode (two actors + a prop; any two Mixamo-style rigs):

```powershell
& "C:\Program Files\Blender Foundation\Blender 5.2\blender.exe" --background --factory-startup --python-exit-code 1 --python blender/tests/test_scene_known_answer.py -- test_assets/models/mannequin.fbx test_assets/models/rook/Rook_Rigged.fbx
```

Regenerate the README GIFs from your own runs:

```powershell
uv run --no-project --with pillow --with numpy python scripts/render_skeleton_gif.py <run>/a0/motion.json <run>/a1/motion.json --out docs/media/two_actors.gif --start 2 --end 8
```

Desktop app, from source:

```powershell
dotnet run --project apps/desktop/src/Sablewren.Desktop
```

Install it for your user with a desktop shortcut (the worker keeps running from this
checkout):

```powershell
powershell -ExecutionPolicy Bypass -File packaging\windows\publish.ps1
```

Full run instructions live in [python/README.md](python/README.md) and [blender/README.md](blender/README.md).

## Licensing

- Everything outside `blender/` is MIT ([LICENSE](LICENSE)).
- `blender/` contains `bpy` scripts and is GPL-3.0-or-later ([blender/LICENSE](blender/LICENSE)),
  as Blender requires for scripts that use its API. The worker calls it as a separate process.
- Third-party models and media are not redistributed. MediaPipe model files are downloaded
  at setup; check each model's license before commercial use. See [docs/licensing.md](docs/licensing.md).
