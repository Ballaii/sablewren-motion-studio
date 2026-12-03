<#
.SYNOPSIS
  Publish Sablewren Animation Studio for this machine and put a shortcut on the desktop.

.DESCRIPTION
  Builds a framework-dependent Release of the desktop app into
  %LOCALAPPDATA%\Programs\Sablewren and creates a "Sablewren Animation Studio" desktop
  shortcut. The worker (python/) and Blender scripts stay in this repository, so the
  app's settings get repo_path pointed here when it is not already set.

  Run from anywhere:  powershell -ExecutionPolicy Bypass -File packaging\windows\publish.ps1
#>
param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\Sablewren'),
    [switch]$NoShortcut
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$project = Join-Path $repo 'apps\desktop\src\Sablewren.Desktop\Sablewren.Desktop.csproj'

if (Get-Process Sablewren.Desktop -ErrorAction SilentlyContinue) {
    throw 'Sablewren Animation Studio is running. Close it, then publish again.'
}

dotnet publish $project -c Release -r win-x64 --self-contained false -o $InstallDir -p:DebugType=none
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }
$exe = Join-Path $InstallDir 'Sablewren.Desktop.exe'

# The published app lives outside the repository, so tell it where the worker is.
$dataDir = Join-Path $env:LOCALAPPDATA 'Sablewren'
$settingsPath = Join-Path $dataDir 'settings.json'
New-Item -ItemType Directory -Force $dataDir | Out-Null
$settings = if (Test-Path $settingsPath) { Get-Content $settingsPath -Raw | ConvertFrom-Json } else { [pscustomobject]@{} }
if (-not ($settings.PSObject.Properties.Name -contains 'repo_path') -or -not $settings.repo_path) {
    $settings | Add-Member -NotePropertyName repo_path -NotePropertyValue $repo -Force
    $settings | ConvertTo-Json -Depth 8 | Set-Content -Encoding utf8 $settingsPath
    Write-Host "Settings: repo_path -> $repo"
}

if (-not $NoShortcut) {
    $desktop = [Environment]::GetFolderPath('Desktop')
    $link = Join-Path $desktop 'Sablewren Animation Studio.lnk'
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($link)
    $shortcut.TargetPath = $exe
    $shortcut.WorkingDirectory = $InstallDir
    $shortcut.IconLocation = "$exe,0"
    $shortcut.Description = 'Sablewren Animation Studio'
    $shortcut.Save()
    Write-Host "Shortcut: $link"
}
Write-Host "Published: $exe"
