# Test Assets and Acceptance
## User-provided test assets — pending
Suggested local code-repository paths (not uploaded to vault):
- `test_assets/video/test_01.mp4` — approximately 5 seconds; 1080p if available, 30/60 FPS, stationary camera, full body and feet visible, one subject, good lighting. Start with a clear arm gesture or step/turn, not a difficult occluded combat move. Source/license: TBD.
- `test_assets/models/mannequin.fbx` — skinned humanoid with armature, neutral A/T pose, clear bone names, textures optional; FBX preferred for Unity round-trip. Source/license: TBD.
Do not commit large media or restricted assets without permission.
## Acceptance criteria
- [ ] Original footage and extracted timeline agree (duration within one output frame).
- [ ] Frame timestamps are monotonic; missing/low-confidence data is flagged.
- [ ] Canonical skeleton maintains fixed segment lengths; valid normalized quaternions; no NaN.
- [ ] Motion visibly follows source; no persistent left/right swap or inverted limbs.
- [ ] Mannequin animates in Blender; FBX imports with valid Unity Humanoid Avatar and plays in Animator.
- [ ] Preview can switch between plain rig and mannequin; custom-model mode follows in viewport phase.
- [ ] Record inference time, hardware, FPS, contact drift, jitter and obvious tracking failures; compare raw versus corrected result.
- [ ] Webcam take can be saved and processed with same pipeline in phase 2.
## Follow-up test clips
Walking, turning, two-handed weapon-like gesture with safe foam prop, crouch, faster swing, occlusion. No performance threshold assumed before baseline.
