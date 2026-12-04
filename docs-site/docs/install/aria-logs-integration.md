---
id: aria-logs-integration
title: VMware Aria Operations for Logs Setup
sidebar_position: 6
---

# VMware Aria Operations for Logs Integration

**MCCES-IT-TOOLS** streams structured single-line UTF-8 JSONL audit events (`C:\ProgramData\MCCES-IT-TOOLS\Logs\audit-*.jsonl`) and mirrored Windows Event Log records directly into **VMware Aria Operations for Logs** without holding exclusive file locks across concurrent RDP sessions.

## Step 1: Deploy the Jump Box Agent Group Configuration

Use the included template at `aria/liagent-agent-group.ini` inside your Aria Operations for Logs **Administration → Management → Agent Groups** console:

1. Create a new Agent Group targeting Jump Box hostnames (for example `JUMPBOX-*`).
2. Paste the contents of `aria/liagent-agent-group.ini`:

```ini
[filelog|MCCES-IT-TOOLS-audit-jsonl]
directory=C:\ProgramData\MCCES-IT-TOOLS\Logs
include=audit-*.jsonl
charset=UTF-8
event_marker=^\{
tags={"application":"mcces-it-tools","log_format":"jsonl","enclave":"jumpbox"}

[winlog|Application]
channel=Application
whitelist=(SourceName == 'MCCES-IT-TOOLS')
tags={"application":"mcces-it-tools","log_format":"windows-event"}
```

:::info Why `event_marker=^\{` Matters
Each JSONL line begins at column 0 with `{` and ends cleanly with `\n`. Setting `event_marker=^\{` guarantees Aria never merges or splits multi-admin events written concurrently across different RDP sessions.
:::

## Step 2: Import the Anomaly & Security Content Pack

1. Download or copy `aria/MCCES-IT-TOOLS-ContentPack.json` to your workstation.
2. In **VMware Aria Operations for Logs**, open **Content Packs → Import Content Pack** and upload `aria/MCCES-IT-TOOLS-ContentPack.json`.
3. Verify the 13 extracted JSON fields load under **Interactive Analytics** (`event_id`, `severity`, `category`, `operator_sam`, `initiator_upn`, `session_id`, `correlation_id`, `plugin_id`, `action_name`, `target`, `outcome`, `result`, `is_after_hours`).

## Step 3: Bind Alert Notifications

Under **Interactive Analytics → Manage Alerts**, configure SMTP, syslog forwarding, or webhook targets for all 5 bundled alerts:

- `MCCES-IT-TOOLS CRITICAL: Unsigned or Tampered PowerShell Plugin Blocked` (`event_id = 1010`)
- `MCCES-IT-TOOLS SECURITY: Core Security Config Modified or Out-of-Band Edit Detected` (`event_id = 1035` or `1036`)
- `MCCES-IT-TOOLS SECURITY: After-Hours Workbench Activity` (`is_after_hours = true`)
- `MCCES-IT-TOOLS ANOMALY: BitLocker Subtree Purge Spike (> 15 in 10m)` (`event_id = 2015`)
- `MCCES-IT-TOOLS ANOMALY: LAPS/BitLocker Secret Retrieval Spike (> 5 in 10m per initiator_upn)` (`event_id = 2015, 2050, or 2055`)

See [Aria Logs Alert Triage Runbooks](../maintenance/aria-alerts-runbook.md) for step-by-step SOC and Lead Admin response actions.
