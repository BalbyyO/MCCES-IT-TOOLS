---
id: event-id-catalog
title: Event ID Catalog (1001–4099)
sidebar_position: 1
---

# Complete Event ID Catalog (`1001`–`4099`)

All events are written as strict single-line UTF-8 JSONL to `C:\ProgramData\MCCES-IT-TOOLS\Logs\audit-YYYY-MM-DD-S{sessionId}-{safeSam}.jsonl`. Events marked **Windows Event Log Mirrored** are also written safely to the Windows `Application` log under source `MCCES-IT-TOOLS`.

## Core & Security Events (`1000`–`1099`)

| Event ID | Canonical Name | Source | Severity | Windows Event Log Mirrored | Description & Telemetry Meaning |
| --- | --- | --- | --- | --- | --- |
| **`1001`** | `SessionSecurityStart` | `Workbench.Core` / `App` | Info / Security | **Yes** (Default) | Jump Box operator session initialized or config reloaded with Pinned DC context. |
| **`1010`** | `PluginSignatureBlocked` | `Workbench.PluginHost` | Critical / Security | **Yes** (Default) | Authenticode check blocked loading a `.psd1`/`.psm1` plugin due to missing/invalid signature, disallowed thumbprint, or missing timestamp. |
| **`1030`** | `OperationalConfigSaved` | `ConfigManager` | Info | No | Tier 2 `operational-mappings.json` atomically saved after SHA-256 optimistic concurrency check and backup rotation. |
| **`1035`** | `CoreSecurityConfigSaved` | `ConfigManager` | Security | **Yes** (Default) | Lead Admin modified Tier 1 `core-security.json`. Triggers immediate Aria security alert. |
| **`1036`** | `ConfigOutOfBandEditDetected` | `ConfigManager` | Critical / Security | **Yes** (Default) | Live SHA-256 checksum mismatched the `.sha256` sidecar file (external editor modification / potential tampering). |

## Active Directory Plugin Events (`2000`–`2099`)

| Event ID | Plugin | Step / Action | Severity | Windows Event Log Mirrored | Description |
| --- | --- | --- | --- | --- | --- |
| **`2000`** | Core / `Mod.ADUsers` / `Mod.ADComputers` / `Mod.ADRecovery` | `PluginStepSucceeded` / `PreFlight` | Info | No | Read-only pre-flight check or generic plugin step succeeded cleanly. |
| **`2001`** | Core / `Mod.ADUsers` | `PluginStepFailed` / `CreateUser` | Info / Error | No | In `Mod.ADUsers`: AD user provisioned cleanly (`SmartcardLogonRequired = $true`, zero static passwords). In core logging: failed plugin step fallback. |
| **`2002`** | `Mod.ADUsers` | `PreFlight` (`SamIncremented`) | Warning | No | Base `{first}.{last}` collided in AD; pre-flight automatically reserved the next numeric suffix (`[SAM+]`). |
| **`2003`** | `Mod.ADUsers` | `DisableUser` | Info | No | Class Teardown disabled the student AD user account on the Pinned DC and stamped offboarding metadata into `Description`. |
| **`2010`** | `Mod.ADComputers` | `CreateComputer` | Info | No | Created fresh `XXXX-WKS-BBBB` workstation object inside the target Room Computer OU with audit metadata. |
| **`2015`** | Core / `Mod.ADComputers` | `SecretAccess` / `PurgeComputer` | Security | **Yes** (Default) | Recursive AD computer + `msFVE-RecoveryInformation` BitLocker child subtree purge (`BeforeState` logs child GUIDs only; never passwords) or secret access event. Monitored by Aria for spike &gt; 15 in 10m. |
| **`2050`** | Core / `Mod.ADUsers` / `Mod.ADComputers` / `Mod.ADRecovery` | `GetLaps` / `HighImpactActionFailure` | Info / Error / Security | **Yes** (Default) | Windows/legacy LAPS secret lookup (`GetLaps` — ticket required, password redacted in log) or high-impact AD plugin failure / blocked validation. |
| **`2051`** | `Mod.ADRecovery` | `ForceExpireLaps` | Security | No | Operator forced LAPS password expiration/rotation on target computer after support ticket use. |
| **`2055`** | Core / `Mod.ADRecovery` | `ConfigRollbackExecuted` / `GetBitLocker` | Security | **Yes** (Default) | Either a 1-click Config Rollback executed in `ConfigManager` OR a BitLocker recovery password lookup (`GetBitLocker` — 48-digit key redacted) completed. |

## Exchange SE 15.2 Events (`3000`–`3099`)

| Event ID | Plugin | Step / Action | Severity | Description |
| --- | --- | --- | --- | --- |
| **`3000`** | `Mod.Exchange` | `PreFlight` | Info / Warning | Verifies Kerberos WinRM reachability and checks whether mailbox already exists (`AlreadyExists` / `Ready`). |
| **`3001`** | `Mod.Exchange` | `EnableMailbox` | Info | Enables Exchange SE mailbox on `-DomainController $Context.PinnedDcFqdn` with auto-balanced DB selection and adds user to Course distribution group. |
| **`3005`** | `Mod.Exchange` | `DisableMailbox` | Info | Disables mailbox cleanly during Class Teardown (`RemotePSSession` disposed in `finally`). |
| **`3099`** | `Mod.Exchange` | Any Exchange Error | Error | Exchange validation, Kerberos session, TLS trust, or cmdlet failure translated into operator fix guidance. |

## Cisco CUCM 15.0 Events (`4000`–`4099`)

| Event ID | Plugin | Step / Action | Severity | Description |
| --- | --- | --- | --- | --- |
| **`4000`** | `Mod.CiscoCUCM` | `PreFlight` | Info | Validates AXL 15.0 HTTPS reachability (`8443`), DPAPI-NG decryption, DN pool headroom, and target `SEP<MAC>` existence. |
| **`4001`** | `Mod.CiscoCUCM` | `ProvisionJabber` | Info | Allocates free DN (`addLine`), creates `CSF<sAMAccountName>` phone (`addPhone`), and binds End User (`updateUser`) with `InitiatorUpn` audit description. |
| **`4005`** | `Mod.CiscoCUCM` | `LdapSync` | Info | Executes CUCM `doLdapSync` when `triggerLdapSyncOnProvision = true`. |
| **`4010`** | `Mod.CiscoCUCM` | `SwapInstructorRoom` | Info | Updates classroom Cisco 8811 (`DirectAxlSwap` `updatePhone` + `applyPhone` without reboot, or `ExtensionMobility`) for single move or A ↔ B swap. |
| **`4015`** | `Mod.CiscoCUCM` | `TeardownUserPhones` | Info | Removes graduated student `CSF<sAMAccountName>` devices and frees assigned directory numbers during Class Teardown. |
| **`4099`** | `Mod.CiscoCUCM` | Any CUCM / AXL Error | Error | AXL SOAP fault, HTTPS TLS validation failure, DPAPI decryption failure, or exhausted DN pool. |
