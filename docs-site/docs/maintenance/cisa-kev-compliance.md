---
id: cisa-kev-compliance
title: CISA KEV & CVE Security Compliance (v1.0.1)
sidebar_position: 5
---

# CISA KEV & CVE Security Compliance (`v1.0.1`)

Every **MCCES-IT-TOOLS** maintenance release is audited against the official **[CISA Known Exploited Vulnerabilities (KEV) Catalog](https://www.cisa.gov/known-exploited-vulnerabilities-catalog)** and **[CVE.org](https://www.cve.org)** advisories covering our Jump Box runtime, transitive build dependencies, and connected infrastructure targets.

## Audit Summary (`v1.0.1` — December 2026)

| Audit Scope | Finding Before `v1.0.1` | Remediation in `v1.0.1` | Verified Result |
| --- | --- | --- | --- |
| **.NET 10.0.15 & PowerShell 7.6.10 NuGet Graph** | 0 vulnerable packages (`ClosedXML 0.105.1`, `Microsoft.PowerShell.SDK 7.6.10`, `ProtectedData 10.0.15`, `EventLog 10.0.15`) | Maintained `.NET 10.0` & `PowerShell 7.6` LTS security baselines | **0 NuGet CVEs** (`dotnet list package --vulnerable --include-transitive`) |
| **`docs-site` Node.js Dependencies** | 24 npm advisories (17 Critical, 2 High, 5 Moderate) across `serialize-javascript`, `tinypool`, `websocket-driver`, and `uuid` | Upgraded `@docusaurus/*` to `3.10.2`, `@easyops-cn/docusaurus-search-local` to `0.55.3`, and pinned patched `overrides` | **0 npm CVEs** (`npm audit`) |
| **Application & Plugin Attack Surface** | Defense-in-depth hardening opportunities identified against XXE, SSRF/redirects, WinRM deserialization, NTFS junctions, and CSV formulas | Implemented 4 code-hardening patches + 14 xUnit & Pester regression tests | **100% tests passing** (69 xUnit + 31 Pester, 0 ScriptAnalyzer warnings) |

---

## Application-Layer Hardening Applied in `v1.0.1`

### 1. XXE & DTD Bomb Prevention (`Mod.CiscoCUCM`)
- Replaced direct `[xml]$Response` parsing in `Get-UsedDnPatternList` with `ConvertFrom-SafeXmlString`.
- Explicitly enforces `DtdProcessing = Prohibit`, `XmlResolver = $null`, `MaxCharactersFromEntities = 1024`, and `MaxCharactersInDocument = 10485760`.

### 2. Anti-SSRF, Loopback & WinRM Deserialization Bounds
- **`EndpointValidator` + PowerShell `Test-SafeEndpointFqdn`:** Blocks IPv4/IPv6 literals (`127.0.0.1`, `169.254.169.254`, `::1`), `localhost` / `*.localhost` / `*.local`, single-label names, and URL-delimiter injection across Settings Core Security saves/tests and all 5 plugins (`Mod.ADUsers`, `Mod.ADComputers`, `Mod.ADRecovery`, `Mod.Exchange`, `Mod.CiscoCUCM`).
- **CUCM Socket Bounds:** Enforces `-TimeoutSec 30` on all AXL SOAP and Extension Mobility `Invoke-RestMethod` calls.
- **Exchange WinRM Session Hardening:** Sets `MaximumRedirection = 0`, `NoCompression = $true`, `NoMachineProfile = $true`, `MaximumReceivedObjectSize = 10485760`, `MaximumReceivedDataSizePerCommand = 52428800`, and bounded timeouts (`OpenTimeout`, `OperationTimeout`, `IdleTimeout`) in `New-PSSessionOption`.

### 3. PluginHost Reparse-Point Blocking & `AllSigned` Lock
- `AuthenticodeVerifier` and `PowerShellPluginRunner` reject any plugin `.psd1`/`.psm1` file or immediate plugin directory carrying `FileAttributes.ReparsePoint` (NTFS symlinks or directory junctions) or escaping the plugins root, immediately logging Critical **Event ID `1010`**.
- Production runspaces lock to `ExecutionPolicy.AllSigned` before importing any verified plugin module.

### 4. Offline Roster & Computer Import Guards (`RosterImporter`, `ComputerLifecycleViewModel`)
- Rejects symlinked import files, enforces a `10 MB` (`MaxImportFileBytes`) size limit and `5,000`-row cap (`MaxImportRows`), and blocks formula-injection prefixes (`=`, `+`, `-`, `@`) with explicit `FORMULA_INJECTION_BLOCKED` diagnostics.

---

## Connected Infrastructure CISA KEV Checklist (Lead Admin Verification)

While **MCCES-IT-TOOLS** hardens the Jump Box client layer, Lead Admins must confirm upstream enclave servers are patched against active CISA KEV entries impacting connected platforms:

| Upstream Platform | Relevant CISA KEV IDs | Vulnerability Risk | Required Enclave Verification |
| --- | --- | --- | --- |
| **Cisco CUCM 15.0** | `CVE-2026-20045`, `CVE-2026-20230` | Remote Code Injection / SSRF → Root Privilege Escalation | Confirm CUCM SU / COP patches from Cisco advisories are applied and AXL port `8443` is restricted by enclave ACLs to Jump Box IPs only. |
| **Microsoft Exchange SE** | `CVE-2023-21529`, `CVE-2024-21410`, `CVE-2022-41040`, `CVE-2022-41082` | PowerShell Remoting Deserialization / Privilege Escalation / SSRF | Confirm cumulative Exchange updates & Extended Protection (EPA) are active and WinRM Kerberos access is scoped to Operator workstations. |
| **Windows Server & Active Directory** | `CVE-2026-33824`, `CVE-2026-56155`, `CVE-2022-26923`, `CVE-2021-42278`, `CVE-2021-42287` | IKE / ADFS / AD CS & sAMAccountName Spoofing Privilege Escalation | Confirm monthly Windows Server 2022 & DC LCUs, Kerberos PAC Enforcement, and strong certificate mapping are enforced across enclave DCs. |
| **VMware Aria Operations for Logs** | `CVE-2023-20887` *(Aria Ops for Networks)* & general agent hygiene | Keep Aria Log Insight Server & Windows Agent updated | Restrict Aria ingestion ports (`9000` / TLS `9543`) to enclave Jump Box subnets. |


## v2.0.1 Security & Dependency Remediation (2026-12-19)

| Layer | Finding | Remediation | Status |
| --- | --- | --- | --- |
| **.NET 10 NuGet (`Workbench.PluginHost`)** | `NU1902` / `GHSA-8965-ccpx-x224` on `System.Net.Http.WinHttpHandler 10.0.15` | Pinned `<PackageReference Include="System.Net.Http.WinHttpHandler" Version="10.0.16" />` | **0 Vulnerable Packages** |
| **Docusaurus npm (`docs-site/`)** | 30 moderate transitive entries via `css-what 2.0.0 - 8.0.0` (`GHSA-4x64-245j-54h4`, `GHSA-2xp8-p559-r942`, `GHSA-9j36-46c5-8qff`) | Added `"css-what": "^8.1.0"` override in `docs-site/package.json` | **Patched via override** |
| **PowerShell 7.6 (`Mod.ADRecovery`)** | Local BitLocker cmdlets lacked `-CimSession` support | Replaced with 100% remote `Win32_EncryptableVolume` CIM methods (`ChangePIN`, `ProtectKeyWithTPMAndPIN`, `BackupRecoveryInformationToActiveDirectory`) | **Verified (Pester)** |
| **PowerShell 7.6 (`Mod.ADGPO`)** | XXE risk on GPO XML & CSV formula injection | Enforced `ConvertFrom-SafeXmlString` (`DtdProcessing.Prohibit`), path traversal guard, and `'` prefix neutralization | **Verified (Pester)** |
