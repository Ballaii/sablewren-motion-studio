# Architecture and Motion Pipeline
## Proposed stack (subject to prototype)
Windows WPF/.NET desktop shell; Python worker; MediaPipe Pose for baseline tracking; OpenCV/FFmpeg for capture and decoding; NumPy/SciPy for math; Blender headless Python for rigging/baking/export. Evaluate Helix Toolkit or an embedded 3D renderer for skinned animation support before committing. Check dependency/model licenses before commercial use.

## Pipeline
Video file OR saved webcam take → timestamped frames → landmark inference/confidence → temporal filtering → canonical skeleton solve → retarget/IK → preview → baked animation export.
Live preview uses fast inference; final offline pass can use a stronger model. No claim of instant or real-time high-quality reconstruction.

## Data boundary
Versioned motion format: timestamps, source FPS, units, coordinate convention, canonical hierarchy, rest offsets, local quaternion rotations, root translations, per-joint confidence and provenance. Retain raw landmarks separately. Document axis/handedness conversion explicitly. Normalize quaternion sign continuity, preserve bone lengths and test round-trip.
MediaPipe world landmarks are body-relative estimates, not reliable absolute world trajectories; treat global root motion as approximate unless a calibrated estimator is added. Reconstruct twist with anatomical priors and temporal continuity; occluded limbs are uncertain.
## Process boundary
UI orchestrates a cancellable Python process with structured progress/errors and output manifest; no cloud dependency for baseline. Keep raw video/model files local, separate from Obsidian documentation.
