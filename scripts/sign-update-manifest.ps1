<#
.SYNOPSIS
  Signs a file with the update signing key and checks the result with the
  public key compiled into the application.

.DESCRIPTION
  The release workflow signs latest.json with the repository secret
  UPDATE_SIGNING_PRIVATE_KEY (an ECDSA P-256 private key in PKCS#8 PEM form,
  passed in the UPDATE_SIGNING_PRIVATE_KEY environment variable) and writes
  the Base64 signature to latest.json.sig. The signature is IEEE P1363 fixed
  field concatenation over the SHA-256 of the file's raw bytes, which is what
  JWinTool.Core.Updates.UpdateSignature verifies.

  It then verifies the signature against the public key constant in
  UpdateSignature.cs, so a release cannot publish a manifest that installed
  copies would refuse. The private key never leaves the process's memory and
  is never written anywhere.

.EXAMPLE
  $env:UPDATE_SIGNING_PRIVATE_KEY = Get-Content update-signing-private.pem -Raw
  pwsh -File scripts/sign-update-manifest.ps1 -ManifestPath dist/latest.json -SignaturePath dist/latest.json.sig
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$ManifestPath,

    [Parameter(Mandatory)]
    [string]$SignaturePath,

    [string]$PublicKeyConstantPath = (Join-Path $PSScriptRoot '..\src\JWinTool.Core\Updates\UpdateSignature.cs')
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$privateKeyPem = $env:UPDATE_SIGNING_PRIVATE_KEY
if ([string]::IsNullOrWhiteSpace($privateKeyPem)) {
    throw 'UPDATE_SIGNING_PRIVATE_KEY is not set, so latest.json cannot be signed.'
}

if (-not (Test-Path -LiteralPath $ManifestPath)) {
    throw "No manifest at $ManifestPath"
}

$bytes = [IO.File]::ReadAllBytes($ManifestPath)
if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) {
    throw 'latest.json starts with a UTF-8 BOM; the signature must cover exactly the published bytes.'
}

$key = [System.Security.Cryptography.ECDsa]::Create()
try {
    $key.ImportFromPem($privateKeyPem)
    $signature = $key.SignData(
        $bytes,
        [System.Security.Cryptography.HashAlgorithmName]::SHA256,
        [System.Security.Cryptography.DSASignatureFormat]::IeeeP1363FixedFieldConcatenation)
}
finally {
    $key.Dispose()
}

if ($signature.Length -ne 64) {
    throw "Expected a 64-byte P-256 signature, got $($signature.Length) bytes."
}

$signatureBase64 = [Convert]::ToBase64String($signature)
[IO.File]::WriteAllText($SignaturePath, $signatureBase64 + "`n", [Text.UTF8Encoding]::new($false))

# Check against the key that is actually compiled into the application: a
# signature made with any other key is one every installed copy will refuse.
$source = Get-Content -LiteralPath $PublicKeyConstantPath -Raw
if ($source -notmatch 'PublicKeyBase64\s*=\s*"([^"]+)"') {
    throw "Could not read the public key constant from $PublicKeyConstantPath"
}
$publicKeyBase64 = $Matches[1]
$publicKey = [Convert]::FromBase64String($publicKeyBase64)

$verifyKey = [System.Security.Cryptography.ECDsa]::Create()
try {
    $verifyKey.ImportSubjectPublicKeyInfo($publicKey, [ref]$null)
    $valid = $verifyKey.VerifyData(
        $bytes,
        $signature,
        [System.Security.Cryptography.HashAlgorithmName]::SHA256,
        [System.Security.Cryptography.DSASignatureFormat]::IeeeP1363FixedFieldConcatenation)
}
finally {
    $verifyKey.Dispose()
}

if (-not $valid) {
    throw 'The signature does not verify with the public key compiled into JWinTool; refusing to continue.'
}

Write-Host "signed $ManifestPath -> $SignaturePath ($($signature.Length) bytes) and verified with the embedded public key"
