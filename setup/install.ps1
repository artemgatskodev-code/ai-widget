# AI Widget setup (ready-made build, nothing else needed: .NET is bundled).
# Copies the app to %LOCALAPPDATA%\Programs\AiWidget, registers the Claude Code / Codex hooks
# (other hooks are kept, settings.json is backed up), turns on autostart and starts the widget.
#   install.ps1              install / update
#   install.ps1 -Uninstall   remove hooks, autostart and files

param([switch]$Uninstall)
$ErrorActionPreference = 'Stop'

$source = Join-Path $PSScriptRoot 'app'
$target = Join-Path $env:LOCALAPPDATA 'Programs\AiWidget'
$hook   = Join-Path $target 'aiw-hook.exe'
$app    = Join-Path $target 'AiWidget.exe'
$run    = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'

Get-Process AiWidget -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 300

if ($Uninstall) {
    if (Test-Path $hook) { & $hook uninstall }
    Remove-ItemProperty -Path $run -Name 'AiWidget' -ErrorAction SilentlyContinue
    Remove-Item $target -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host 'AI Widget removed.'
    return
}

if (-not (Test-Path (Join-Path $source 'AiWidget.exe'))) { throw "App files not found in $source" }

Write-Host "Copying to $target..."
if (Test-Path $target) { Remove-Item $target -Recurse -Force }
New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item (Join-Path $source '*') $target -Recurse -Force
# Files from a downloaded zip carry the "from the internet" mark; drop it so Windows doesn't nag on every start.
Get-ChildItem $target -Recurse -File | Unblock-File

Write-Host 'Registering hooks...'
& $hook install
if ($LASTEXITCODE -ne 0) { throw 'Hook install failed' }

Set-ItemProperty -Path $run -Name 'AiWidget' -Value "`"$app`""

Start-Process $app
Write-Host 'Done. AI Widget is running (right-click it for settings).'
Write-Host 'Restart running Claude Code / Codex sessions so they pick up the hooks.'
