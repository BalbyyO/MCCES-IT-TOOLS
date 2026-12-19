---
id: bulk-class-users
title: Bulk Class Users & Class Teardown
sidebar_position: 2
---

# Bulk Class Users & Class Teardown

Use **Tab 1 — Bulk Class Users** to onboard an entire incoming class of students across Active Directory (`Mod.ADUsers`), Exchange SE (`Mod.Exchange`), and Cisco Jabber CSF (`Mod.CiscoCUCM`), or to cleanly offboard a graduating class via **Class Teardown**.

![Bulk Class Provisioning Dry-Run Preview](/img/screenshots/02-bulk-users-dryrun.png)

## Control & Column Reference

<ol className="callout-list">
  <li>
    <span className="callout-num">1</span>
    <strong>Course, Room # &amp; Class #:</strong>
    Course drives the target Student AD OU and default security/distribution groups; Room # and Class # (e.g., <code>26-04A</code>) stamp the AD <code>Description</code> alongside your UPN and UTC timestamp.
  </li>
  <li>
    <span className="callout-num">2</span>
    <strong>Target Services Checkboxes:</strong>
    Select any combination of <strong>AD User (Smartcard Required)</strong>, <strong>Exchange SE Mailbox</strong>, and <strong>Cisco Jabber CSF</strong>. Every AD account created always sets <code>SmartcardLogonRequired = $true</code> cleanly with zero static passwords.
  </li>
  <li>
    <span className="callout-num">3</span>
    <strong>Drag &amp; Drop Upload Zone OR Paste from Excel Grid:</strong>
    Drop any <code>.xlsx</code> or <code>.csv</code> file (parsed offline via ClosedXML—no Excel installation needed), click <strong>Browse File...</strong>, or paste tab-separated rows directly from an open spreadsheet (<code>EDIPI, FirstName, LastName, Rank, Component</code>) and click <strong>Parse Pasted Grid</strong>.
  </li>
  <li>
    <span className="callout-num">4</span>
    <strong>Color-Coded Pre-Flight DataGrid:</strong>
    Displays exact resolved identities before any change is written:
    <ul>
      <li><code>Resolved UPN</code>: Auto-computed using <code>{`{EDIPI}117274@mil`}</code> (Active/Reserve) or <code>{`{EDIPI}117272@mil`}</code> (Civilian).</li>
      <li><code>sAMAccountName</code> &amp; <code>[SAM+]</code> Badge: Enforces lowercase <code>{`{first}.{last}`}</code> truncated safely to 20 characters; automatically increments numeric suffix on AD collision (emits <strong>Event ID <code>2002</code></strong>).</li>
      <li><code>DisplayName</code>: Enforces Title Case <code>{`{LastName} {Rank} {FirstName}`}</code>.</li>
      <li><code>Target OU</code> &amp; <code>Validation Errors</code>: Confirms target OU reachability and checks for CN collisions.</li>
    </ul>
  </li>
  <li>
    <span className="callout-num">5</span>
    <strong>Mandatory Pre-Flight &amp; Execute Bar:</strong>
    <strong>Execute Provisioning</strong> remains disabled until <strong>Pre-Flight Dry-Run</strong> completes with <code>Blocking Errors: 0</code>.
  </li>
  <li>
    <span className="callout-num">6</span>
    <strong>Blocking Errors &amp; Collision Counters:</strong>
    Summarizes total blocking rows (which must be resolved in the source spreadsheet/paste grid) and safe auto-incremented <code>sAMAccountName</code> warnings.
  </li>
</ol>

## Class Teardown Orchestration

To offboard a graduating class, load the class roster into Tab 1, click **Teardown Dry-Run**, inspect the preview, and click **Execute Class Teardown**. Each step logs cleanly and continues safely if a single service was never provisioned:

```mermaid
flowchart LR
    Roster["Loaded Class Roster"] --> DryRun["1. Teardown Dry-Run\n(Read-Only Preview)"]
    DryRun --> Gate{"Blocking Errors\n== 0?"}
    Gate -->|Yes| S1["2. Mod.CiscoCUCM\nRemove CSF Phones & Free DNs (4015)"]
    S1 --> S2["3. Mod.Exchange\nDisable-Mailbox on Pinned DC (3005)"]
    S2 --> S3["4. Mod.ADUsers\nDisable-ADAccount & Stamp Audit Desc (2003)"]
```


## v2.0.1 Additions — Dynamic Child OUs, Security Group Chips & Offboarding Move

- **Dynamic Nested Child-OU Discovery:** Pick a parent Course/Program OU, then click **Refresh OUs** to populate nested cohort sub-OUs (e.g., `Cohort-01`, `Overflow-Cohorts / Cohort-01.5`) straight from Active Directory without editing JSON.
- **RBAC-Gated `+ Create Sub-OU`:** Operators in `rbac.matrix.createSubOu` (default `SG-IT-LeadAdmins` / `SG-IT-AccountAdmins`) can create a new child OU directly from Tab 1.
- **Security Group Chips:** Displays the selected course's assigned `defaultSecurityGroups` as clear tag pills before Pre-Flight Dry-Run.
- **Optional Offboarding Move (`OffboardingTargetOuDn`):** When configured in Settings Box 4, Class Teardown (`DisableUser`) automatically moves disabled accounts to the quarantine/offboarding OU via `Move-ADObject`.
