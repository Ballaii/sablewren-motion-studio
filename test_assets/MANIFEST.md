# Local test assets (not committed)

Everything in this folder except this file is git-ignored. Place files at these paths.

| Path | Description | Source / license | sha256 |
|------|-------------|------------------|--------|
| `video/test_01.mp4` | Owner's capture "video capture test #1": H.264 1280×720, 25 fps constant, 9.54 s, AAC audio | Owner-recorded; private, not for redistribution | `c51de84c29da56c37d5b78f49368c697031609b03b62a31caef092a600d5402e` |
| `models/mannequin.fbx` | Mixamo "Y Bot": `mixamorig:*` skeleton, T-pose, 2 meshes, armature scale 0.01 | Adobe Mixamo; usable in projects, not redistributable as a standalone asset | `092e3f20f671c950b72fc33ced69580e1632878753dadcee5e6469d21daa2df5` |

Notes:
- The test clip is 9.5 s, longer than the planned 5 s; trim with the worker's trim options.
- CI never needs these files; it uses `contracts/examples/` synthetic fixtures.
