---
id: upgrades-and-signing
title: Upgrades, Releases & Code Re-Signing
sidebar_position: 1
---

# Upgrades, Releases & Code Re-Signing

Because **MCCES-IT-TOOLS** enforces Authenticode signatures across every binary and PowerShell plugin on a shared multi-session Jump Box, follow this zero-conflict upgrade procedure.

## Pre-Upgrade Checklist

1. Build and pass the automated `.NET 10` xUnit test suite and PowerShell Pester suite on your build workstation:
   ```powershell
   dotnet test MCCES-IT-TOOLS.sln -c Release
   Invoke-Pester -Path .\tests\Pester\*.Tests.ps1
   ```
2. Check open RDP sessions on the Jump Box (`qwinsta`) so binaries are not locked in memory while replacing `C:\Program Files\MCCES-IT-TOOLS\`:
   ```powershell
   qwinsta
   Get-Process Workbench.App -ErrorAction SilentlyContinue | Select-Object Id, SessionId, StartTime
   ```
3. Notify active IT Admins to close their Workbench window before staging the binary swap. **Never** delete or overwrite `C:\ProgramData\MCCES-IT-TOOLS\` during an application upgrade.

## Staging & Re-Signing Releases

Publish and sign the release bundle before transferring it across your enclave air-gap media:

```powershell
# 1. Clean publish + copy plugins
dotnet publish src\Workbench.App\Workbench.App.csproj -c Release -r win-x64 --no-self-contained -o .\publish\JumpBoxRelease
Copy-Item -Path .\plugins -Destination .\publish\JumpBoxRelease\plugins -Recurse -Force

# 2. Apply Authenticode SHA256 signature to all .exe, .dll, .psd1, .psm1 files
pwsh -NoProfile -File .\build\Sign-Release.ps1 `
    -Thumbprint 'A1B2C3D4E5F60123456789ABCDEF0123456789AB' `
    -ArtifactsPath '.\publish\JumpBoxRelease' `
    -CertStoreLocation 'Cert:\CurrentUser\My' `
    -VerifyAfterSign $true
```

## Rotating an Enterprise Code Signing Certificate

When renewing an expiring Enterprise Code Signing certificate:

1. **Before removing the old thumbprint**, add the **new** certificate thumbprint alongside the old one inside `core-security.json` (`allowedCodeSigningThumbprints` array), so both old and new plugins remain trusted during cutover.
2. Import the new public certificate (and any updated Issuing CA) into `Cert:\LocalMachine\TrustedPublisher` and `Cert:\LocalMachine\Root` on the Jump Box.
3. Re-sign the release folder with the new thumbprint using `build/Sign-Release.ps1`.
4. Deploy the updated release binaries/plugins to `C:\Program Files\MCCES-IT-TOOLS\` and re-apply `icacls` read-only permissions.
5. Verify a clean launch and plugin execution, then remove the retired thumbprint from `allowedCodeSigningThumbprints`.
