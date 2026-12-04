---
id: secret-and-config-lifecycle
title: Config & Secret Lifecycle Management
sidebar_position: 2
---

# Configuration & Secret Lifecycle Management

Multiple IT Admins frequently keep **Settings & Mappings** open simultaneously on the Jump Box. To prevent silent race conditions or undocumented tampering, `ConfigManager` enforces SHA-256 optimistic concurrency, `.sha256` sidecars, atomic temp-file swaps, and 30-revision backup rotation.

## Optimistic Concurrency, Out-of-Band Detection & Rollback Flow

```mermaid
flowchart TD
    Load["Load JSON + Verify .sha256 Sidecar"] --> HashCheck{"Sidecar matches\nactual SHA-256?"}
    HashCheck -->|No| OOB["Emit Event ID 1036\nShow Warning Banner"]
    HashCheck -->|Yes| Session["Store loaded ContentHash in Session"]

    Session --> SaveReq["Admin Clicks Save"]
    SaveReq --> LockCheck{"Current file SHA-256 ==\nSession loaded hash?"}
    LockCheck -->|No| Conflict["Throw ConfigConcurrencyException\nPrompt Reload From Disk"]
    LockCheck -->|Yes| Atomic["Write .tmp -> Deserialize Verify\nBackup prev to Config\\Backups\\ -> Atomic Replace"]
    Atomic --> Trim["Rotate Backups (Keep Latest 30)"]
    Trim --> Notify["FileSystemWatcher fires Reload Banner\nin other active RDP sessions"]
    Atomic -->|ConfigRollbackExecuted| RollbackEvent["Emit Event ID 2055"]
```

## Rotating the CUCM AXL Service Credential

Rotate `svc-mcces-it-axl` per your organizational password rotation cadence:

1. Generate and apply the new high-entropy password on `svc-mcces-it-axl` in **CUCM 15.0 Administration**.
2. On the Jump Box as a **Lead Admin**, re-seal the blob over the existing file path:
   ```powershell
   pwsh -NoProfile -File .\build\Protect-CucmSecret.ps1 `
       -ItAdminsGroup 'CORP\SG-MCCES-IT-Operators' `
       -Username 'svc-mcces-it-axl' `
       -OutputPath 'C:\ProgramData\MCCES-IT-TOOLS\Secrets\cucm-axl.dpapi'
   ```
3. Open **Tab 5 → Core Security** and click **Test CUCM Connection** to verify live AXL 15.0 authentication succeeds immediately in-memory.

## Safely Restoring Config After an Accidental Edit

Never restore config files manually by copying JSON in Notepad (which leaves `.sha256` sidecars mismatched and triggers **Event ID `1036`**). Always use the built-in **History & Rollback** drawer inside **Settings & Mappings**:

1. Click **History & Rollback** in the footer of Tab 5.
2. Select the target timestamped snapshot in `Config Backups (1-Click Rollback)`.
3. Click **1-Click Rollback Selected** (`Event ID 2055`). Active peer RDP sessions will immediately receive the **Config Reload Banner** to synchronize.

## Log Archival Policy

Audit files under `C:\ProgramData\MCCES-IT-TOOLS\Logs\` are named `audit-YYYY-MM-DD-S{sessionId}-{safeSam}.jsonl` and protected with NTFS `DENY Delete` for operator accounts. Retention pruning must be performed only by automated privileged enclave archival jobs (`NT AUTHORITY\SYSTEM`) after confirming VMware Aria Operations for Logs ingestion.
