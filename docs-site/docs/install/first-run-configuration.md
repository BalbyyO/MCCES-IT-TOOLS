---
id: first-run-configuration
title: First-Run Configuration (Settings GUI)
sidebar_position: 5
---

# First-Run Configuration (Tier 1 & Tier 2 Settings)

On first launch, a Lead Admin must populate **Tier 1 (`core-security.json`)** environment endpoints and RBAC groups, followed by **Tier 2 (`operational-mappings.json`)** Courses, Classrooms (`LAB101`, `LAB102`), CUCM DN pools, and Instructors.

## Verifying Tier 1 Lock & Connectivity (`Core Security`)

Open **Tab 5 — Settings & Mappings → Core Security**.

If a standard IT Admin (`ItAdminGroups`) opens this sub-tab, the banner and fields are locked read-only while `Test DC Connection` and `Test CUCM Connection` diagnostics remain available:

![Settings Core Security Sub-Tab Locked](/img/screenshots/10-settings-core-security-locked.png)

<ol className="callout-list">
  <li><span className="callout-num">1</span><strong>Core Security Sub-Tab:</strong> Houses Tier 1 infrastructure settings stored in <code>core-security.json</code>.</li>
  <li><span className="callout-num">2</span><strong>RBAC Read-Only Lock Banner:</strong> Displayed whenever the current user is not a member of <code>leadAdminGroupName</code> (or <code>leadAdminGroups</code>).</li>
  <li><span className="callout-num">3</span><strong>Environment & Security Fields:</strong> Define <code>DomainFqdn</code> (e.g., <code>corp.example.local</code>), pinned <code>DomainControllers</code> list, <code>AllowedCodeSigningThumbprints</code>, <code>RequireAuthenticodeForPlugins</code>, CUCM AXL FQDN, DPAPI secret path, Lead Admin group, and backup retention count (default <code>30</code>).</li>
  <li><span className="callout-num">4</span><strong>Live Connection Diagnostics:</strong> <strong>Test DC Connection</strong> verifies LDAPS/DC reachability; <strong>Test CUCM Connection</strong> validates AXL 15.0 HTTPS TLS trust and DPAPI decryption capability on port <code>8443</code>.</li>
  <li><span className="callout-num">5</span><strong>Save Core Security:</strong> Enabled only for Lead Admins. Atomically writes <code>core-security.json</code>, updates the <code>.sha256</code> sidecar, rotates backups, and emits <strong>Event ID <code>1035</code></strong>.</li>
</ol>

## Configuring Classrooms, OUs & Cisco 8811 Phones (`Rooms & 8811 Hardware`)

Switch to the **Rooms & 8811 Hardware** sub-tab to map each physical classroom to its Active Directory Computer OU, workstation naming prefix, and Cisco 8811 hardware MAC:

![Settings Rooms & 8811 Hardware](/img/screenshots/08-settings-rooms-cucm.png)

<ol className="callout-list">
  <li><span className="callout-num">1</span><strong>Rooms & 8811 Hardware Sub-Tab:</strong> Tier 2 operational mappings stored in <code>operational-mappings.json</code> (editable by both Lead Admins and standard IT Admins).</li>
  <li><span className="callout-num">2</span><strong>Room Mapping Grid:</strong> Columns configure <code>RoomCode</code> (<code>LAB101</code>), <code>SectionPrefix</code> (<code>CRSA</code> used to generate <code>CRSA-WKS-BBBB</code> workstation names), <code>TargetComputerOuDn</code>, <code>InstructorPhoneMac</code> (strictly formatted as <code>SEP</code> + 12 uppercase hex digits, e.g., <code>SEP001122334455</code>), and <code>VLAN</code>.</li>
  <li><span className="callout-num">3</span><strong>Add Room / Browse Computer OU...:</strong> Adds or removes classroom entries, or opens the built-in AD browser dialog to select the exact OU Distinguished Name without manual typing errors.</li>
  <li><span className="callout-num">4</span><strong>Save Operational Mappings:</strong> Runs pre-save validation (MAC regex check, overlapping DN pool detection, valid expiration days) before performing an optimistic SHA-256 atomic save and emitting <strong>Event ID <code>1030</code></strong>.</li>
</ol>

## Configuring CUCM Pools & 1-Click Rollback History

Switch to **CUCM & DN Pools** and toggle the **History & Rollback** drawer on the right to manage directory number pools and revision snapshots:

![Settings CUCM & DN Pools with History Drawer](/img/screenshots/09-settings-history-rollback.png)

<ol className="callout-list">
  <li><span className="callout-num">1</span><strong>CUCM & DN Pools Sub-Tab:</strong> Selects <code>RoomSwapMode</code> (<code>DirectAxlSwap</code> or <code>ExtensionMobility</code>) and manages Jabber CSF / Instructor DN ranges.</li>
  <li><span className="callout-num">2</span><strong>DN Pools Grid:</strong> Defines <code>PoolName</code>, <code>StartDn</code>, <code>EndDn</code>, and <code>RoutePartition</code>. Pre-save validation blocks saving if two pools within the same partition overlap.</li>
  <li><span className="callout-num">3</span><strong>Config Backups (1-Click Rollback) Drawer:</strong> Lists up to 30 rotating timestamped JSON snapshots stored in <code>Config\Backups</code>.</li>
  <li><span className="callout-num">4</span><strong>1-Click Rollback Selected:</strong> Restores the chosen snapshot atomically via <code>ConfigManager.RollbackAsync</code> and logs <strong>Event ID <code>2055</code></strong>. (Standard IT Admins may roll back Tier 2 mappings; only Lead Admins may roll back Tier 1 Core Security.)</li>
</ol>
