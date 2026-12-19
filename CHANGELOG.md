# Changelog

All notable changes to **MCCES-IT-TOOLS** are documented in this file.

## [2.0.1] - 2026-12-19

### Major Upgrade — Unified Tier 1 / Tier 2 Jump-Box Operations Console
- **Dynamic AD Topology, Schema v2 & Clear-Box Settings (`Workbench.Core` + Tab 7):**
  - Added non-breaking in-memory Schema `1.0` → `2.0` migration (`ConfigSchemaMigrator` + `LenientSchemaVersionConverter`) storing both immutable `ObjectGuid` and cached `DistinguishedName` for OUs and security groups.
  - Built `AdTopologyService` with live nested child-OU discovery, RBAC-gated `+ Create Sub-OU`, and **Sync AD Health** GUID drift detection (`PATH DRIFT` badge + 1-click **Accept Updated Path**, Event IDs `1040`/`1041`).
  - Added dual configurable `UpnFormatMode` (`EnterpriseEmployeeId` for `{EmployeeID}@{UpnDomain}` and `DodAffiliationCode` for backward-compatible `{EDIPI}{117274|117272}@{UpnDomain}`), `DnsServers[]`, `DhcpServers[]`, optional `EndpointManagerBitLockerSource`, and **Granular RBAC Matrix** in `core-security.json`.
  - Allowed multi-label `.local` FQDNs (`>= 3` labels, e.g., `dc01.corp.example.local`) in `EndpointValidator` and all 8 plugins while still blocking single-label `*.local`, `localhost`, and IP literals.
- **New PowerShell 7.6 LTS Plugins (`v2.0.1`, 47/47 Pester, 0 PSScriptAnalyzer findings):**
  - **`Mod.ADGPO` (Event IDs `5001–5099`):** Strictly `READ-ONLY` GPO Inspector (`Capabilities = @('ReadOnly')`) walking `gPLink`/`gPOptions` natively (avoiding PowerShell 7.6 `Get-GPInheritance` remoting bug), Base-scoped `tokenGroups` Security Filtering, per-GUID cached `Get-GPOReport -ReportType Xml` parsed via XXE-safe `ConvertFrom-SafeXmlString`, Simulated RSoP, and CSV formula-safe export.
  - **`Mod.DNS` (Event IDs `6001–6099`):** Strictly `READ-ONLY` DNS Explorer over WSMan `CimSession` (`-OperationTimeoutSec 15`), supporting multi-zone search, `A ↔ PTR` mismatch detection, duplicate IP scanning, stale record filtering, and AD computer orphan cross-checks.
  - **`Mod.DHCP` (Event IDs `7001–7099`):** DHCP Scope Dashboard (utilization bars + Options `003`/`006`/`015`/`066`/`067`/`150`), lease search (`SEP<MAC>`), `BAD_ADDRESS` conflict scanner, and `SG-IT-DhcpAdmins` RBAC + dry-run-gated write operations (`ConvertLeaseToReservation`, `CreateReservation`, `RemoveReservation`, `ClearLease`, `InvokeFailoverReplication`).
- **Upgraded Recovery Vault (`Mod.ADRecovery`, Event IDs `2050–2057`):**
  - Fixed LAPS priority to decrypt **Encrypted Windows LAPS** first (`Get-LapsADPassword -DomainController <dc> -AsPlainText`) → Cleartext → Legacy LAPS, emitting Event `2053` on unauthorized decryption.
  - Added **LAPS Password History** (`2052`), **Read-Only Room Escrow Health Scan** (`2056`, zero secrets), multi-key BitLocker recovery sorted newest-first (`2055`), and gated **Online Atomic BitLocker PIN Reset** (`2057`, 100% remote `Win32_EncryptableVolume.ChangePIN()` / `ProtectKeyWithTPMAndPIN()` + `BackupRecoveryInformationToActiveDirectory()` with PIN never logged).
- **Upgraded `Mod.ADUsers` (`v2.0.1`):** Dual UPN modes, dynamic child-OU override, and optional `OffboardingTargetOuDn` `Move-ADObject` on `DisableUser`.
- **WPF UI & 360° Host Lookup (`impeccable` Dark & Light Themes):**
  - Replaced Aero2 bleed with native `ControlTemplate`s for `TabItem`, `ComboBox`, `ComboBoxItem`, `Button`, and `ProgressBar` plus Clear-Box card styles and semantic status pills.
  - Expanded shell to **7 operational tabs** including **360° Host Lookup** with 1-click **Open in Recovery Vault →** (preserving `ReasonTicket` gate) and inline DHCP Option `150` quick-check in Room Swap.
- **Security & CISA KEV Hardening (Catalog `2026.12.18`):**
  - Upgraded LTS dependencies: `System.Diagnostics.EventLog`, `System.DirectoryServices`, `System.Security.Cryptography.ProtectedData`, and `System.IO.Packaging` to `10.0.16` (keeping `System.Net.Http.WinHttpHandler 10.0.16` for `NU1902` / `GHSA-8965-ccpx-x224` / `CVE-2026-133287`), `DocumentFormat.OpenXml` to `3.5.1`, and `Microsoft.PowerShell.SDK` to `7.6.11`.
  - Applied 4 code-level security hardenings: Kerberos Signing/Sealing + `IsSafeDistinguishedName` + RFC 4514 `EscapeRdnValue` in `AdTopologyService`; `PathSafetyValidator.EnsureSafeLocalPath` across `ConfigManager`, `AuditLogger`, `DpapiSecretProtector`, and `Mod.ADGPO` `ExportReport`; DNS/DHCP/`EndpointManagerUrl` HTTPS+FQDN validation in `SettingsViewModel`; `MaxDepth = 32` in `WorkbenchJsonOptions` plus `-Authentication Kerberos` WSMan `CimSession` options and query character allowlists in `Mod.DNS`, `Mod.DHCP`, and `Mod.ADRecovery`.
  - Added dedicated xUnit & Pester regression tests and updated `.github/ISSUE_TEMPLATE/bug_report.yml` to list all 8 plugins.
- **Aria Pack & Documentation:** Updated `aria/MCCES-IT-TOOLS-ContentPack.json` to `v2.0.1`, regenerated 15 sanitized annotated WPF screenshots (`corp.example.local` placeholders), and expanded `docs-site/` into a universal all-skill-level offline portal.

### Distribution
- Added portable **self-contained `win-x64` release packaging** (`build/New-ReleasePackage.ps1`), bundling the `.NET 10.0.16` Desktop Runtime, all 8 PowerShell plugins, `config/*.template.json`, `aria/` assets, `docs/DEPLOYMENT.md`, helper scripts, and `README-FIRST.txt` (intentionally unsigned so each organization re-signs with its Enterprise CA using `Sign-Release.ps1 -SkipValidlySigned`).
- Added automated GitHub Actions release pipeline (`.github/workflows/release.yml`) that runs all `.NET`, Pester, and `PSScriptAnalyzer` gates, builds the app ZIP and offline Docusaurus portal ZIP, generates a **CycloneDX JSON SBOM**, computes **`SHA256SUMS.txt`**, attaches **GitHub build-provenance attestations**, and publishes assets to the matching GitHub Release.

## [1.0.1] - 2026-12-03

### Security & Vulnerability Remediation (CISA KEV & CVE.org Audit)
- **Docusaurus / Node Dependency Remediation (24 → 0 CVEs):**
  - Upgraded `@docusaurus/*` packages from `3.7.0` to `3.10.2` and `@easyops-cn/docusaurus-search-local` to `0.55.3`.
  - Applied `overrides` in `docs-site/package.json` for `serialize-javascript@^7.1.4` (`GHSA-5c6j-r48x-rmvq`, `GHSA-qj8w-gfj5-8c6v`, `GHSA-m5mm-p8h7-m29v`), `tinypool@^2.2.0` (`GHSA-5gmw-xhrv-c9v3`, `GHSA-85c8-ppgw-ccpr`), `websocket-driver@^0.8.3` (`GHSA-c4gv-fww2-jp3r`, etc.), and `uuid@^11.1.1` (`GHSA-w5hq-g745-h8pq`).
  - Verified `.NET 10.0.15` LTS, `PowerShell 7.6.10` LTS, and `ClosedXML 0.105.1` (`dotnet list package --vulnerable --include-transitive`: 0 vulnerable packages).
- **XXE & DTD Entity Expansion Prevention (`Mod.CiscoCUCM`):**
  - Replaced raw `[xml]$Response` casting in `Get-UsedDnPatternList` with `ConvertFrom-SafeXmlString` enforcing `DtdProcessing.Prohibit`, `XmlResolver = $null`, and document/entity character caps.
- **SSRF, Loopback, Redirect & WinRM Deserialization Hardening (`Core`, `SettingsViewModel`, `Mod.*`):**
  - Added `EndpointValidator.TryValidateFqdn` in `Workbench.Core` and `Test-SafeEndpointFqdn` across all 5 PowerShell plugins (`Mod.ADUsers`, `Mod.ADComputers`, `Mod.ADRecovery`, `Mod.Exchange`, `Mod.CiscoCUCM`) to block IP literals (`127.0.0.1`, `169.254.169.254`, `::1`), `localhost`/`*.localhost`/`*.local`, single-label hosts, and URL-delimiter injection (`CVE-2026-20230` & `CVE-2022-41040` defense-in-depth).
  - Enforced `-TimeoutSec 30` on CUCM AXL SOAP & Extension Mobility HTTP calls.
  - Hardened Exchange WinRM `New-PSSessionOption` with `MaximumRedirection = 0`, `NoCompression = $true`, `NoMachineProfile = $true`, bounded object/command payload sizes (`10 MB` / `50 MB`), and bounded timeouts (`CVE-2023-21529` & `CVE-2022-41040` hardening).
- **PluginHost Symlink / Junction Blocking & Runspace Policy (`Workbench.PluginHost`):**
  - Blocked `.psm1`/`.psd1` files and plugin subdirectories carrying `FileAttributes.ReparsePoint` (symlinks/junctions) or escaping `plugins/`, emitting Critical **Event ID `1010`**.
  - Locked runspace creation to `ExecutionPolicy.AllSigned` in production when `RequireAuthenticodeForPlugins` is active with `AuthenticodeVerifier`.
- **Spreadsheet Import DoS & Formula-Injection Guards (`RosterImporter`, `ComputerLifecycleViewModel`):**
  - Added `10 MB` file size limit, `5,000`-row cap, symlink rejection, and explicit `FORMULA_INJECTION_BLOCKED` blocking for cells starting with `=`, `+`, `-`, or `@`.

### UI, Docs & Tests
- Added `Directory.Build.props` (`1.0.1`), bumped all 5 PowerShell plugins, Aria Content Pack, and `docs-site` to `1.0.1`, and displayed the `v1.0.1` badge pill in `MainWindow.xaml`.
- Added 14 new xUnit security tests (`tests/Workbench.Tests/SecurityHardeningV101Tests.cs`) and 5 new Pester security checks across `Mod.CiscoCUCM.Tests.ps1` and `Mod.Exchange.Tests.ps1`.
- Added the [CISA KEV & CVE Compliance Runbook](docs-site/docs/maintenance/cisa-kev-compliance.md) and regenerated all 10 WPF screenshots.

## [1.0.0] - 2026-12-03

- Initial public release of **MCCES-IT-TOOLS** (`.NET 10.0` WPF console, `Workbench.Core`, Authenticode `PluginHost`, 5 PowerShell 7.6 plugins, VMware Aria Operations for Logs pack, and Docusaurus portal).
