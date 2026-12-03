# Development Workflow and Risks
## Proposed responsibilities
Codex: baseline Python pipeline, motion schema, tests, process API, WPF orchestration and Unity validation.
Claude Code: Blender rig/retargeting, motion cleanup, visual preview UX and animation quality review.
Use a shared source repo and versioned motion contract; run tests before handoffs. Actual code repository not created yet.
## Risks
Monocular depth ambiguity; limb occlusion, motion blur, twist ambiguity, foot sliding, global root drift, unusual rigs, GPU/runtime compatibility, asset/model commercial licensing. Never equate landmark coordinates with production-quality bone animation. Capture of props/fingers is separate from body inference. Assess performance on user's hardware.
## Decision log
- 2026-12-02: video import and live webcam recording are core modes.
- 2026-12-02: support plain rig and imported model preview; include neutral mannequin as default.
- 2026-12-02: first test uses five-second footage and rigged mannequin supplied by user.
- Working assumptions: Windows/local-first, WPF/Python/Blender, MediaPipe baseline, Unity Humanoid FBX target. Revisit after prototype.
