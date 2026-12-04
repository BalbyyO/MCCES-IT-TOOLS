## Summary

<!-- Briefly describe what this change does and why it is needed. -->

## Related Issue

Closes #

## Component Area

- [ ] `.NET 10` WPF UI / Core (`src/Workbench.*`)
- [ ] PowerShell 7.6 Plugin (`plugins/Mod.*`)
- [ ] Security / Signing / DPAPI (`build/`, `ConfigManager`, `AuditLogger`)
- [ ] VMware Aria Logs (`aria/`)
- [ ] Docusaurus Documentation (`docs-site/`)

## Pre-Merge Verification Checklist

- [ ] Sanitization verified (zero production domains, IPs, credentials, EDIPIs, or cert thumbprints)
- [ ] `dotnet build MCCES-IT-TOOLS.sln -c Release` and `dotnet test MCCES-IT-TOOLS.sln -c Release --no-build` pass
- [ ] `Invoke-Pester -Path .\tests\Pester\*.Tests.ps1` and `Invoke-ScriptAnalyzer` pass
- [ ] `docs-site` builds with zero broken links (`npm run build`) and screenshots updated if UI changed
