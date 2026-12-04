# Changelog

All notable changes to **MCCES-IT-TOOLS** are documented in this file.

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
