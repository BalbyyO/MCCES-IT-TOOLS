---
id: computer-lifecycle
title: Computer Lifecycle & BitLocker Purge
sidebar_position: 3
---

# Computer Lifecycle & BitLocker Subtree Purge

Use **Tab 2 — Computer Lifecycle** (`Mod.ADComputers`) to create standardized workstation AD accounts named **`XXXX-WKS-BBBB`** (`{SectionPrefix}-WKS-{Last4AlphanumericSerial}`) in the selected Room OU, or cleanly rebuild an entire classroom while recursively purging stale BitLocker recovery children.

## Mode A: Quick Serial Paste / Barcode Scanner

Use **Quick Serial Paste / Barcode** when imaging or staging laptops/desktops in bulk with a handheld barcode scanner or clipboard serial list:

![Computer Lifecycle Quick Serial Paste Mode](/img/screenshots/03-computer-lifecycle-serial.png)

<ol className="callout-list">
  <li>
    <span className="callout-num">1</span>
    <strong>Three Lifecycle Input Modes:</strong>
    Switch cleanly between <strong>Spreadsheet Upload</strong> (<code>.xlsx</code>/<code>.csv</code> with Section &amp; Serial columns), <strong>Quick Serial Paste / Barcode</strong>, and <strong>Rebuild Existing Room</strong>.
  </li>
  <li>
    <span className="callout-num">2</span>
    <strong>Room #, Section Prefix &amp; Class #:</strong>
    Selecting a Room (e.g., <code>LAB101</code>) automatically populates its configured <code>SectionPrefix</code> (<code>CRSA</code>) and target Computer OU (<code>OU=LAB101,OU=Workstations,...</code>).
  </li>
  <li>
    <span className="callout-num">3</span>
    <strong>Paste Full Serial Numbers Box:</strong>
    Scan or paste full hardware serial numbers one per line (e.g., <code>5CG3421A9B</code>). Clicking Enter on a USB barcode scanner advances immediately to the next line.
  </li>
  <li>
    <span className="callout-num">4</span>
    <strong>Live <code>XXXX-WKS-BBBB</code> Validation Preview:</strong>
    Instantly formats each serial into its standardized computer name (<code>CRSA-WKS-1A9B</code>) and flags malformed inputs (such as <code>BAD</code> having fewer than 4 alphanumeric characters) before running Pre-Flight.
  </li>
  <li>
    <span className="callout-num">5</span>
    <strong>Pre-Flight Results Grid:</strong>
    Shows <code>READY</code> for clean new computers, <code>WARN</code> when an existing AD computer and BitLocker subtree are detected, and <code>FAIL</code> for invalid serials. Notice row <code>BAD</code> keeps <strong>Execute Computer Lifecycle</strong> locked until fixed.
  </li>
  <li>
    <span className="callout-num">6</span>
    <strong>Locked Execute Button:</strong>
    Remains greyed out while <code>Blocking Errors &gt; 0</code>. Remove or correct bad lines and re-run <strong>Pre-Flight Dry-Run</strong>.
  </li>
</ol>

## Mode B: Rebuild Existing Room & Recursive BitLocker Purge

Use **Rebuild Existing Room** when re-imaging an entire lab so existing AD computer objects and all nested `msFVE-RecoveryInformation` BitLocker child objects are recreated cleanly without AD rejoin errors or orphaned BitLocker history:

![Computer Lifecycle Rebuild Existing Room Mode](/img/screenshots/04-computer-lifecycle-rebuild.png)

<ol className="callout-list">
  <li>
    <span className="callout-num">1</span>
    <strong>Rebuild Existing Room Radio Toggle:</strong>
    Queries every workstation object inside the selected Room OU automatically—no spreadsheet or serial list required.
  </li>
  <li>
    <span className="callout-num">2</span>
    <strong>Recursive Purge Notice:</strong>
    Confirms that Pre-Flight only counts child BitLocker objects (read-only) and will never prompt interactively during Execution.
  </li>
  <li>
    <span className="callout-num">3</span>
    <strong>Pre-Flight Grid with <code>BitLocker Children</code> Column:</strong>
    Lists every computer currently in the room (<code>CRSA-WKS-1A9B</code>, etc.) along with exact counts of nested <code>msFVE-RecoveryInformation</code> child objects queued for deletion.
  </li>
  <li>
    <span className="callout-num">4</span>
    <strong>Total BitLocker Child Objects to Purge Counter:</strong>
    Aggregate warning counter (<code>BitLocker Child Objects to Purge: 5</code>) giving operators explicit sign-off visibility before execution. When executed, `Mod.ADComputers` logs child GUIDs (never recovery passwords) in `BeforeState`, recursively removes subtrees with `Event ID 2015`, and recreates fresh accounts (`Event ID 2010`).
  </li>
  <li>
    <span className="callout-num">5</span>
    <strong>Execute Computer Lifecycle:</strong>
    Active once <code>Blocking Errors: 0</code>. Also triggers Aria alert monitoring if purges exceed 15 computers in 10 minutes.
  </li>
</ol>


## v2.0.1 Addition — Optional DNS/DHCP & Escrow Pre-Flight Check

Enable **Cross-check DNS/DHCP & Escrow on Pre-Flight** in the top header bar to run a metadata-only room escrow health scan (`Event ID 2056`) alongside computer Pre-Flight validation and surface any stale DNS/DHCP notes in the Live Action Console before purging objects.
