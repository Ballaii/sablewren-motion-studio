# Sablewren desktop v0.1

Windows WPF shell on .NET SDK 10.0.203, with a portable net10.0 Core library.
Run these commands from the repository root:

```powershell
dotnet build apps/desktop/Sablewren.Desktop.slnx -warnaserror
dotnet test apps/desktop/Sablewren.Desktop.slnx
dotnet run --project apps/desktop/src/Sablewren.Desktop
```

NuGet restore needs internet access on first build. Packages are pinned in the
project files. Worker process tests require Windows; ordinary tests need no video,
model, Blender, Unity, or running Python worker.

Set up the Python 3.12 worker with `uv sync` in `python/`. Settings can override
repository, worker executable, Blender, pose model and default rig paths. Otherwise
the locator walks upward for `contracts/`, uses the repository's venv worker, then
falls back to `uv run sablewren-worker` with `python/` as working directory.

Choose a video and rig, set the half-open source PTS trim, then Run. Stage progress,
warnings and stderr appear live. Cancel writes a cancel line, closes stdin and kills
the Job Object after 10 seconds if the process has not exited. Workers start suspended
and enter the kill-on-close Job Object before any worker instructions execute.

Settings live at `%LOCALAPPDATA%\Sablewren\settings.json`; new runs live beneath
`%LOCALAPPDATA%\Sablewren\runs\`. Each run preserves its absolute-path `job.json`
beside the worker manifest. Refresh scans manifests; select a run to load motion and
the saved source video. Open output opens its folder and exported files in Explorer.
Runs without a saved job can preview motion but have no source video link.

Playback uses clip time; source video seeks use the first kept raw source timestamp
(falling back to motion trim start). Paused scrubbing seeks immediately, and playback
corrects video drift over 120 ms. Missing media and codec failures appear in the log.
Root travel is always labelled approximate. The viewport, timeline control and theme
are intentionally minimal seams for Claude, documented in `docs/handoff.md`.

`ExportFps` is persisted as a preference; job/1.0 has no export-rate field, so the
current worker/Blender adapter still exports at 30 fps.

Optional private-media integration test (explicitly skipped in CI):

```powershell
$env:SABLEWREN_LOCAL_JOB = '1'
dotnet test apps/desktop/Sablewren.Desktop.slnx --filter Category=LocalOnly --logger 'console;verbosity=normal'
Remove-Item Env:SABLEWREN_LOCAL_JOB
```

This uses `test_assets/video/test_01.mp4`, `test_assets/models/mannequin.fbx` and
Blender at the documented default path, trims [0.04, 5.04), verifies completion,
125 motion samples and all six artifact hashes. Outputs remain under ignored
`out/desktop-proof-<id>/`; no private assets are copied into source control.
