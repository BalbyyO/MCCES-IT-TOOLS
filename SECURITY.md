# Security Policy

## Security Architecture Commitments

**MCCES-IT-TOOLS** is designed for air-gapped, DISA STIG-hardened Jump Box operations:

- **No Static Passwords on Created Accounts:** Student accounts enforce `SmartcardLogonRequired = $true`.
- **Authenticode Plugin Verification:** PowerShell plugins are verified against trusted Enterprise Code Signing thumbprints before loading (`Event ID 1010`).
- **Strict TLS & Zero Trust Bypass:** Exchange Kerberos WinRM and CUCM 15.0 AXL SOAP enforce TLS certificate verification (`requireValidTlsCert = true`). Never bypass `ServerCertificateValidationCallback`.
- **In-Memory Credential Handling Only:** CUCM AXL credentials are sealed with AD-group-bound DPAPI-NG (`Protect-CucmSecret.ps1`), decrypted transiently in memory, and excluded from logs alongside `[JsonIgnore] TransientSecrets` and recursive secret regex redaction.
- **v1.0.1 Hardening Controls:** Prohibits XML DTD/XXE processing in CUCM AXL responses, blocks IP-literal/loopback/metadata SSRF endpoints across UI and plugins, enforces WinRM `MaximumRedirection = 0` and payload caps, blocks NTFS reparse-point/junction plugin modules with `ExecutionPolicy.AllSigned`, and guards CSV/XLSX imports against formula injection (`=`, `+`, `-`, `@`) and oversized files (`10 MB` / `5,000` rows). See the [CISA KEV & CVE Compliance Runbook](docs-site/docs/maintenance/cisa-kev-compliance.md).

## Reporting a Vulnerability

Do **not** open a public GitHub issue for security vulnerabilities, credential leaks, or RBAC bypasses.

Instead, report findings privately using **GitHub Security Advisories** (**Security → Advisories → Report a vulnerability** in `BalbyyO/MCCES-IT-TOOLS`) or contact the repository owner directly via GitHub with:

1. Affected component (`Workbench.Core`, `Workbench.PluginHost`, `Mod.*`, build script, or config schema)
2. Steps to reproduce and security impact
3. Any suggested remediation patch
