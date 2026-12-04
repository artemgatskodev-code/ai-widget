# Builds AI Widget, installs it to %LOCALAPPDATA%\Programs\AiWidget,
# registers Claude Code hooks (existing hooks are kept, settings.json is backed up)
# and starts the widget.
#   .\install.ps1              install / update
#   .\install.ps1 -Uninstall   remove hooks, autostart and files

param([switch]$Uninstall)
$ErrorActionPreference = 'Stop'

$root   = $PSScriptRoot
$target = Join-Path $env:LOCALAPPDATA 'Programs\AiWidget'
$hook   = Join-Path $target 'aiw-hook.exe'
$app    = Join-Path $target 'AiWidget.exe'

Get-Process AiWidget -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 300

if ($Uninstall) {
    if (Test-Path $hook) { & $hook uninstall }
    Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'AiWidget' -ErrorAction SilentlyContinue
    Remove-Item $target -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host 'AI Widget removed.'
    return
}

Write-Host 'Publishing...'
dotnet publish "$root\AiWidget\AiWidget.csproj" -c Release -o $target --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Widget publish failed' }
dotnet publish "$root\AiWidget.Hook\AiWidget.Hook.csproj" -c Release -r win-x64 -o $target --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Hook publish failed' }

Write-Host 'Registering Claude Code hooks...'
& $hook install
if ($LASTEXITCODE -ne 0) { throw 'Hook install failed' }

# Autostart at logon (can be toggled from the widget's right-click menu).
Set-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'AiWidget' -Value "`"$app`""

Start-Process $app
Write-Host "Done. Widget installed to $target"
Write-Host 'Restart running Claude Code sessions so they pick up the new hooks.'
