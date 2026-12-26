<#
.SYNOPSIS
  Writes the signed update manifest a release publishes as latest.json.

.DESCRIPTION
  The manifest is what the tray application's "Check for Updates" reads: the
  newest version, and for the Windows x64 platform the installer URL, its
  SHA-256 and its size. The release workflow signs the raw bytes of the file
  with the update signing key and uploads latest.json.sig next to it, so a
  manifest that is not signed by the key compiled into the application is
  rejected before anything it names is downloaded.

  The manifest is UTF-8 without a BOM and uses LF line endings. The signature
  is over these exact bytes, so the file must not be re-serialized after this
  script writes it.

.EXAMPLE
  pwsh -File scripts/generate-update-manifest.ps1 -Version 1.0.1 -Repository j7ur8/JWinTool `
      -InstallerPath dist/JWinTool-setup-1.0.1.exe -Notes "Bug fixes." -Output dist/latest.json
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$Version,

    [Parameter(Mandatory)]
    [string]$Repository,

    [Parameter(Mandatory)]
    [string]$InstallerPath,

    [string]$Notes = '',

    [Parameter(Mandatory)]
    [string]$Output
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if ($Version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+$') {
    throw "Version must be a plain X.Y.Z value, got '$Version'"
}
foreach ($part in $Version.Split('.')) {
    if ($part.Length -gt 1 -and $part.StartsWith('0')) {
        throw "Version parts must not have leading zeros, got '$Version'"
    }
}

if (-not (Test-Path -LiteralPath $InstallerPath)) {
    throw "No installer at $InstallerPath"
}
$installer = Get-Item -LiteralPath $InstallerPath
$name = $installer.Name
$expectedName = "JWinTool-setup-$Version.exe"
if ($name -ne $expectedName) {
    throw "The installer is named $name, expected $expectedName"
}

$sha256 = (Get-FileHash -LiteralPath $installer.FullName -Algorithm SHA256).Hash.ToLowerInvariant()

$manifest = [ordered]@{
    version  = $Version
    pub_date = [DateTimeOffset]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ')
    notes    = $Notes
    platforms = [ordered]@{
        'windows-x86_64' = [ordered]@{
            url    = "https://github.com/$Repository/releases/download/v$Version/$name"
            sha256 = $sha256
            size   = $installer.Length
        }
    }
}

$json = ($manifest | ConvertTo-Json -Depth 5) -replace "`r`n", "`n"
$directory = Split-Path -Parent $Output
if ($directory) {
    New-Item -ItemType Directory -Force -Path $directory | Out-Null
}
[IO.File]::WriteAllText($Output, $json + "`n", [Text.UTF8Encoding]::new($false))
Write-Host "wrote $Output for $Version ($sha256)"
