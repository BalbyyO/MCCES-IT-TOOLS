#Requires -Version 7.0
<#
.SYNOPSIS
    Seals the CUCM 15.0 AXL Application User credential using AD-backed DPAPI-NG (SID=<IT-Admins-SID>).

.DESCRIPTION
    One-time interactive script for Lead Admins on the Windows Server 2022 Jump Box.
    Prompts securely for the svc-mcces-it-axl credential, encrypts it via Windows DPAPI-NG
    bound to the IT Admins AD security group SID, writes the blob to
    C:\ProgramData\MCCES-IT-TOOLS\Secrets\cucm-axl.dpapi, verifies the ASN.1 CMS header,
    and applies restrictive NTFS permissions.

.PARAMETER ItAdminsSid
    Security Identifier (S-1-5-21-...) of the IT Admins AD security group allowed to decrypt the secret.

.PARAMETER ItAdminsGroup
    Optional DOMAIN\GroupName used to resolve ItAdminsSid automatically if ItAdminsSid is not supplied.

.PARAMETER Username
    CUCM Application User name (default: svc-mcces-it-axl).

.PARAMETER OutputPath
    Destination path for the sealed DPAPI-NG file (default: C:\ProgramData\MCCES-IT-TOOLS\Secrets\cucm-axl.dpapi).
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [Parameter()]
    [string]$ItAdminsSid,

    [Parameter()]
    [string]$ItAdminsGroup,

    [Parameter()]
    [ValidateNotNullOrEmpty()]
    [string]$Username = 'svc-mcces-it-axl',

    [Parameter()]
    [ValidateNotNullOrEmpty()]
    [string]$OutputPath = 'C:\ProgramData\MCCES-IT-TOOLS\Secrets\cucm-axl.dpapi'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($ItAdminsSid)) {
    if ([string]::IsNullOrWhiteSpace($ItAdminsGroup)) {
        throw 'Specify either -ItAdminsSid (S-1-5-21-...) or -ItAdminsGroup (DOMAIN\GroupName).'
    }

    $ntAccount = [System.Security.Principal.NTAccount]::new($ItAdminsGroup.Trim())
    $ItAdminsSid = $ntAccount.Translate([System.Security.Principal.SecurityIdentifier]).Value
}

$ItAdminsSid = $ItAdminsSid.Trim()
if ($ItAdminsSid -notmatch '^S-1-5(-[0-9]+)+$') {
    throw "Invalid Windows SID format: '$ItAdminsSid'."
}

$descriptorString = "SID=$ItAdminsSid"
Write-Information "Target DPAPI-NG descriptor: $descriptorString" -InformationAction Continue
Write-Information "Output file: $OutputPath" -InformationAction Continue

$secureInput = Read-Host -Prompt "Enter credential secret for '$Username'" -AsSecureString
if ($null -eq $secureInput -or $secureInput.Length -eq 0) {
    throw 'Empty credential secret is not allowed.'
}

$nativeSource = @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

public static class DpapiNgSealerNative
{
    private const uint NcryptSilentFlag = 0x00000040;

    [DllImport("ncrypt.dll", CharSet = CharSet.Unicode)]
    private static extern int NCryptCreateProtectionDescriptor(string pwszDescriptorString, uint dwFlags, out IntPtr phDescriptor);

    [DllImport("ncrypt.dll")]
    private static extern int NCryptCloseProtectionDescriptor(IntPtr hDescriptor);

    [DllImport("ncrypt.dll")]
    private static extern int NCryptProtectSecret(
        IntPtr hDescriptor,
        uint dwFlags,
        byte[] pbData,
        uint cbData,
        IntPtr pMemPara,
        IntPtr hWnd,
        out IntPtr ppbProtectedBlob,
        out uint pcbProtectedBlob);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    public static byte[] Protect(byte[] plaintextBytes, string descriptor)
    {
        IntPtr hDesc = IntPtr.Zero;
        IntPtr pBlob = IntPtr.Zero;
        try
        {
            int status = NCryptCreateProtectionDescriptor(descriptor, 0, out hDesc);
            if (status != 0)
            {
                throw new CryptographicException($"NCryptCreateProtectionDescriptor failed: 0x{status:X8}", new Win32Exception(status));
            }

            status = NCryptProtectSecret(hDesc, NcryptSilentFlag, plaintextBytes, (uint)plaintextBytes.Length, IntPtr.Zero, IntPtr.Zero, out pBlob, out uint cbBlob);
            if (status != 0)
            {
                throw new CryptographicException($"NCryptProtectSecret failed: 0x{status:X8}", new Win32Exception(status));
            }

            byte[] managed = new byte[checked((int)cbBlob)];
            Marshal.Copy(pBlob, managed, 0, managed.Length);
            return managed;
        }
        finally
        {
            if (pBlob != IntPtr.Zero) LocalFree(pBlob);
            if (hDesc != IntPtr.Zero) NCryptCloseProtectionDescriptor(hDesc);
        }
    }
}
'@

$bstrPtr = [IntPtr]::Zero
$payloadBytes = $null

try {
    if (-not ('DpapiNgSealerNative' -as [type])) {
        Add-Type -TypeDefinition $nativeSource -Language CSharp -ErrorAction Stop
    }

    $bstrPtr = [System.Runtime.InteropServices.Marshal]::SecureStringToBSTR($secureInput)
    $secretText = [System.Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstrPtr)

    $payloadJson = (@{
            username = $Username
            secret   = $secretText
        } | ConvertTo-Json -Compress)

    $payloadBytes = [System.Text.Encoding]::UTF8.GetBytes($payloadJson)
    $protectedBlob = [DpapiNgSealerNative]::Protect($payloadBytes, $descriptorString)

    if ($protectedBlob.Length -lt 4 -or $protectedBlob[0] -ne 0x30) {
        throw 'Sealed payload did not produce a valid ASN.1 CMS DPAPI-NG envelope.'
    }

    if ($PSCmdlet.ShouldProcess($OutputPath, "Write DPAPI-NG sealed CUCM secret ($descriptorString)")) {
        $parentDir = Split-Path -Path $OutputPath -Parent
        if (-not [string]::IsNullOrWhiteSpace($parentDir) -and -not (Test-Path -LiteralPath $parentDir)) {
            $null = New-Item -Path $parentDir -ItemType Directory -Force
        }

        [System.IO.File]::WriteAllBytes($OutputPath, $protectedBlob)

        # Tighten NTFS ACLs: disable inheritance, grant FullControl to SYSTEM/Administrators, Read to ItAdminsSid
        $acl = Get-Acl -LiteralPath $OutputPath
        $acl.SetAccessRuleProtection($true, $false)
        foreach ($existingRule in @($acl.Access)) {
            $null = $acl.RemoveAccessRule($existingRule)
        }

        $sysSid = [System.Security.Principal.SecurityIdentifier]::new('S-1-5-18')
        $adminsSid = [System.Security.Principal.SecurityIdentifier]::new('S-1-5-32-544')
        $itSid = [System.Security.Principal.SecurityIdentifier]::new($ItAdminsSid)

        $acl.AddAccessRule([System.Security.AccessControl.FileSystemAccessRule]::new($sysSid, 'FullControl', 'Allow'))
        $acl.AddAccessRule([System.Security.AccessControl.FileSystemAccessRule]::new($adminsSid, 'FullControl', 'Allow'))
        $acl.AddAccessRule([System.Security.AccessControl.FileSystemAccessRule]::new($itSid, 'Read', 'Allow'))
        Set-Acl -LiteralPath $OutputPath -AclObject $acl

        Write-Information "Successfully sealed CUCM AXL secret to '$OutputPath' ($($protectedBlob.Length) bytes, descriptor '$descriptorString')." -InformationAction Continue
    }
}
finally {
    if ($null -ne $payloadBytes) {
        [System.Security.Cryptography.CryptographicOperations]::ZeroMemory($payloadBytes)
    }
    if ($bstrPtr -ne [IntPtr]::Zero) {
        [System.Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstrPtr)
    }
    if ($null -ne $secureInput) {
        $secureInput.Dispose()
    }
}
