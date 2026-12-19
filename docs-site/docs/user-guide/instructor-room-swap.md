---
id: instructor-room-swap
title: Instructor 8811 Room Swap (CUCM)
sidebar_position: 5
---

# Instructor Cisco 8811 Room Swap

Use **Tab 4 — Instructor 8811 Room Swap (`Mod.CiscoCUCM`)** to move an instructor's extension, caller ID display, and ownership onto a classroom podium Cisco 8811 phone (`SEP<MAC>`) without manually digging through CUCM web pages or rebooting phones mid-day.

![Instructor 8811 Room Swap Dry-Run Preview](/img/screenshots/07-room-swap-preview.png)

## Screen Breakdown

<ol className="callout-list">
  <li>
    <span className="callout-num">1</span>
    <strong>Swap Operation Mode Toggle:</strong>
    <ul>
      <li><strong>Assign Instructor to Room 8811:</strong> Binds a selected instructor profile from <code>operational-mappings.json</code> onto a target room's Cisco 8811 phone.</li>
      <li><strong>Swap Two Rooms (A ↔ B):</strong> Atomically exchanges the assigned instructor identities/lines between two classrooms when instructors trade labs between class blocks.</li>
    </ul>
  </li>
  <li>
    <span className="callout-num">2</span>
    <strong>Configured CUCM Swap Mode Indicator:</strong>
    Displays the active CUCM strategy configured in **Tab 5 → CUCM &amp; DN Pools**:
    <ul>
      <li><code>DirectAxlSwap</code>: Calls CUCM 15.0 AXL <code>updatePhone</code> (Line 1 DN, <code>ownerUserName</code>, <code>display</code>, and audit <code>description</code> containing your <code>InitiatorUpn</code>) followed by <code>applyPhone</code> without requiring a hard reboot.</li>
      <li><code>ExtensionMobility</code>: Uses CUCM EM login/logout AXL operations for devices configured with Extension Mobility profiles.</li>
    </ul>
  </li>
  <li>
    <span className="callout-num">3</span>
    <strong>Instructor, Room # &amp; Auto-Resolved <code>SEP&lt;MAC&gt;</code>:</strong>
    Selecting a Destination Room (<code>LAB102</code>) automatically resolves its registered 8811 hardware device name (<code>SEP001122334466</code>) from `operational-mappings.json` so operators never type MAC addresses manually.
  </li>
  <li>
    <span className="callout-num">4</span>
    <strong>Dry-Run Preview Card:</strong>
    Click <strong>Dry-Run Preview</strong> to query CUCM AXL read-only, confirm the target phone exists and TLS validates on port <code>8443</code>, and display the exact AXL change plan (`READY (DirectAxlSwap)...`).
  </li>
  <li>
    <span className="callout-num">5</span>
    <strong>Execute 8811 Swap:</strong>
    Unlocked only after a passing Dry-Run Preview. Executes the CUCM AXL transaction (`Event ID 4010`), stamps the room's updated instructor metadata in logs, and cleans up AXL session memory immediately.
  </li>
</ol>


## v2.0.1 Addition — Inline DHCP Lease & Option 150 Quick-Check

Click **Check DHCP Lease & Option 150** in the bottom action bar before swapping a room to verify the destination Cisco 8811 phone's active DHCP lease (`SEP<MAC>`) and confirm **Option `150`** TFTP server configuration (`Mod.DHCP` Events `7001`/`7002`).
