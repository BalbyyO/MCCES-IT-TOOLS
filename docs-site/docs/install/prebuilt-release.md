---
id: prebuilt-release
title: Download the Prebuilt Release
sidebar_position: 2
---

# Download the Prebuilt Release

If you prefer not to compile **MCCES-IT-TOOLS** from source, download the prebuilt, self-contained **Windows x64** package directly from **[GitHub Releases](https://github.com/BalbyyO/MCCES-IT-TOOLS/releases)**.

## Release Assets

Each release includes four verified assets built on GitHub Actions (`windows-latest`):

| Asset | Purpose |
| --- | --- |
| `MCCES-IT-TOOLS-v<version>-win-x64.zip` | Portable self-contained `.NET 10.0` WPF console (`Workbench.App.exe`), bundled runtime, all 8 PowerShell plugins, `config/*.template.json`, `aria/` pack, `docs/DEPLOYMENT.md`, `scripts/Sign-Release.ps1`, `scripts/Protect-CucmSecret.ps1`, and `README-FIRST.txt`. |
| `MCCES-IT-TOOLS-v<version>-docs-offline.zip` | Static offline build of this documentation portal (`DOCS_BASE_URL=/`) ready to host on internal IIS or any static HTTP/HTTPS server. |
| `MCCES-IT-TOOLS-v<version>-sbom.cdx.json` | CycloneDX JSON Software Bill of Materials (SBOM) covering the `.NET` dependency graph for supply-chain review (EO 14028 / DoD compliance). |
| `SHA256SUMS.txt` | Lowercase SHA-256 digests for all release assets above. |

:::note No .NET 10 Desktop Runtime Required
Because the package is **self-contained**, you do **not** need to install the `.NET 10 Desktop Runtime` separately on the Jump Box. Other prerequisites listed in [Prerequisites & Architecture](./prerequisites.md) and `docs\DEPLOYMENT.md` (PowerShell 7.6 LTS, RSAT tools, and the VMware Aria Operations for Logs agent) still apply.
:::

## Why the Package Ships Unsigned

GitHub Actions cannot sign binaries with your organization's internal **Enterprise Code Signing** certificate, and STIG Authenticode enforcement remains **enabled** (`"requireAuthenticodeForPlugins": true` in `config\core-security.template.json`).

PowerShell plugins are intentionally blocked (**Critical Event ID `1010`**) until you verify and re-sign the extracted folder with your own Enterprise CA certificate.

## Verify → Re-Sign → Deploy

### 1. Verify Integrity & Build Provenance

On an internet-connected workstation (before transferring to an air-gapped enclave):

```powershell
# Remove Mark-of-the-Web
Unblock-File .\MCCES-IT-TOOLS-v2.0.1-win-x64.zip

# Confirm SHA-256 matches SHA256SUMS.txt
(Get-FileHash .\MCCES-IT-TOOLS-v2.0.1-win-x64.zip -Algorithm SHA256).Hash.ToLowerInvariant()
Get-Content .\SHA256SUMS.txt

# Verify GitHub build-provenance attestation (GitHub CLI)
gh attestation verify .\MCCES-IT-TOOLS-v2.0.1-win-x64.zip --repo BalbyyO/MCCES-IT-TOOLS
```

### 2. Extract & Re-Sign In-House

Extract the ZIP to a local staging directory and sign only unsigned application binaries and PowerShell plugins using `-SkipValidlySigned` (preserving Microsoft signatures on bundled `.NET` runtime DLLs and built-in PowerShell modules):

```powershell
Expand-Archive .\MCCES-IT-TOOLS-v2.0.1-win-x64.zip -DestinationPath C:\Staging\MCCES-IT-TOOLS

pwsh -NoProfile -File C:\Staging\MCCES-IT-TOOLS\MCCES-IT-TOOLS-v2.0.1-win-x64\scripts\Sign-Release.ps1 `
    -Thumbprint '<YOUR-ENTERPRISE-CODE-SIGNING-THUMBPRINT>' `
    -ArtifactsPath 'C:\Staging\MCCES-IT-TOOLS\MCCES-IT-TOOLS-v2.0.1-win-x64' `
    -SkipValidlySigned
```

### 3. Deploy & Launch

1. Follow `docs\DEPLOYMENT.md` (and [Jump Box Setup](./jumpbox-setup.md)) to copy the signed folder to the Jump Box, apply STIG `icacls` NTFS permissions, register the Windows Event Log source, seal the CUCM credential with `scripts\Protect-CucmSecret.ps1`, and import the Aria pack from `aria\`.
2. On first launch, `config\core-security.json` and `config\operational-mappings.json` are generated automatically from `config\*.template.json`.
3. Add your Enterprise Code Signing thumbprint to `environment.allowedCodeSigningThumbprints` in `config\core-security.json`, replacing placeholder FQDNs (`corp.example.local`) with your enclave values.
4. Launch `Workbench.App.exe`.
