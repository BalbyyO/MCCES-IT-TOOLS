---
id: managing-mappings
title: Managing Operational Mappings
sidebar_position: 6
---

# Managing Operational Mappings (Tier 2 Settings)

Standard IT Admins maintain classroom OUs, course security groups, CUCM DN pools, and instructor profiles inside **Tab 5 — Settings & Mappings** without needing domain-level JSON file access or Lead Admin escalation.

:::note Lead Admin Boundary
Standard IT Admins can freely edit the first four sub-tabs (**Courses & OUs**, **Rooms & 8811 Hardware**, **CUCM & DN Pools**, **Naming & Vault Rules**) and trigger 1-click rollbacks on `operational-mappings.json`. The fifth sub-tab (**Core Security**) is read-only locked unless you belong to `LeadAdminGroupName`.
:::

## Sub-Tab Guide

| Sub-Tab | What You Manage | Pre-Save Validation Enforced |
| --- | --- | --- |
| **Courses & OUs** | `CourseCode`, `DisplayName`, `TargetUserOuDn`, default security groups CSV, Exchange distribution list, default expiration days | Non-empty `CourseCode` and `TargetUserOuDn` |
| **Rooms & 8811 Hardware** | `RoomCode` (`LAB101`), `SectionPrefix` (`CRSA`), `TargetComputerOuDn`, 8811 phone `InstructorPhoneMac` (`SEP001122334455`), VLAN, seat capacity | Validates `SEP` + 12 uppercase hex chars on non-empty MACs |
| **CUCM & DN Pools** | `RoomSwapMode` (`DirectAxlSwap` / `ExtensionMobility`), Jabber LDAP sync toggle, `StartDn`..`EndDn` ranges & `RoutePartition` | Blocks overlapping DN ranges within the same `RoutePartition` |
| **Naming & Vault Rules** | UPN domain suffix, `Active`/`Civilian` EDIPI codes (`117274`/`117272`), max `sAMAccountName` length (`20`), clipboard auto-clear timer (`30s`), live preview | Immediate preview card updates as you edit |

## Multi-Admin Editing Safely

- Whenever you save `operational-mappings.json`, **MCCES-IT-TOOLS** compares the SHA-256 hash of the file you originally loaded against the current file on disk.
- If another RDP admin saved new room mappings first, Workbench blocks the overwrite with a **Concurrency Conflict** banner (**Reload From Disk** button) so neither admin's changes are silently lost.
- Other active RDP sessions immediately display the top **Reload Config** banner so every operator sees your new Course, Room, or Instructor entries right away.
- Mistyped an OU or MAC mapping? Open **History & Rollback** and use **1-Click Rollback Selected** (`Event ID 2055`) to restore any of the last 30 automatic snapshots.


## v2.0.1 Upgrade — Clear-Box Cards & AD GUID Drift Sync

**Tab 7 — Settings & Mappings** uses **4 visually distinct Clear-Box cards** storing both immutable `ObjectGuid` and cached `DistinguishedName` values:

![Clear-Box Settings and AD Health Sync](/img/screenshots/15-settings-clear-box.png)

- Click **Sync AD Health** (`Event ID 1040`) to detect renamed or moved OUs (`PATH DRIFT` pill) or deleted targets (`MISSING`).
- Click **Accept Updated Path** (`Event ID 1041`) to update drifted paths in one click, then click **Save Operational Mappings**.
- For full step-by-step adoption guidance, RSAT install scripts, and Granular RBAC delegation, see [Adapting MCCES-IT-TOOLS to Your Organization](../install/adapting-to-your-org.md).
