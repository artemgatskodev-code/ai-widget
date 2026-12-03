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

if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force $app | Out-Null

# AiwPack=true keeps these inner builds from packing again.
$common = @('-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '-o', $app,
            '--artifacts-path', $build, '-p:AiwPack=true', '--nologo', '-v', 'q')
dotnet publish "$root\AiWidget\AiWidget.csproj" @common
if ($LASTEXITCODE -ne 0) { throw 'Widget publish failed' }
dotnet publish "$root\AiWidget.Hook\AiWidget.Hook.csproj" @common
if ($LASTEXITCODE -ne 0) { throw 'Hook publish failed' }

Get-ChildItem $app -Filter *.pdb | Remove-Item
Copy-Item "$root\setup\*" $stage

$tmp = Join-Path $dist "AiWidget.tmp.zip"
if (Test-Path $tmp) { Remove-Item $tmp }
Compress-Archive -Path $stage -DestinationPath $tmp -CompressionLevel Optimal
Move-Item $tmp $zip -Force
Remove-Item $stage -Recurse -Force

$mb = [math]::Round((Get-Item $zip).Length / 1MB, 1)
Write-Host "Package: $zip ($mb MB)"
