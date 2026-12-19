---
id: interface-tour
title: Interface Tour & Live Action Console
sidebar_position: 1
---

# Workbench Interface Tour

Every workspace tab in **MCCES-IT-TOOLS** shares the top Identity Header Bar, the real-time Configuration Reload Banner, and the bottom **Live Action Console** for instant troubleshooting and Aria Logs correlation.

![MCCES-IT-TOOLS Main Shell Overview](/img/screenshots/01-main-shell-overview.png)

## Screen Element Breakdown

<ol className="callout-list">
  <li>
    <span className="callout-num">1</span>
    <strong>Session Identity Pills (Admin UPN · RDP Session · Pinned DC):</strong>
    Displays your Smartcard UPN, your Windows RDP Session ID (<code>S4</code> — stamped onto your session-isolated log filename <code>audit-YYYY-MM-DD-S4-jsmith.jsonl</code>), and the pinned Domain Controller FQDN (<code>dc01.corp.example.local</code>) passed via <code>-Server</code> to eliminate AD replication lag.
  </li>
  <li>
    <span className="callout-num">2</span>
    <strong>Dark / Light Theme Toggle:</strong>
    Switches cleanly between Dark Mode (default) and Light Mode with zero external network assets.
  </li>
  <li>
    <span className="callout-num">3</span>
    <strong>Live Config Reload Banner:</strong>
    Triggered automatically via <code>FileSystemWatcher</code> whenever a peer admin saves changes to <code>operational-mappings.json</code> or <code>core-security.json</code>. Click <strong>Reload Config</strong> to refresh Course/Room/Instructor dropdowns safely without restarting Workbench, or <strong>Dismiss</strong> to finish reading the current view. (If an external/Notepad edit occurs, this banner turns red/warning and flags <strong>Event ID <code>1036</code></strong>.)
  </li>
  <li>
    <span className="callout-num">4</span>
    <strong>Seven Operational Tabs (v2.0.1):</strong>
    <ul>
      <li><strong>1. Bulk Class Users:</strong> Student onboarding, dynamic nested child-OU discovery, <code>+ Create Sub-OU</code>, and Class Teardown.</li>
      <li><strong>2. Computer Lifecycle:</strong> Spreadsheet import, Quick Serial barcode paste (<code>XXXX-WKS-BBBB</code>), optional DNS/DHCP/escrow check, and BitLocker subtree cleanup.</li>
      <li><strong>3. Recovery Vault:</strong> Encrypted Windows LAPS + history, Room Escrow Health Scan, multi-key BitLocker recovery, and gated Online PIN Reset.</li>
      <li><strong>4. Room Swap (8811):</strong> Single-room or A ↔ B swap via CUCM 15.0 AXL SOAP + inline DHCP Option <code>150</code> quick-check.</li>
      <li><strong>5. GPO Inspector (Read-Only):</strong> Native <code>gPLink</code> precedence chain, <code>tokenGroups</code> Security Filtering, XML keyword search, and Simulated RSoP.</li>
      <li><strong>6. Network Diagnostics (DNS &amp; DHCP):</strong> Read-Only DNS Explorer, DHCP Scope Dashboard &amp; gated reservations, and 360° Host Lookup.</li>
      <li><strong>7. Settings &amp; Mappings:</strong> Four Clear-Box cards, Sync AD Health GUID drift detection, Granular RBAC Matrix, and 1-click config rollback.</li>
    </ul>
  </li>
  <li>
    <span className="callout-num">5</span>
    <strong>Collapsible Live Action Console:</strong>
    Expand or collapse real-time step results at the bottom of any tab. Newest steps appear at the top with UTC timestamps.
  </li>
  <li>
    <span className="callout-num">6</span>
    <strong>Active CorrelationId + Copy CorrelationId:</strong>
    Unique GUID generated per Dry-Run or Execute run and included in every JSONL audit record. Paste this GUID into VMware Aria Operations for Logs (<code>correlation_id = "..."</code>) to view every AD, Exchange, and CUCM action from that job in one timeline.
  </li>
  <li>
    <span className="callout-num">7</span>
    <strong>Step Outcome Grid (OK / WARN / FAIL + Fix Guidance):</strong>
    Shows individual step status, Event ID, target account/computer, human-readable message, and actionable fix guidance when a pre-flight validation or permission check fails.
  </li>
</ol>
