# Unity validation plan

Target Unity 6.3 LTS (6000.3.13f1), Blender 5.x and a constrained Mixamo-style humanoid.
This is a plan only. No Unity project, import or Animator playback has been performed.
The first milestone is the five-second video-to-FBX playback proof.

1. Run the Python five-second proof. Retain the local motion JSON and manifest.
2. Use Claude's Blender adapter to import the mannequin, retarget/bake and produce
   character-plus-animation and animation-only FBX. Record Blender version, exporter
   settings, sample rate and source/model hashes.
3. Create a validation project when separately requested. Keep private imports in
   ignored `Assets/Imported/`; never commit the source clip or mannequin.
4. Import character FBX at meter scale as Humanoid. Create/configure its Avatar and
   confirm validity, anatomical sides, T-pose, hips/spine/chest/head/limb/foot mapping.
5. Add a floor grid, an Animator and a controller playing the baked clip without
   looping. Review front, side and perspective views against source footage.
6. Inspect asymmetric gestures, heading, bend direction, flips, shoulder pose, rest
   offsets, constant lengths, jitter, foot sliding and floor penetration. Compare
   first/last poses and duration within one export frame of source PTS coverage.
7. Test Animator root motion enabled/disabled. Record displacement, vertical bob and
   floor behavior against the Python root track. Account for importer root-transform
   settings and label travel approximate.
8. Test animation-only FBX using the matching character Avatar workflow. Copy an Avatar
   only when its imported skeleton matches the hierarchy. Compare playback to the
   character-plus-animation export; retarget to a second compatible Humanoid too.
9. Save Unity/Blender versions, Avatar validity, duration, sample rate, root travel,
   screenshots/video and visible failures in a local report.

Future Editor automation should verify importer settings, Avatar validity, clip
duration, finite sampled transforms, Animator playback and root motion. Use asymmetric
synthetic motion to check Blender basis and Unity handedness. Python-launched checks
must be marked `unity` and skip without the Editor/project. Import success and math
tests do not establish visual animation quality.
