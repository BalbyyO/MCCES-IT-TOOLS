# Contributing to MCCES-IT-TOOLS

Thank you for helping improve **MCCES-IT-TOOLS**. Because this platform runs on DISA STIG-hardened, air-gapped Jump Boxes, all contributions must preserve offline operation, Smartcard-only authentication, secret redaction, and clean test verification.

## Development Environment

- **Windows 10/11 or Windows Server 2022** with `.NET 10.0 LTS` SDK (`net10.0-windows`)
- **PowerShell 7.6+**, `Pester` v5+, and `PSScriptAnalyzer`
- **Node.js >= 20** (for `docs-site/`)

## Before Opening a Pull Request

1. **Sanitization Check:** Never commit real domain FQDNs, internal IPs, certificate thumbprints, EDIPI values, DPAPI blobs, or `.pfx`/`.cer` files. Always use placeholder domains such as `corp.example.mil`.
2. **Pass All Verification Suites:**
   ```powershell
   dotnet build MCCES-IT-TOOLS.sln -c Release
   dotnet test MCCES-IT-TOOLS.sln -c Release --no-build
   Invoke-Pester -Path .\tests\Pester\*.Tests.ps1 -Output Detailed
   Invoke-ScriptAnalyzer -Path .\plugins, .\build -Recurse -Severity Warning,Error
   ```
3. **Update Documentation & Screenshots:** If you add settings, tabs, Event IDs, or UI workflows, update the corresponding guides under `docs-site/docs/` and regenerate screenshots via `tools/ScreenshotGenerator/`. Verify `npm run build` passes inside `docs-site/`.
4. **Conventional Commits:** Prefix PR titles and commits cleanly (`feat:`, `fix:`, `docs:`, `security:`, `chore:`, `test:`).
