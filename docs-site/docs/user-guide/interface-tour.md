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
    Displays your Smartcard UPN, your Windows RDP Session ID (<code>S4</code> — stamped onto your session-isolated log filename <code>audit-YYYY-MM-DD-S4-jsmith.jsonl</code>), and the pinned Domain Controller FQDN (<code>dc01.corp.example.mil</code>) passed via <code>-Server</code> to eliminate AD replication lag.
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
    <strong>Five Operational Tabs:</strong>
    <ul>
      <li><strong>1. Bulk Class Users:</strong> Student onboarding &amp; Class Teardown across AD, Exchange SE, and Cisco Jabber CSF.</li>
      <li><strong>2. Computer Lifecycle:</strong> Spreadsheet import, Quick Serial barcode paste (<code>XXXX-WKS-BBBB</code>), and full Room Rebuild with BitLocker subtree cleanup.</li>
      <li><strong>3. Recovery Vault:</strong> Ticket-gated Windows LAPS &amp; BitLocker key lookup with 30-second clipboard auto-clear.</li>
      <li><strong>4. Instructor 8811 Room Swap:</strong> Single-room assignment or A ↔ B dual-room phone swap via CUCM 15.0 AXL SOAP.</li>
      <li><strong>5. Settings &amp; Mappings:</strong> Course/Room/DN-Pool configuration, 1-click config rollback, and Lead Admin Core Security controls.</li>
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
