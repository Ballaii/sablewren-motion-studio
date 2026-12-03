# Licensing inventory

Not legal advice. Re-check before any commercial release.

| Component | License | Distributed by us? | Notes |
|-----------|---------|--------------------|-------|
| Repository code outside `blender/` | MIT | yes | |
| `blender/` adapter | GPL-3.0-or-later | yes | Uses `bpy`; run as a separate Blender process. Whether a process boundary keeps the rest MIT is a judgement call; keep `blender/` self-contained. |
| Blender | GPL | no | User installs it. |
| MediaPipe (code) | Apache-2.0 | via pip | |
| MediaPipe Pose Landmarker model | check model card | no (downloaded at setup) | Record sha256 in every `raw_landmarks.json`. |
| OpenCV (`opencv-python`) | Apache-2.0 (wheel bundles FFmpeg LGPL) | via pip | Keep build notices if we redistribute a packaged worker. |
| FFmpeg / ffprobe | LGPL/GPL depending on build | no | |
| Mixamo Y Bot (local test rig) | Adobe Mixamo terms | **no** | Never commit. |
| Owner test footage | private | **no** | Never commit. |
