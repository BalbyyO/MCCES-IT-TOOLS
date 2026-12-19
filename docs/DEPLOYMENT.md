> **Full Documentation Portal Available:** See [`docs-site/`](../docs-site/) for the complete offline Docusaurus portal covering first-time installation, adapting to your organization, maintenance runbooks, annotated Operator User Guide screenshots, Event ID `1001`–`7099` catalog, and IIS intranet hosting.

# MCCES-IT-TOOLS — Windows Server 2022 Jump Box Deployment Guide

This runbook covers deploying the **MCCES-IT-TOOLS** onto a DISA STIG-hardened, air-gapped Windows Server 2022 Jump Box supporting concurrent Smartcard-enforced RDP sessions.

---

## 1. Jump Box Prerequisites

Install the following offline packages (from your enclave software repository):

1. **.NET 10.0 LTS Desktop Runtime (x64)** (`windowsdesktop-runtime-10.0.x-win-x64.exe`).
2. **PowerShell 7.6 LTS (x64)** (`PowerShell-7.6.x-win-x64.msi`).
3. **RSAT Management Tools (AD, GPMC, DNS, DHCP)** for all `v2.0.1` plugins on the Jump Box:
   ```powershell
   Install-WindowsFeature -Name @('RSAT-AD-PowerShell','GPMC','RSAT-DNS-Server','RSAT-DHCP') -IncludeManagementTools
   ```
4. **VMware Aria Operations for Logs Agent** (`VMware-Log-Insight-Agent-x.x.msi`).
5. **TLS 1.2 / 1.3 & FIPS Compliance**: Ensure Windows Server 2022 Schannel enforces TLS 1.2+ and FIPS mode is enabled per DoD STIG; no outbound internet access is required.

---

## 2. Directory Layout & STIG NTFS Permissions (`icacls`)

Create the runtime installation and data directories:

```powershell
$AppRoot  = 'C:\Program Files\MCCES-IT-TOOLS'
$DataRoot = 'C:\ProgramData\MCCES-IT-TOOLS'

New-Item -Path $AppRoot, "$AppRoot\plugins", "$DataRoot\Config\Backups", "$DataRoot\Logs", "$DataRoot\Secrets" -ItemType Directory -Force
```

Copy the signed release binaries (`Workbench.App.exe`, `Workbench.*.dll`), all 8 plugins (`Mod.ADUsers`, `Mod.ADComputers`, `Mod.ADRecovery`, `Mod.ADGPO`, `Mod.DNS`, `Mod.DHCP`, `Mod.Exchange`, `Mod.CiscoCUCM`), and starter Schema v2 configs from:
- `config/core-security.template.json` → `C:\ProgramData\MCCES-IT-TOOLS\Config\core-security.json`
- `config/operational-mappings.template.json` → `C:\ProgramData\MCCES-IT-TOOLS\Config\operational-mappings.json`

Apply STIG-aligned NTFS ACLs (replace `CORP\SG-IT-LeadAdmins` and `CORP\SG-IT-Tier2Operators` with your domain groups):

```cmd
:: 1. Application binaries & signed plugins: Read-only for operators, FullControl for SYSTEM/Admins
icacls "C:\Program Files\MCCES-IT-TOOLS" /inheritance:r
icacls "C:\Program Files\MCCES-IT-TOOLS" /grant:r "NT AUTHORITY\SYSTEM:(OI)(CI)F" "BUILTIN\Administrators:(OI)(CI)F" "CORP\SG-IT-Tier2Operators:(OI)(CI)RX" "CORP\SG-IT-LeadAdmins:(OI)(CI)RX"

:: 2. Config directory: Operators need Modify on operational-mappings.json; Core Security is Lead-Admin guarded
icacls "C:\ProgramData\MCCES-IT-TOOLS\Config" /inheritance:r
icacls "C:\ProgramData\MCCES-IT-TOOLS\Config" /grant:r "NT AUTHORITY\SYSTEM:(OI)(CI)F" "BUILTIN\Administrators:(OI)(CI)F" "CORP\SG-IT-LeadAdmins:(OI)(CI)M" "CORP\SG-IT-Tier2Operators:(OI)(CI)M"
icacls "C:\ProgramData\MCCES-IT-TOOLS\Config\core-security.json" /inheritance:r
icacls "C:\ProgramData\MCCES-IT-TOOLS\Config\core-security.json" /grant:r "NT AUTHORITY\SYSTEM:F" "BUILTIN\Administrators:F" "CORP\SG-IT-LeadAdmins:M" "CORP\SG-IT-Tier2Operators:R"

:: 3. Append-Only Audit Logs directory: Operators may create/append files, DENIED Delete & Delete Subfolders
icacls "C:\ProgramData\MCCES-IT-TOOLS\Logs" /inheritance:r
icacls "C:\ProgramData\MCCES-IT-TOOLS\Logs" /grant:r "NT AUTHORITY\SYSTEM:(OI)(CI)F" "BUILTIN\Administrators:(OI)(CI)F" "CORP\SG-IT-Tier2Operators:(CI)(AD,WA,RD,RA,REA)"
icacls "C:\ProgramData\MCCES-IT-TOOLS\Logs" /deny "CORP\SG-IT-Tier2Operators:(OI)(CI)(DE,DC)" "CORP\SG-IT-LeadAdmins:(OI)(CI)(DE,DC)"

:: 4. Secrets directory: Locked to SYSTEM, Administrators, and Operators (Read only; sealed via DPAPI-NG)
icacls "C:\ProgramData\MCCES-IT-TOOLS\Secrets" /inheritance:r
icacls "C:\ProgramData\MCCES-IT-TOOLS\Secrets" /grant:r "NT AUTHORITY\SYSTEM:(OI)(CI)F" "BUILTIN\Administrators:(OI)(CI)F" "CORP\SG-IT-Tier2Operators:(OI)(CI)RX"
```

---

## 3. Windows Event Log Source Registration

Run once as Administrator on the Jump Box so Event IDs `1001, 1010, 1035, 1036, 2015, 2050, 2055` mirror cleanly to the `Application` log:

```powershell
if (-not [System.Diagnostics.EventLog]::SourceExists('MCCES-IT-TOOLS')) {
    New-EventLog -LogName 'Application' -Source 'MCCES-IT-TOOLS'
}
```

---

## 4. Enterprise CA Code Signing Workflow

Before copying binaries and plugins to the air-gapped Jump Box, sign all `.exe`, `.dll`, `.psd1`, and `.psm1` artifacts on your build workstation using `build/Sign-Release.ps1`:

```powershell
pwsh -NoProfile -File .\build\Sign-Release.ps1 `
    -Thumbprint '<ENTERPRISE_CODE_SIGNING_CERT_THUMBPRINT>' `
    -ArtifactsPath '.\publish\JumpBoxRelease' `
    -CertStoreLocation 'Cert:\CurrentUser\My'
```

Add the Enterprise Code Signing certificate thumbprint to `allowedCodeSigningThumbprints` in `C:\ProgramData\MCCES-IT-TOOLS\Config\core-security.json` and ensure the issuing Enterprise Root/Intermediate CA certificates are installed in `Cert:\LocalMachine\Root` and `Cert:\LocalMachine\TrustedPublisher` on the Jump Box.

---

## 5. CUCM 15.0 Application User & DPAPI-NG Secret Sealing

1. In **Cisco Unified CM Administration (v15.0)**:
   - Create an Access Control Group named `ACG-MCCES-IT-AXL` with roles:
     - `Standard AXL API Access`
     - `Standard CCM Admin Users` (or scoped Device/End User update roles)
     - `Standard EM Authentication Proxy Rights` (if using `ExtensionMobility` swap mode)
   - Create Application User `svc-mcces-it-axl`, assign a high-entropy password, and add it to `ACG-MCCES-IT-AXL`.
   - Export CUCM Tomcat/CallManager HTTPS certificates and import them into `Cert:\LocalMachine\Root` on the Jump Box (strict TLS validation is always enforced on port `8443`).
2. On the Jump Box (as a Lead Admin), seal the credential using `build/Protect-CucmSecret.ps1`:
   ```powershell
   pwsh -NoProfile -File .\build\Protect-CucmSecret.ps1 `
       -ItAdminsGroup 'CORP\SG-IT-Tier2Operators' `
       -Username 'svc-mcces-it-axl' `
       -OutputPath 'C:\ProgramData\MCCES-IT-TOOLS\Secrets\cucm-axl.dpapi'
   ```

---

## 6. VMware Aria Operations for Logs Configuration

1. **Agent Group Configuration**:
   - In Aria Operations for Logs, navigate to **Administration → Agents → Agent Groups**.
   - Create or edit your Windows Jump Box Agent Group and paste the `[filelog|mcces-it-tools-audit]` and `[parser|json-mcces-it-tools-audit]` stanzas from `aria/liagent-agent-group.ini`.
   - For standalone local fallback, append the same stanzas to `C:\ProgramData\VMware\Log Insight Agent\liagent.ini` and restart `VMware Log Insight Agent`.
2. **Import Security & Anomaly Content Pack**:
   - Navigate to **Content Packs → Import Content Pack** and upload `aria/MCCES-IT-TOOLS-ContentPack.json`.
   - Configure alert email/webhook targets for immediate alerts (`1010`, `1035`/`1036`, `is_after_hours = true`), threshold alerts (`2015` spike, `2050`/`2055` spike), and open the **MCCES-IT-TOOLS - Security & Forensic Overview** dashboard.
