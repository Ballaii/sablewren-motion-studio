# Viewport and Character Import
## Views
1. Plain rig: bones/joints, confidence display and tracking diagnostics.
2. Default mannequin: neutral rigged humanoid; inspect motion without distracting materials.
3. Imported character: skinned rigged FBX or GLB/glTF, with textures where supported. Optional overlay of target bones.
Shared playback time, orbit/pan/zoom, front/side/top view, floor grid and optional root path.
## Retargeting
Canonical source skeleton remains independent from the preview model. Map hips/spine/head, shoulders, upper/lower arms, hands, upper/lower legs and feet; optional fingers/toes. Detect missing bones and allow manual mapping. Calibrate A/T rest pose, scale and orientation; use local-space rotation offsets and optional IK/contact correction.
## Character profiles
Save model path, mapping, rest pose calibration, scale/axis metadata and offsets. Switching model must not trigger source inference again.
## Export
Animation-only FBX (skeleton + baked action, no mesh), character + animation FBX, BVH baseline and raw motion JSON. Unity Humanoid import requires compatible skeleton/avatar mapping. Unrigged models and automatic rigging are out of MVP scope.
