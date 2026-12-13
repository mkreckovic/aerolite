# Builds installer\output\AeroLite-Setup-<version>.exe. Needs the .NET SDK and Inno Setup 7.

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$publish = Join-Path $PSScriptRoot 'publish'

[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
$version = "$($props.Project.PropertyGroup.Version)".Trim()
if (-not $version) { throw 'No <Version> in Directory.Build.props.' }

$compiler = @(
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 7\ISCC.exe'),
    (Join-Path $env:ProgramFiles 'Inno Setup 7\ISCC.exe'),
    (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 7\ISCC.exe')
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $compiler) { throw 'Inno Setup 7 was not found. Install it with: winget install JRSoftware.InnoSetup.7' }

if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }

# Self-contained, so the laptop needs no .NET installed.
& dotnet publish (Join-Path $root 'src\AeroLite.App') -c Release -r win-x64 --self-contained true `
    -p:PublishReadyToRun=true -p:DebugType=none -o $publish --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }

& $compiler "/DAppVersion=$version" /Qp (Join-Path $PSScriptRoot 'AeroLite.iss')
if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed with exit code $LASTEXITCODE." }

$setup = Join-Path $PSScriptRoot "output\AeroLite-Setup-$version.exe"
"{0}  ({1:N1} MB)" -f $setup, ((Get-Item $setup).Length / 1MB)
