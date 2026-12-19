---
title: GPO Inspector (Read-Only)
sidebar_position: 5
description: Guide to inspecting linked/inherited GPO precedence, Security Filtering via tokenGroups, XML keyword search, simulated RSoP, and offline exports.
---

# GPO Inspector `(Read-Only)`

**Tab 5 — GPO Inspector** gives Tier 1 and Tier 2 administrators instant visibility into which Group Policy Objects apply to any User, Computer, or OU—**with zero risk of accidental policy edits**.

![GPO Inspector Read-Only View](/img/screenshots/11-gpo-inspector.png)

## 1. Strictly Read-Only Design (`Capabilities = @('ReadOnly')`)

- The `Mod.ADGPO` PowerShell plugin contains **zero** `Set-*`, `New-*`, or `Remove-*` Active Directory or Group Policy cmdlets.
- A blue **`READ-ONLY`** lock pill appears permanently in the tab header.
- Every inspection is audited under Event IDs **`5001–5004`** (errors: **`5099`**).

### Why v2.0.1 Avoids `Get-GPInheritance`

In PowerShell 7.6 LTS, calling the Windows PowerShell `Get-GPInheritance` cmdlet across implicit compatibility remoting serializes `InheritedGpoLinks` into unusable text strings. **`Mod.ADGPO` solves this natively**:

1. It walks the ancestor OU/Domain chain directly using `Get-ADObject -Properties gPLink,gPOptions` against your pinned DC.
2. It reverses `gPLink` order so **Precedence #1** matches the exact highest-priority order shown in GPMC.
3. It checks **Security Filtering** using a Base-scoped `tokenGroups` SID lookup (handling nested security groups automatically).
4. It fetches GPO XML reports **per-GUID on demand**, caches them in memory for your session, and parses them strictly through `ConvertFrom-SafeXmlString` (`DtdProcessing.Prohibit`, blocking XXE attacks).

---

## 2. Three Inspection Modes

### Mode A — Object Lookup (User / Computer / OU)

1. Choose `Auto`, `User`, `Computer`, or `OU`.
2. Enter a `sAMAccountName` (e.g., `alex.miller`), computer name (e.g., `PRGA-WKS-0042`), or full OU DN.
3. Click **Inspect GPO Precedence** (annotation **2**).
4. Review each row's computed **Status**:
   - `Applied` — Link is enabled and applies to the object.
   - `Enforced` — Overrides Block Inheritance on child OUs.
   - `Blocked Inheritance` — Stopped by `gPOptions = 1` on a closer child OU.
   - `Link Disabled` — Link exists but is disabled (`flags = 1`).
   - `WMI Filtered` — A WMI filter is attached (verify client OS/hardware condition).
   - `Security Filtered Out` — The object's `tokenGroups` SIDs do not hold `Apply Group Policy`.

### Mode B — Keyword Search (GPO XML)

Search across linked and unlinked GPO XML reports for a setting keyword such as `BitLocker`, `LAPS`, `USB`, `SmartCard`, or `Firewall`. Set **Max GPOs** (default `150`, max `500`) to keep scans responsive on large domains.

### Mode C — Simulated RSoP (Computer + User)

Enter both a **Computer** name and a **User** `sAMAccountName` to view the Computer Configuration and User Configuration GPO stacks side-by-side without logging into the remote endpoint.

---

## 3. Exporting Offline Reports (CSV Formula-Safe)

Click **Export HTML** or **Export CSV** in the top-right corner.

- **HTML Export** HTML-encodes every cell for safe offline sharing in tickets.
- **CSV Export** neutralizes spreadsheet formula-injection prefixes (`=`, `+`, `-`, `@`) by prepending a single quote (`'`), and blocks directory traversal (`..`) in output paths.
