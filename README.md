# MCCES-IT-TOOLS

[![Release](https://img.shields.io/badge/Release-v2.0.1-2563eb.svg)](CHANGELOG.md)
[![Deploy Docs](https://github.com/BalbyyO/MCCES-IT-TOOLS/actions/workflows/deploy-docs.yml/badge.svg)](https://github.com/BalbyyO/MCCES-IT-TOOLS/actions/workflows/deploy-docs.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![.NET 10 LTS](https://img.shields.io/badge/.NET-10.0--windows-512BD4.svg)](MCCES-IT-TOOLS.sln)
[![PowerShell 7.6 LTS](https://img.shields.io/badge/PowerShell-7.6%20LTS-012456.svg)](plugins)

**MCCES-IT-TOOLS** is an air-gapped `.NET 10.0` (LTS) WPF + **PowerShell 7.6** (LTS) **Tier 1 / Tier 2 Jump-Box Operations Console** designed for **DISA STIG-hardened Windows Server 2022 Jump Boxes** with concurrent Smartcard-enforced RDP administrators across Active Directory, GPO, DNS, DHCP, Exchange SE 15.2, and Cisco CUCM 15.0.

**[Read the Full Documentation Portal](https://balbyyo.github.io/MCCES-IT-TOOLS/)** · **[Adapting to Your Organization](docs-site/docs/install/adapting-to-your-org.md)** · **[Operator User Guide](docs-site/docs/user-guide/interface-tour.md)** · **[Changelog (v2.0.1)](CHANGELOG.md)** · **[CISA KEV Compliance](docs-site/docs/maintenance/cisa-kev-compliance.md)**

---

![MCCES-IT-TOOLS Main Shell Overview](docs-site/static/img/screenshots/01-main-shell-overview.png)

## Download Prebuilt Release

No compiler required: grab the portable self-contained `win-x64` package, offline docs ZIP, CycloneDX SBOM, and `SHA256SUMS.txt` from **[GitHub Releases](https://github.com/BalbyyO/MCCES-IT-TOOLS/releases)** (see [Download the Prebuilt Release](docs-site/docs/install/prebuilt-release.md)).

1. **Verify** SHA-256 against `SHA256SUMS.txt` (and optionally `gh attestation verify <zip> --repo BalbyyO/MCCES-IT-TOOLS`).
2. **Re-sign** in-house with `scripts\Sign-Release.ps1 -Thumbprint <YOUR-THUMBPRINT> -ArtifactsPath <folder> -SkipValidlySigned` (the package ships unsigned so STIG Authenticode enforcement stays enabled with your Enterprise CA).
3. **Deploy** per `docs\DEPLOYMENT.md`, add your thumbprint to `config\core-security.json`, and run `Workbench.App.exe` (no separate `.NET 10 Desktop Runtime` install needed).

## Key Capabilities

- **Two-Tier RBAC Configuration (`ConfigManager`):** Splits Tier 1 `core-security.json` (Lead Admin locked) from Tier 2 `operational-mappings.json` (IT Admin editable), with SHA-256 optimistic concurrency, 30-revision backup rotation, 1-click rollback (`Event 2055`), out-of-band edit detection (`Event 1036`), and live multi-RDP `FileSystemWatcher` reload banners.
- **Authenticode-Enforced PowerShell 7.6 Plugin Host:** Blocks unsigned or untrusted `.psd1`/`.psm1` plugins before execution (`Event 1010`), pinning every AD and Exchange call to `-Server $Context.PinnedDcFqdn`.
- **Smartcard-Enforced Bulk Class Onboarding & Teardown (`Mod.ADUsers`, `Mod.Exchange`, `Mod.CiscoCUCM`):** Parses `.xlsx` rosters locally via ClosedXML (no Microsoft Office needed), enforces DoD EDIPI UPNs (`117274`/`117272@mil`), auto-increments 20-char `sAMAccountName` collisions (`Event 2002`), enables Exchange mailboxes via Kerberos WinRM (`Event 3001`), and provisions Jabber CSF phones (`Event 4001`) after a mandatory Pre-Flight Dry-Run gate.
- **Computer Lifecycle & Recursive BitLocker Cleanup (`Mod.ADComputers`):** Supports spreadsheet import, USB barcode/serial paste (`XXXX-WKS-BBBB`), and full Room OU rebuilds with BitLocker child object (`msFVE-RecoveryInformation`) counting and non-interactive recursive purge (`Event 2015`).
- **Ticket-Gated Recovery Vault (`Mod.ADRecovery`):** Queries Windows/legacy LAPS (`Event 2050`) and BitLocker 48-digit keys (`Event 2055`) behind a mandatory Reason/Ticket gate with masked display, clipboard-history exclusion, and 30-second auto-clear countdown.
- **Cisco 8811 Room Swap (`Mod.CiscoCUCM`):** Supports single instructor moves and two-room A ↔ B swaps (`Event 4010`) via strict TLS CUCM 15.0 AXL SOAP and AD-SID-sealed DPAPI-NG secrets (`build/Protect-CucmSecret.ps1`).
- **Tamper-Evident Logging & Aria Operations for Logs Integration:** Append-only per-RDP-session UTF-8 JSONL logs with recursive secret redaction, Windows Event Log mirroring, and ready-to-import Aria Content Pack (`aria/MCCES-IT-TOOLS-ContentPack.json`).

## Repository Layout

| Path | Description |
| --- | --- |
| [`MCCES-IT-TOOLS.sln`](MCCES-IT-TOOLS.sln) | .NET 10 Windows solution (`Contracts`, `Core`, `PluginHost`, `App`, `Tests`) |
| [`plugins/`](plugins) | Eight PowerShell 7.6 modules (`Mod.ADUsers`, `Mod.ADComputers`, `Mod.ADRecovery`, `Mod.ADGPO`, `Mod.DNS`, `Mod.DHCP`, `Mod.Exchange`, `Mod.CiscoCUCM`) |
| [`build/`](build) | `New-ReleasePackage.ps1` self-contained packager, `Sign-Release.ps1` Authenticode signer & `Protect-CucmSecret.ps1` DPAPI-NG sealer |
| [`config/`](config) | Sanitized `core-security.template.json` & `operational-mappings.template.json` |
| [`aria/`](aria) | VMware Aria Operations for Logs Agent Group `.ini` & Anomaly Content Pack `.json` |
| [`docs-site/`](docs-site) | Self-contained offline-searchable Docusaurus documentation site + IIS `web.config` |
| [`tools/ScreenshotGenerator/`](tools/ScreenshotGenerator) | Headless WPF automation generating 15 sanitized callout-annotated screenshots |

## Build & Verification

### .NET 10 Build & xUnit Suite

```powershell
dotnet build MCCES-IT-TOOLS.sln -c Release
dotnet test MCCES-IT-TOOLS.sln -c Release --no-build
```

### PowerShell 7.6 Pester & PSScriptAnalyzer

```powershell
Invoke-Pester -Path .\tests\Pester\*.Tests.ps1 -Output Detailed
Invoke-ScriptAnalyzer -Path .\plugins, .\build -Recurse -Severity Warning,Error
```

### Offline Documentation Site (Docusaurus 3)

```powershell
Set-Location .\docs-site
npm ci
npm run build
```

## License

Licensed under the [MIT License](LICENSE).
