---
title: Adapting MCCES-IT-TOOLS to Your Organization
sidebar_position: 5
description: Universal plain-English guide for configuring Clear-Box Settings, Tiered RBAC, RSAT prerequisites, WinRM/CIM firewall checks, and AD GUID drift sync in any environment.
---

# Adapting MCCES-IT-TOOLS to Your Organization

You do **not** need to fork code or memorize legacy organizational unit (OU) names to run **MCCES-IT-TOOLS v2.0.1** in a company, university, hospital, or government lab. All domain names, server FQDNs, OUs, security groups, and naming rules live in two JSON files managed visually through **Tab 7 — Settings & Mappings**.

This guide uses only sanitized enterprise placeholders (`corp.example.local`, `DC=corp,DC=example,DC=local`, `OU=Program-A`, and `SG-IT-*`).

---

## 1. Plain-English Prerequisites: *Why* Each Component Is Required

| Requirement | Why It Exists | Who Needs It |
| --- | --- | --- |
| **RSAT Active Directory (`RSAT-AD-PowerShell`)** | Lets the workbench query/create users, computers, child OUs, and read `tokenGroups` / `gPLink` without opening ADUC. | Jump Box |
| **Group Policy Management (`GPMC`)** | Supplies `Get-GPO` and `Get-GPOReport -ReportType Xml` for the **Read-Only GPO Inspector** (`Mod.ADGPO`). | Jump Box |
| **RSAT DNS Server Tools (`RSAT-DNS-Server`)** | Provides native CDXML/CIM cmdlets (`Get-DnsServerZone`, `Get-DnsServerResourceRecord`) for the **Read-Only DNS Explorer**. | Jump Box |
| **RSAT DHCP Server Tools (`RSAT-DHCP`)** | Provides native CIM cmdlets for scope utilization, Options `003`/`006`/`015`/`066`/`067`/`150`, and gated reservations. | Jump Box |
| **Windows LAPS Module (`LAPS`)** | Built into Windows Server 2022 (April 2023+ CU). Required for `Get-LapsADPassword -AsPlainText` to decrypt **Encrypted Windows LAPS**. | Jump Box + AD Schema |
| **Tiered RBAC Groups** | Separates who can change workbench security settings (**Lead Admins**), decrypt LAPS (**LAPS Decryptors**), modify DHCP reservations (**DHCP Admins**), or run read-only diagnostics (**Tier 2 Operators**). | Active Directory |

---

## 2. Copy-Pasteable Jump Box Setup Script (PowerShell 7.6 / Admin)

Run once on the Windows Server 2022 Jump Box from an elevated PowerShell prompt:

```powershell
# Install required RSAT roles for v2.0.1 plugins
Install-WindowsFeature -Name @(
    'RSAT-AD-PowerShell',
    'GPMC',
    'RSAT-DNS-Server',
    'RSAT-DHCP'
) -IncludeManagementTools

# Verify key modules load cleanly
Get-Module -ListAvailable ActiveDirectory, GroupPolicy, DnsServer, DhcpServer, LAPS |
    Select-Object Name, Version | Format-Table -AutoSize

# Test WinRM/CIM reachability against your DNS and DHCP servers (15s timeout)
$servers = @('dc01.corp.example.local', 'dns01.corp.example.local', 'dhcp01.corp.example.local')
foreach ($srv in $servers) {
    try {
        $cs = New-CimSession -ComputerName $srv -OperationTimeoutSec 15 -ErrorAction Stop
        Write-Host "[OK] CIM/WSMan reachable: $srv" -ForegroundColor Green
        Remove-CimSession -CimSession $cs
    }
    catch {
        Write-Warning "[FAIL] Cannot connect to $srv over WSMan/Kerberos: $($_.Exception.Message)"
    }
}
```

---

## 3. Recommended Tiered RBAC Groups & Delegation

Create these groups (or map your own existing AD group names inside **Settings → Core Security**):

| Group Placeholder | Recommended Delegation | Workbench Access |
| --- | --- | --- |
| `CORP\SG-IT-LeadAdmins` | Edit `core-security.json`, manage code signing thumbprints | Full Access (Lead Admin unlock) |
| `CORP\SG-IT-Tier1Admins` | Modify operational mappings, force-expire LAPS, DHCP writes | Operations + Gated Writes |
| `CORP\SG-IT-Tier2Operators` | Read-only GPO/DNS/DHCP, Bulk Users (if delegated) | Day-to-Day Operator |
| `CORP\SG-IT-LapsDecryptors` | Delegated `Set-LapsADReadPasswordPermission` + decrypt right | Encrypted Windows LAPS Reveal |
| `CORP\SG-IT-DhcpAdmins` | Built-in `DHCP Administrators` on DHCP server | DHCP Reservations / Failover |
| `CORP\SG-IT-DhcpReaders` | Built-in `DHCP Users` on DHCP server | Read-Only Scopes & Leases |
| `CORP\SG-IT-AccountAdmins` | Create/modify Users & child OUs under `OU=Program-A,...` | Bulk Users + `+ Create Sub-OU` |
| `CORP\SG-IT-ComputerAdmins` | Manage Computer objects + BitLocker recovery read | Computer Lifecycle + PIN Reset |

### Example: Delegate Encrypted Windows LAPS Decryption

```powershell
Set-LapsADReadPasswordPermission `
    -Identity 'OU=Program-A-Workstations,OU=Computers,OU=Trainees,OU=Division-Alpha,OU=Operations,DC=corp,DC=example,DC=local' `
    -AllowedPrincipals 'CORP\SG-IT-LapsDecryptors' `
    -DomainController 'dc01.corp.example.local'
```

> **Important:** Standard `Domain Users` or `Tier 2 Operators` should **never** hold LAPS decryption rights. When an unauthorized operator attempts to decrypt LAPS, `Mod.ADRecovery` logs **Event ID `2053`** and displays which RBAC group is required.

---

## 4. Using Clear-Box Settings & AD GUID Drift Sync

Open **Tab 7 — Settings & Mappings → Courses & OUs**. Every program is configured through **4 visually distinct Clear-Box cards**—zero manual JSON editing required:

![Clear-Box Settings and AD Health Sync](/img/screenshots/15-settings-clear-box.png)

1. **Box 1 — Target Accounts Parent OU:** Map only the program's **Parent OU** (for example `OU=Program-A,OU=Accounts,OU=Trainees,OU=Division-Alpha,OU=Operations,DC=corp,DC=example,DC=local`). Leave **Enable dynamic nested child-OU discovery** checked so weekly cohort sub-OUs (`OU=Cohort-01`, `OU=Overflow-Cohorts/OU=Cohort-01.5`) appear automatically in Tab 1.
2. **Box 3 — Default Security Groups:** Add comma-separated group names (or click **Browse Group...**) from **any** OU tree in the domain.
3. **Sync AD Health & GUID Drift Detection:** Because MCCES-IT-TOOLS v2.0.1 stores **both** the immutable AD `ObjectGuid` and the cached `DistinguishedName`, clicking **Sync AD Health** catches OUs that another admin renamed or moved:
   - **Green `SYNCED`**: GUID and DN match live Active Directory.
   - **Amber `PATH DRIFT`**: GUID exists at a new DN. Review the **Drifted live path** shown inside Box 1, then click **Accept Updated Path** and **Save Operational Mappings**.
   - **Red `MISSING`**: The object GUID was deleted or is unreachable on the pinned DC.

---

## 5. Choosing Your UPN Format Mode

Under **Settings → Naming & Vault Rules**, pick the mode that fits your organization:

- **`EnterpriseEmployeeId`** *(default for `v2.0.1` starter templates)*: Generates `{EmployeeID}@{UpnDomain}` (example: `EMP1042@corp.example.local`).
- **`DodAffiliationCode`** *(backward-compatible with `v1.0.1`)*: Generates `{EDIPI}{117274|117272}@{UpnDomain}` (Active/Reserve = `117274`, Civilian = `117272`).

The **Live Naming Rule Preview** card updates immediately as you type.
