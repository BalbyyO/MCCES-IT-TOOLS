---
title: Troubleshooting Playbook
sidebar_position: 5
description: Quick "If you see X, do Y" playbook for MCCES-IT-TOOLS v2.0.1 operators and Lead Admins.
---

# Troubleshooting Playbook ("If You See X, Do Y")

| Symptom / Event ID | Likely Cause | Fix |
| --- | --- | --- |
| **Event `1010` — Plugin Signature Blocked** | Plugin `.psm1`/`.psd1` is unsigned, modified, or a symlink/junction. | Re-sign with `build/Sign-Release.ps1` using a cert in `AllowedCodeSigningThumbprints`. Verify no reparse points exist in `plugins/`. |
| **Event `1036` — Out-of-Band Edit Detected** | Someone edited JSON directly in Notepad instead of Tab 7 Settings. | Click **Reload Config** on the banner or inspect `Config/Backups/` and use **History & 1-Click Rollback**. |
| **Event `1040` — `PATH DRIFT` Badge** | An OU or security group was renamed/moved in Active Directory. | Open **Settings → Courses & OUs**, inspect the **Drifted live path** inside Box 1, click **Accept Updated Path**, and save. |
| **Event `2053` — Encrypted Windows LAPS Decrypt Denied** | Operator is missing AD LAPS read/decrypt delegation. | Add the operator to your configured `SG-IT-LapsDecryptors` group and verify `Set-LapsADReadPasswordPermission` on the OU. |
| **User Forgot BitLocker Pre-Boot PIN** | AD does not store TPM+PIN values (they live inside the TPM). | Retrieve the **48-digit Recovery Password** (`Event 2055`), unlock Windows, then run **Online BitLocker PIN Reset** (`Event 2057`). |
| **DNS/DHCP CIM Timeout (15s)** | WinRM/WSMan port `5985` or firewall rule blocked, or invalid FQDN. | Confirm FQDN (e.g., `dns01.corp.example.local`, not an IP literal) and test with `New-CimSession -ComputerName <fqdn> -OperationTimeoutSec 15`. |
| **Cisco 8811 Stuck "Registering"** | Missing/wrong DHCP **Option `150`** TFTP IP or stale lease. | Open **Room Swap → Check DHCP Lease & Option 150** or **Network Diagnostics → DHCP Scopes** to verify Option `150` matches CUCM TFTP. |
| **PXE Imaging Fails on Lab Workstation** | Missing/wrong DHCP **Options `066` / `067`** or scope exhausted. | Inspect **DHCP Scopes & Leases** for `Option 066/067`, check utilization %, and run **BAD_ADDRESS Scan**. |
