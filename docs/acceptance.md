# Milestone 1 acceptance (5-second proof)

From [note 04](notes/04%20-%20Test%20Assets%20and%20Acceptance.md), made checkable. "Auto" checks run in tests;
"manual" ones are recorded in `docs/runs/<date>.md` for each baseline run.

| # | Criterion | How | Status |
|---|-----------|-----|--------|
| 1 | Extracted timeline matches the source (duration within one output frame). | auto (media test) | passing locally |
| 2 | Timestamps strictly increasing; missing / low-confidence data flagged per joint. | auto (schema + tests) | |
| 3 | Fixed segment lengths; unit quaternions; no NaN/Inf. | auto | |
| 4 | Basis conversion and FK round trip on synthetic poses. | auto (python tests) | passing (46 tests) |
| 5 | Subject-left stays subject-left through Python → Blender; root travel independent of rig placement. | auto (`blender/tests/test_bake_known_answer.py`) | passing on Blender 5.2.2 |
| 6 | Motion visibly follows the source; no persistent L/R swap or inverted limbs. | manual review of bake | first look plausible (2026-12-03); owner review pending |
| 7 | FBX imports into Unity 6.3 with a valid Humanoid Avatar and plays in an Animator. | `validation/unity/` | |
| 8 | Root travel direction and scale plausible; labelled approximate. | manual | |
| 9 | Record inference time, hardware, detection rate, jitter, foot slide, obvious failures; raw vs filtered. | run report | |

Thresholds for 6, 8 and 9 are set after the first baseline run, not before.
