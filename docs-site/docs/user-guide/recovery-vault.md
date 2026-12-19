---
title: Recovery Vault (LAPS, BitLocker Keys & PIN Reset)
sidebar_position: 4
description: Deep dive into Encrypted Windows LAPS decryption, Password History, RBAC Event 2053 diagnostics, why AD never stores BitLocker pre-boot PINs, Room Escrow Health Scan, and gated Online PIN Reset.
---

# Recovery Vault `(LAPS & BitLocker)`

**Tab 3 — Recovery Vault** provides ticket-gated, audited retrieval of **Windows LAPS**, **Legacy LAPS**, and **BitLocker 48-digit Recovery Passwords**—plus a **Read-Only Room Escrow Health Scan** and a **gated Online BitLocker PIN Reset** workflow.

![Recovery Vault Masked View](/img/screenshots/05-recovery-vault-masked.png)

---

## 1. Critical Architecture Fact: BitLocker PINs vs. Recovery Passwords

> **Active Directory NEVER stores BitLocker pre-boot TPM+PIN values.**

The pre-boot PIN is hashed inside the workstation's **TPM** chip. When a user forgets their PIN, you follow this exact two-step workflow:

```mermaid
flowchart LR
    A["User locked out at\nBitLocker PIN prompt"] --> B["IT Admin opens Recovery Vault\n+ enters Reason / Ticket #"]
    B --> C["Retrieve 48-digit Recovery Password\n(Event ID 2055 · TransientSecrets only)"]
    C --> D["User unlocks Windows\nwith 48-digit key"]
    D --> E["Tier 1 / Computer Admin runs\nOnline BitLocker PIN Reset (Event 2057)"]
    E --> F["Atomic Win32_EncryptableVolume.ChangePIN()\n+ AD Recovery Backup (PIN NEVER logged)"]
```

---

## 2. Windows LAPS Smart Fallback & Decryption (`Event IDs 2050–2053`)

`Mod.ADRecovery` queries credentials in strict security order against your pinned DC:

1. **Encrypted Windows LAPS** (`msLAPS-EncryptedPassword`) via `Get-LapsADPassword -Identity <dn> -DomainController <pinnedDc> -AsPlainText`.
2. **Cleartext Windows LAPS** (`msLAPS-Password` JSON) if encryption is not enabled.
3. **Legacy LAPS** (`ms-Mcs-AdmPwd`) for older unmigrated endpoints.

- **Event ID `2053` — Unauthorized Decryption:** If you lack membership in your configured LAPS Decryptor group (e.g., `CORP\SG-IT-LapsDecryptors`), the vault displays a clear red RBAC banner instead of a cryptic PowerShell stack trace.
- **LAPS Password History (`Event ID 2052`):** Click **LAPS History** to inspect rotated prior passwords (`-IncludeHistory`). Historical secrets live strictly inside `[JsonIgnore] TransientSecrets` and are masked by default.
- **Force Expire LAPS (`Event ID 2051`):** Updates the LAPS expiration attribute to force an immediate password rotation on next workstation check-in.

---

## 3. Multi-Key BitLocker Lookup & Room Escrow Health Scan

- **All Escrowed Keys Returned (`Event ID 2055`):** Search by **Computer Name**, **Room OU / Code**, or **8-character Recovery Key ID**. Every matching key is listed newest-first with `WhenCreated`, 8-char `RecoveryKeyId8`, and full `RecoveryGuid`.
- **Read-Only Room Escrow Health Scan (`Event ID 2056`):** Select **Room Escrow Health Scan (No Secrets)** and enter a Computer OU DN. This scan requires **no** `ReasonTicket` and exposes **zero** secrets—it flags every workstation as `SYNCED` or `MISSING ESCROW`.

---

## 4. Gated Online BitLocker PIN Reset (`Event ID 2057`)

For online Windows endpoints, authorized admins (`rbac.matrix.bitLockerPinReset`, default `SG-IT-LeadAdmins` / `SG-IT-ComputerAdmins`) can reset a user's TPM+PIN remotely:

1. Enter a mandatory **Reason / Ticket #** and target hostname.
2. Enter a temporary PIN (`6–20` characters) in the masked `PasswordBox`.
3. Click **Dry-Run** to unlock **Reset PIN**.
4. `Mod.ADRecovery` executes **100% remote** CIM methods on `Win32_EncryptableVolume`:
   - Uses atomic **`ChangePIN()`** when a TPM+PIN protector already exists (zero window without a PIN protector).
   - Falls back to **`ProtectKeyWithTPMAndPIN()`** only when no TPM+PIN protector is present.
   - Calls **`BackupRecoveryInformationToActiveDirectory()`** to confirm the 48-digit recovery password is escrowed in AD.
5. The in-memory PIN variable is wiped immediately after submission and is **never** written to logs, `AfterState`, `Details`, or console messages.

---

## 5. Masked Reveal & 30-Second Clipboard Auto-Clear

- Values remain masked (`••••••••••••`) until you click **Reveal**.
- Clicking **Copy (30s)** writes the secret to the Windows clipboard with `ExcludeClipboardContentFromMonitorProcessing` / `CanIncludeInClipboardHistory = 0` so Windows Clipboard History and Cloud Sync never capture it.
- A visible countdown clears the clipboard automatically at `0s` (and immediately on window close).
