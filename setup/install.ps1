# AI Widget setup (ready-made build, nothing else needed: .NET is bundled).
# Copies the app to %LOCALAPPDATA%\Programs\AiWidget, registers the Claude Code / Codex hooks
# (other hooks are kept, settings.json is backed up), turns on autostart and starts the widget.
#   install.ps1              install / update
#   install.ps1 -Uninstall   remove hooks, autostart and files
#   install.ps1 -Update      run by the widget itself for a downloaded update: no window, leaves autostart as it is,
#                            logs to %LOCALAPPDATA%\AiWidget\update.log and starts the old version again if it fails

param([switch]$Uninstall, [switch]$Update)
$ErrorActionPreference = 'Stop'

$source = Join-Path $PSScriptRoot 'app'
$target = Join-Path $env:LOCALAPPDATA 'Programs\AiWidget'
$old    = "$target.old"
$hook   = Join-Path $target 'aiw-hook.exe'
$app    = Join-Path $target 'AiWidget.exe'
$run    = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'

if ($Update) {
    Start-Transcript -Path (Join-Path $env:LOCALAPPDATA 'AiWidget\update.log') -Force | Out-Null
    # The widget exits by itself right after starting this script: give it a moment to save its state.
    Get-Process AiWidget -ErrorAction SilentlyContinue | Wait-Process -Timeout 10 -ErrorAction SilentlyContinue
}
Get-Process AiWidget -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 300

if ($Uninstall) {
    if (Test-Path $hook) { & $hook uninstall }
    Remove-ItemProperty -Path $run -Name 'AiWidget' -ErrorAction SilentlyContinue
    Remove-Item $target -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host 'AI Widget removed.'
    return
}

try {
    if (-not (Test-Path (Join-Path $source 'AiWidget.exe'))) { throw "App files not found in $source" }

    # Move the installed version aside first: a rename fails as a whole while any of its files is in use
    # (aiw-hook.exe runs briefly on every agent tool call), so a busy install is retried, never half deleted.
    if (Test-Path $old) { Remove-Item $old -Recurse -Force -ErrorAction SilentlyContinue }
    if (Test-Path $target) {
        for ($i = 1; ; $i++) {
            try { Rename-Item $target $old; break }
            catch { if ($i -ge 20) { throw }; Start-Sleep -Milliseconds 500 }
        }
    }

    Write-Host "Copying to $target..."
    try {
        New-Item -ItemType Directory -Force $target | Out-Null
        Copy-Item (Join-Path $source '*') $target -Recurse -Force
    } catch {
        # Put the previous version back.
        Remove-Item $target -Recurse -Force -ErrorAction SilentlyContinue
        if (Test-Path $old) { Rename-Item $old $target }
        throw
    }
    Remove-Item $old -Recurse -Force -ErrorAction SilentlyContinue
    # Files from a downloaded zip carry the "from the internet" mark; drop it so Windows doesn't nag on every start.
    Get-ChildItem $target -Recurse -File | Unblock-File

    Write-Host 'Registering hooks...'
    & $hook install
    if ($LASTEXITCODE -ne 0) { throw 'Hook install failed' }

    # An update keeps the user's choice ("Start with Windows" in the widget's menu).
    if (-not $Update) { Set-ItemProperty -Path $run -Name 'AiWidget' -Value "`"$app`"" }

    Start-Process $app
    Write-Host 'Done. AI Widget is running (right-click it for settings).'
    if (-not $Update) { Write-Host 'Restart running Claude Code / Codex sessions so they pick up the hooks.' }
} catch {
    if (-not $Update) { throw }
    Write-Host "Update failed: $_"
    # Don't leave the user without a widget: start whatever is installed now.
    if (Test-Path $app) { Start-Process $app }
} finally {
    if ($Update) { Stop-Transcript | Out-Null }
}
