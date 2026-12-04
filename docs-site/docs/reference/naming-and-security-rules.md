---
id: naming-and-security-rules
title: Naming, Redaction & Security Rules
sidebar_position: 3
---

# Naming Standards, Redaction & Security Controls

## Student Account Naming Rules (`IdentityFormatter`)

| Attribute | Deterministic Rule | Example Input → Output |
| --- | --- | --- |
| **UserPrincipalName (UPN)** | `{EDIPI}{117274\|117272}@mil` (`117274` for Active/Reserve; `117272` for Civilian) | EDIPI `1234567890` (Active) → `1234567890117274@mil` |
| **sAMAccountName** | Lowercase `{first}.{last}`, stripped non-alphanumeric (preserving `.`), capped at **20 characters**; increments numeric suffix (`2`, `3`, ...) on collision | `David` + `Anderson-Williams` → `david.anderson-willi` (or `carlos.mendez2` on collision) |
| **DisplayName** | Title Case `{LastName} {Rank} {FirstName}` | `jOHNSON`, `sgt`, `aLICE` → `Johnson Sgt Alice` |
| **Smartcard Enforcement** | `SmartcardLogonRequired = $true` unconditionally on all created student AD users | Zero interactive passwords ever generated |
| **Description Audit Stamp** | Includes Initiator UPN, UTC timestamp, `Course`, `ClassId`, and `Room` | Traces creator back to smartcard UPN |

## Workstation Naming Rules

| Pattern | Rule | Example |
| --- | --- | --- |
| **`XXXX-WKS-BBBB`** | Uppercase `SectionPrefix` + `-WKS-` + last 4 alphanumeric characters of hardware serial | Section `CRSA`, Serial `5CG3421A9B` → `CRSA-WKS-1A9B` |
| **Jabber Device Name** | `CSF` + sanitized student `sAMAccountName` | `carlos.mendez2` → `CSFcarlos.mendez2` |
| **Classroom 8811 MAC** | Must start with `SEP` followed by exactly 12 uppercase hex characters (`^SEP[0-9A-F]{12}$`) | `SEP001122334455` |

## Audit Log Redaction & Privacy Invariants

`AuditLogger` applies recursive deep redaction before any JSONL event hits disk:

1. Any property key (case-insensitive) in `redactedKeys` (`password`, `authorization`, `recoveryPassword`, `msFVE-RecoveryPassword`, `msLAPS-Password`, `ms-Mcs-AdmPwd`, `secret`, `token`) is replaced with `"[REDACTED]"`.
2. Any string value matching the 48-digit BitLocker recovery password pattern (`\b\d{6}(-\d{6}){7}\b`) is scrubbed cleanly to `"[REDACTED]"`, even if nested inside error messages or plugin metadata.
3. `PluginStepResult.TransientSecrets` is annotated with `[JsonIgnore]` in `Workbench.Contracts` so revealed LAPS/BitLocker credentials can **never** serialize into JSONL logs or Aria payloads.
4. Every logged timestamp evaluates `is_after_hours` against `audit.localTimeZoneId`, `workDays`, `workHoursStart`, and `workHoursEnd`.
