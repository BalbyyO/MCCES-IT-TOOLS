---
id: cucm-exchange-setup
title: Exchange SE & CUCM 15.0 Integration
sidebar_position: 4
---

# Exchange SE 15.2 & Cisco CUCM 15.0 Integration

MCCES-IT-TOOLS automates mailbox provisioning (`Mod.Exchange`) and Jabber/8811 phone provisioning (`Mod.CiscoCUCM`) directly from the Jump Box without embedding plaintext service passwords or bypassing TLS validation.

---

## Part A: Exchange Server Subscription Edition (15.2)

`Mod.Exchange` connects over **Kerberos implicit WinRM remoting** (`New-PSSession -ConfigurationName Microsoft.Exchange -Authentication Kerberos`) using the logged-in administrator's Smartcard Kerberos TGT.

### Configuration Requirements

1. Set `environment.exchangeEndpointFqdn` in `core-security.json` (e.g., `exch01.corp.example.local`) and confirm `"requireValidTlsCert": true`.
2. Ensure WinRM HTTPS or Kerberos PowerShell remoting is enabled on the Exchange Client Access role and the operator group (`CORP\SG-IT-Tier2Operators`) holds RBAC permissions for `Mail Recipients` (`Enable-Mailbox`, `Disable-Mailbox`, `Get-Mailbox`) and `Distribution Groups` (`Add-DistributionGroupMember`).
3. Verify connectivity from an operator RDP session on the Jump Box:
   ```powershell
   $s = New-PSSession -ConfigurationName Microsoft.Exchange `
       -ConnectionUri 'http://exch01.corp.example.local/PowerShell/' `
       -Authentication Kerberos
   Import-PSSession $s -CommandName Get-Mailbox -AllowClobber
   Remove-PSSession $s
   ```

:::info Replication-Safe Execution
When provisioning a class, `Mod.Exchange` passes `-DomainController $Context.PinnedDcFqdn` on every `Enable-Mailbox` and `Disable-Mailbox` call so newly created AD users from `Mod.ADUsers` are immediately visible without waiting for inter-DC replication.
:::

---

## Part B: Cisco CUCM 15.0 AXL SOAP & DPAPI-NG Secret Sealing

`Mod.CiscoCUCM` communicates with CUCM `15.0` AXL (`http://www.cisco.com/AXL/API/15.0`) on TCP port `8443` using **strict HTTPS certificate validation**.

### 1. Create CUCM Application User & Access Control Group

In **Cisco Unified CM Administration (v15.0)**:

1. Navigate to **User Management → User Settings → Access Control Group** and create `ACG-MCCES-IT-AXL`.
2. Assign the following roles to `ACG-MCCES-IT-AXL`:
   - `Standard AXL API Access`
   - `Standard CCM Admin Users` (or scoped Phone / Line / End User roles)
   - `Standard EM Authentication Proxy Rights` *(required only when using `ExtensionMobility` swap mode)*
3. Navigate to **User Management → Application User**, create `svc-mcces-it-axl` with a strong password, and add it to `ACG-MCCES-IT-AXL`.
4. Download the **Tomcat / CallManager certificate** from CUCM OS Administration and import it into `Cert:\LocalMachine\Root` on the Jump Box so `Invoke-WebRequest` / `HttpClient` validates TLS natively.

### 2. Seal the AXL Credential with AD-Backed DPAPI-NG

Run `build/Protect-CucmSecret.ps1` **interactively once as a Lead Admin on the Jump Box**. This binds decryption (`NCryptProtectSecret`) to the Active Directory security group SID of your IT Admins (`SID=S-1-5-21-...`), rather than a single Windows user profile:

```powershell
pwsh -NoProfile -File .\build\Protect-CucmSecret.ps1 `
    -ItAdminsGroup 'CORP\SG-IT-Tier2Operators' `
    -Username 'svc-mcces-it-axl' `
    -OutputPath 'C:\ProgramData\MCCES-IT-TOOLS\Secrets\cucm-axl.dpapi'
```

- When prompted, type the `svc-mcces-it-axl` password interactively (never pass plaintext passwords on command lines or scripts).
- The script verifies the resulting CMS/ASN.1 header, applies restrictive NTFS ACLs, and prints the exact protection descriptor string to store in `core-security.json`:
  - `cucmSecretFilePath`: `C:\ProgramData\MCCES-IT-TOOLS\Secrets\cucm-axl.dpapi`
  - `cucmProtectionDescriptor`: `SID=S-1-5-21-...`
- At runtime, `Mod.CiscoCUCM` decrypts the secret in memory during the operator's session, injects the operator's `InitiatorUpn` into every phone/line `description` for non-repudiation, and zeroes all credential references immediately after use.
