---
id: prerequisites
title: Prerequisites & STIG Baseline
sidebar_position: 1
---

# Prerequisites & DISA STIG Baseline

Before deploying **MCCES-IT-TOOLS** onto a Windows Server 2022 Jump Box, stage the required offline packages inside your enclave software repository and verify host security posture.

## Software Prerequisites (Air-Gapped Stage)

| Component | Minimum Version | Purpose |
| --- | --- | --- |
| Operating System | Windows Server 2022 (Desktop Experience) | Multi-session RDP Jump Box host |
| .NET Desktop Runtime | **.NET 10.0 LTS (x64)** (`windowsdesktop-runtime-10.0.x-win-x64.exe`) | Runs `Workbench.App.exe` WPF shell |
| PowerShell | **PowerShell 7.6 LTS (x64)** (`PowerShell-7.6.x-win-x64.msi`) | Out-of-process host engine for all 5 signed plugins |
| RSAT AD PowerShell | `RSAT-AD-PowerShell` Windows Feature | Provides `ActiveDirectory` cmdlets (`Get-ADUser`, `Remove-ADObject`, etc.) |
| VMware Aria Logs Agent | `VMware-Log-Insight-Agent` | Tails per-session JSONL audit files cleanly without file locking |
| Enterprise Code Signing Cert | Internal CA Code Signing EKU (`1.3.6.1.5.5.7.3.3`) | Signs release `.exe`, `.dll`, `.psd1`, `.psm1` files |

:::info No Microsoft Office Required
Workstation and class roster `.xlsx` spreadsheets are parsed directly in `.NET 10` using ClosedXML. Do **not** install Microsoft Excel or Office COM interop on the Jump Box.
:::

## DISA STIG Host Requirements

Verify the following Windows Server 2022 controls are active before onboarding operators:

1. **FIPS Cryptography & TLS 1.2 / 1.3:** Schannel must allow TLS 1.2 or 1.3 and disallow SSLv3/TLS 1.0/TLS 1.1. The Exchange WinRM client and CUCM 15.0 AXL SOAP client enforce strict TLS certificate validation (`requireValidTlsCert = true`).
2. **Smartcard-Required RDP Sessions:** Interactive logon and RDP sessions require CAC/PIV Smartcard authentication. `Mod.ADUsers` sets `SmartcardLogonRequired = $true` on every provisioned student account and never creates static passwords.
3. **Enterprise PKI Trust Store:** Import your internal Root and Intermediate Issuing CA certificates—plus the Exchange SE and CUCM Tomcat certificates if issued separately—into `Cert:\LocalMachine\Root` (and Trusted Publishers for your code-signing certificate).
4. **Firewall & Enclave Connectivity:**
   - **Domain Controllers (`dc01.corp.example.mil`):** TCP `389`/`636` (LDAP/LDAPS), TCP `88` (Kerberos), TCP `3268`/`3269` (Global Catalog), TCP `445` (SMB/SYSVOL)
   - **Exchange SE (`exch01.corp.example.mil`):** TCP `5985` / `5986` (Kerberos WinRM PowerShell remoting)
   - **Cisco CUCM (`cucm01.corp.example.mil`):** TCP `8443` (AXL SOAP over HTTPS)
   - **VMware Aria Operations for Logs:** TCP `9000` (CFAPI) or TCP `9543` (CFAPI over TLS)

## Required Active Directory Security Groups

Create two dedicated security groups in Active Directory before installation:

- **`CORP\SG-MCCES-IT-LeadAdmins`**: Lead Administrators authorized to edit Tier 1 `core-security.json`, register Trusted Code Signing thumbprints, seal CUCM secrets, and restore Core Security backups.
- **`CORP\SG-MCCES-IT-Operators`**: Day-to-day IT Administrators authorized to run user/computer/recovery/room-swap workflows and manage Tier 2 `operational-mappings.json`.
