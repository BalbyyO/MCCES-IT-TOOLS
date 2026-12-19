---
title: Event ID Catalog (1001–7099)
sidebar_position: 1
description: Complete reference of every MCCES-IT-TOOLS v2.0.1 JSONL and Windows Event Log Event ID.
---

# Event ID Catalog (`1001–7099`)

Every action performed in **MCCES-IT-TOOLS v2.0.1** emits strict single-line UTF-8 JSONL to per-RDP-session logs (`audit-YYYY-MM-DD-S{sessionId}-{safeSam}.jsonl`) for **VMware Aria Operations for Logs** ingestion. Security-critical Event IDs are also mirrored to the Windows Application Event Log (source: `MCCES-IT-TOOLS`).

## Core Security & Configuration (`1001–1041`)

| Event ID | Mirrored | Severity | Meaning |
| --- | --- | --- | --- |
| `1001` | Yes | Info | Workbench session start / configuration reload. |
| `1010` | Yes | Critical | Authenticode signature verification blocked an unsigned/tampered PowerShell plugin. |
| `1030` | No | Info | `operational-mappings.json` saved atomically. |
| `1035` | Yes | Security | `core-security.json` saved by a Lead Admin. |
| `1036` | Yes | Critical | Out-of-band edit / SHA-256 sidecar mismatch detected. |
| `1040` | No | Warning | AD object GUID path drift detected during Sync AD Health. |
| `1041` | No | Info | Drifted AD path accepted or RBAC-gated child sub-OU created. |

## Active Directory Provisioning & Recovery (`2000–2057`)

| Event ID | Mirrored | Severity | Meaning |
| --- | --- | --- | --- |
| `2000` | No | Info | Pre-flight dry-run succeeded. |
| `2001` | No | Info | AD user created (`SmartcardLogonRequired = $true`). |
| `2002` | No | Warning | `sAMAccountName` collision resolved via numeric suffix. |
| `2003` | No | Info | AD user disabled during Class Teardown (optionally moved to `OffboardingTargetOuDn`). |
| `2010` | No | Info | AD computer object created (`XXXX-WKS-BBBB`). |
| `2015` | Yes | Security | Recursive AD computer + `msFVE-RecoveryInformation` subtree purge (GUIDs only; zero keys logged). |
| `2050` | Yes | Security | LAPS credential lookup (`GetLaps`) or high-impact failure. |
| `2051` | No | Security | LAPS password force-expired (`ForceExpireLaps`). |
| `2052` | No | Security | Windows LAPS password history retrieved (`-IncludeHistory`, secrets in `TransientSecrets` only). |
| `2053` | Yes | Security | Encrypted Windows LAPS decryption denied (verify LAPS Decryptor RBAC group). |
| `2055` | Yes | Security | BitLocker 48-digit recovery password retrieved (GUID logged; password in `TransientSecrets` only). |
| `2056` | No | Info | Read-only Room Escrow Health Scan or 360° Host Metadata lookup (zero secrets). |
| `2057` | Yes | Security | Online atomic BitLocker PIN reset executed (`Win32_EncryptableVolume.ChangePIN`; PIN never logged). |

## Exchange SE & Cisco CUCM (`3001–4099`)

| Event ID | Meaning |
| --- | --- |
| `3001` / `3005` / `3099` | Exchange SE mailbox enabled / disabled / error. |
| `4001` / `4005` / `4010` / `4099` | Cisco CUCM Jabber CSF provisioned / LDAP sync / 8811 Room Swap / redacted SOAP fault. |

## GPO Inspector — Strictly Read-Only (`5001–5099`)

| Event ID | Meaning |
| --- | --- |
| `5001` | Object GPO precedence lookup (`InspectObject`). |
| `5002` | GPO XML keyword search (`KeywordSearch`, per-GUID cached). |
| `5003` | Simulated RSoP (Computer + User side-by-side). |
| `5004` | Offline HTML/CSV GPO report export (CSV formula-sanitized). |
| `5099` | GPO Inspector validation or execution error. |

## DNS Explorer — Strictly Read-Only (`6001–6099`)

| Event ID | Meaning |
| --- | --- |
| `6001` | Multi-zone DNS record search (`SearchRecords`). |
| `6002` | Forward ↔ Reverse (`A` ↔ `PTR`) mismatch detection. |
| `6003` | Duplicate IPv4 `A` record scan. |
| `6004` | Stale / aging dynamic DNS record scan. |
| `6005` | AD ↔ DNS orphan computer cross-check. |
| `6099` | DNS Explorer validation or CIM/WSMan error. |

## DHCP Diagnostics & Gated Writes (`7001–7099`)

| Event ID | Mirrored | Severity | Meaning |
| --- | --- | --- | --- |
| `7001` | No | Info | Lease search (`Hostname`, `IP`, `MAC`, `SEP<MAC>`). |
| `7002` | No | Info | Scope utilization dashboard & Options `003`/`006`/`015`/`066`/`067`/`150`. |
| `7003` | No | Warning | `BAD_ADDRESS` conflict scan. |
| `7010` | Yes | Security | Active lease converted to static reservation (`SG-IT-DhcpAdmins`). |
| `7011` | Yes | Security | Static DHCP reservation created. |
| `7012` | Yes | Security | Static DHCP reservation removed. |
| `7013` | Yes | Security | Stale or `BAD_ADDRESS` lease cleared. |
| `7014` | Yes | Security | DHCP failover scope replication triggered (`CimSession`). |
| `7099` | No | Error | DHCP validation or CIM/WSMan error. |
