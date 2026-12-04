# Builds the standalone package dist\AiWidget.zip: widget + hook with .NET bundled, plus setup scripts.
# Runs automatically after every successful Release build of the widget (see AiWidget.csproj),
# or by hand: .\pack.ps1
$ErrorActionPreference = 'Stop'

$root  = $PSScriptRoot
$dist  = Join-Path $root 'dist'
$stage = Join-Path $dist 'AiWidget'
$app   = Join-Path $stage 'app'
$zip   = Join-Path $dist 'AiWidget.zip'
# Separate bin/obj so the package build never touches the normal (framework-dependent) build outputs.
$build = Join-Path $dist '.build'

# Version: $env:AIW_VERSION (CI sets it from the release tag), else the v* tag on the checked-out commit,
# else the dev version from Directory.Build.props. A leading "v" is dropped: v1.2.3 -> 1.2.3.
$version = $env:AIW_VERSION
if (-not $version) {
    try { $version = & git -C $root describe --tags --exact-match --match 'v*' 2>$null } catch { $version = $null }
}
$versionArgs = @()
if ($version) {
    $version = $version.Trim() -replace '^v', ''
    if ($version -notmatch '^\d+(\.\d+){1,3}(-[0-9A-Za-z.-]+)?$') { throw "Bad version '$version' (expected e.g. 1.2.3 or 1.2.3-beta)" }
    $versionArgs = @("-p:Version=$version")
}

if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force $app | Out-Null

# AiwPack=true keeps these inner builds from packing again.
$common = @('-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
            '--artifacts-path', $build, '-p:AiwPack=true', '--nologo', '-v', 'q') + $versionArgs
dotnet publish "$root\AiWidget\AiWidget.csproj" @common -o $app
if ($LASTEXITCODE -ne 0) { throw 'Widget publish failed' }

# The hook goes to its own folder first and is then copied in. Publishing it straight into $app would let its
# incremental clean delete files its previous publish left there: after a ReadyToRun build that is the whole .NET
# runtime, which the widget needs.
$hookOut = Join-Path $build 'hook-publish'
if (Test-Path $hookOut) { Remove-Item $hookOut -Recurse -Force }
$common += @('-o', $hookOut)

# The Visual Studio 2026 C++ environment scripts call vswhere.exe by name; it lives in the installer folder,
# which is not on PATH by default.
$vsInstaller = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
if ((Test-Path "$vsInstaller\vswhere.exe") -and ($env:PATH -notlike "*$vsInstaller*")) { $env:PATH = "$vsInstaller;$env:PATH" }
# The hook is published as Native AOT (fast startup on every tool call). That needs the Visual Studio C++ build
# tools; without them fall back to ReadyToRun, which works everywhere but starts several times slower.
# AIW_REQUIRE_AOT=1 (CI) turns the fallback off, so a broken AOT build fails instead of shipping the slow hook.
dotnet publish "$root\AiWidget.Hook\AiWidget.Hook.csproj" @common
if ($LASTEXITCODE -ne 0) {
    if ($env:AIW_REQUIRE_AOT -eq '1') { throw 'Native AOT publish of aiw-hook failed (AIW_REQUIRE_AOT=1: no fallback)' }
    Write-Warning 'Native AOT publish of aiw-hook failed (Visual Studio "Desktop development with C++" missing?). Falling back to ReadyToRun.'
    dotnet publish "$root\AiWidget.Hook\AiWidget.Hook.csproj" @common '-p:PublishAot=false'
    if ($LASTEXITCODE -ne 0) { throw 'Hook publish failed' }
}
Copy-Item "$hookOut\*" $app -Recurse -Force

Get-ChildItem $app -Filter *.pdb | Remove-Item
Copy-Item "$root\setup\*" $stage

$tmp = Join-Path $dist "AiWidget.tmp.zip"
if (Test-Path $tmp) { Remove-Item $tmp }
Compress-Archive -Path $stage -DestinationPath $tmp -CompressionLevel Optimal
Move-Item $tmp $zip -Force
Remove-Item $stage -Recurse -Force

$mb = [math]::Round((Get-Item $zip).Length / 1MB, 1)
$shown = if ($version) { $version } else { 'dev build' }
Write-Host "Package: $zip ($mb MB, $shown)"
