---
id: recovery-vault
title: Recovery Vault (LAPS & BitLocker)
sidebar_position: 4
---

# Recovery Vault (Windows LAPS & BitLocker)

Use **Tab 3 — Recovery Vault (`Mod.ADRecovery`)** to look up local administrator passwords (Windows LAPS `msLAPS-Password` or legacy LAPS `ms-Mcs-AdmPwd`) and BitLocker 48-digit recovery keys (`msFVE-RecoveryPassword`) across active directory.

All queries require a **Reason / Ticket #** and all retrieved secrets remain masked on screen until explicitly revealed, never written to JSONL logs, and automatically wiped from the Windows Clipboard after **30 seconds**.

## Step 1: Searching & Mandatory Ticket Gate (Masked State)

![Recovery Vault Masked Secret Search](/img/screenshots/05-recovery-vault-masked.png)

<ol className="callout-list">
  <li>
    <span className="callout-num">1</span>
    <strong>Search Mode Selector:</strong>
    <ul>
      <li><strong>Computer Name:</strong> Queries both Windows/legacy LAPS and newest-first BitLocker recovery keys on the computer account.</li>
      <li><strong>Room OU / Code:</strong> Enumerates BitLocker recovery records across an entire lab OU.</li>
      <li><strong>8-Char BitLocker Key ID:</strong> Locates the exact computer and 48-digit key from the first 8 hex characters displayed on the student's blue BitLocker recovery screen (e.g., <code>4F8A9C12</code>).</li>
    </ul>
  </li>
  <li>
    <span className="callout-num">2</span>
    <strong>Mandatory Reason / Ticket # Gate:</strong>
    <strong>Search Vault</strong>, <strong>Force Expire LAPS</strong>, <strong>Reveal</strong>, and <strong>Copy (30s Auto-Clear)</strong> remain blocked until a valid ticket or justification (e.g., <code>INC-2026-0418</code>) is entered. This string is permanently audited into Aria Logs.
  </li>
  <li>
    <span className="callout-num">3</span>
    <strong>Search Vault &amp; Force Expire LAPS:</strong>
    <strong>Search Vault</strong> executes <code>GetLaps</code> (`Event 2050`) / <code>GetBitLocker</code> (`Event 2055`). After assisting a student, click <strong>Force Expire LAPS</strong> (`Event 2051`) to rotate the LAPS password immediately on next policy refresh.
  </li>
  <li>
    <span className="callout-num">4</span>
    <strong>Matching Recovery Records Grid:</strong>
    Select the target row (LAPS credential or newest-first BitLocker recovery GUID) to load its encrypted value into protected memory.
  </li>
  <li>
    <span className="callout-num">5</span>
    <strong>Masked Secret &amp; Reveal Button:</strong>
    Displays <code>••••••••••••</code> by default to protect against shoulder surfing during shared screens or room walks.
  </li>
</ol>

## Step 2: Revealing & Copying with 30-Second Clipboard Auto-Clear

![Recovery Vault Revealed Secret and 30s Countdown](/img/screenshots/06-recovery-vault-revealed.png)

<ol className="callout-list">
  <li>
    <span className="callout-num">1</span>
    <strong>Revealed In-Memory Secret Display:</strong>
    Clicking <strong>Reveal</strong> displays the secret cleanly on screen (button toggles to <strong>Hide</strong>). The plaintext secret is held strictly inside <code>TransientSecrets</code> in memory and is marked <code>[JsonIgnore]</code> so it never reaches disk or logs.
  </li>
  <li>
    <span className="callout-num">2</span>
    <strong>Clipboard-History Exclusion &amp; Live 30s Countdown:</strong>
    Clicking <strong>Copy (30s Auto-Clear)</strong> places the password onto the RDP clipboard with the Windows <code>CanIncludeInClipboardHistory = false</code> metadata flag so Windows Cloud Clipboard/History never caches it, then immediately starts the 30-second wipe timer.
  </li>
  <li>
    <span className="callout-num">3</span>
    <strong>Immediate Wipe Control (Clear Now):</strong>
    Once pasted into the target prompt, click <strong>Clear Now</strong> (or wait for the 30s countdown to reach 0) to purge the clipboard immediately. Closing Workbench also clears the clipboard automatically.
  </li>
  <li>
    <span className="callout-num">4</span>
    <strong>Live Action Console Audit Confirmation:</strong>
    Confirms **Event ID `2050`** (LAPS) and **Event ID `2055`** (BitLocker) logged safely with redacted secrets and your active `CorrelationId`.
  </li>
</ol>
