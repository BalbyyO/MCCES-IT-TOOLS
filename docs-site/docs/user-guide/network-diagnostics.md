---
title: Network Diagnostics (DNS, DHCP & 360° Lookup)
sidebar_position: 6
description: Operator guide for the Read-Only DNS Explorer, DHCP Scope Dashboard & Options 003/006/015/066/067/150, gated reservation writes, and 360° Host Lookup.
---

# Network Diagnostics `(DNS & DHCP)`

**Tab 6 — Network Diagnostics** brings DNS hygiene, DHCP scope troubleshooting, and cross-system host lookup into one fast console powered by native CDXML/CIM WSMan sessions (`-OperationTimeoutSec 15`, auto-cleaned in `finally` blocks).

---

## 1. Sub-Tab 1 — DNS Explorer `(Read-Only)`

![DNS Explorer Read-Only](/img/screenshots/12-dns-explorer.png)

- **Strictly Read-Only (`Mod.DNS`, Event IDs `6001–6005`):** Zero DNS write or delete cmdlets are enabled in `v2.0.1`.
- **Multi-Zone Search (`6001`):** Pick a DNS server from `core-security.json` (`DnsServers`), optionally specify a zone (e.g., `corp.example.local`), record type (`A`, `AAAA`, `PTR`, `CNAME`, `SRV`, `TXT`, `MX`, `NS`, or `ALL`), and wildcard filter.
- **One-Click Hygiene Scans:**
  - **Detect A ↔ PTR Mismatch (`6002`):** Finds forward `A` records whose IP address has a missing or mismatched reverse `PTR` record.
  - **Scan Duplicate IPs (`6003`):** Flags multiple `A` records claiming the same IPv4 address (common after rapid lab re-imaging).
  - **Find Stale Records (`6004`):** Lists dynamic records older than your configured threshold (default `30` days).
  - **Cross-Check AD Orphans (`6005`):** Compares DNS `A` records against Active Directory computer accounts to surface deleted or disabled hosts.

---

## 2. Sub-Tab 2 — DHCP Scopes & Leases

![DHCP Scopes and Leases Dashboard](/img/screenshots/13-dhcp-dashboard.png)

### Plain-English Guide to Key DHCP Scope Options

| Option | Name | Why It Matters in Troubleshooting |
| --- | --- | --- |
| **`003`** | Router / Default Gateway | Without it, endpoints get an IP but cannot reach other subnets or DCs. |
| **`006`** | DNS Servers | Points clients to your internal DNS (`dns01.corp.example.local`). |
| **`015`** | Domain Name | Default DNS search suffix (e.g., `corp.example.local`). |
| **`066` / `067`** | PXE Boot Server / Boot File | Used for network OS imaging (e.g., `pxe01.corp.example.local` / `wdsmgfw.efi`). |
| **`150`** | Cisco VoIP TFTP Server | Tells Cisco 8811 desk phones where to download firmware and CUCM config XML. |

- **Scope Utilization Bars (`7002`):** Monitor `InUse` vs `Free` addresses at a glance. Scopes at **80%+** should be reviewed for exhaustion; **90%+** requires immediate lease cleanup or expansion.
- **Lease Search (`7001`):** Search by Hostname, IP address, MAC address (colons/hyphens optional), or Cisco VoIP **`SEP<MAC>`**.
- **`BAD_ADDRESS` Conflict Scan (`7003`):** Immediately isolates IP conflicts across scopes.

### RBAC & Dry-Run-Gated Write Actions (`Event IDs 7010–7014`)

Only members of your configured **`SG-IT-DhcpAdmins`** group (in `core-security.json → rbac.matrix.dhcpWrite`) see write buttons unlocked. Every write requires passing **Dry-Run** first:

| Action | Event ID | Purpose |
| --- | --- | --- |
| `ConvertLeaseToReservation` | `7010` | Locks an active lease into a permanent static reservation. |
| `CreateReservation` | `7011` | Pre-stages a reservation by Scope ID, IP, MAC, and name. |
| `RemoveReservation` | `7012` | Deletes a retired reservation. |
| `ClearLease` | `7013` | Removes a stale or `BAD_ADDRESS` lease. |
| `InvokeFailoverReplication` | `7014` | Syncs scope changes across DHCP failover partners via `CimSession`. |

---

## 3. Sub-Tab 3 — 360° Host Lookup

![360 Host Lookup Cross-Tab Console](/img/screenshots/14-host-lookup-360.png)

Type a single Hostname, IP, or MAC and click **Run Parallel Lookup**. The console queries **AD metadata**, **DNS records**, **DHCP leases**, and **metadata-only LAPS/BitLocker escrow status** simultaneously—displaying **zero plaintext secrets**.

Click **Open in Recovery Vault →** (annotation **2**) to jump straight to Tab 3 with the hostname pre-filled. You must still enter a mandatory **Reason / Ticket #** before viewing or copying any recovery secret.
