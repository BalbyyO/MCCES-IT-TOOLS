---
id: configuration-schema
title: JSON Configuration Schemas
sidebar_position: 2
---

# JSON Configuration Schemas

MCCES-IT-TOOLS stores configuration in two strictly separated UTF-8 JSON files under `C:\ProgramData\MCCES-IT-TOOLS\Config\`, each paired with a `.sha256` integrity sidecar.

---

## Tier 1: `core-security.json` (`CoreSecurityConfig`)

Editable **only** by members of `rbac.leadAdminGroups` (`core-security.json` NTFS `Modify` restricted to Lead Admins).

```json
{
  "schemaVersion": "1.0",
  "environment": {
    "domainFqdn": "corp.example.mil",
    "domainNetBios": "CORP",
    "siteCode": "LAB-SITE-01",
    "domainControllers": [
      "dc01.corp.example.mil",
      "dc02.corp.example.mil"
    ],
    "allowedCodeSigningThumbprints": [
      "A1B2C3D4E5F60123456789ABCDEF0123456789AB"
    ],
    "requireAuthenticodeForPlugins": true,
    "requireTimestampOnSignature": false,
    "cucmEndpointFqdn": "cucm01.corp.example.mil",
    "cucmSecretFilePath": "C:\\ProgramData\\MCCES-IT-TOOLS\\Secrets\\cucm-axl.dpapi",
    "cucmProtectionDescriptor": "SID=S-1-5-21-0000000000-0000000000-0000000000-512",
    "exchangeEndpointFqdn": "exch01.corp.example.mil",
    "requireValidTlsCert": true
  },
  "rbac": {
    "leadAdminGroupName": "CORP\\SG-MCCES-IT-LeadAdmins",
    "leadAdminGroups": [ "CORP\\SG-MCCES-IT-LeadAdmins" ],
    "itAdminGroups": [ "CORP\\SG-MCCES-IT-Operators" ]
  },
  "audit": {
    "logDirectory": "C:\\ProgramData\\MCCES-IT-TOOLS\\Logs",
    "eventLogSource": "MCCES-IT-TOOLS",
    "eventLogName": "Application",
    "localTimeZoneId": "Pacific Standard Time",
    "workHoursStart": "06:30:00",
    "workHoursEnd": "18:00:00",
    "workDays": [ "Monday", "Tuesday", "Wednesday", "Thursday", "Friday" ],
    "redactedKeys": [
      "password",
      "authorization",
      "recoveryPassword",
      "msFVE-RecoveryPassword",
      "msLAPS-Password",
      "ms-Mcs-AdmPwd",
      "secret",
      "token"
    ],
    "windowsEventLogMirrorEventIds": [ 1001, 1010, 1035, 1036, 2015, 2050, 2055 ]
  },
  "configRetention": {
    "maxBackupRevisions": 30,
    "backupSubdirectory": "Backups"
  }
}
```

:::caution Critical Security Flags
Never disable `requireAuthenticodeForPlugins` or `requireValidTlsCert` in production. Setting either flag to `false` creates a STIG finding and opens plugins/AXL traffic to tampering.
:::

---

## Tier 2: `operational-mappings.json` (`OperationalMappingsConfig`)

Editable by both Lead Admins and standard IT Admins through Tab 5 (`Settings & Mappings`).

```json
{
  "schemaVersion": "1.0",
  "namingRules": {
    "upnDomain": "mil",
    "activeReserveCode": "117274",
    "civilianCode": "117272",
    "samMaxLength": 20,
    "computerPattern": "{SECTION}-WKS-{SERIAL4}"
  },
  "cucm": {
    "roomSwapMode": "DirectAxlSwap",
    "triggerLdapSyncOnProvision": true,
    "dnPools": [
      {
        "poolName": "Student-Jabber-Pool",
        "startDn": 41000,
        "endDn": 41499,
        "routePartition": "PT_Internal"
      }
    ],
    "instructors": [
      {
        "instructorId": "INST01",
        "displayName": "Sgt Jordan Rivera",
        "upn": "jordan.rivera@mil",
        "extension": "42012",
        "assignedRoomCode": "LAB101"
      }
    ]
  },
  "vaultRules": {
    "clipboardClearSeconds": 30,
    "requireReasonTicket": true
  },
  "courses": [
    {
      "courseCode": "CRSA",
      "displayName": "CRSA - Network Operations",
      "targetUserOuDn": "OU=CRSA,OU=Students,DC=corp,DC=example,DC=mil",
      "defaultSecurityGroups": [ "GG-Students-CRSA", "GG-VDI-Access" ],
      "exchangeDistributionGroup": "DL-CRSA-Students@corp.example.mil",
      "defaultAccountExpirationDays": 90
    }
  ],
  "rooms": [
    {
      "roomCode": "LAB101",
      "building": "Bldg 1400",
      "sectionPrefix": "CRSA",
      "targetComputerOuDn": "OU=LAB101,OU=Workstations,DC=corp,DC=example,DC=mil",
      "vlanName": "VLAN_101_STUDENTS",
      "seatCapacity": 24,
      "instructorPhoneMac": "SEP001122334455",
      "currentInstructorName": "Sgt R. Taylor"
    }
  ]
}
```
