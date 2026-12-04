---
id: jumpbox-setup
title: Jump Box Installation & NTFS ACLs
sidebar_position: 2
---

# Jump Box Installation & NTFS Permissions

Follow this procedure on the target Windows Server 2022 Jump Box as a Domain/Local Administrator to lay down binaries, configure STIG-compliant NTFS permissions, and register the Windows Event Log source.

## Step 1: Install Runtime Features & Packages

Run an elevated PowerShell session to verify RSAT AD tools and install offline installers:

```powershell
# 1. Install RSAT Active Directory PowerShell module
Install-WindowsFeature -Name RSAT-AD-PowerShell

# 2. Verify .NET 10 Desktop Runtime and PowerShell 7.6 LTS are installed
dotnet --list-runtimes | Select-String 'Microsoft.WindowsDesktop.App 10.'
pwsh -NoLogo -NoProfile -Command '$PSVersionTable.PSVersion'
```

## Step 2: Create Directory Hierarchy & Stage Files

Create the immutable application directory under `Program Files` and the data hierarchy under `ProgramData`:

```powershell
$AppRoot  = 'C:\Program Files\MCCES-IT-TOOLS'
$DataRoot = 'C:\ProgramData\MCCES-IT-TOOLS'

New-Item -Path $AppRoot, "$AppRoot\plugins", "$DataRoot\Config\Backups", "$DataRoot\Logs", "$DataRoot\Secrets" -ItemType Directory -Force
```

Copy your **signed** release bundle (built and signed via `build/Sign-Release.ps1`) into `C:\Program Files\MCCES-IT-TOOLS\`:

```text
C:\Program Files\MCCES-IT-TOOLS\
├── Workbench.App.exe
├── Workbench.Contracts.dll
├── Workbench.Core.dll
├── Workbench.PluginHost.dll
├── plugins\
│   ├── Mod.ADUsers\        (Mod.ADUsers.psd1, Mod.ADUsers.psm1)
│   ├── Mod.ADComputers\    (Mod.ADComputers.psd1, Mod.ADComputers.psm1)
│   ├── Mod.ADRecovery\     (Mod.ADRecovery.psd1, Mod.ADRecovery.psm1)
│   ├── Mod.Exchange\       (Mod.Exchange.psd1, Mod.Exchange.psm1)
│   └── Mod.CiscoCUCM\      (Mod.CiscoCUCM.psd1, Mod.CiscoCUCM.psm1)
```

Seed the two configuration templates into `C:\ProgramData\MCCES-IT-TOOLS\Config\`:

- Copy `config/core-security.template.json` → `C:\ProgramData\MCCES-IT-TOOLS\Config\core-security.json`
- Copy `config/operational-mappings.template.json` → `C:\ProgramData\MCCES-IT-TOOLS\Config\operational-mappings.json`

## Step 3: Enforce STIG NTFS Permissions (`icacls`)

Apply least-privilege ACLs so:
1. Operators cannot tamper with binaries or signed PowerShell plugins.
2. Only `CORP\SG-MCCES-IT-LeadAdmins` can write `core-security.json`.
3. Audit logs are strictly **append-only**—neither Operators nor Lead Admins may delete or truncate JSONL audit logs.

```cmd
:: 1. Application binaries & signed plugins: Read & Execute only for Operators/LeadAdmins
icacls "C:\Program Files\MCCES-IT-TOOLS" /inheritance:r
icacls "C:\Program Files\MCCES-IT-TOOLS" /grant:r "NT AUTHORITY\SYSTEM:(OI)(CI)F" "BUILTIN\Administrators:(OI)(CI)F" "CORP\SG-MCCES-IT-Operators:(OI)(CI)RX" "CORP\SG-MCCES-IT-LeadAdmins:(OI)(CI)RX"

:: 2. Config directory: Operators need Modify on operational-mappings.json & Backups; core-security.json locked to Lead Admins
icacls "C:\ProgramData\MCCES-IT-TOOLS\Config" /inheritance:r
icacls "C:\ProgramData\MCCES-IT-TOOLS\Config" /grant:r "NT AUTHORITY\SYSTEM:(OI)(CI)F" "BUILTIN\Administrators:(OI)(CI)F" "CORP\SG-MCCES-IT-LeadAdmins:(OI)(CI)M" "CORP\SG-MCCES-IT-Operators:(OI)(CI)M"
icacls "C:\ProgramData\MCCES-IT-TOOLS\Config\core-security.json" /inheritance:r
icacls "C:\ProgramData\MCCES-IT-TOOLS\Config\core-security.json" /grant:r "NT AUTHORITY\SYSTEM:F" "BUILTIN\Administrators:F" "CORP\SG-MCCES-IT-LeadAdmins:M" "CORP\SG-MCCES-IT-Operators:R"

:: 3. Append-only Audit Logs: Operators create/append files, explicitly DENIED Delete (DE) & Delete Child (DC)
icacls "C:\ProgramData\MCCES-IT-TOOLS\Logs" /inheritance:r
icacls "C:\ProgramData\MCCES-IT-TOOLS\Logs" /grant:r "NT AUTHORITY\SYSTEM:(OI)(CI)F" "BUILTIN\Administrators:(OI)(CI)F" "CORP\SG-MCCES-IT-Operators:(CI)(AD,WA,RD,RA,REA)" "CORP\SG-MCCES-IT-LeadAdmins:(CI)(AD,WA,RD,RA,REA)"
icacls "C:\ProgramData\MCCES-IT-TOOLS\Logs" /deny "CORP\SG-MCCES-IT-Operators:(OI)(CI)(DE,DC)" "CORP\SG-MCCES-IT-LeadAdmins:(OI)(CI)(DE,DC)"

:: 4. Secrets directory: Locked to SYSTEM, Administrators, and Operators (Read only; sealed with DPAPI-NG)
icacls "C:\ProgramData\MCCES-IT-TOOLS\Secrets" /inheritance:r
icacls "C:\ProgramData\MCCES-IT-TOOLS\Secrets" /grant:r "NT AUTHORITY\SYSTEM:(OI)(CI)F" "BUILTIN\Administrators:(OI)(CI)F" "CORP\SG-MCCES-IT-Operators:(OI)(CI)RX"
```

## Step 4: Register Windows Event Log Source

Critical and security Event IDs (`1001, 1010, 1035, 1036, 2015, 2050, 2055`) mirror into the Windows Event Log (`Application` log by default). Register the `MCCES-IT-TOOLS` source once with administrative rights so standard operator sessions do not require registry write privileges at runtime:

```powershell
if (-not [System.Diagnostics.EventLog]::SourceExists('MCCES-IT-TOOLS')) {
    New-EventLog -LogName 'Application' -Source 'MCCES-IT-TOOLS'
}
```
