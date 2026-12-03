# Blender adapter (GPL-3.0-or-later)

Bakes a `motion/1.x` clip onto a supported rig and exports FBX/BVH for Unity.

```powershell
& "C:\Program Files\Blender Foundation\Blender 5.2\blender.exe" --background --factory-startup --python-exit-code 1 `
  --python blender/sablewren_blender/cli.py -- `
  --motion out/motion.json --rig test_assets/models/mannequin.fbx --out out/export
```

Outputs in `--out`:

| File | Contents |
|------|----------|
| `animation.fbx` | Armature + baked action, no mesh (needs an Avatar from a matching skeleton in Unity) |
| `character.fbx` | Armature + skinned meshes + baked action |
| `animation.bvh` | Baseline interchange (if Blender's BVH exporter is available) |
| `bake_report.json` | Frames, fps, mapped joints, hip scale, warnings |

## Supported rigs (constrained profile, v1)

Only `mixamo` (bone names `mixamorig:*`, T-pose rest). Rigs that lack any mapped bone are
rejected with the list of missing bones. Fingers are left at rest. Unmapped intermediate
bones (`Spine2`, end bones) keep identity pose.

## Math

See the docstring in [`sablewren_blender/retarget.py`](sablewren_blender/retarget.py):
each bone's pose basis is `Rest⁻¹ · K·delta·K⁻¹ · Rest` with `K = A⁻¹·C`, which needs no
hierarchy traversal because canonical rest rotations are identity and both rigs share a
T-pose rest. Root travel is scaled by target hip height ÷ canonical hip height.

## Tests

`tests/test_bake_known_answer.py` bakes `contracts/examples/motion_synthetic_v1.json`
(left arm lowers, root walks 1 m forward) and checks that the subject's **left** arm moves
down, the right arm stays level, and the hips move forward by the scaled distance.
Verified on Blender 5.2.2 LTS with the Mixamo Y Bot.
