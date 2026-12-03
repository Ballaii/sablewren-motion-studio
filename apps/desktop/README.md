# Desktop shell (deferred)

Phase 3 placeholder only. The first milestone is the five-second Python -> Blender ->
Unity proof. No WPF project or viewport is implemented.

A later Windows WPF shell will host the Python worker using the shared worker protocol,
read UTF-8 NDJSON on stdout, retain stderr logs, hold stdin open until cancel and own
a Windows Job Object for descendant cleanup. Rendering, persistence, packaging and
webcam UX follow acceptance of the motion/export proof.
