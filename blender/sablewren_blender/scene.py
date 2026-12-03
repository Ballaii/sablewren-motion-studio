# SPDX-License-Identifier: GPL-3.0-or-later
"""Scene mode: several actors (and their held props) baked into one shared world.

Input is scene/1.0 (docs/milestone-2.md). Every actor's rig is imported into the same
Blender scene at the origin; canonical root displacement already holds each actor's world
offset, and one shared travel scale (actor a0's hip ratio) keeps paired actors aligned.
"""

import json
import pathlib

import bpy
from mathutils import Quaternion, Vector

from sablewren_blender import export, retarget
from sablewren_blender.motion_io import load_motion
from sablewren_blender.rig_profiles import detect_profile

PROP_WIDTH_M = 0.03


def import_rig_into_scene(path):
    """Import an FBX rig without resetting the scene; return its armature."""
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=str(path), automatic_bone_orientation=False)
    new = [o for o in bpy.data.objects if o not in before]
    armatures = [o for o in new if o.type == "ARMATURE"]
    if len(armatures) != 1:
        raise RuntimeError(f"expected one armature in {path}, found {len(armatures)}")
    armature = armatures[0]
    if armature.animation_data:
        armature.animation_data.action = None
    return armature


def _resolve(base, path):
    p = pathlib.Path(path)
    return p if p.is_absolute() else (base / p)


def _make_prop_object(prop_id, length, scale):
    """Thin box from the grip (origin) along local +Z (= canonical prop +Y after C)."""
    mesh = bpy.data.meshes.new(f"{prop_id}_mesh")
    w = PROP_WIDTH_M * scale / 2
    h = length * scale
    verts = [(-w, -w, 0), (w, -w, 0), (w, w, 0), (-w, w, 0),
             (-w, -w, h), (w, -w, h), (w, w, h), (-w, w, h)]
    faces = [(0, 1, 2, 3), (4, 7, 6, 5), (0, 4, 5, 1), (1, 5, 6, 2), (2, 6, 7, 3), (3, 7, 4, 0)]
    mesh.from_pydata(verts, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(prop_id, mesh)
    bpy.context.scene.collection.objects.link(obj)
    obj.rotation_mode = "QUATERNION"
    return obj


def canonical_fk(joints, rotations, root_translation):
    """Global canonical positions and rotations (docs/conventions.md, identity rest)."""
    pos, rot = [None] * len(joints), [None] * len(joints)
    for i, j in enumerate(joints):
        q = rotations[i] if isinstance(rotations[i], Quaternion) else retarget._quat(rotations[i])
        t = Vector(j["rest_translation_m"])
        p = j["parent_index"]
        if p < 0:
            pos[i], rot[i] = t + Vector(root_translation), q
        else:
            pos[i] = pos[p] + rot[p] @ t
            rot[i] = rot[p] @ q
    return pos, rot


def bake_prop(prop, motion, armature, profile, body_scale, fps):
    """Key a prop's world transform so it stays in the rig's hand.

    The prop pose is taken relative to the canonical grip hand (the hand nearer the prop
    origin on average) and re-applied to the posed target hand bone, scaled by the rig's
    body scale. Rotation maps through C exactly like bone rotations (identity rest).
    """
    c = retarget.CANONICAL_TO_BLENDER
    c_q = c.to_quaternion()
    joints = motion["skeleton"]["joints"]
    ids = [j["id"] for j in joints]
    samples = motion["samples"]
    times = samples["time_s"]
    ps = prop["samples"]

    # Pick the grip hand.
    dist = {"left_hand": 0.0, "right_hand": 0.0}
    step = max(1, len(times) // 50)
    for f in range(0, len(times), step):
        pos, _ = canonical_fk(joints, samples["rotations_xyzw"][f],
                              samples["root_translation_m"][f])
        origin = Vector(ps["translation_m"][f])
        for hand in dist:
            dist[hand] += (pos[ids.index(hand)] - origin).length
    hand = min(dist, key=dist.get)
    hand_index = ids.index(hand)
    hand_bone = armature.pose.bones[profile.bone_map[hand]]

    obj = _make_prop_object(prop["prop_id"], prop.get("length_m", 0.9), body_scale)
    scene = bpy.context.scene
    duration = times[-1] - times[0]
    n_frames = int(round(duration * fps)) + 1
    previous = None
    for f in range(n_frames):
        t = times[0] + f / fps
        rots = retarget._sample(times, samples["rotations_xyzw"], t, retarget._slerp_row)
        root = retarget._sample(times, samples["root_translation_m"], t, retarget._lerp_vec)
        pos, _ = canonical_fk(joints, rots, root)
        p_pos = Vector(retarget._sample(times, ps["translation_m"], t, retarget._lerp_vec))
        p_rot = retarget._sample(times, ps["rotation_xyzw"], t, _slerp_single)
        p_rot = p_rot if isinstance(p_rot, Quaternion) else retarget._quat(p_rot)

        scene.frame_set(f + 1)
        hand_world = armature.matrix_world @ hand_bone.head
        obj.location = hand_world + c @ ((p_pos - pos[hand_index]) * body_scale)
        rot = c_q @ p_rot @ c_q.inverted()
        if previous is not None:
            rot.make_compatible(previous)
        previous = rot
        obj.rotation_quaternion = rot
        obj.keyframe_insert("location", frame=f + 1)
        obj.keyframe_insert("rotation_quaternion", frame=f + 1)
    return obj, hand


def _slerp_single(qa, qb, f):
    return retarget._quat(qa).slerp(retarget._quat(qb), f)


CLIP_NAME_CHARS = set("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_-")


def load_clips(path):
    """clips.json (docs/v1.md): [{name, start_s, end_s}] in result time; validated."""
    clips = json.loads(pathlib.Path(path).read_text(encoding="utf-8"))["clips"]
    seen = set()
    for clip in clips:
        name = clip["name"]
        if not name or set(name) - CLIP_NAME_CHARS or name in seen:
            raise RuntimeError(f"invalid or duplicate clip name {name!r}")
        if not 0 <= clip["start_s"] < clip["end_s"]:
            raise RuntimeError(f"clip {name!r}: need 0 <= start_s < end_s")
        seen.add(name)
    return clips


def export_clips(clips, actors, props, out, fps):
    """One animation FBX per actor (and per prop) per clip, over the clip's frame range."""
    scene = bpy.context.scene
    full = (scene.frame_start, scene.frame_end)
    report = []
    try:
        for clip in clips:
            first = round(clip["start_s"] * fps) + 1
            last = min(round(clip["end_s"] * fps) + 1, full[1])
            if last <= first:
                raise RuntimeError(f"clip {clip['name']!r} is outside the take")
            scene.frame_start, scene.frame_end = first, last
            cdir = out / "clips" / clip["name"]
            cdir.mkdir(parents=True, exist_ok=True)
            files = []
            for actor, _motion, armature, _result in actors:
                path = cdir / f"{actor['actor_id']}.fbx"
                export.export_fbx(path, armature, include_meshes=False)
                files.append(path.name)
            for prop_id, obj in props:
                path = cdir / f"{prop_id}.fbx"
                export.export_object_fbx(path, obj)
                files.append(path.name)
            report.append({**clip, "frame_start": first, "frame_end": last, "files": files})
    finally:
        scene.frame_start, scene.frame_end = full
    (out / "clips").mkdir(parents=True, exist_ok=True)
    (out / "clips" / "clips_report.json").write_text(
        json.dumps({"fps": fps, "clips": report}, indent=2), encoding="utf-8")
    return report


def run_scene(scene_path, out_dir, fps=30, clips=None):
    """Bake the scene. Without clips: full-take exports + preview.glb + bake_report.json.
    With clips: only the per-clip FBX files (and clips/clips_report.json)."""
    scene_path = pathlib.Path(scene_path)
    base = scene_path.parent
    data = json.loads(scene_path.read_text(encoding="utf-8"))
    if not str(data.get("schema_version", "")).startswith("scene/1."):
        raise RuntimeError(f"unsupported scene schema {data.get('schema_version')!r}")
    out = pathlib.Path(out_dir)
    out.mkdir(parents=True, exist_ok=True)

    bpy.ops.wm.read_factory_settings(use_empty=True)
    for action in list(bpy.data.actions):
        bpy.data.actions.remove(action)

    report = {"actors": [], "props": [], "blender": bpy.app.version_string, "fps": fps}
    travel_scale = None
    actors = []
    for actor in data["actors"]:
        motion = load_motion(_resolve(base, actor["motion"]))
        armature = import_rig_into_scene(_resolve(base, actor["rig"]))
        armature.name = f"{actor['actor_id']}_rig"
        # Drop actions the FBX brought with it.
        for action in list(bpy.data.actions):
            if action.users == 0 or action.name.startswith(("Armature|", "mixamo")):
                bpy.data.actions.remove(action)
        profile, missing = detect_profile(b.name for b in armature.data.bones)
        if missing:
            raise RuntimeError(f"{actor['actor_id']}: rig does not match profile "
                               f"{profile.name!r}; missing bones: {missing}")
        retarget.check_target_rest_pose(armature, profile)
        result = retarget.bake(motion, armature, profile, fps=fps,
                               action_name=actor["actor_id"], travel_scale=travel_scale)
        if travel_scale is None:
            travel_scale = result["travel_scale"]
        result.update(actor_id=actor["actor_id"], profile=profile.name)
        report["actors"].append(result)
        actors.append((actor, motion, armature, result))

    props = []
    for actor, motion, armature, result in actors:
        profile, _ = detect_profile(b.name for b in armature.data.bones)
        for prop in motion.get("props") or []:
            obj, hand = bake_prop(prop, motion, armature, profile, result["hip_scale"], fps)
            props.append((prop["prop_id"], obj))
            report["props"].append({"prop_id": prop["prop_id"], "actor_id": actor["actor_id"],
                                    "hand": hand, "fbx": f"{prop['prop_id']}.fbx",
                                    "length_m": prop.get("length_m", 0.9)})

    if clips is not None:
        report["clips"] = export_clips(clips, actors, props, out, fps)
        return report

    for actor, _motion, armature, result in actors:
        adir = out / actor["actor_id"]
        adir.mkdir(exist_ok=True)
        export.export_fbx(adir / "animation.fbx", armature, include_meshes=False)
        export.export_fbx(adir / "character.fbx", armature, include_meshes=True)
        # BVH needs this actor's action alone on the timeline; it exports the active armature.
        result["bvh"] = export.export_bvh(adir / "animation.bvh", armature)
    for prop_id, obj in props:
        export.export_object_fbx(out / f"{prop_id}.fbx", obj)

    glb = out / "preview.glb"
    export.export_preview_glb(glb)
    report["preview_glb"] = glb.name
    # The viewer maps canonical skeletons onto the GLB with the same per-actor mapping.
    report["canonical_to_preview"] = {
        r["actor_id"]: {"origin": r["source_root_rest"], "offset_blender": r["target_hip_world"],
                        "scale": r["travel_scale"], "body_scale": r["hip_scale"]}
        for r in report["actors"]}
    (out / "bake_report.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
    return report

