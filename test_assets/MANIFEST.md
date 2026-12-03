# Local test assets (not committed)

Everything in this folder except this file is git-ignored. Place files at these paths.

| Path | Description | Source / license | sha256 |
|------|-------------|------------------|--------|
| `video/test_01.mp4` | Owner's capture "video capture test #1": H.264 1280×720, 25 fps constant, 9.54 s, AAC audio | Owner-recorded; private, not for redistribution | `c51de84c29da56c37d5b78f49368c697031609b03b62a31caef092a600d5402e` |
| `models/mannequin.fbx` | Mixamo "Y Bot": `mixamorig:*` skeleton, T-pose, 2 meshes, armature scale 0.01 | Adobe Mixamo; usable in projects, not redistributable as a standalone asset | `092e3f20f671c950b72fc33ced69580e1632878753dadcee5e6469d21daa2df5` |
| `video/test_02_sword.mp4` | Owner's sword/staff clip ("longer more stronger anim test"): 640×360, 29.97 fps, 147.5 s, one person, close and far shots | Owner-recorded; private | `4c6fcc38395e68c63da713bd7c5de03cac736ecc144de6a243743f04a5176a4f` |
| `video/test_03_two_people.mp4` | Owner's two-person finisher clip: 640×360, 23.976 fps, 12.7 s | Owner-recorded; private | `cac133168f360af3452fb5ee3748c4f6e2acb7c52e48929b2929a8af23013638` |
| `models/rook/Rook_Rigged.fbx` (+ 4 texture PNGs) | "Rook" from the owner's *seconds thief* project: `mixamorig:*` skeleton incl. fingers, T-pose, ~1 m tall, 11 meshes | Owner's project asset; private | `cadd804001de9a8d1dd8c5d434b28f0ba114d0691df99e32a29fb669309c4de6` |

Notes:
- The test clip is 9.5 s, longer than the planned 5 s; trim with the worker's trim options.
- CI never needs these files; it uses `contracts/examples/` synthetic fixtures.
