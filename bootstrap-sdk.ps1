<#
.SYNOPSIS
  Installs the .NET SDK used to build JWinTool, without administrator rights.

.DESCRIPTION
  Fetches the official .NET SDK zip and unpacks it into a portable folder instead
  of running an installer. Nothing is written outside the target directory and no
  machine-wide PATH or registry entry is created, so this can be re-run safely
  and removed by deleting the folder.

  If the download needs a proxy, pass it with -Proxy. The proxy is only used for
  downloads; it is never persisted.

.EXAMPLE
  pwsh -File bootstrap-sdk.ps1
  pwsh -File bootstrap-sdk.ps1 -Force          # reinstall over an existing copy
#>
[CmdletBinding()]
param(
    # 10.0.401 is the current LTS (support ends 2028-11-14). 8.0 and 9.0 both
    # reach end-of-life on 2026-11-10, so they are not worth targeting.
    [string]$SdkVersion = '10.0.401',

    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'dotnet'),

    [string]$Proxy = 'http://127.0.0.1:7890',

    [switch]$Force
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Write-Step($message) { Write-Host "==> $message" -ForegroundColor Cyan }
function Write-Note($message) { Write-Host "    $message" -ForegroundColor DarkGray }

$zipName = "dotnet-sdk-$SdkVersion-win-x64.zip"
$downloadUrl = "https://builds.dotnet.microsoft.com/dotnet/Sdk/$SdkVersion/$zipName"
$dotnetExe = Join-Path $InstallDir 'dotnet.exe'

# ---------------------------------------------------------------------------
# Already installed?
# ---------------------------------------------------------------------------
if ((Test-Path $dotnetExe) -and -not $Force) {
    $existing = & $dotnetExe --version 2>$null
    if ($existing -eq $SdkVersion) {
        Write-Step "SDK $SdkVersion already present at $InstallDir"
        & $dotnetExe --list-runtimes | Where-Object { $_ -like 'Microsoft.WindowsDesktop.App*' } | ForEach-Object { Write-Note $_ }
        exit 0
    }
    Write-Step "Found SDK '$existing' at $InstallDir, want $SdkVersion (use -Force to replace)"
}

# ---------------------------------------------------------------------------
# Download
# ---------------------------------------------------------------------------
$cacheDir = Join-Path $InstallDir '.cache'
New-Item -ItemType Directory -Force -Path $cacheDir | Out-Null
$zipPath = Join-Path $cacheDir $zipName

if ($Proxy) {
    Write-Step "Using proxy $Proxy"
    $env:HTTP_PROXY = $Proxy
    $env:HTTPS_PROXY = $Proxy
    $env:NO_PROXY = 'localhost,127.0.0.1,::1'
}

# -Force means a fresh download, so a stale cache is dropped rather than
# resumed. Otherwise a cached zip is only reused when it could plausibly be
# complete (the 100 MB floor checked below); anything smaller falls through to
# curl, whose --continue-at - resumes the partial download. Reusing a partial
# zip outright would sail past download and die at the size check instead.
if ($Force -and (Test-Path $zipPath)) {
    Remove-Item $zipPath -Force
}

if (Test-Path $zipPath) {
    Write-Step "Reusing cached $zipPath"
} else {
    Write-Step "Downloading $zipName (~286 MiB)"
    Write-Note $downloadUrl

    # curl.exe ships with Windows 10+ and gives us -C - (resume) for free.
    # --proxy is passed explicitly so the proxy need not be set in the environment.
    $curlArgs = @(
        '--fail', '--location', '--progress-bar',
        '--continue-at', '-',
        '--output', $zipPath
    )
    if ($Proxy) { $curlArgs += @('--proxy', $Proxy) }
    $curlArgs += $downloadUrl

    & curl.exe @curlArgs
    if ($LASTEXITCODE -ne 0) {
        throw "curl failed with exit code $LASTEXITCODE while downloading $downloadUrl"
    }
}

$zipSize = (Get-Item $zipPath).Length
Write-Note "Downloaded $([math]::Round($zipSize / 1MB, 1)) MiB"
if ($zipSize -lt 100MB) {
    throw "Refusing to extract: $zipPath is only $zipSize bytes, which is far short of a complete SDK archive."
}

# ---------------------------------------------------------------------------
# Extract
# ---------------------------------------------------------------------------
if (Test-Path $InstallDir) {
    Write-Step "Removing previous installation at $InstallDir"
    Get-ChildItem -Path $InstallDir -Force | Where-Object { $_.Name -ne '.cache' } | Remove-Item -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null

Write-Step "Extracting to $InstallDir"
# Use the Windows bsdtar by absolute path, never a bare `tar`: when this script
# is launched from Git Bash, /usr/bin/tar (GNU tar) wins the PATH lookup and
# misreads "C:\dotnet" as a remote "host:path" spec. bsdtar is also far faster
# than Expand-Archive on an SDK-sized archive (~30k entries).
$tarExe = Join-Path $env:SystemRoot 'System32\tar.exe'
if (-not (Test-Path $tarExe)) {
    throw "Expected $tarExe to exist; it ships with Windows 10 1803 and later."
}

& $tarExe -xf $zipPath -C $InstallDir
if ($LASTEXITCODE -ne 0) {
    throw "tar failed with exit code $LASTEXITCODE while extracting $zipPath"
}

# ---------------------------------------------------------------------------
# Verify
# ---------------------------------------------------------------------------
Write-Step 'Verifying the installation'
if (-not (Test-Path $dotnetExe)) {
    throw "Expected $dotnetExe after extraction but it is not there."
}

$version = & $dotnetExe --version
Write-Note "dotnet --version : $version"
if ($version -ne $SdkVersion) {
    throw "Expected SDK $SdkVersion but got '$version'."
}

$runtimes = & $dotnetExe --list-runtimes
$desktop = $runtimes | Where-Object { $_ -like 'Microsoft.WindowsDesktop.App*' }
if (-not $desktop) {
    throw 'Microsoft.WindowsDesktop.App is missing from the SDK; WinForms projects cannot be built.'
}
$desktop | ForEach-Object { Write-Note $_ }

Write-Host ''
Write-Host "SDK $SdkVersion ready at $InstallDir" -ForegroundColor Green
Write-Host ''
Write-Note 'build.ps1 finds this automatically; add it to PATH only if you want'
Write-Note 'a bare `dotnet` command in your own shells.'
