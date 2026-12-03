<#
.SYNOPSIS
  Build the portable Windows zip: unzip, double-click, use.

.DESCRIPTION
  Produces out\portable\Sablewren-<version>-win-x64.zip holding:
    Sablewren.Desktop.exe + the .NET runtime (self-contained publish)
    worker\contracts, worker\blender\sablewren_blender
    worker\python\src (worker source), worker\python\models (MediaPipe pose model)
    worker\python\runtime (standalone CPython 3.12 with the worker's dependencies)
  The app finds worker\ next to its exe. Blender is not bundled; the app picks up an
  installed Blender 5.x or the one set in Settings.

  Needs the dev setup first (python\: uv sync, scripts/download_model.py).
  Run:  powershell -ExecutionPolicy Bypass -File packaging\windows\build_portable.ps1
#>
param(
    [string]$Version = '1.0',
    [switch]$NoZip
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$name = "Sablewren-$Version-win-x64"
$stage = Join-Path $repo "out\portable\$name"
$zip = Join-Path $repo "out\portable\$name.zip"
$project = Join-Path $repo 'apps\desktop\src\Sablewren.Desktop\Sablewren.Desktop.csproj'
$pythonDir = Join-Path $repo 'python'
$standalone = Join-Path $pythonDir '.uv-python\cpython-3.12-windows-x86_64-none'
$model = Join-Path $pythonDir 'models\pose_landmarker_full.task'

foreach ($required in @($standalone, $model)) {
    if (-not (Test-Path $required)) { throw "Missing $required. Run 'uv sync' and 'uv run python scripts/download_model.py' in python\ first." }
}
if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
if (Test-Path $zip) { Remove-Item -Force $zip }
New-Item -ItemType Directory -Force $stage | Out-Null

Write-Host '== App (self-contained)'
dotnet publish $project -c Release -r win-x64 --self-contained true -o $stage -p:DebugType=none
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

Write-Host '== Worker files'
$worker = Join-Path $stage 'worker'
$workerPython = Join-Path $worker 'python'
New-Item -ItemType Directory -Force (Join-Path $worker 'blender'), (Join-Path $workerPython 'models') | Out-Null
Copy-Item -Recurse (Join-Path $repo 'contracts') $worker
Copy-Item -Recurse (Join-Path $repo 'blender\sablewren_blender') (Join-Path $worker 'blender')
Copy-Item (Join-Path $repo 'blender\LICENSE') (Join-Path $worker 'blender\LICENSE')
Copy-Item -Recurse (Join-Path $pythonDir 'src') $workerPython
Copy-Item $model, (Join-Path $pythonDir 'models\README.md') (Join-Path $workerPython 'models')
Get-ChildItem $pythonDir\models -Filter *.json | Copy-Item -Destination (Join-Path $workerPython 'models')

Write-Host '== Python runtime'
$runtime = Join-Path $workerPython 'runtime'
Copy-Item -Recurse $standalone $runtime
Remove-Item -Force -ErrorAction SilentlyContinue (Join-Path $runtime 'Lib\EXTERNALLY-MANAGED')
$runtimePython = Join-Path $runtime 'python.exe'
$requirements = Join-Path $env:TEMP "sablewren-portable-requirements.txt"
Push-Location $pythonDir
try {
    uv export --frozen --no-dev --no-hashes --no-emit-project -o $requirements | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "uv export failed ($LASTEXITCODE)" }
    uv pip install --python $runtimePython --system --break-system-packages --no-cache -r $requirements
    if ($LASTEXITCODE -ne 0) { throw "uv pip install failed ($LASTEXITCODE)" }
} finally { Pop-Location; Remove-Item -Force -ErrorAction SilentlyContinue $requirements }
# The worker source stays outside site-packages so its repository-relative paths resolve
# to worker\ (contracts, blender scripts, model). Relative .pth entries resolve from site-packages.
Set-Content -Encoding ascii (Join-Path $runtime 'Lib\site-packages\sablewren.pth') '..\..\..\src'

Write-Host '== Trim'
Get-ChildItem $stage -Recurse -Directory -Filter __pycache__ | Remove-Item -Recurse -Force
foreach ($unused in 'Lib\test', 'Lib\idlelib', 'Lib\tkinter', 'Lib\turtledemo', 'tcl', 'include', 'libs') {
    $path = Join-Path $runtime $unused
    if (Test-Path $path) { Remove-Item -Recurse -Force $path }
}

Write-Host '== Smoke test'
& $runtimePython -I -c "import sys; sys.path.insert(0, r'$workerPython\src'); import mediapipe, cv2, av, scipy, jsonschema; import sablewren.worker.cli as c; assert c.REPOSITORY.samefile(r'$worker'), c.REPOSITORY; print('worker ok', c.REPOSITORY)"
if ($LASTEXITCODE -ne 0) { throw 'Bundled worker smoke test failed' }
& $runtimePython -c "import sablewren.worker.cli"
if ($LASTEXITCODE -ne 0) { throw 'sablewren.pth does not put the worker on the path' }

Copy-Item (Join-Path $PSScriptRoot 'PORTABLE_README.txt') (Join-Path $stage 'README.txt')
Copy-Item (Join-Path $repo 'LICENSE') (Join-Path $stage 'LICENSE.txt')

if (-not $NoZip) {
    Write-Host '== Zip'
    Push-Location (Split-Path $stage)
    try { tar -a -c -f $zip $name } finally { Pop-Location }
    if ($LASTEXITCODE -ne 0) { throw "zip failed ($LASTEXITCODE)" }
    '{0}  {1:N0} MB' -f $zip, ((Get-Item $zip).Length / 1MB)
}
Write-Host "Staged: $stage"
