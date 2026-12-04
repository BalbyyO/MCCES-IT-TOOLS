---
id: intro
title: Architecture & Overview
sidebar_position: 1
---

# MCCES-IT-TOOLS

**MCCES-IT-TOOLS** is a `.NET 10.0` (LTS) WPF + **PowerShell 7.6** (LTS) automation console engineered specifically for **DISA STIG-hardened, air-gapped Windows Server 2022 Jump Boxes** where multiple Smartcard-enforced administrators operate concurrently over Remote Desktop Services (RDP).

Zero Microsoft Office dependencies are required on the Jump Box (all `.xlsx` imports run locally via ClosedXML), zero secrets are persisted in plain text or written to audit logs, and every privileged action enforces a mandatory **Pre-Flight Dry-Run** before any directory or voice infrastructure change can execute.

## System Architecture

```mermaid
flowchart LR
    subgraph JumpBox["Windows Server 2022 Jump Box (Multi-Admin RDP)"]
        UI["Workbench.App (.NET 10 WPF MVVM)"]
        Core["Workbench.Core\nConfigManager + AuditLogger + IdentityFormatter"]
        Host["Workbench.PluginHost\nAuthenticode Gate (Event 1010)"]
        Cfg["C:\\ProgramData\\MCCES-IT-TOOLS\\Config\\\ncore-security.json + operational-mappings.json"]
        Sec["C:\\ProgramData\\MCCES-IT-TOOLS\\Secrets\\\ncucm-axl.dpapi (DPAPI-NG SID-Sealed)"]
        Logs["JSONL Audit Logs\naudit-YYYY-MM-DD-S{id}-{sam}.jsonl"]
        Evt["Windows Event Log\nApplication / MCCES-IT-TOOLS"]
        Aria["VMware Aria Agent\n(Port 9000 / TLS 9543)"]
    end

    subgraph Downstream["Internal Infrastructure Targets"]
        AD["Active Directory (Pinned DC)\nMod.ADUsers · Mod.ADComputers · Mod.ADRecovery"]
        Exch["Exchange SE 15.2 (Kerberos WinRM)\nMod.Exchange"]
        CUCM["Cisco CUCM 15.0 (AXL SOAP :8443)\nMod.CiscoCUCM"]
        AriaSrv["VMware Aria Operations for Logs"]
    end

    UI --> Core
    UI --> Host
    Core <--> Cfg
    Core --> Logs
    Core --> Evt
    Logs --> Aria --> AriaSrv
    Host -->|Signed .psd1/.psm1| AD
    Host -->|Kerberos PSSession| Exch
    Host -->|AXL HTTPS + TLS Check| CUCM
    Host -.->|In-memory decrypt only| Sec
```

## Two-Tier Role Matrix

MCCES-IT-TOOLS separates immutable security infrastructure (**Tier 1**) from day-to-day classroom and roster mappings (**Tier 2**):

| Capability / Operation | Standard IT Admin (`ItAdminGroups`) | Lead Admin (`LeadAdminGroups`) |
| --- | --- | --- |
| Bulk User Provisioning & Class Teardown | Allowed | Allowed |
| Computer Lifecycle & BitLocker Purge | Allowed | Allowed |
| Recovery Vault (LAPS & BitLocker Lookup) | Allowed (Ticket Required) | Allowed (Ticket Required) |
| Instructor Cisco 8811 Room Swap | Allowed | Allowed |
| Edit Tier 2 Operational Mappings (`operational-mappings.json`) | Allowed (via Workbench UI) | Allowed |
| Trigger 1-Click Rollback on Operational Mappings | Allowed | Allowed |
| Edit Tier 1 Core Security (`core-security.json`) | **Read-Only Locked** | Allowed |
| Trigger 1-Click Rollback on Core Security | **Blocked** | Allowed |
| Seal CUCM AXL Credentials (`Protect-CucmSecret.ps1`) | **Blocked** | Allowed |
| Manage Authenticode Signing Thumbprints | **Blocked** | Allowed |

## Concurrency & Audit Guarantees

- **Per-Session Append-Only JSONL Logs:** Each RDP session writes strictly single-line UTF-8 JSONL to `audit-YYYY-MM-DD-S{sessionId}-{safeSam}.jsonl` with `FileShare.Read` and NTFS `DENY Delete`. Concurrent admins never lock each other out.
- **Recursive Secret Redaction:** `AuditLogger` strips all keys matching `password`, `authorization`, `recoveryPassword`, `msFVE-RecoveryPassword`, `msLAPS-Password`, `ms-Mcs-AdmPwd`, `secret`, `token`, any 48-digit BitLocker key pattern (`\b\d{6}(-\d{6}){7}\b`), and never serializes `PluginStepResult.TransientSecrets`.
- **Optimistic Config Concurrency:** Both configuration tiers maintain a `.sha256` sidecar hash and rotate up to 30 snapshots in `Config/Backups/`. Concurrent edits trigger `ConfigConcurrencyException` before overwriting another admin's work, and out-of-band external edits raise **Event ID `1036`**.
