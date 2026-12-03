<p align="center">
  <img src="docs/media/logo.png" width="120" alt="Sablewren raven logo" />
</p>

<h1 align="center">Sablewren Animation Studio</h1>

<p align="center">
  <b>Turn an ordinary video into game-ready animation clips.</b><br/>
  Local motion capture for Windows: film a take, solve it, cut clips, drop the FBX into Unity.<br/>
  To aid indie devs staging their animations.
</p>

<p align="center">
  <img alt="version" src="https://img.shields.io/badge/version-1.0-E0A44A" />
  <img alt="platform" src="https://img.shields.io/badge/platform-Windows-202227" />
  <img alt="Blender" src="https://img.shields.io/badge/Blender-5.x-202227" />
  <img alt="Unity" src="https://img.shields.io/badge/Unity-6.3_Humanoid-202227" />
  <img alt="runs locally" src="https://img.shields.io/badge/runs-100%25_local-57AB5A" />
</p>

<p align="center">
  <img src="docs/media/single_actor.gif" width="32%" alt="Solved skeleton from a single-person clip" />
  <img src="docs/media/sword_prop.gif" width="32%" alt="Sword swing with the prop solved from the hands" />
  <img src="docs/media/two_actors.gif" width="32%" alt="Two people tracked in one video" />
</p>
<p align="center"><sub>Solved skeletons from real phone footage. One actor · a sword solved from the hands · two people in one shot.<br/>
Joint colour shows how sure the solver is: white seen, amber inferred, orange held, red missing.</sub></p>

---

## Why Sablewren

No suits, no markers, no cloud. Point a camera at yourself, act out the move, and get
animation that plays on your own characters. Everything runs on your machine.

| | |
|---|---|
| 🎥 **Any video** | A phone clip is enough. Trim the part you want right on the timeline. |
| 👥 **One or two people** | Each person keeps their identity through the take, and both share one world, so paired moves (grabs, throws, finishers) stay lined up. |
| 🗡️ **Props from the hands** | A sword or staff is solved from the grip and exported as its own animated object that stays in the hand. |
| 🧍 **Your characters** | Any Mixamo-style rig, one per actor (Mixamo's free Y Bot works as a mannequin). Characters keep their own proportions. |
| ✂️ **Clips from one take** | Record once, then cut a slash, a guard and a dodge out of the same take. Each clip exports as its own FBX. |
| 💾 **Projects** | Save the whole session and pick it up later, results and clips included. |

## How it works

```mermaid
flowchart LR
    V[/"🎥 video"/] --> T["Track people<br/>MediaPipe Pose"]
    T --> S["Solve a clean skeleton<br/>fixed bone lengths, floor contact"]
    S --> B["Bake onto your rig<br/>Blender, headless"]
    B --> P["Preview<br/>skeleton · character · video"]
    P --> C["Cut clips<br/>In / Out"]
    C --> F[/"🎮 FBX per clip<br/>Unity Humanoid"/]
```

## The workflow

1. **Open a project** and choose a video. Set In / Out on the timeline to keep only the
   part you need.
2. **Pick people and rigs.** One or two actors, each with their own character. Tick
   *Object in hands* if someone holds a sword or stick.
3. **Solve and bake.** Progress streams in; cancel at any time.
4. **Preview.** Watch the skeleton, the character or both, in sync with the source video.
5. **Cut clips.** Mark In / Out, name the clip, add it. Repeat for every move in the take.
6. **Export clips** and drop the FBX files into Unity.

| Key | Action |
|---|---|
| <kbd>Space</kbd> | Play / pause |
| <kbd>←</kbd> <kbd>→</kbd> | Step one frame |
| <kbd>I</kbd> <kbd>O</kbd> <kbd>X</kbd> | Set In, set Out, clear the range |
| <kbd>M</kbd> | Skeleton / character / both |
| <kbd>Ctrl</kbd>+<kbd>S</kbd> | Save project |

## Get started

**Download and run.** Get `Sablewren-1.0-win-x64.zip` from the
[latest release](https://github.com/Ballaii/sablewren-motion-studio/releases/latest), unzip it
and double-click `Sablewren.Desktop.exe`. The only other thing you need is
[Blender 5.x](https://www.blender.org/); Sablewren finds it in Program Files by itself.
For a character, download Y Bot from [Mixamo](https://www.mixamo.com/) as FBX in T-pose,
or rig your own model there.

**Build from source.** You need Windows, [uv](https://docs.astral.sh/uv/),
[.NET 10](https://dotnet.microsoft.com/) and [Blender 5.x](https://www.blender.org/).

```powershell
git clone https://github.com/Ballaii/sablewren-motion-studio.git
cd sablewren-motion-studio\python
uv sync
uv run python scripts/download_model.py
cd ..
powershell -ExecutionPolicy Bypass -File packaging\windows\publish.ps1
```

That installs the app for your user and puts a **Sablewren Animation Studio** shortcut
on your desktop. `packaging\windows\build_portable.ps1` builds the portable zip.

## Good to know

Sablewren works from a single camera, so some things are estimates. Depth toward the
camera, axial twist (for example how far a forearm rolls) and movement across the
room are inferred. They are marked as approximate in the app instead of being shown as
exact. Clear footage of the whole body, in steady light, gives the best results.

## For developers

How the pieces fit together, the data contracts and the coordinate conventions are in
[docs/](docs/): start with [docs/v1.md](docs/v1.md) and
[docs/conventions.md](docs/conventions.md). How the project is worked on:
[AGENTS.md](AGENTS.md).

## License

MIT, except `blender/`, which is GPL-3.0-or-later as Blender requires for scripts that
use its API (it runs as a separate process). Third-party models and media are not
included. The portable zip bundles Python, the worker's packages and the MediaPipe pose
model (Apache-2.0), each under its own licence. Details: [docs/licensing.md](docs/licensing.md).
