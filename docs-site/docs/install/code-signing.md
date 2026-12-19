---
id: code-signing
title: Enterprise Code Signing Setup
sidebar_position: 3
---

# Enterprise Code Signing & Authenticode Gate

In production (`requireAuthenticodeForPlugins: true`), `Workbench.PluginHost` refuses to load any `.psd1` or `.psm1` module unless:
1. `Get-AuthenticodeSignature` returns `Valid`.
2. The signer certificate's thumbprint matches one of the entries listed in `environment.allowedCodeSigningThumbprints` inside `core-security.json`.
3. Optionally (if `requireTimestampOnSignature: true`), the signature includes a valid RFC 3161 timestamp.

Any failed signature check emits **Event ID `1010` (`PluginSignatureBlocked`)** to both the session JSONL log and Windows Event Log, and stops execution before PowerShell runs the script.

## Step 1: Publish & Sign the Release Artifact Tree

Run `dotnet publish` on your build workstation, copy `plugins/` into the output directory, and execute `build/Sign-Release.ps1`:

```powershell
# Publish Workbench.App for win-x64
dotnet publish src\Workbench.App\Workbench.App.csproj -c Release -r win-x64 --no-self-contained -o .\publish\JumpBoxRelease
Copy-Item -Path .\plugins -Destination .\publish\JumpBoxRelease\plugins -Recurse -Force

# Sign all .exe, .dll, .psd1, and .psm1 files using your Enterprise Code Signing cert
pwsh -NoProfile -File .\build\Sign-Release.ps1 `
    -Thumbprint 'A1B2C3D4E5F60123456789ABCDEF0123456789AB' `
    -ArtifactsPath '.\publish\JumpBoxRelease' `
    -CertStoreLocation 'Cert:\CurrentUser\My' `
    -HashAlgorithm 'SHA256'
```

:::tip Air-Gapped Signing Without Timestamp Server
On disconnected enclaves, omit `-TimestampServer` when invoking `build/Sign-Release.ps1`, and set `"requireTimestampOnSignature": false` in `core-security.json` so valid signatures do not fail due to unreachable internet TSAs. If your enclave hosts an internal RFC 3161 responder, pass `-TimestampServer "http://tsa.corp.example.local/tsp"` and set `"requireTimestampOnSignature": true`.
:::

:::info Signing the Prebuilt Self-Contained Release Package
When re-signing the downloaded self-contained `win-x64` release ZIP, pass `-SkipValidlySigned` to `scripts\Sign-Release.ps1` so already-trusted Microsoft signatures on the bundled `.NET 10` runtime DLLs and built-in PowerShell modules remain intact while your Enterprise CA signs `Workbench.App.exe`, app/plugin DLLs, and all `.psd1`/`.psm1` plugin modules.
:::

## Step 2: Trust the Signing Chain on the Jump Box

Ensure the Jump Box trusts the Enterprise Code Signing certificate chain in **Local Machine** stores (accessible to all RDP sessions):

```powershell
# Import issuing Root CA & Code Signing public certificate (.cer)
Import-Certificate -FilePath .\Enterprise-Root-CA.cer -CertStoreLocation Cert:\LocalMachine\Root
Import-Certificate -FilePath .\Enterprise-CodeSigning.cer -CertStoreLocation Cert:\LocalMachine\TrustedPublisher
```

## Step 3: Register Allowed Thumbprints in `core-security.json`

Verify every plugin signature directly on the Jump Box before enabling operator access:

```powershell
Get-ChildItem 'C:\Program Files\MCCES-IT-TOOLS\plugins' -Include *.psd1,*.psm1 -Recurse |
    Get-AuthenticodeSignature |
    Select-Object Path, Status, @{Name='Thumbprint';Expression={$_.SignerCertificate.Thumbprint}}
```

Record the exact uppercase hex thumbprint in `core-security.json` under `environment.allowedCodeSigningThumbprints`.
