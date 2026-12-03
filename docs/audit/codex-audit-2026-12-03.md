Read all six notes (`00`–`05`). No files modified.

**Assessment:** the direction is coherent, but the motion contract, export proof and renderer choice need resolution before substantial scaffolding. Most issues are gaps or sequencing conflicts rather than direct contradictions.

**1. Contradictions, gaps and ambiguities**

| Notes | Finding | Proposed resolution |
|---|---|---|
| 01, 02, 04 | Fixed bone lengths are required for acceptance, but listed under phase 4 refinement. Filtering is also both part of the baseline pipeline and deferred refinement. | Move fixed lengths, invalid-data handling and minimal temporal stabilization into phase 1; defer advanced cleanup. |
| 01, 04 | Skeleton/mannequin preview is an acceptance requirement, while the desktop viewport arrives in phase 3. | Define phase 1 preview as Blender playback plus skeleton diagnostics; WPF preview belongs to phase 3. |
| 00, 01, 03 | “MVP” spans video, webcam, custom characters, BVH and two FBX variants without a release boundary. | Separate the five-second technical proof from the first usable desktop release. |
| 02, 03 | “Rest offsets” and “local quaternion rotations” do not specify bone frames, rest rotations, multiplication order or absolute-versus-delta rotations. | Freeze an executable FK convention before Python/Blender implementation diverges. |
| 03 | Arbitrary rigged FBX/GLB support lacks limits for twist bones, helper nodes, multiple skins, nonuniform scale and materials. | Publish a supported-rig profile and actionable rejection diagnostics. |
| 05 | Canonical solving, cleanup, retargeting and viewport work cross ownership boundaries. | Codex owns canonical FK/schema and process host; Claude owns target-rig adaptation, cleanup and renderer implementation; jointly approve boundary fixtures and export results. |
| 04 | “Visibly follows source,” jitter and contact drift have no measurement definitions or thresholds. | Establish a baseline, then approve measurable thresholds and a repeatable visual-review checklist. |
| 02–04 | No project format, cache invalidation, crash recovery, offline installation policy or source-retention policy. | Specify these before workspace orchestration and packaging. |

**2. Technical risks and concrete mitigations**

- **Landmarks do not uniquely determine rotations.** MediaPipe reports 33 landmarks, with world coordinates in meters relative to the hip midpoint; these are not joint orientations. [MediaPipe documentation](https://developers.google.com/edge/mediapipe/solutions/vision/pose_landmarker)  
  Construct pelvis/torso frames from multiple landmarks, limb swing from segment directions, and twist from bend planes plus anatomical priors. Near straight limbs, bend-plane estimates become unstable: detect degeneracy, preserve the previous valid frame and flag inferred twist. Reconstruct spine/clavicle joints explicitly; do not imply they were directly measured. Validate with synthetic poses and FK reconstruction.

- **Global motion and floor contact remain uncertain.** Hip-centered estimates do not supply a camera-independent trajectory. Begin with in-place output preserving pelvis bob and heading; label trajectory estimates as approximate. Define calibration, scale and floor assumptions before introducing root travel. Apply contact correction only to sufficiently supported intervals.

- **Coordinate errors can survive visual inspection.** Use explicit basis matrices and `R′ = C R C⁻¹`; do not swap quaternion components by intuition. Unity uses left-handed coordinates, whereas Helix defaults to right-handed coordinates and row-major matrices. [Unity conventions](https://docs.unity.com/en-us/engine/6000.3/manual/working-with-gameobjects/gameobject-fundamentals/rotation-orientation/quaternion-and-euler-rotations-in-unity), [Helix conventions](https://github.com/helix-toolkit/helix-toolkit)  
  Test asymmetric poses, known ±90° rotations, facing direction and translation through Python → Blender → Unity. Keep display mirroring separate from anatomical left/right.

- **Blender playback does not prove Unity compatibility.** Pin Blender and exporter versions/settings. Bake evaluated target-bone transforms, control action selection and sampling, disable unwanted leaf bones, and explicitly handle bind transforms, scale and root placement. FBX stores baked constraint results rather than the constraints themselves. [Blender FBX manual](https://docs.blender.org/manual/en/5.2/files/import_export/fbx_legacy.html)  
  Launch headless with factory startup, auto-execution disabled and a nonzero Python error exit code. [Command-line reference](https://docs.blender.org/manual/en/3.6/advanced/command_line/arguments.html)  
  Require an actual Unity Humanoid Avatar, Animator playback, root-motion checks and retargeting onto a second compatible character. Animation-only exports need a documented Avatar workflow; copying an Avatar is appropriate for matching skeletons, not arbitrary hierarchies. [Unity import guidance](https://docs.unity.cn/Manual/ConfiguringtheAvatar.html)

- **“Helix Toolkit” is too broad a renderer decision.** Its WPF and WPF.SharpDX packages are distinct. [Project documentation](https://github.com/helix-toolkit/helix-toolkit)  
  Prototype **WPF.SharpDX plus its Assimp integration** using one real skinned character. Prove bind-pose correctness, external pose application, timeline scrubbing, overlays, texture loading and resource disposal on target hardware. Prefer a normalized preview GLB generated through the same rig adapter as export; retain original import metadata. Keep the renderer behind an interface until this passes.

- **Windows distribution is a separate engineering milestone.** Pin Python, wheel versions and architecture; start with CPU inference and benchmark the owner’s hardware. Prefer a PyInstaller **one-folder** worker initially: one-file builds extract to temporary storage and add startup cost. [PyInstaller behavior](https://www.pyinstaller.org/en/stable/operating-mode.html)  
  Bundle models explicitly; MediaPipe model files are not included automatically. [MediaPipe packaging guidance](https://developers.google.com/edge/mediapipe/solutions/setup_python)  
  Keep Blender’s Python separate from the inference environment. Test on a clean Windows machine without Python, including offline startup, Unicode paths, webcam access and cancellation.

- **Timestamp loss breaks both motion and acceptance tests.** Preserve presentation timestamps and stream time base; nominal FPS is insufficient for variable-frame-rate video. Track capture, encoded and inference drops separately. Use the same recorded-take decoder for webcam final processing, then resample explicitly for export.

- **Licensing needs artifact-level review.** Record exact dependency versions, model hashes/licenses, asset redistribution rights and binary build configurations. MediaPipe code is Apache-2.0; verify the selected model separately. [MediaPipe license](https://github.com/google-ai-edge/mediapipe/blob/master/LICENSE)  
  Blender states that published `bpy` scripts must use a GPL-compatible license; assess the adapter and bundled Blender obligations before choosing the repository license. A subprocess boundary alone is not a license determination. [Blender policy](https://www.blender.org/about/license/?es_p=801892)  
  FFmpeg obligations depend on enabled components; retain build configuration and corresponding notices/source arrangements. [FFmpeg licensing](https://ffmpeg.org/legal.html)

**3. Proposed repository and motion contract**

```text
apps/desktop/             WPF shell, process host, renderer adapter
python/
  pyproject.toml
  src/sablewren/
    media/                decode, capture, timestamps
    tracking/             MediaPipe adapter
    motion/               canonical solve, FK, schema validation
    processing/           cleanup stages
    worker/               CLI and process protocol
blender/                  rig import, calibration, retarget, bake/export
contracts/                motion, raw landmarks, jobs, profiles + examples
tests/
  unit/
  contract/               Python/C# compatibility fixtures
  integration/            decode, worker, Blender
  fixtures/               synthetic and redistributable small assets
validation/unity/         pinned project, import checks, playback scene
packaging/windows/        reproducible bundles and installer
docs/                     ADRs, conventions, acceptance, license inventory
test_assets/              ignored private media; tracked manifest only
```

**Proposed `motion/1.0` contract:**

| Area | Required fields and semantics |
|---|---|
| Identity | `schema_version`, `clip_id`, `skeleton_id`, `skeleton_hash`, producer/version. Major changes break compatibility; additive minor changes remain readable. Reject unsupported majors. |
| Coordinates | Meters, seconds, radians; right-handed **+X right, +Y up, −Z forward**; column vectors and active rotations. Store explicit source-to-canonical calibration and adapter transforms. |
| Skeleton | Ordered stable joint IDs, parent indices, `rest_translation_m`, `rest_rotation_xyzw`; root parent `-1`. Canonical T-pose; fixed offsets; no animated scale. |
| Samples | Strictly increasing `time_s`, `root_translation_m`, and `[joint][xyzw]` normalized local rotation deltas. Root rotation appears once in the joint array. |
| FK rule | `L_j(t) = T(rest_translation_j) R(rest_rotation_j) R(delta_j(t))`; `G_j = G_parent L_j`. For the root, add `root_translation_m` to its rest translation. Identity deltas reproduce rest pose. |
| Quality | Per-joint confidence plus `observed/inferred/held/missing` status and warnings. Separate solver confidence from raw detector visibility/presence. No NaN/Infinity; finite fallback poses remain explicitly flagged. |
| Timing | Original PTS/time base, source frame index, trim interval, clip duration and optional nominal FPS; separate export sample rate. Specify endpoint and resampling rules. |
| Provenance | Source/model/config hashes, solver version, calibration ID, root-motion mode, floor estimate and processing history. Preserve quaternion sign continuity. |

Keep **raw landmarks immutable and separate**: original image/world coordinates, landmark ordering, timestamps, visibility/presence, missing detections and source conventions. Keep target mappings, bind transforms and calibration in versioned character profiles keyed by model hash.

**Process API:** UTF-8 NDJSON over stdin/stdout; logs on stderr. Versioned messages carry `job_id`, sequence, stage and event type: `progress`, `warning`, `error`, `completed`, `cancelled`. Large data travels through files. WPF owns a Windows Job Object covering worker descendants; cancellation is cooperative with timed termination fallback. Publish the completion manifest atomically, listing artifact versions, paths and hashes.

Before handoff, require synthetic FK/basis tests, schema agreement across Python/C#, timestamp fixtures, cancellation/crash tests, and a real Blender → Unity export check.

**4. Questions for the project owner before scaffolding**

1. What exactly ships first: the five-second proof, a video-only desktop tool, or video plus webcam?
2. Which Windows versions, CPU/GPU/RAM and architectures must be supported?
3. Which Unity version and existing Humanoid character define the acceptance target?
4. Is in-place motion acceptable initially, and how important is approximate root travel?
5. Can capture require a stationary camera, full-body visibility and a short calibration pose?
6. Which clip and mannequin are approved, and may either be redistributed in tests?
7. Which quality failures are tolerable, and what baseline would justify continuing development?
8. Must arbitrary FBX/GLB rigs work initially, or can the first release support a constrained rig profile?
9. Must preview and FBX export match exactly, including cleanup and contact corrections?
10. Must installation and first use work fully offline, and may Blender be a separately installed prerequisite?
11. Will the app be open source, proprietary or commercial, and which licensing constraints apply?
12. Should projects retain source video by default, where should caches live, and what deletion/recovery controls are required?