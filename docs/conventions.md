# Conventions (normative)

These rules are shared by the Python pipeline, the Blender adapter and the desktop app.
Changing any of them requires a new major version of `contracts/motion.schema.json`.

## Units

- Length: meters. Time: seconds (float64). Angles in data: quaternions only; radians in code.

## Canonical coordinate frame (glTF style, right-handed)

| Axis | Meaning |
|------|---------|
| +Y   | up |
| +Z   | the character's forward (the subject faces +Z in rest pose) |
| +X   | the character's **left** (X = Y × Z) |

Anatomical left/right always means the **subject's** left/right, never the image's.
Display mirroring is a viewport option and never alters data.

## Quaternions

- Stored as `[x, y, z, w]`, unit length (|q| - 1 < 1e-6), no NaN/Inf.
- Active rotations, column vectors: `v' = R v`.
- Sign continuity: for consecutive samples of the same joint, `dot(q[t], q[t-1]) >= 0`
  (flip the sign of `q[t]` otherwise). Writers enforce this; readers may assume it.

## Forward kinematics (the executable definition)

For joint `j` with parent `p`:

```
L_j(t) = T(rest_translation_j) * R(rest_rotation_j) * R(delta_j(t))
G_j(t) = G_p(t) * L_j(t)          (G_root = L_root)
```

For the root joint, `rest_translation_root` is replaced by
`rest_translation_root + root_translation(t)`.

Identity deltas therefore reproduce the rest pose exactly. In `sablewren.canonical.v1`
every `rest_rotation` is identity and the rest pose is a T-pose.

## Conversions to other tools

Basis change matrix `C` maps canonical vectors to the target space; rotations convert as
`R' = C R C^-1`. Never swap quaternion components by intuition: convert through matrices
and test with asymmetric poses.

| Target | Space | `C` (rows) |
|--------|-------|------------|
| Blender | right-handed, +Z up, character faces -Y | `[[1,0,0],[0,0,-1],[0,1,0]]` |
| Unity   | left-handed, +Y up, character faces +Z, +X right | `[[-1,0,0],[0,1,0],[0,0,1]]` (det = -1, handedness flip) |

For the Unity row the determinant is -1, so the rotation conversion flips handedness; the
FBX exporter and Unity importer normally handle this. Use the table only for code that
writes Unity-space data directly.

## Time

- `time_s` holds the source presentation timestamps (PTS × time base), rebased so the
  first kept frame after trimming is `0.0`. Strictly increasing.
- Nominal FPS is informational. Resampling to an export rate is an explicit, recorded step.

## Root motion

`root_motion.mode` is `"approximate"` (default, per the 2026-12-03 decision) or `"in_place"`.
MediaPipe world landmarks are hip-relative; approximate root travel comes from a separate
estimator and must be labelled as approximate in every UI and export manifest.
