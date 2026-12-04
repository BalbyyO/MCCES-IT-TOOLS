---
id: aria-alerts-runbook
title: Aria Logs Alert Triage Runbooks
sidebar_position: 3
---

# VMware Aria Logs Alert Triage Runbooks

This runbook defines immediate investigation and containment steps for all 5 automated alerts included in `aria/MCCES-IT-TOOLS-ContentPack.json`.

## Incident Triage Flow

```mermaid
flowchart LR
    Alert["Aria Alert Fires"] --> Grab["Copy correlation_id,\noperator_sam, session_id"]
    Grab --> Pivot["Pivot in Aria Interactive Analytics:\ncorrelation_id = '<GUID>'"]
    Pivot --> Classify{"Alert Type?"}
    Classify -->|"1010 Signed Block"| P1["Quarantine / Inspect plugins\\\nVerify SHA256 & Thumbprint"]
    Classify -->|"1035 / 1036 Config"| P2["Compare Config\\Backups\\\nRollback if unauthorized (2055)"]
    Classify -->|"2015 / 2050 / 2055 Spike"| P3["Validate Ticket # (reason_ticket)\n& Account Session Activity"]
```

---

## Alert 1: `MCCES-IT-TOOLS CRITICAL: Unsigned or Tampered PowerShell Plugin Blocked`

- **Trigger:** `event_id = 1010` (`PluginSignatureBlocked`)
- **Severity:** Critical
- **What Happened:** A `.psd1` or `.psm1` module under `plugins\` failed Authenticode validation, signer thumbprint verification, or required RFC 3161 timestamp validation. Execution was halted before loading the script.
- **Triage Steps:**
  1. Note `target` (module path) and `operator_sam` from the alert payload.
  2. On the Jump Box, inspect file signature status and last writer:
     ```powershell
     Get-ChildItem 'C:\Program Files\MCCES-IT-TOOLS\plugins' -Include *.psd1,*.psm1 -Recurse |
         Get-AuthenticodeSignature | Format-Table Path, Status, @{N='Thumbprint';E={$_.SignerCertificate.Thumbprint}}
     ```
  3. If tampered or modified outside change control, restore verified signed plugins from release media and audit NTFS permissions on `C:\Program Files\MCCES-IT-TOOLS`.
  4. If due to an enterprise certificate renewal, update `allowedCodeSigningThumbprints` in **Tab 5 → Core Security**.

---

## Alert 2: `MCCES-IT-TOOLS SECURITY: Core Security Config Modified or Out-of-Band Edit Detected`

- **Trigger:** `event_id = 1035` (`CoreSecurityConfigSaved`) or `event_id = 1036` (`ConfigOutOfBandEditDetected`)
- **Severity:** Critical
- **What Happened:**
  - `1035`: A Lead Admin saved Tier 1 `core-security.json`.
  - `1036`: A config file's live SHA-256 checksum mismatched its saved `.sha256` sidecar—indicating Notepad or external script tampering outside `ConfigManager`.
- **Triage Steps:**
  1. For `1035`, confirm an approved Lead Admin (`operator_sam`) performed the change under an authorized maintenance ticket.
  2. For `1036`, inspect `details.expected_sha256` vs `details.actual_sha256` and diff the live JSON against the newest snapshot in `C:\ProgramData\MCCES-IT-TOOLS\Config\Backups\`.
  3. If unauthorized, roll back cleanly via **Settings & Mappings → History & Rollback → 1-Click Rollback Selected**.

---

## Alert 3: `MCCES-IT-TOOLS SECURITY: After-Hours Workbench Activity`

- **Trigger:** `is_after_hours = true`
- **Severity:** Warning
- **Triage Steps:**
  1. Filter Aria by `correlation_id` to inspect the full job sequence.
  2. Verify `details.reason_ticket` and `operator_sam` match an on-call shift or approved change window.
  3. Review `audit.workHoursStart`, `audit.workHoursEnd`, and `audit.workDays` in `core-security.json` if duty hours changed.

---

## Alert 4: `MCCES-IT-TOOLS ANOMALY: BitLocker Subtree Purge Spike (> 15 in 10m)`

- **Trigger:** Count of `event_id = 2015` &gt; 15 within 10 minutes
- **Severity:** High
- **What Happened:** High-volume recursive AD computer & BitLocker `msFVE-RecoveryInformation` purges (`Mod.ADComputers`) or recovery secret accesses occurred rapidly.
- **Triage Steps:**
  1. Group matching events by `operator_sam`, `target`, and `action_name`.
  2. If legitimately rebuilding a full 24-seat classroom (`LAB101`), confirm the targets match a single `RoomCode` and ticketed lab refresh.
  3. If unscheduled or spanning multiple rooms, suspend the operator's Jump Box session and check AD Recycle Bin if accidental deletion occurred.

---

## Alert 5: `MCCES-IT-TOOLS ANOMALY: LAPS/BitLocker Secret Retrieval Spike (> 5 in 10m per initiator_upn)`

- **Trigger:** Count of `event_id IN (2015, 2050, 2055)` &gt; 5 within 10 minutes per `initiator_upn`
- **Severity:** High
- **Triage Steps:**
  1. Pivot in Aria on `initiator_upn` and inspect `details.reason_ticket` across every lookup.
  2. Confirm whether multiple ticket IDs justify the burst (e.g., post-patch BitLocker PIN recovery event) or whether bulk credential harvesting is occurring.
  3. Force-rotate LAPS passwords on affected machines using **Recovery Vault → Force Expire LAPS** (`Event ID 2051`) if unauthorized viewing is suspected.
