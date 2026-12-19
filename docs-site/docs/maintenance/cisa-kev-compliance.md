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


## v2.0.1 Security & Dependency Remediation (CISA KEV Catalog `2026.12.18` — 2026-12-19)

| Layer | Finding | Remediation | Status |
| --- | --- | --- | --- |
| **.NET 10.0 LTS NuGet Graph** | December 2026 `.NET 10.0.16` LTS updates (`CVE-2026-128145`, `CVE-2026-133287` / `GHSA-hwvw-m6xq-h925`, `GHSA-8965-ccpx-x224`) | Upgraded `System.Diagnostics.EventLog`, `System.DirectoryServices`, `System.Security.Cryptography.ProtectedData`, `System.IO.Packaging` to `10.0.16` (keeping `System.Net.Http.WinHttpHandler 10.0.16`), and `DocumentFormat.OpenXml` to `3.5.1` | **0 Vulnerable Packages** |
| **PowerShell 7.6 LTS SDK** | Runtime update available from `7.6.10` | Upgraded `Microsoft.PowerShell.SDK` to **`7.6.11`** LTS | **Verified** |
| **Docusaurus npm (`docs-site/`)** | 30 moderate transitive entries via `css-what 2.0.0 - 8.0.0` (`GHSA-4x64-245j-54h4`, `GHSA-2xp8-p559-r942`, `GHSA-9j36-46c5-8qff`) | Added `"css-what": "^8.1.0"` override in `docs-site/package.json` | **0 npm CVEs** |
| **Hardening 1 — LDAP Bind & DN Validation (`AdTopologyService`)** | `DirectoryEntry` lacked explicit Kerberos Signing/Sealing and DN input validation / full RFC 4514 RDN escaping | Enforced `AuthenticationTypes.Secure \| Signing \| Sealing`, added `IsSafeDistinguishedName` and RFC 4514 `EscapeRdnValue` | **Verified (xUnit)** |
| **Hardening 2 — Local Path Safety (`PathSafetyValidator` + `Mod.ADGPO`)** | Defense-in-depth against link-following / path-equivalence (`CVE-2025-60710`, `CVE-2026-105519`) | Added `PathSafetyValidator.EnsureSafeLocalPath` (blocks UNC, device paths, ADS, reserved Windows names, root escape, reparse points) wired into `ConfigManager`, `AuditLogger`, `DpapiSecretProtector`, and `Mod.ADGPO` `ExportReport` | **Verified (xUnit + Pester)** |
| **Hardening 3 — Endpoint Validation (`SettingsViewModel`)** | `DnsServersCsv`, `DhcpServersCsv`, and `EndpointManagerUrl` lacked save-time SSRF/TLS validation | Validated DNS/DHCP entries via `EndpointValidator.TryValidateFqdn` and enforced `https://`, no `UserInfo`, and valid FQDN on `EndpointManagerUrl` | **Verified (xUnit)** |
| **Hardening 4 — JSON Depth & Kerberos CIM Auth** | Unbounded JSON recursion (`CVE-2026-128145` hardening) & default CIM auth options (`Mod.DNS`, `Mod.DHCP`, `Mod.ADRecovery`) | Set `MaxDepth = 32` on `AuditJsonOptions`/`ConfigJsonOptions`; enforced `-Authentication Kerberos -SessionOption (New-CimSessionOption -Protocol Wsman)` on all `New-CimSession` calls; restricted `Mod.DNS`/`Mod.DHCP` query allowlists | **Verified (xUnit + Pester)** |
| **PowerShell 7.6 (`Mod.ADRecovery` & `Mod.ADGPO`)** | Remote BitLocker cmdlet compatibility & GPO XML XXE / CSV formula injection | Used 100% remote `Win32_EncryptableVolume` CIM methods, `ConvertFrom-SafeXmlString` (`DtdProcessing.Prohibit`), path traversal guard, and `'` prefix neutralization | **Verified (Pester)** |
