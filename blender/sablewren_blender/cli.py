# SPDX-License-Identifier: GPL-3.0-or-later
"""Headless entry point. Run with:

  blender --background --factory-startup --python-exit-code 1 \
      --python blender/sablewren_blender/cli.py -- \
      --motion out/motion.json --rig test_assets/models/mannequin.fbx --out out/export

Writes <out>/animation.fbx (armature only), <out>/character.fbx (armature + skinned
meshes), <out>/animation.bvh when the BVH exporter is available, and <out>/bake_report.json.
With --scene <scene.json> --clips <clips.json>, it re-bakes the scene and writes only
<out>/clips/<name>/<actor_id>.fbx and <prop_id>.fbx for each clip, plus
<out>/clips/clips_report.json.
Any failure raises, so Blender exits with code 1.
"""

import argparse
import json
import pathlib
import sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent.parent))

import bpy  # noqa: E402

from sablewren_blender import export, retarget, scene  # noqa: E402
from sablewren_blender.motion_io import load_motion  # noqa: E402
from sablewren_blender.rig_profiles import detect_profile  # noqa: E402


def parse_args(argv):
    argv = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="sablewren_blender")
    p.add_argument("--scene", help="scene/1.0 JSON: multi-actor + props + preview.glb")
    p.add_argument("--clips", help="clips.json (docs/v1.md): export only these sub-ranges")
    p.add_argument("--motion", help="single motion/1.x file (milestone-1 form)")
    p.add_argument("--rig", help="rigged humanoid FBX (with --motion)")
    p.add_argument("--out", required=True)
    p.add_argument("--fps", type=int, default=30)
    p.add_argument("--save-blend", action="store_true")
    return p.parse_args(argv)


def import_rig(path):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=str(path), automatic_bone_orientation=False)
    armatures = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    if len(armatures) != 1:
        raise RuntimeError(f"expected one armature in {path}, found {len(armatures)}")
    armature = armatures[0]
    # Drop any animation that came with the rig so only our bake is exported.
    if armature.animation_data:
        armature.animation_data.action = None
    for action in list(bpy.data.actions):
        bpy.data.actions.remove(action)
    return armature


def main():
    args = parse_args(sys.argv)
    out = pathlib.Path(args.out)
    out.mkdir(parents=True, exist_ok=True)
    if args.scene and args.clips:
        clips = scene.load_clips(args.clips)
        report = scene.run_scene(args.scene, out, fps=args.fps, clips=clips)
        print("SABLEWREN_CLIPS_OK", json.dumps({"clips": [
            {"name": c["name"], "files": c["files"]} for c in report["clips"]]}))
        return
    if args.clips:
        raise SystemExit("--clips needs --scene")
    if args.scene:
        report = scene.run_scene(args.scene, out, fps=args.fps)
        if args.save_blend:
            bpy.ops.wm.save_as_mainfile(filepath=str(out / "bake.blend"))
        print("SABLEWREN_SCENE_OK", json.dumps({"actors": len(report["actors"]),
                                                "props": len(report["props"])}))
        return
    if not (args.motion and args.rig):
        raise SystemExit("give --scene, or --motion and --rig")

    motion = load_motion(args.motion)
    armature = import_rig(args.rig)
    profile, missing = detect_profile(b.name for b in armature.data.bones)
    if missing:
        raise RuntimeError(f"rig does not match profile {profile.name!r}; missing bones: {missing}")

    retarget.check_target_rest_pose(armature, profile)
    report = retarget.bake(motion, armature, profile, fps=args.fps)
    export.export_fbx(out / "animation.fbx", armature, include_meshes=False)
    export.export_fbx(out / "character.fbx", armature, include_meshes=True)
    report["bvh"] = export.export_bvh(out / "animation.bvh", armature)
    report.update(profile=profile.name, blender=bpy.app.version_string,
                  root_motion=motion["root_motion"]["mode"])
    if args.save_blend:
        bpy.ops.wm.save_as_mainfile(filepath=str(out / "bake.blend"))
    (out / "bake_report.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
    print("SABLEWREN_BAKE_OK", json.dumps(report))


if __name__ == "__main__":
    main()
