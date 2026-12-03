Sablewren Animation Studio 1.0 (Windows, portable)
====================================================

Turn an ordinary video into game-ready animation clips.

Start
-----
1. Unzip this folder anywhere you can write to (for example Documents\Sablewren).
2. Install Blender 5.x from https://www.blender.org/ if you do not have it.
   Sablewren finds "C:\Program Files\Blender Foundation\Blender 5.x" by itself.
   If Blender is somewhere else, set its blender.exe in Settings (top bar).
3. Get a character: download Y Bot from https://www.mixamo.com/ as FBX in T-pose,
   or rig your own model there.
4. Double-click Sablewren.Desktop.exe.

Nothing needs to be installed besides Blender. The motion worker, its Python runtime
and the pose model are in the worker folder. Everything runs on this computer.

Projects, settings and results are stored in %LOCALAPPDATA%\Sablewren.

Workflow: open a project, choose a video, set In / Out, pick people and rigs, Solve and
bake, preview, cut clips with In / Out, Export clips, drop the FBX files into Unity.

Licences
--------
Sablewren is MIT, except worker\blender, which is GPL-3.0-or-later. The bundled
Python runtime and packages keep their own licences (see worker\python\runtime\LICENSE.txt
and each package's *.dist-info folder in worker\python\runtime\Lib\site-packages).
OpenCV and PyAV include FFmpeg under the LGPL. The MediaPipe Pose Landmarker model is
Apache-2.0. Source code: https://github.com/Ballaii/sablewren-motion-studio
