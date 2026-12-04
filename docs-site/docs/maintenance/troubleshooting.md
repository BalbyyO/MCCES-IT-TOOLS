---
id: troubleshooting
title: Troubleshooting & Error Resolution
sidebar_position: 4
---

# Troubleshooting & Error Resolution

Use this diagnostic matrix alongside the **Live Action Console** `CorrelationId` to resolve common Jump Box and downstream integration errors.

## Active Directory (`Mod.ADUsers`, `Mod.ADComputers`, `Mod.ADRecovery`)

| Symptom / Console Message | Root Cause | Resolution |
| --- | --- | --- |
| `PinnedDcFqdn is required` or DC unreachable | `core-security.json` has empty `domainControllers` or DC port `636`/`389` blocked | Open **Tab 5 → Core Security**, verify `Domain Controllers (CSV)`, and click **Test DC Connection**. |
| `SAM Collisions Auto-Incremented` (`[SAM+]`) | Existing AD user already holds `{first}.{last}` | Safe warning (`Event ID 2002`): Workbench automatically reserves `{first}.{last}2` during Dry-Run. Verify the student is not already provisioned under another Course OU. |
| `CN collision` in target OU | Different account has the same `LastName Rank FirstName` CN in that OU | Check if the student graduated cleanly (`Class Teardown`) or has a duplicate record in `studentUserOu`. |
| `Access is denied` purging BitLocker child subtrees | Operator AD delegation lacks `Delete Subtree` permission on computer objects in the Room OU | Delegate `Delete` on `msFVE-RecoveryInformation` child objects and `Delete Subtree` on computer objects in that Room OU. |
| LAPS value empty in Recovery Vault | Machine has not checked in to Windows LAPS / legacy LAPS GPO or operator lacks Read permission on `msLAPS-Password` | Confirm LAPS GPO and verify operator AD group holds `Read msLAPS-Password` / `ms-Mcs-AdmPwd` rights on the Room OU. |

## Exchange SE 15.2 (`Mod.Exchange`)

| Symptom / Console Message | Root Cause | Resolution |
| --- | --- | --- |
| WinRM Kerberos session fails | SPN mismatch, firewall blocking TCP `5985`/`5986`, or Exchange server cert untrusted | Verify `exchangeEndpointFqdn` matches the FQDN on the Exchange certificate and the Issuing CA exists in `Cert:\LocalMachine\Root`. |
| `Couldn't find object` right after AD user creation | Non-pinned DC latency | Confirm `PinnedDcFqdn` is populated in Header Bar so `Mod.ADUsers` and `Mod.Exchange` target the exact same Domain Controller. |

## Cisco CUCM 15.0 (`Mod.CiscoCUCM`)

| Symptom / Console Message | Root Cause | Resolution |
| --- | --- | --- |
| TLS trust failure on port `8443` | CUCM Tomcat certificate not trusted on Jump Box | Export CUCM Tomcat root/chain cert and import to `Cert:\LocalMachine\Root`. Workbench **never** disables TLS certificate validation. |
| DPAPI-NG decryption error (`Event 4099`) | Current operator is not in the AD group SID sealed inside `cucm-axl.dpapi`, or file ACL blocks read | Confirm operator membership in `CORP\SG-MCCES-IT-Operators`, re-login RDP to refresh Kerberos PAC/SID tokens, or re-seal via `Protect-CucmSecret.ps1`. |
| `No free DNs available in pool` | Configured `StartDn..EndDn` range in `operational-mappings.json` is exhausted | Expand or add a new `DN Pool` under **Tab 5 → CUCM & DN Pools** or run **Class Teardown** on graduated classes. |
| 8811 phone `SEP<MAC>` not found | Typo in room hardware mapping or wrong format | Verify `InstructorPhoneMac` in **Tab 5 → Rooms & 8811 Hardware** uses uppercase `SEP` + 12 hex chars matching CUCM Device Name. |

## Configuration Concurrency & Logs

| Symptom / Console Message | Root Cause | Resolution |
| --- | --- | --- |
| `ConfigConcurrencyException` banner when saving | Another RDP admin saved `operational-mappings.json` after you loaded Tab 5 | Click **Reload From Disk**, re-apply your specific row edits cleanly, and click **Save Operational Mappings** again. |
| Yellow **Reload Config** banner at top of window | Peer admin saved config (`FileSystemWatcher` fired) | Click **Reload Config** so dropdowns and OU mappings synchronize immediately. |
| **Event ID `1036`** Out-of-Band Edit Warning | Someone modified a `.json` file outside Workbench (e.g. Notepad) | Review git/backup diffs and use **1-Click Rollback Selected** if unapproved, or re-save inside Settings to re-sync `.sha256`. |
