---
title: JSON Configuration Schemas (v2.0)
sidebar_position: 2
description: Reference for Schema v2 core-security.json and operational-mappings.json including GUID references, Granular RBAC Matrix, and automatic v1 to v2 migration.
---

# JSON Configuration Schemas (`SchemaVersion: "2.0"`)

MCCES-IT-TOOLS stores configuration in two NTFS-separated JSON files under `config/`:

1. **`core-security.json`** *(Lead Admins only)* — domain/DNS/DHCP/Exchange/CUCM endpoints, Authenticode thumbprints, Granular RBAC Matrix, audit/redaction rules, backup retention.
2. **`operational-mappings.json`** *(IT Admins)* — UPN format mode, naming rules, Courses & OUs (with `ObjectGuid` + `DistinguishedName` + `OffboardingTargetOuDn`), Rooms & 8811 hardware, CUCM DN pools.

## Automatic Non-Breaking `v1.0` → `v2.0` Migration

- `ConfigManager` accepts `"1.0"`, `"2.0"`, or integer `2` on `schemaVersion` via `LenientSchemaVersionConverter`.
- Existing `v1.0.1` files migrate **in memory** during read-only loads so non-Lead operators **never** trigger NTFS write errors or Event ID `1036` out-of-band edit alarms.
- When an authorized admin saves through **Settings & Mappings**, the previous `v1.0` file is backed up to `Config/Backups/` before the new `v2.0` JSON is written atomically.

## Key Schema v2 Additions

### `core-security.json`
- `environment.dnsServers[]` — FQDN-validated DNS servers (`dns01.corp.example.local`). Multi-label `.local` (`>= 3` labels) is supported; single-label `*.local`, `localhost`, and IP literals are blocked.
- `environment.dhcpServers[]` — FQDN-validated DHCP servers (`dhcp01.corp.example.local`).
- `environment.endpointManagerBitLockerSource` — optional pluggable future slot (`enabled`, `providerName`, `endpointUrl`).
- `rbac.matrix` — granular group mappings for `coreSecurity`, `operationalMappings`, `bulkProvisioning`, `createSubOu`, `computerLifecycle`, `lapsDecrypt`, `bitLockerRecovery`, `bitLockerPinReset`, `gpoInspector`, `dnsExplorer`, `dhcpRead`, `dhcpWrite`, and `roomSwap`.
- `audit.redactedKeys` — expanded to include `msLAPS-EncryptedPassword`, `msLAPS-EncryptedPasswordHistory`, `lapsPasswordHistory`, `pin`, `newPin`, `temporaryPin`, and `bitlockerPin`.

### `operational-mappings.json`
- `namingRules.upnFormatMode` — `"EnterpriseEmployeeId"` (`{EmployeeID}@{UpnDomain}`) or `"DodAffiliationCode"` (`{EDIPI}{117274|117272}@{UpnDomain}`).
- `courses[].targetUserOuGuid` — immutable AD GUID used for `PATH DRIFT` detection.
- `courses[].enableDynamicChildOus` — enables Tab 1 live nested cohort discovery (`default: true`).
- `courses[].offboardingTargetOuDn` / `offboardingTargetOuGuid` — optional account move target during Class Teardown (`DisableUser`).
- `courses[].defaultSecurityGroupRefs[]` — `{ objectGuid, distinguishedName, displayName, healthStatus }`.
- `rooms[].targetComputerOuGuid` — immutable AD GUID for workstation OU drift tracking.

See sanitized starter files in the repository:
- `config/core-security.template.json`
- `config/operational-mappings.template.json`
