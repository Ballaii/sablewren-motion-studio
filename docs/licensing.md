# Licensing inventory

Not legal advice. Re-check before any commercial release.

| Component | License | Distributed by us? | Notes |
|-----------|---------|--------------------|-------|
| Repository code outside `blender/` | MIT | yes | |
| `blender/` adapter | GPL-3.0-or-later | yes | Uses `bpy`; run as a separate Blender process. Whether a process boundary keeps the rest MIT is a judgement call; keep `blender/` self-contained. |
| Blender | GPL | no | User installs it. |
| MediaPipe (code) | Apache-2.0 | via pip; bundled in the portable zip | |
| MediaPipe Pose Landmarker model | Apache-2.0 (model card) | portable zip only (source builds download it) | Record sha256 in every `raw_landmarks.json`. |
| OpenCV (`opencv-python`) | Apache-2.0 (wheel bundles FFmpeg LGPL) | via pip; bundled in the portable zip | The zip keeps each package's dist-info licence files unchanged. |
| FFmpeg / ffprobe | LGPL/GPL depending on build | no | |
| Mixamo Y Bot (local test rig) | Adobe Mixamo terms | **no** | Never commit. |
| Owner test footage | private | **no** | Never commit. |

## Portable zip

`packaging/windows/build_portable.ps1` bundles a standalone CPython 3.12 (PSF licence,
`worker/python/runtime/LICENSE.txt`) with the worker's packages installed unchanged, so their
`*.dist-info` licence files ship with them. PyAV and OpenCV include FFmpeg under the LGPL as
shared libraries. Blender is not bundled.
