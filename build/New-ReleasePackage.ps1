#Requires -Version 7.0
<#
.SYNOPSIS
    Builds the portable, self-contained win-x64 release package for MCCES-IT-TOOLS.

.DESCRIPTION
    Publishes Workbench.App as a self-contained win-x64 directory (not single-file, not trimmed),
    bundles config templates, all 8 PowerShell plugins, Aria Operations for Logs assets,
    deployment documentation, helper scripts from the tooling directory, and README-FIRST.txt.
    Runs strict presence/absence integrity assertions before creating the ZIP archive.
    Optionally builds and packages the offline Docusaurus documentation portal.

.PARAMETER Version
    Semantic version matching Directory.Build.props (e.g., 2.0.1).

.PARAMETER SourceRoot
    Path to the repository source tree (defaults to parent of this script's directory).

.PARAMETER OutputDirectory
    Directory where release ZIP archives are written (defaults to <SourceRoot>\artifacts\out).

.PARAMETER RuntimeIdentifier
    .NET runtime identifier for self-contained publishing (default: win-x64).

.PARAMETER IncludeDocs
    When specified, builds docs-site with DOCS_BASE_URL='/' and emits the offline docs ZIP.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version,

    [Parameter()]
    [ValidateNotNullOrEmpty()]
    [string]$SourceRoot = (Split-Path -Path $PSScriptRoot -Parent),

    [Parameter()]
    [ValidateNotNullOrEmpty()]
    [string]$OutputDirectory,

    [Parameter()]
    [ValidateNotNullOrEmpty()]
    [string]$RuntimeIdentifier = 'win-x64',

    [Parameter()]
    [switch]$IncludeDocs
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.IO.Compression.FileSystem

$resolvedSource = (Resolve-Path -LiteralPath $SourceRoot).Path
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path -Path $resolvedSource -ChildPath 'artifacts\out'
}
$resolvedOutput = [System.IO.Path]::GetFullPath($OutputDirectory)
$artifactsBase = Split-Path -Path $resolvedOutput -Parent
$stagingRoot = Join-Path -Path $artifactsBase -ChildPath 'staging'
$packageName = "MCCES-IT-TOOLS-v$Version-$RuntimeIdentifier"
$packageDir = Join-Path -Path $stagingRoot -ChildPath $packageName

# 1. Verify Directory.Build.props version matches -Version
$propsPath = Join-Path -Path $resolvedSource -ChildPath 'Directory.Build.props'
if (-not (Test-Path -LiteralPath $propsPath -PathType Leaf)) {
    throw "Directory.Build.props was not found at '$propsPath'."
}
[xml]$propsXml = Get-Content -LiteralPath $propsPath -Raw
$propsVersionNode = $propsXml.SelectSingleNode('/Project/PropertyGroup/Version')
if ($null -eq $propsVersionNode -or [string]::IsNullOrWhiteSpace($propsVersionNode.InnerText)) {
    throw "Could not read <Version> from '$propsPath'."
}
$propsVersion = $propsVersionNode.InnerText.Trim()
if ($propsVersion -ne $Version) {
    throw "Version mismatch: Directory.Build.props has '$propsVersion', but -Version is '$Version'."
}

# 2. Clean staging and output directories
foreach ($dirToClean in @($stagingRoot, $resolvedOutput)) {
    if (Test-Path -LiteralPath $dirToClean) {
        Remove-Item -LiteralPath $dirToClean -Recurse -Force
    }
}
$null = New-Item -ItemType Directory -Path $packageDir -Force
$null = New-Item -ItemType Directory -Path $resolvedOutput -Force

# 3. Publish self-contained win-x64 application (not single-file, not trimmed)
$appProject = Join-Path -Path $resolvedSource -ChildPath 'src\Workbench.App\Workbench.App.csproj'
if (-not (Test-Path -LiteralPath $appProject -PathType Leaf)) {
    throw "App project not found at '$appProject'."
}

Write-Information "Publishing $appProject ($RuntimeIdentifier, self-contained, v$Version)..." -InformationAction Continue
& dotnet publish $appProject `
    -c Release `
    -r $RuntimeIdentifier `
    --self-contained true `
    -p:PublishSingleFile=false `
    -p:PublishTrimmed=false `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $packageDir
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

# 4. Copy supporting templates, plugins, Aria assets, docs, metadata, and helper scripts
$configDest = Join-Path -Path $packageDir -ChildPath 'config'
$null = New-Item -ItemType Directory -Path $configDest -Force
foreach ($templateFile in @('core-security.template.json', 'operational-mappings.template.json')) {
    $srcTemplate = Join-Path -Path $resolvedSource -ChildPath (Join-Path 'config' $templateFile)
    if (-not (Test-Path -LiteralPath $srcTemplate -PathType Leaf)) {
        throw "Required config template missing: '$srcTemplate'."
    }
    Copy-Item -LiteralPath $srcTemplate -Destination (Join-Path -Path $configDest -ChildPath $templateFile) -Force
}

$pluginsSrc = Join-Path -Path $resolvedSource -ChildPath 'plugins'
$pluginsDest = Join-Path -Path $packageDir -ChildPath 'plugins'
$null = New-Item -ItemType Directory -Path $pluginsDest -Force
$pluginDirs = Get-ChildItem -LiteralPath $pluginsSrc -Directory -Filter 'Mod.*' | Sort-Object -Property Name
foreach ($pDir in $pluginDirs) {
    $destModDir = Join-Path -Path $pluginsDest -ChildPath $pDir.Name
    $null = New-Item -ItemType Directory -Path $destModDir -Force
    $moduleFiles = Get-ChildItem -LiteralPath $pDir.FullName -File |
        Where-Object { $_.Extension -in @('.psd1', '.psm1') }
    foreach ($mf in $moduleFiles) {
        Copy-Item -LiteralPath $mf.FullName -Destination (Join-Path -Path $destModDir -ChildPath $mf.Name) -Force
    }
}

$ariaSrc = Join-Path -Path $resolvedSource -ChildPath 'aria'
$ariaDest = Join-Path -Path $packageDir -ChildPath 'aria'
if (Test-Path -LiteralPath $ariaSrc -PathType Container) {
    Copy-Item -LiteralPath $ariaSrc -Destination $ariaDest -Recurse -Force
}

$docsDest = Join-Path -Path $packageDir -ChildPath 'docs'
$null = New-Item -ItemType Directory -Path $docsDest -Force
$deploymentDoc = Join-Path -Path $resolvedSource -ChildPath 'docs\DEPLOYMENT.md'
if (Test-Path -LiteralPath $deploymentDoc -PathType Leaf) {
    Copy-Item -LiteralPath $deploymentDoc -Destination (Join-Path -Path $docsDest -ChildPath 'DEPLOYMENT.md') -Force
}

foreach ($rootDoc in @('LICENSE', 'CHANGELOG.md', 'README.md')) {
    $srcDoc = Join-Path -Path $resolvedSource -ChildPath $rootDoc
    if (Test-Path -LiteralPath $srcDoc -PathType Leaf) {
        Copy-Item -LiteralPath $srcDoc -Destination (Join-Path -Path $packageDir -ChildPath $rootDoc) -Force
    }
}

# Copy helper scripts from the tooling directory ($PSScriptRoot), not $SourceRoot
$scriptsDest = Join-Path -Path $packageDir -ChildPath 'scripts'
$null = New-Item -ItemType Directory -Path $scriptsDest -Force
foreach ($scriptName in @('Sign-Release.ps1', 'Protect-CucmSecret.ps1')) {
    $srcScript = Join-Path -Path $PSScriptRoot -ChildPath $scriptName
    if (-not (Test-Path -LiteralPath $srcScript -PathType Leaf)) {
        throw "Required helper script missing from tooling directory '$PSScriptRoot': '$scriptName'."
    }
    Copy-Item -LiteralPath $srcScript -Destination (Join-Path -Path $scriptsDest -ChildPath $scriptName) -Force
}

# 5. Write README-FIRST.txt
$readmeFirst = @"
MCCES-IT-TOOLS v$Version ($RuntimeIdentifier, Self-Contained, UNSIGNED)
=================================================================

This package is intentionally UNSIGNED because GitHub cannot sign with your
organization's internal Enterprise Code Signing certificate. Authenticode
enforcement for PowerShell plugins stays ENABLED (RequireAuthenticodeForPlugins = true)
in config\core-security.template.json.

Verify -> Re-Sign -> Deploy
---------------------------

1. VERIFY INTEGRITY & PROVENANCE
   - Download $packageName.zip and SHA256SUMS.txt from the GitHub Release.
   - Remove the Mark-of-the-Web:
       Unblock-File .\$packageName.zip
   - Compare the SHA-256 hash against SHA256SUMS.txt:
       (Get-FileHash .\$packageName.zip -Algorithm SHA256).Hash.ToLowerInvariant()
   - Optional (on an internet-connected workstation prior to air-gap transfer):
       gh attestation verify .\$packageName.zip --repo BalbyyO/MCCES-IT-TOOLS

2. EXTRACT ON A STAGING HOST
   - Extract $packageName.zip to a local staging directory (avoid UNC shares).

3. RE-SIGN WITH YOUR ENTERPRISE CODE SIGNING CERTIFICATE
   - Run Sign-Release.ps1 with -SkipValidlySigned so already-trusted runtime
     DLLs and built-in PowerShell modules retain their Microsoft signatures:
       pwsh -File .\scripts\Sign-Release.ps1 ``
         -Thumbprint <YOUR-ENTERPRISE-CODE-SIGNING-THUMBPRINT> ``
         -ArtifactsPath <extracted-folder> ``
         -SkipValidlySigned

4. DEPLOY TO THE JUMP BOX
   - Follow docs\DEPLOYMENT.md for install path, STIG icacls NTFS permissions,
     Windows Event Log source registration, CUCM DPAPI-NG secret sealing
     (scripts\Protect-CucmSecret.ps1), and Aria Operations for Logs setup (aria\).
   - On first launch, config\core-security.json and config\operational-mappings.json
     are generated automatically from config\*.template.json.
   - Add your Enterprise Code Signing thumbprint to AllowedCodeSigningThumbprints
     in config\core-security.json (example domain placeholder: corp.example.local).

5. LAUNCH
   - Run Workbench.App.exe.
   - No .NET 10 Desktop Runtime installation is required (bundled in this package).
   - Other prerequisites in docs\DEPLOYMENT.md (PowerShell 7.6 LTS, RSAT tools,
     and Aria Operations for Logs agent) still apply.
   - PowerShell plugins remain blocked (Critical Event ID 1010) until re-signed
     with a thumbprint listed in AllowedCodeSigningThumbprints. This is by design.
"@

$utf8Bom = [System.Text.UTF8Encoding]::new($true)
[System.IO.File]::WriteAllText((Join-Path -Path $packageDir -ChildPath 'README-FIRST.txt'), $readmeFirst, $utf8Bom)

# 6. Integrity assertions
$requiredRelativePaths = @(
    'Workbench.App.exe',
    'hostfxr.dll',
    'Workbench.Core.dll',
    'Workbench.PluginHost.dll',
    'System.Management.Automation.dll',
    'config\core-security.template.json',
    'config\operational-mappings.template.json',
    'scripts\Sign-Release.ps1',
    'README-FIRST.txt'
)
foreach ($rel in $requiredRelativePaths) {
    $full = Join-Path -Path $packageDir -ChildPath $rel
    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) {
        throw "Package assertion failed: required file missing: '$rel'."
    }
}

$pluginManifests = @(Get-ChildItem -LiteralPath $pluginsDest -Recurse -File | Where-Object { $_.Directory.Name -like 'Mod.*' -and $_.Name -eq "$($_.Directory.Name).psd1" })
if ($pluginManifests.Count -ne 8) {
    throw "Package assertion failed: expected exactly 8 plugin manifests under plugins\Mod.*\Mod.*.psd1, found $($pluginManifests.Count)."
}

$utilityManifest = Get-ChildItem -LiteralPath $packageDir -Recurse -File -Filter 'Microsoft.PowerShell.Utility.psd1' | Select-Object -First 1
if ($null -eq $utilityManifest) {
    throw 'Package assertion failed: Microsoft.PowerShell.Utility.psd1 was not found anywhere in the published output (hosted PowerShell would fail).'
}
$utilityRelPath = [System.IO.Path]::GetRelativePath($packageDir, $utilityManifest.FullName)
Write-Information "Located built-in PowerShell module manifest: $utilityRelPath" -InformationAction Continue

$forbiddenExact = @('config\core-security.json', 'config\operational-mappings.json')
foreach ($rel in $forbiddenExact) {
    if (Test-Path -LiteralPath (Join-Path -Path $packageDir -ChildPath $rel)) {
        throw "Package assertion failed: live config file must not be bundled: '$rel'."
    }
}

$forbiddenFiles = @(Get-ChildItem -LiteralPath $packageDir -Recurse -File | Where-Object { $_.Extension -in @('.pdb', '.jsonl', '.dpapi', '.pfx') })
if ($forbiddenFiles.Count -gt 0) {
    $names = ($forbiddenFiles | ForEach-Object { [System.IO.Path]::GetRelativePath($packageDir, $_.FullName) }) -join ', '
    throw "Package assertion failed: forbidden file(s) present in staging folder: $names"
}

# 7. Create portable app ZIP (includeBaseDirectory = $true)
$appZipPath = Join-Path -Path $resolvedOutput -ChildPath "$packageName.zip"
[System.IO.Compression.ZipFile]::CreateFromDirectory(
    $packageDir,
    $appZipPath,
    [System.IO.Compression.CompressionLevel]::Optimal,
    $true)

$producedFiles = [System.Collections.Generic.List[string]]::new()
$producedFiles.Add($appZipPath)

# 8. Optional offline Docusaurus documentation portal ZIP
if ($IncludeDocs) {
    $docsSiteDir = Join-Path -Path $resolvedSource -ChildPath 'docs-site'
    if (-not (Test-Path -LiteralPath $docsSiteDir -PathType Container)) {
        throw "docs-site directory not found at '$docsSiteDir'."
    }

    Write-Information 'Building offline Docusaurus documentation portal (DOCS_BASE_URL=/)...' -InformationAction Continue
    Push-Location -LiteralPath $docsSiteDir
    $previousBaseUrl = $env:DOCS_BASE_URL
    try {
        & npm ci
        if ($LASTEXITCODE -ne 0) {
            throw "npm ci failed with exit code $LASTEXITCODE."
        }
        $env:DOCS_BASE_URL = '/'
        & npm run build
        if ($LASTEXITCODE -ne 0) {
            throw "npm run build failed with exit code $LASTEXITCODE."
        }
    }
    finally {
        $env:DOCS_BASE_URL = $previousBaseUrl
        Pop-Location
    }

    $docsBuildDir = Join-Path -Path $docsSiteDir -ChildPath 'build'
    if (-not (Test-Path -LiteralPath $docsBuildDir -PathType Container)) {
        throw "Docusaurus build output missing at '$docsBuildDir'."
    }

    $readmeOffline = @"
MCCES-IT-TOOLS v$Version — Offline Documentation Portal
======================================================

Serve this folder from IIS or any static HTTP/HTTPS web server.
Opening index.html directly via file:// is NOT supported (client-side routing
and the offline search index require an HTTP origin).

Example quick local preview using Node.js or PowerShell/IIS:
  - Copy the contents of this folder to an IIS site root (e.g., C:\inetpub\mcces-docs)
    and browse to http://localhost:<port>/ (no internet access required).
"@
    [System.IO.File]::WriteAllText((Join-Path -Path $docsBuildDir -ChildPath 'README-OFFLINE.txt'), $readmeOffline, $utf8Bom)

    $docsZipPath = Join-Path -Path $resolvedOutput -ChildPath "MCCES-IT-TOOLS-v$Version-docs-offline.zip"
    [System.IO.Compression.ZipFile]::CreateFromDirectory(
        $docsBuildDir,
        $docsZipPath,
        [System.IO.Compression.CompressionLevel]::Optimal,
        $false)
    $producedFiles.Add($docsZipPath)
}

# 9. Report output artifacts and sizes
Write-Information 'Release packaging complete:' -InformationAction Continue
foreach ($outFile in $producedFiles) {
    $info = Get-Item -LiteralPath $outFile
    $sizeMb = [Math]::Round($info.Length / 1MB, 2)
    Write-Output "$($info.FullName) ($sizeMb MB)"
}
