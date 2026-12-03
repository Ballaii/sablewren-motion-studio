# SPDX-License-Identifier: GPL-3.0-or-later
"""Bake canonical motion onto a target armature.

Derivation (docs/conventions.md, canonical rest rotations are identity):
  canonical global rotation  Gr_j = Gr_p * delta_j
  K = A^-1 * C               (C: canonical -> Blender world, A: armature world rotation)
  desired armature-space rotation  D_j = K * Gr_j * K^-1, applied on top of the rest pose
  pose basis  B_j = Rest_j^-1 * (D_p^-1 * D_j) * Rest_j = Rest_j^-1 * K delta_j K^-1 * Rest_j
So each bone's basis depends only on its own canonical local delta. Unmapped target
bones keep an identity basis and pass their parent's rotation through.
This holds when target and source share the rest pose (T-pose for v1 profiles).
"""

import bisect
import math

import bpy
from mathutils import Matrix, Quaternion, Vector

# Canonical (Y up, +Z forward, +X left) -> Blender (Z up, -Y forward, +X left).
CANONICAL_TO_BLENDER = Matrix(((1, 0, 0), (0, 0, -1), (0, 1, 0)))


def _quat(xyzw):
    x, y, z, w = xyzw
    return Quaternion((w, x, y, z))


def _sample(times, rows, t, lerp):
    """Interpolate rows (list per frame) at time t, clamped to the clip."""
    if t <= times[0]:
        return rows[0]
    if t >= times[-1]:
        return rows[-1]
    i = bisect.bisect_right(times, t) - 1
    a, b = times[i], times[i + 1]
    return lerp(rows[i], rows[i + 1], (t - a) / (b - a))


def _slerp_row(ra, rb, f):
    return [_quat(qa).slerp(_quat(qb), f) for qa, qb in zip(ra, rb, strict=True)]


def _lerp_vec(va, vb, f):
    return Vector(va).lerp(Vector(vb), f)


def check_target_rest_pose(armature, profile, tolerance_deg=20.0):
    """Reject rigs whose rest pose is not the T-pose the bake assumes.

    Upper arms must point sideways (subject-left arm toward +X in Blender space after
    the armature transform), legs must point down.
    """
    mw = armature.matrix_world.to_3x3()
    cos_tol = math.cos(math.radians(tolerance_deg))
    expected = {
        "left_upper_arm": Vector((1, 0, 0)), "right_upper_arm": Vector((-1, 0, 0)),
        "left_upper_leg": Vector((0, 0, -1)), "right_upper_leg": Vector((0, 0, -1)),
    }
    problems = []
    for joint, want in expected.items():
        bone = armature.data.bones[profile.bone_map[joint]]
        direction = (mw @ (bone.tail_local - bone.head_local)).normalized()
        if direction.dot(want) < cos_tol:
            problems.append(f"{bone.name} points {tuple(round(c, 2) for c in direction)}, "
                            f"expected {tuple(want)}")
    if problems:
        raise ValueError("rig rest pose is not a T-pose facing -Y: " + "; ".join(problems))


def rig_floor_z(armature):
    """Rest floor height in world Z: lowest point of the rig's skinned meshes (soles),
    or of its bones when it has no mesh."""
    meshes = [o for o in bpy.data.objects if o.type == "MESH" and o.find_armature() == armature]
    if meshes:
        return min((o.matrix_world @ Vector(c)).z for o in meshes for c in o.bound_box)
    mw = armature.matrix_world
    return min(min((mw @ b.head_local).z, (mw @ b.tail_local).z) for b in armature.data.bones)


def bake(motion, armature, profile, fps=30, action_name="sablewren_take", travel_scale=None):
    """Bake motion onto armature. travel_scale overrides how canonical root displacement is
    scaled (scene mode uses one shared value so paired actors stay aligned); the body
    itself always keeps the rig's own proportions."""
    joints = motion["skeleton"]["joints"]
    samples = motion["samples"]
    times = samples["time_s"]
    joint_ids = [j["id"] for j in joints]
    root_index = next(i for i, j in enumerate(joints) if j["parent_index"] == -1)
    warnings = []

    a_rot = armature.matrix_world.to_quaternion()
    k = a_rot.inverted() @ CANONICAL_TO_BLENDER.to_quaternion()
    k_inv = k.inverted()

    bones = {}
    for i, jid in enumerate(joint_ids):
        name = profile.bone_map.get(jid)
        if name is None or name not in armature.pose.bones:
            warnings.append(f"canonical joint {jid!r} has no target bone; left at rest")
            continue
        rest = armature.data.bones[name].matrix_local.to_quaternion()
        bones[i] = (armature.pose.bones[name], rest, rest.inverted())

    for pb in armature.pose.bones:
        pb.rotation_mode = "QUATERNION"
        pb.rotation_quaternion = Quaternion()
        pb.location = Vector()

    # Root translation: scale canonical meters to the target's hip height.
    root_rest = Vector(joints[root_index]["rest_translation_m"])
    floor = motion.get("root_motion", {}).get("floor_height_m") or 0.0
    root_bone_name = profile.bone_map["hips"]
    root_data = armature.data.bones[root_bone_name]
    target_hip_world = armature.matrix_world @ root_data.head_local
    # Hip height is measured above the rig's own rest floor (lowest bone point), so
    # moving the rig in the scene does not change the travel scale.
    target_floor_z = rig_floor_z(armature)
    source_hip_height = root_rest.y - floor
    target_hip_height = target_hip_world.z - target_floor_z
    if source_hip_height <= 0 or target_hip_height <= 0:
        raise ValueError(f"non-positive hip height: source {source_hip_height:.4f} m, "
                         f"target {target_hip_height:.4f} m")
    scale = target_hip_height / source_hip_height
    travel = scale if travel_scale is None else travel_scale
    inv_world = armature.matrix_world.inverted()
    root_rest_rot_inv = root_data.matrix_local.to_3x3().normalized().inverted()
    in_place = motion.get("root_motion", {}).get("mode") == "in_place"

    if armature.animation_data is None:
        armature.animation_data_create()
    armature.animation_data.action = bpy.data.actions.new(action_name)

    duration = times[-1] - times[0]
    n_frames = int(round(duration * fps)) + 1
    previous = {}
    for f in range(n_frames):
        t = times[0] + f / fps
        rots = _sample(times, samples["rotations_xyzw"], t, _slerp_row)
        rots = [q if isinstance(q, Quaternion) else _quat(q) for q in rots]
        for i, (pb, rest, rest_inv) in bones.items():
            basis = rest_inv @ (k @ rots[i] @ k_inv) @ rest
            if i in previous:
                basis.make_compatible(previous[i])
            previous[i] = basis
            pb.rotation_quaternion = basis
            pb.keyframe_insert("rotation_quaternion", frame=f + 1)

        # Root displacement from rest, scaled, applied at the rig's own rest hip position.
        d = Vector(_sample(times, samples["root_translation_m"], t, _lerp_vec))
        if in_place:
            d.x = d.z = 0.0
        world = target_hip_world + CANONICAL_TO_BLENDER @ (d * travel)
        arm = inv_world @ world
        root_pb = armature.pose.bones[root_bone_name]
        root_pb.location = root_rest_rot_inv @ (arm - root_data.head_local)
        root_pb.keyframe_insert("location", frame=f + 1)

    scene = bpy.context.scene
    scene.render.fps, scene.render.fps_base = int(fps), 1.0
    scene.frame_start, scene.frame_end = 1, n_frames
    return {"frames": n_frames, "fps": fps, "mapped_joints": len(bones),
            "hip_scale": scale, "travel_scale": travel,
            "target_hip_world": list(target_hip_world), "source_root_rest": list(root_rest),
            "warnings": warnings}
