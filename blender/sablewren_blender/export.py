# SPDX-License-Identifier: GPL-3.0-or-later
"""FBX/BVH export settings for Unity Humanoid import (Unity 6.3 LTS)."""

import bpy

FBX_COMMON = dict(
    use_selection=True,
    apply_scale_options="FBX_SCALE_ALL",
    axis_forward="-Z",
    axis_up="Y",
    add_leaf_bones=False,
    primary_bone_axis="Y",
    secondary_bone_axis="X",
    bake_anim=True,
    bake_anim_use_all_bones=True,
    bake_anim_use_nla_strips=False,
    bake_anim_use_all_actions=False,
    bake_anim_force_startend_keying=True,
    bake_anim_step=1.0,
    bake_anim_simplify_factor=0.0,
)


def _select_only(objects):
    bpy.ops.object.select_all(action="DESELECT")
    for obj in objects:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = objects[0]


def export_fbx(path, armature, include_meshes):
    objs = [armature]
    if include_meshes:
        objs += [o for o in bpy.data.objects
                 if o.type == "MESH" and o.find_armature() == armature]
    _select_only(objs)
    types = {"ARMATURE", "MESH"} if include_meshes else {"ARMATURE"}
    bpy.ops.export_scene.fbx(filepath=str(path), object_types=types, **FBX_COMMON)


def export_bvh(path, armature):
    """BVH is a baseline interchange format; returns False if the exporter is absent."""
    if not hasattr(bpy.ops.export_anim, "bvh"):
        return False
    _select_only([armature])
    scene = bpy.context.scene
    try:
        bpy.ops.export_anim.bvh(filepath=str(path), frame_start=scene.frame_start,
                                frame_end=scene.frame_end, rotate_mode="NATIVE",
                                root_transform_only=False)
    except (AttributeError, RuntimeError):
        return False
    return True


def export_object_fbx(path, obj):
    """A single animated object (prop) as its own FBX."""
    _select_only([obj])
    bpy.ops.export_scene.fbx(filepath=str(path), object_types={"MESH", "EMPTY"}, **FBX_COMMON)


def export_preview_glb(path):
    """Everything in the scene as one GLB for the desktop viewer.

    One scene-wide animation (all actors and props baked together), skins, embedded
    textures, Y-up (glTF axes equal the canonical axes).
    """
    bpy.ops.object.select_all(action="DESELECT")
    bpy.ops.export_scene.gltf(
        filepath=str(path),
        export_format="GLB",
        export_yup=True,
        export_skins=True,
        export_animations=True,
        export_animation_mode="SCENE",
        export_anim_scene_split_object=False,  # one clip for every actor and prop
        export_anim_slide_to_zero=True,  # frame 1 -> t = 0, same clock as motion.json
        export_force_sampling=True,
        export_frame_range=True,
        export_apply=False,
        export_image_format="AUTO",
        use_selection=False,
    )
