<#
.SYNOPSIS
    Signs MCCES-IT-TOOLS release artifacts using an internal Enterprise Code Signing certificate.

.DESCRIPTION
    Recursively discovers .exe, .dll, .psd1, and .psm1 artifacts under the target directory,
    validates the specified code-signing certificate (private key, validity window, and Code Signing EKU),
    applies SHA256 Authenticode signatures, and optionally verifies every signed artifact via
    Get-AuthenticodeSignature. Designed for air-gapped DoD/Gov build environments (timestamp server is optional).

.PARAMETER Thumbprint
    SHA-1 or SHA-256 thumbprint of the Enterprise Code Signing certificate (whitespace and colons are stripped).

.PARAMETER ArtifactsPath
    Root directory containing compiled release binaries and PowerShell plugin scripts to sign.

.PARAMETER CertStoreLocation
    Certificate store path to search (default: Cert:\CurrentUser\My).

.PARAMETER HashAlgorithm
    Authenticode digest algorithm (default: SHA256).

.PARAMETER TimestampServer
    Optional RFC 3161 or Authenticode timestamp URL. Omit in air-gapped environments.

.PARAMETER VerifyAfterSign
    When set (default: $true), runs Get-AuthenticodeSignature on every artifact and fails if Status is not Valid
    or if the signer thumbprint does not match.

.PARAMETER SkipValidlySigned
    When set, leaves files that already have a Valid Authenticode signature (such as Microsoft-signed
    self-contained .NET runtime DLLs and built-in PowerShell modules) untouched instead of re-signing them.
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string]$Thumbprint,

    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string]$ArtifactsPath,

    [Parameter()]
    [ValidateNotNullOrEmpty()]
    [string]$CertStoreLocation = 'Cert:\CurrentUser\My',

    [Parameter()]
    [ValidateSet('SHA256', 'SHA384', 'SHA512')]
    [string]$HashAlgorithm = 'SHA256',

    [Parameter()]
    [string]$TimestampServer,

    [Parameter()]
    [bool]$VerifyAfterSign = $true,

    [Parameter()]
    [switch]$SkipValidlySigned
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$CodeSigningEkuOid = '1.3.6.1.5.5.7.3.3'
$SignableExtensions = @('.exe', '.dll', '.psd1', '.psm1')

$normalizedThumbprint = ($Thumbprint -replace '[\s:]', '').ToUpperInvariant()
if ($normalizedThumbprint -notmatch '^[0-9A-F]{40}([0-9A-F]{24})?$') {
    throw "Invalid certificate thumbprint format: '$Thumbprint'."
}

if (-not (Test-Path -LiteralPath $ArtifactsPath -PathType Container)) {
    throw "ArtifactsPath does not exist or is not a directory: '$ArtifactsPath'."
}

if (-not (Test-Path -LiteralPath $CertStoreLocation)) {
    throw "Certificate store location not found: '$CertStoreLocation'."
}

$certPath = Join-Path -Path $CertStoreLocation -ChildPath $normalizedThumbprint
$certificate = Get-Item -LiteralPath $certPath -ErrorAction SilentlyContinue
if ($null -eq $certificate) {
    throw "Code signing certificate '$normalizedThumbprint' was not found in '$CertStoreLocation'."
}

if (-not $certificate.HasPrivateKey) {
    throw "Certificate '$normalizedThumbprint' does not have an accessible private key."
}

$now = [DateTime]::UtcNow
if ($now -lt $certificate.NotBefore.ToUniversalTime() -or $now -gt $certificate.NotAfter.ToUniversalTime()) {
    throw "Certificate '$normalizedThumbprint' is outside its validity period ($($certificate.NotBefore.ToString('u')) .. $($certificate.NotAfter.ToString('u')))."
}

$hasCodeSigningEku = $false
foreach ($ekuExt in $certificate.EnhancedKeyUsageList) {
    if ($ekuExt.ObjectId -eq $CodeSigningEkuOid) {
        $hasCodeSigningEku = $true
        break
    }
}

if (-not $hasCodeSigningEku) {
    throw "Certificate '$normalizedThumbprint' does not contain the Code Signing EKU ($CodeSigningEkuOid)."
}

$resolvedRoot = (Resolve-Path -LiteralPath $ArtifactsPath).Path
$filesToSign = Get-ChildItem -LiteralPath $resolvedRoot -Recurse -File |
    Where-Object { $SignableExtensions -contains $_.Extension.ToLowerInvariant() } |
    Sort-Object -Property FullName

if ($null -eq $filesToSign -or @($filesToSign).Count -eq 0) {
    throw "No signable artifacts (.exe, .dll, .psd1, .psm1) were found under '$resolvedRoot'."
}

Write-Information "Signing $(@($filesToSign).Count) artifact(s) under '$resolvedRoot' with thumbprint $normalizedThumbprint ($HashAlgorithm)..." -InformationAction Continue

$failedFiles = [System.Collections.Generic.List[string]]::new()
$signedCount = 0
$skippedCount = 0

foreach ($file in $filesToSign) {
    if ($SkipValidlySigned) {
        $existingSig = Get-AuthenticodeSignature -LiteralPath $file.FullName
        if ($existingSig.Status -eq [System.Management.Automation.SignatureStatus]::Valid) {
            $skippedCount++
            continue
        }
    }

    if ($PSCmdlet.ShouldProcess($file.FullName, "Set-AuthenticodeSignature ($HashAlgorithm)")) {
        $signParams = @{
            LiteralPath   = $file.FullName
            Certificate   = $certificate
            HashAlgorithm = $HashAlgorithm
            IncludeChain  = 'Signer'
        }

        if (-not [string]::IsNullOrWhiteSpace($TimestampServer)) {
            $signParams['TimestampServer'] = $TimestampServer
        }

        $signature = Set-AuthenticodeSignature @signParams
        if ($null -eq $signature -or $signature.Status -eq [System.Management.Automation.SignatureStatus]::UnknownError) {
            $statusMsg = if ($null -eq $signature) { 'Null signature result' } else { "$($signature.Status): $($signature.StatusMessage)" }
            $failedFiles.Add("$($file.FullName) -> $statusMsg")
            continue
        }

        if ($VerifyAfterSign) {
            $verified = Get-AuthenticodeSignature -LiteralPath $file.FullName
            $signerThumb = if ($null -ne $verified.SignerCertificate) { $verified.SignerCertificate.Thumbprint.ToUpperInvariant() } else { '' }
            if ($verified.Status -ne [System.Management.Automation.SignatureStatus]::Valid -or $signerThumb -ne $normalizedThumbprint) {
                $failedFiles.Add("$($file.FullName) -> Verification failed (Status=$($verified.Status), Signer='$signerThumb', Message='$($verified.StatusMessage)')")
                continue
            }
        }

        $signedCount++
    }
}

if ($failedFiles.Count -gt 0) {
    $summary = ($failedFiles -join [Environment]::NewLine)
    throw "Authenticode signing failed for $($failedFiles.Count) file(s):$([Environment]::NewLine)$summary"
}

Write-Information "Successfully signed and verified $signedCount artifact(s) ($skippedCount validly-signed file(s) skipped)." -InformationAction Continue
