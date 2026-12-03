---
tags: [motion-capture, sablewren, project]
status: prototyping
created: 2026-12-02
---
# Sablewren Motion Studio
Working title. Standalone local-first motion capture application for game animation, initially targeting Windows and Unity humanoids.

## Core modes
- Video to Animation: import an ordinary video, trim, reconstruct motion, preview, export.
- Live Capture: select webcam, preview tracking, countdown, record a take, retain source video and timestamps, then reconstruct and refine using the same offline pipeline.
- Viewport modes: plain skeleton, default mannequin, imported rigged character; optional skeleton overlay, floor grid and root trajectory.
- Motion data stays independent of target character; retarget without reprocessing source.

## Project notes
- [[01 - MVP and Roadmap]]
- [[02 - Architecture and Motion Pipeline]]
- [[03 - Viewport and Character Import]]
- [[04 - Test Assets and Acceptance]]
- [[05 - Development Workflow and Risks]]

## First milestone
Five-second footage → reconstructed skeleton → mannequin → FBX → Unity Humanoid playback. No implementation or quality claims yet.
