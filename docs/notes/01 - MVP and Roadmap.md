# MVP and Roadmap
## Phase 0 — assets (user)
- [ ] Obtain a five-second single-person video.
- [ ] Obtain a rigged humanoid mannequin.
- [ ] Record asset origin/license and source FPS.
## Phase 1 — technical proof of concept
- [ ] Decode video preserving timestamps.
- [ ] Extract body landmarks and confidence.
- [ ] Build consistent bone hierarchy and rest pose; reconstruct local joint rotations.
- [ ] Save versioned raw and processed motion data.
- [ ] Bake mannequin animation in Blender; export BVH and FBX.
- [ ] Import FBX in Unity as Humanoid and verify playback.
## Phase 2 — webcam
- [ ] Device selection, preview, skeletal overlay, countdown, start/stop.
- [ ] Store actual recorded video and timestamps, report dropped frames.
- [ ] Process recorded take with same offline pipeline.
## Phase 3 — desktop workspace
- [ ] Video import, trim, timeline, transport, progress/cancel and error reporting.
- [ ] 3D viewport with rig/mannequin/custom-model modes, camera controls.
- [ ] Character profiles, mapping, calibration and retargeting.
## Phase 4 — refinement
- [ ] Confidence-aware smoothing, missing-joint handling, fixed bone lengths, floor/contact correction.
- [ ] In-place vs root motion, mirroring, looping, adjustable output FPS.
- [ ] Animation-only and character+animation FBX exports; raw data export.
## Later
Finger tracking, prop/weapon tracking, facial capture, multi-person capture, batch processing, alternative AI backends.
