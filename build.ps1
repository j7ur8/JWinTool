<#
.SYNOPSIS
  Builds, tests and packages JWinTool.

.DESCRIPTION
  Mirrors JMacTool's build-app.sh role. Produces dist\JWinTool\, a folder that
  runs by double-click on a machine with no .NET installed (the runtime is
  published alongside the two entry points).

  Run this from pwsh. The SDK lookup and NuGet restore are handled here rather
  than assumed: pass -DotNetRoot if dotnet is not on the PATH, and -Proxy if a
  proxy is needed for the download.

.EXAMPLE
  pwsh -File build.ps1
  pwsh -File build.ps1 -SkipTests -Configuration Debug
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [switch]$SkipTests,

    # Self-contained is the default so dist\JWinTool runs without the SDK.
    # Pass -FrameworkDependent to get a tiny output that needs .NET installed.
    [switch]$FrameworkDependent,

    [string]$DotNetRoot = '',

    [string]$Proxy = 'http://127.0.0.1:7890',

    [string]$Runtime = 'win-x64'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = $PSScriptRoot
$dist = Join-Path $root 'dist'
$appDir = Join-Path $dist 'JWinTool'
$version = (Get-Content (Join-Path $root 'VERSION') -Raw).Trim()

function Write-Step($message) { Write-Host "==> $message" -ForegroundColor Cyan }
function Write-Note($message) { Write-Host "    $message" -ForegroundColor DarkGray }

# ---------------------------------------------------------------------------
# Locate the SDK
# ---------------------------------------------------------------------------
function Resolve-DotNet {
    $candidates = [System.Collections.Generic.List[string]]::new()
    if ($DotNetRoot) { $candidates.Add((Join-Path $DotNetRoot 'dotnet.exe')) }
    if ($env:DOTNET_ROOT) { $candidates.Add((Join-Path $env:DOTNET_ROOT 'dotnet.exe')) }
    $candidates.Add((Join-Path $env:LOCALAPPDATA 'dotnet\dotnet.exe'))

    # A portable SDK may also sit in a Program Files folder or the root of any
    # fixed drive.
    foreach ($drive in [System.IO.DriveInfo]::GetDrives()) {
        if ($drive.DriveType -eq 'Fixed') {
            $driveRoot = $drive.RootDirectory.FullName
            $candidates.Add((Join-Path $driveRoot 'Program Files\dotnet\dotnet.exe'))
            $candidates.Add((Join-Path $driveRoot 'dotnet\dotnet.exe'))
        }
    }

    $onPath = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($onPath) { $candidates.Add($onPath.Source) }

    foreach ($candidate in $candidates) {
        # A runtime-only install has no sdk folder; prefer the one that does.
        if ($candidate -and (Test-Path $candidate) -and
            (Test-Path (Join-Path (Split-Path $candidate -Parent) 'sdk'))) {
            return $candidate
        }
    }

    throw "No .NET SDK found. Run `pwsh -File bootstrap-sdk.ps1` first, or pass -DotNetRoot <dir>."
}

$dotnet = Resolve-DotNet
$sdkVersion = & $dotnet --version
Write-Step "Using .NET SDK $sdkVersion ($dotnet)"

# NuGet must reach the network for the test packages. The proxy is scoped to
# this process only: nothing is persisted.
if ($Proxy) {
    $env:HTTP_PROXY = $Proxy
    $env:HTTPS_PROXY = $Proxy
    $env:NO_PROXY = 'localhost,127.0.0.1,::1'
}
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_ROOT = Split-Path $dotnet -Parent

$selfContained = -not $FrameworkDependent
$selfContainedArg = if ($selfContained) { '--self-contained' } else { '--no-self-contained' }

# ---------------------------------------------------------------------------
# Build
# ---------------------------------------------------------------------------
$projects = @(
    'src/JWinTool.Core/JWinTool.Core.csproj',
    'src/JWinTool.App/JWinTool.App.csproj',
    'src/JWinTool.Cli/JWinTool.Cli.csproj',
    'src/JWinTool.Installer/JWinTool.Installer.csproj'
)

Write-Step "Building ($Configuration)"
foreach ($project in $projects) {
    & $dotnet build (Join-Path $root $project) -c $Configuration --nologo -v minimal
    if ($LASTEXITCODE -ne 0) { throw "Build failed for $project" }
}

# ---------------------------------------------------------------------------
# Test
# ---------------------------------------------------------------------------
if (-not $SkipTests) {
    Write-Step 'Running tests'
    & $dotnet test (Join-Path $root 'tests/JWinTool.Core.Tests/JWinTool.Core.Tests.csproj') `
        -c $Configuration --nologo -v minimal
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
} else {
    Write-Note 'Tests skipped (-SkipTests)'
}

# ---------------------------------------------------------------------------
# Publish
# ---------------------------------------------------------------------------
Write-Step "Publishing to $appDir"
if (Test-Path $appDir) { Remove-Item -Recurse -Force $appDir }
New-Item -ItemType Directory -Force -Path $appDir | Out-Null

# Both entry points publish into the SAME folder: they share the engine and the
# same runtime, so publishing separately would duplicate ~150 MB. Publishing is a
# merge, not a wipe, so the tray app's WinForms runtime and the CLI's
# runtimeconfig.json coexist.
$publishTargets = @('src/JWinTool.App/JWinTool.App.csproj', 'src/JWinTool.Cli/JWinTool.Cli.csproj')

foreach ($project in $publishTargets) {
    Write-Note (Split-Path $project -Leaf)
    & $dotnet publish (Join-Path $root $project) `
        -c $Configuration `
        -r $Runtime `
        $selfContainedArg `
        -o $appDir `
        --nologo `
        -v minimal
    if ($LASTEXITCODE -ne 0) { throw "Publish failed for $project" }
}

# ---------------------------------------------------------------------------
# Short command shims
# ---------------------------------------------------------------------------
# `jp` is the everyday command; `jpmanager` keeps existing docs and aliases
# working, the same compatibility the macOS build keeps for the CLI name.
foreach ($shim in @('jp.cmd', 'jpmanager.cmd')) {
    $body = "@echo off`r`n`"%~dp0JWinTool.Cli.exe`" %*`r`n"
    Set-Content -Path (Join-Path $appDir $shim) -Value $body -Encoding ASCII -NoNewline
}

# ---------------------------------------------------------------------------
# Verify
# ---------------------------------------------------------------------------
foreach ($expected in @('JWinTool.exe', 'JWinTool.Cli.exe', 'jp.cmd')) {
    if (-not (Test-Path (Join-Path $appDir $expected))) {
        throw "Expected $expected in $appDir but it is not there."
    }
}

Write-Step 'Smoke test'
$cli = Join-Path $appDir 'JWinTool.Cli.exe'
& $cli --help | Select-Object -First 3 | ForEach-Object { Write-Note $_ }
if ($LASTEXITCODE -ne 0) { throw "The packaged CLI returned $LASTEXITCODE for --help." }

# ---------------------------------------------------------------------------
# Setup installer
# ---------------------------------------------------------------------------
# The payload folder is zipped and embedded into a single self-contained
# JWinTool-setup-<version>.exe, so the setup runs anywhere and installs the
# whole program from one file. The installer is always self-contained: it has
# to work on machines with no .NET, regardless of -FrameworkDependent.
# Bundle compression stays OFF: it would shave the exe to under the
# uncompressed payload size and the embedding check below would lose its
# meaning (an already-zipped resource barely deflates a second time).
Write-Step 'Packaging installer'
$payloadZip = Join-Path $dist 'payload.zip'
if (Test-Path $payloadZip) { Remove-Item $payloadZip -Force }
[IO.Compression.ZipFile]::CreateFromDirectory($appDir, $payloadZip)

$setupDir = Join-Path $dist 'setup'
& $dotnet publish (Join-Path $root 'src/JWinTool.Installer/JWinTool.Installer.csproj') `
    -c $Configuration `
    -r $Runtime `
    --self-contained `
    -p:PublishSingleFile=true `
    -p:PayloadZipPath=$payloadZip `
    -o $setupDir `
    --nologo `
    -v minimal
if ($LASTEXITCODE -ne 0) { throw 'Publishing the installer failed.' }

$setupExe = Join-Path $dist "JWinTool-setup-$version.exe"
Move-Item (Join-Path $setupDir 'JWinTool.Setup.exe') $setupExe -Force
Remove-Item -Recurse -Force $setupDir
Remove-Item -Force $payloadZip

# Launching the elevated setup would pop UAC mid-build, so verify by size
# instead: the exe has to be bigger than the payload it claims to carry.
$payloadBytes = [long](Get-ChildItem $appDir -Recurse -File | Measure-Object -Property Length -Sum).Sum
$setupBytes = (Get-Item $setupExe).Length
if ($setupBytes -le $payloadBytes) {
    throw "The setup exe ($setupBytes bytes) does not contain the payload ($payloadBytes bytes)."
}

$size = (Get-ChildItem $appDir -Recurse -File | Measure-Object -Property Length -Sum).Sum
Write-Host ''
Write-Host "Built $appDir ($version, $([math]::Round($size / 1MB, 1)) MiB)" -ForegroundColor Green
Write-Note 'JWinTool.exe     tray application'
Write-Note 'JWinTool.Cli.exe command line (or: jp)'
Write-Note "JWinTool-setup-$version.exe installer ($([math]::Round($setupBytes / 1MB, 1)) MiB)"
