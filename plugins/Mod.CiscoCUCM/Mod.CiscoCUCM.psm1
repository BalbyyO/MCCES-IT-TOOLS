#Requires -Version 7.0
Set-StrictMode -Version Latest

function Get-PluginManifest {
    <#
    .SYNOPSIS
        Returns plugin metadata for Mod.CiscoCUCM.
    .DESCRIPTION
        Declares supported CUCM 15.0 AXL SOAP actions for Jabber CSF provisioning, 8811 Room Swap, and teardown.
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param()

    return @{
        Id                = 'Mod.CiscoCUCM'
        Name              = 'Cisco CUCM 15.0 AXL & Room Swap'
        Version           = '2.0.1'
        Description       = 'Manages Cisco CUCM 15.0 Jabber CSF devices, DN pools, DirectAxlSwap/ExtensionMobility 8811 swaps, and offboarding over HTTPS port 8443.'
        Author            = 'MCCES-IT-TOOLS'
        Category          = 'UnifiedCommunications'
        RequiresElevation = $false
        RequiredRoles     = @('ItAdmin', 'LeadAdmin')
        SupportedActions  = @('ProvisionJabber', 'SwapInstructorRoom', 'SwapRoom8811', 'TeardownUserPhones')
    }
}

function Test-PluginPreFlight {
    <#
    .SYNOPSIS
        Performs read-only pre-flight checks against CUCM 15.0 AXL endpoint and DN pool.
    .DESCRIPTION
        Validates endpoint FQDN, DPAPI-NG credential availability, free DNs in pool, or 8811 SEP<MAC> hardware mappings without mutating CUCM.
    #>
    [CmdletBinding()]
    [OutputType([object[]])]
    param(
        [Parameter(Mandatory = $true)]
        [ValidateNotNull()]
        [object]$Context,

        [Parameter()]
        [object[]]$Items = @(),

        [Parameter()]
        [object]$Config
    )

    $endpointInfo = Resolve-CucmEndpoint -Context $Context -Config $Config
    if (-not $endpointInfo.IsValid) {
        return , ([object[]]@(Format-CucmStepResult -StepName 'PreFlight' -Success $false -Status 'Failed' -EventId 4099 -Severity 'Error' -Message $endpointInfo.Message))
    }

    $action = Resolve-RequestedAction -Context $Context -DefaultAction 'ProvisionJabber'
    $itemList = @($Items)
    if ($itemList.Count -eq 0) {
        return , ([object[]]@(Format-CucmStepResult -StepName 'PreFlight' -Success $false -Status 'Failed' -EventId 4099 -Severity 'Warning' -Message 'No items were supplied for CUCM pre-flight.'))
    }

    try {
        $apiCred = Get-CucmApiCredential -SecretFilePath $endpointInfo.SecretFilePath
    }
    catch {
        $rawErr = if ($null -ne $_.Exception) { $_.Exception.Message } else { [string]$_ }
        return , ([object[]]@(Format-CucmStepResult -StepName 'PreFlight' -Success $false -Status 'Failed' -EventId 4099 -Severity 'Error' -Message "Failed to unseal CUCM AXL credential file '$($endpointInfo.SecretFilePath)'." -TechnicalError $rawErr))
    }

    $results = @()
    foreach ($item in $itemList) {
        $itemAction = Resolve-ItemAction -Item $item -DefaultAction $action
        if ($itemAction -in @('SwapInstructorRoom', 'SwapRoom8811')) {
            $swapInfo = Resolve-SwapRequest -Item $item -Config $Config
            if (-not $swapInfo.IsValid) {
                $results += Format-CucmStepResult -StepName 'PreFlight' -Success $false -Status 'ValidationFailed' -EventId 4099 -Severity 'Error' -Message $swapInfo.Message
                continue
            }

            $results += Format-CucmStepResult -StepName 'PreFlight' -Success $true -Status 'Ready' -EventId 4000 -Severity 'Info' -Message "CUCM pre-flight ready ($($swapInfo.SwapMode)) on '$($endpointInfo.EndpointFqdn)'." -Target $swapInfo.PrimaryTarget -AfterState @{
                SwapMode     = $swapInfo.SwapMode
                EndpointFqdn = $endpointInfo.EndpointFqdn
                InitiatorUpn = Resolve-InitiatorUpn -Context $Context
            }
            continue
        }

        $userInfo = Resolve-JabberUserInfo -Item $item
        if (-not $userInfo.IsValid) {
            $results += Format-CucmStepResult -StepName 'PreFlight' -Success $false -Status 'ValidationFailed' -EventId 4099 -Severity 'Error' -Message $userInfo.Message -Target $userInfo.Target
            continue
        }

        if ($itemAction -eq 'TeardownUserPhones') {
            $results += Format-CucmStepResult -StepName 'PreFlight' -Success $true -Status 'Ready' -EventId 4000 -Severity 'Info' -Message "CUCM teardown pre-flight ready for '$($userInfo.CsfDeviceName)'." -Target $userInfo.CsfDeviceName
            continue
        }

        try {
            $pool = Resolve-DnPool -Config $Config -Item $item
            $freeDn = Find-NextFreeDirectoryNumber -EndpointFqdn $endpointInfo.EndpointFqdn -ApiCredential $apiCred -StartDn $pool.StartDn -EndDn $pool.EndDn -ReservedDns @{}
            $results += Format-CucmStepResult -StepName 'PreFlight' -Success $true -Status 'Ready' -EventId 4000 -Severity 'Info' -Message "CUCM pre-flight ready: '$($userInfo.CsfDeviceName)' will receive DN '$freeDn' in partition '$($pool.RoutePartition)'." -Target $userInfo.CsfDeviceName -AfterState @{
                CsfDeviceName  = $userInfo.CsfDeviceName
                ProposedDn     = $freeDn
                RoutePartition = $pool.RoutePartition
                InitiatorUpn   = Resolve-InitiatorUpn -Context $Context
            }
        }
        catch {
            $fault = ConvertTo-CucmFaultResult -ErrorRecord $_ -Operation 'query free CUCM DN' -Target $userInfo.CsfDeviceName
            $results += Format-CucmStepResult -StepName 'PreFlight' -Success $false -Status 'Failed' -EventId 4099 -Severity 'Error' -Message $fault.Message -Target $userInfo.CsfDeviceName -TechnicalError $fault.RedactedFaultXml
        }
    }

    return , ([object[]]$results)
}

function Invoke-PluginAction {
    <#
    .SYNOPSIS
        Executes ProvisionJabber, SwapInstructorRoom/SwapRoom8811, or TeardownUserPhones against CUCM 15.0.
    .DESCRIPTION
        Invokes CUCM 15.0 AXL SOAP over HTTPS port 8443 with strict TLS validation and non-repudiation description stamping.
    #>
    [CmdletBinding()]
    [OutputType([object[]])]
    param(
        [Parameter(Mandatory = $true)]
        [ValidateNotNull()]
        [object]$Context,

        [Parameter()]
        [object[]]$Items = @(),

        [Parameter()]
        [object]$Config,

        [Parameter()]
        [string]$ActionName
    )

    $endpointInfo = Resolve-CucmEndpoint -Context $Context -Config $Config
    if (-not $endpointInfo.IsValid) {
        return , ([object[]]@(Format-CucmStepResult -StepName 'InvokeAction' -Success $false -Status 'Failed' -EventId 4099 -Severity 'Error' -Message $endpointInfo.Message))
    }

    $defaultAction = if (-not [string]::IsNullOrWhiteSpace($ActionName)) {
        $ActionName.Trim()
    }
    else {
        Resolve-RequestedAction -Context $Context -DefaultAction 'ProvisionJabber'
    }

    $itemList = @($Items)
    if ($itemList.Count -eq 0) {
        return , ([object[]]@(Format-CucmStepResult -StepName $defaultAction -Success $false -Status 'Failed' -EventId 4099 -Severity 'Warning' -Message 'No items were supplied for CUCM execution.'))
    }

    try {
        $apiCred = Get-CucmApiCredential -SecretFilePath $endpointInfo.SecretFilePath
    }
    catch {
        $rawErr = if ($null -ne $_.Exception) { $_.Exception.Message } else { [string]$_ }
        return , ([object[]]@(Format-CucmStepResult -StepName $defaultAction -Success $false -Status 'Failed' -EventId 4099 -Severity 'Error' -Message "Failed to unseal CUCM AXL credential file '$($endpointInfo.SecretFilePath)'." -TechnicalError $rawErr))
    }

    $initiatorUpn = Resolve-InitiatorUpn -Context $Context
    $reservedDns = @{}
    $results = @()

    foreach ($item in $itemList) {
        $itemAction = Resolve-ItemAction -Item $item -DefaultAction $defaultAction
        switch ($itemAction) {
            'ProvisionJabber' {
                $results += Invoke-ProvisionJabberItem -Item $item -Config $Config -EndpointFqdn $endpointInfo.EndpointFqdn -ApiCredential $apiCred -InitiatorUpn $initiatorUpn -ReservedDns $reservedDns
            }
            { $_ -in @('SwapInstructorRoom', 'SwapRoom8811') } {
                $results += Invoke-SwapInstructorRoomItem -Item $item -Config $Config -EndpointFqdn $endpointInfo.EndpointFqdn -ApiCredential $apiCred -InitiatorUpn $initiatorUpn
            }
            'TeardownUserPhones' {
                $results += Invoke-TeardownUserPhoneItem -Item $item -Config $Config -EndpointFqdn $endpointInfo.EndpointFqdn -ApiCredential $apiCred -InitiatorUpn $initiatorUpn
            }
            default {
                $results += Format-CucmStepResult -StepName $itemAction -Success $false -Status 'UnsupportedAction' -EventId 4099 -Severity 'Error' -Message "Unsupported Mod.CiscoCUCM action '$itemAction'."
            }
        }
    }

    return , ([object[]]$results)
}

function Invoke-ProvisionJabberItem {
    param(
        [object]$Item,
        [object]$Config,
        [string]$EndpointFqdn,
        [hashtable]$ApiCredential,
        [string]$InitiatorUpn,
        [hashtable]$ReservedDns
    )

    $userInfo = Resolve-JabberUserInfo -Item $Item
    if (-not $userInfo.IsValid) {
        return @(Format-CucmStepResult -StepName 'ProvisionJabber' -Success $false -Status 'ValidationFailed' -EventId 4099 -Severity 'Error' -Message $userInfo.Message -Target $userInfo.Target)
    }

    $stepOutputs = @()
    try {
        $pool = Resolve-DnPool -Config $Config -Item $Item
        $dn = Get-ObjectField -InputObject $Item -Names @('DirectoryNumber', 'Extension', 'Dn')
        if ([string]::IsNullOrWhiteSpace($dn)) {
            $dn = Find-NextFreeDirectoryNumber -EndpointFqdn $EndpointFqdn -ApiCredential $ApiCredential -StartDn $pool.StartDn -EndDn $pool.EndDn -ReservedDns $ReservedDns
        }
        $ReservedDns[$dn] = $true

        $escapedDesc = Protect-XmlValue -Value "Jabber CSF provisioned by $InitiatorUpn"
        $escapedDn = Protect-XmlValue -Value $dn
        $escapedPartition = Protect-XmlValue -Value $pool.RoutePartition
        $escapedCsf = Protect-XmlValue -Value $userInfo.CsfDeviceName
        $escapedUserId = Protect-XmlValue -Value $userInfo.UserId
        $escapedDisplay = Protect-XmlValue -Value $userInfo.DisplayName

        $addLineXml = Build-AxlSoapEnvelope -OperationBody @"
<ns:addLine>
  <line>
    <pattern>$escapedDn</pattern>
    <routePartitionName>$escapedPartition</routePartitionName>
    <description>$escapedDesc</description>
    <alertingName>$escapedDisplay</alertingName>
    <asciiAlertingName>$escapedDisplay</asciiAlertingName>
  </line>
</ns:addLine>
"@
        $null = Invoke-CucmAxlRequest -EndpointFqdn $EndpointFqdn -ApiCredential $ApiCredential -SoapAction 'CUCM:DB ver=15.0 addLine' -SoapBody $addLineXml

        $addPhoneXml = Build-AxlSoapEnvelope -OperationBody @"
<ns:addPhone>
  <phone>
    <name>$escapedCsf</name>
    <description>$escapedDesc</description>
    <product>Cisco Unified Client Services Framework</product>
    <class>Phone</class>
    <protocol>SIP</protocol>
    <protocolSide>User</protocolSide>
    <devicePoolName>Default</devicePoolName>
    <commonPhoneConfigName>Standard Common Phone Profile</commonPhoneConfigName>
    <securityProfileName>Cisco Unified Client Services Framework - Standard SIP Non-Secure Profile</securityProfileName>
    <ownerUserName>$escapedUserId</ownerUserName>
    <lines>
      <line>
        <index>1</index>
        <display>$escapedDisplay</display>
        <dirn>
          <pattern>$escapedDn</pattern>
          <routePartitionName>$escapedPartition</routePartitionName>
        </dirn>
      </line>
    </lines>
  </phone>
</ns:addPhone>
"@
        $null = Invoke-CucmAxlRequest -EndpointFqdn $EndpointFqdn -ApiCredential $ApiCredential -SoapAction 'CUCM:DB ver=15.0 addPhone' -SoapBody $addPhoneXml

        if (Test-ShouldTriggerLdapSync -Config $Config -Item $Item) {
            $ldapDirName = Resolve-LdapDirectoryName -Config $Config -Item $Item
            $escapedDirName = Protect-XmlValue -Value $ldapDirName
            $syncXml = Build-AxlSoapEnvelope -OperationBody @"
<ns:doLdapSync>
  <name>$escapedDirName</name>
  <sync>true</sync>
</ns:doLdapSync>
"@
            $null = Invoke-CucmAxlRequest -EndpointFqdn $EndpointFqdn -ApiCredential $ApiCredential -SoapAction 'CUCM:DB ver=15.0 doLdapSync' -SoapBody $syncXml
            $stepOutputs += Format-CucmStepResult -StepName 'LdapSync' -Success $true -Status 'Synced' -EventId 4005 -Severity 'Info' -Message "Triggered CUCM 15.0 doLdapSync for directory '$ldapDirName'." -Target $ldapDirName
        }

        $updateUserXml = Build-AxlSoapEnvelope -OperationBody @"
<ns:updateUser>
  <userid>$escapedUserId</userid>
  <associatedDevices>
    <device>$escapedCsf</device>
  </associatedDevices>
  <associatedGroups>
    <userGroup>
      <name>Standard CCM End Users</name>
    </userGroup>
    <userGroup>
      <name>Standard CTI Enabled</name>
    </userGroup>
  </associatedGroups>
</ns:updateUser>
"@
        $null = Invoke-CucmAxlRequest -EndpointFqdn $EndpointFqdn -ApiCredential $ApiCredential -SoapAction 'CUCM:DB ver=15.0 updateUser' -SoapBody $updateUserXml

        $stepOutputs += Format-CucmStepResult -StepName 'ProvisionJabber' -Success $true -Status 'Provisioned' -EventId 4001 -Severity 'Info' -Message "Provisioned Jabber device '$($userInfo.CsfDeviceName)' with DN '$dn' and bound end user '$($userInfo.UserId)'." -Target $userInfo.CsfDeviceName -AfterState @{
            CsfDeviceName   = $userInfo.CsfDeviceName
            DirectoryNumber = $dn
            RoutePartition  = $pool.RoutePartition
            OwnerUserId     = $userInfo.UserId
            InitiatorUpn    = $InitiatorUpn
        } -Details @{
            cucm_endpoint = $EndpointFqdn
            axl_version   = '15.0'
            initiator_upn = $InitiatorUpn
        }
    }
    catch {
        $fault = ConvertTo-CucmFaultResult -ErrorRecord $_ -Operation 'provision Jabber CSF' -Target $userInfo.CsfDeviceName
        $stepOutputs += Format-CucmStepResult -StepName 'ProvisionJabber' -Success $false -Status 'Failed' -EventId 4099 -Severity 'Error' -Message $fault.Message -Target $userInfo.CsfDeviceName -Details @{
            raw_fault_xml = $fault.RedactedFaultXml
        } -TechnicalError $fault.RedactedFaultXml
    }

    return $stepOutputs
}

function Invoke-SwapInstructorRoomItem {
    param(
        [object]$Item,
        [object]$Config,
        [string]$EndpointFqdn,
        [hashtable]$ApiCredential,
        [string]$InitiatorUpn
    )

    $swapInfo = Resolve-SwapRequest -Item $Item -Config $Config
    if (-not $swapInfo.IsValid) {
        return @(Format-CucmStepResult -StepName 'SwapInstructorRoom' -Success $false -Status 'ValidationFailed' -EventId 4099 -Severity 'Error' -Message $swapInfo.Message)
    }

    try {
        foreach ($assignment in $swapInfo.Assignments) {
            if ($swapInfo.SwapMode -eq 'ExtensionMobility') {
                Invoke-ExtensionMobilitySwap -EndpointFqdn $EndpointFqdn -ApiCredential $ApiCredential -DeviceName $assignment.PhoneMac -UserId $assignment.UserId
            }
            else {
                Invoke-DirectAxlPhoneSwap -EndpointFqdn $EndpointFqdn -ApiCredential $ApiCredential -PhoneMac $assignment.PhoneMac -UserId $assignment.UserId -DisplayName $assignment.DisplayName -Extension $assignment.Extension -RoutePartition $assignment.RoutePartition -InitiatorUpn $InitiatorUpn
            }
        }

        return @(Format-CucmStepResult -StepName 'SwapInstructorRoom' -Success $true -Status 'Swapped' -EventId 4010 -Severity 'Info' -Message "Completed 8811 Room Swap via '$($swapInfo.SwapMode)' for '$($swapInfo.PrimaryTarget)'." -Target $swapInfo.PrimaryTarget -AfterState @{
            SwapMode     = $swapInfo.SwapMode
            Assignments  = $swapInfo.Assignments
            InitiatorUpn = $InitiatorUpn
        } -Details @{
            cucm_endpoint = $EndpointFqdn
            swap_mode     = $swapInfo.SwapMode
            initiator_upn = $InitiatorUpn
        })
    }
    catch {
        $fault = ConvertTo-CucmFaultResult -ErrorRecord $_ -Operation "8811 room swap ($($swapInfo.SwapMode))" -Target $swapInfo.PrimaryTarget
        return @(Format-CucmStepResult -StepName 'SwapInstructorRoom' -Success $false -Status 'Failed' -EventId 4099 -Severity 'Error' -Message $fault.Message -Target $swapInfo.PrimaryTarget -Details @{
            raw_fault_xml = $fault.RedactedFaultXml
        } -TechnicalError $fault.RedactedFaultXml)
    }
}

function Invoke-DirectAxlPhoneSwap {
    param(
        [string]$EndpointFqdn,
        [hashtable]$ApiCredential,
        [string]$PhoneMac,
        [string]$UserId,
        [string]$DisplayName,
        [string]$Extension,
        [string]$RoutePartition,
        [string]$InitiatorUpn
    )

    $escapedMac = Protect-XmlValue -Value $PhoneMac
    $escapedUser = Protect-XmlValue -Value $UserId
    $escapedDisplay = Protect-XmlValue -Value $DisplayName
    $escapedDn = Protect-XmlValue -Value $Extension
    $escapedPart = Protect-XmlValue -Value $RoutePartition
    $escapedDesc = Protect-XmlValue -Value "8811 Room Swap ($DisplayName) by $InitiatorUpn"

    $updatePhoneXml = Build-AxlSoapEnvelope -OperationBody @"
<ns:updatePhone>
  <name>$escapedMac</name>
  <description>$escapedDesc</description>
  <ownerUserName>$escapedUser</ownerUserName>
  <lines>
    <line>
      <index>1</index>
      <display>$escapedDisplay</display>
      <dirn>
        <pattern>$escapedDn</pattern>
        <routePartitionName>$escapedPart</routePartitionName>
      </dirn>
    </line>
  </lines>
</ns:updatePhone>
"@
    $null = Invoke-CucmAxlRequest -EndpointFqdn $EndpointFqdn -ApiCredential $ApiCredential -SoapAction 'CUCM:DB ver=15.0 updatePhone' -SoapBody $updatePhoneXml

    # Apply phone config immediately without device reboot
    $applyPhoneXml = Build-AxlSoapEnvelope -OperationBody @"
<ns:applyPhone>
  <name>$escapedMac</name>
</ns:applyPhone>
"@
    $null = Invoke-CucmAxlRequest -EndpointFqdn $EndpointFqdn -ApiCredential $ApiCredential -SoapAction 'CUCM:DB ver=15.0 applyPhone' -SoapBody $applyPhoneXml
}

function Invoke-ExtensionMobilitySwap {
    param(
        [string]$EndpointFqdn,
        [hashtable]$ApiCredential,
        [string]$DeviceName,
        [string]$UserId
    )

    $emUri = "https://${EndpointFqdn}:8443/emservice/EMServiceServlet"
    $escapedAppUser = Protect-XmlValue -Value $ApiCredential.Username
    $escapedAppSecret = Protect-XmlValue -Value $ApiCredential.Secret
    $escapedDevice = Protect-XmlValue -Value $DeviceName
    $escapedUser = Protect-XmlValue -Value $UserId

    $logoutXml = @"
<request>
  <appInfo>
    <appID>$escapedAppUser</appID>
    <appCertificate>$escapedAppSecret</appCertificate>
  </appInfo>
  <logout>
    <deviceName>$escapedDevice</deviceName>
  </logout>
</request>
"@
    $null = Invoke-RestMethod -Uri $emUri -Method Post -ContentType 'application/x-www-form-urlencoded' -Body @{ xml = $logoutXml } -TimeoutSec 30 -ErrorAction Stop

    $loginXml = @"
<request>
  <appInfo>
    <appID>$escapedAppUser</appID>
    <appCertificate>$escapedAppSecret</appCertificate>
  </appInfo>
  <login>
    <deviceName>$escapedDevice</deviceName>
    <userID>$escapedUser</userID>
  </login>
</request>
"@
    $null = Invoke-RestMethod -Uri $emUri -Method Post -ContentType 'application/x-www-form-urlencoded' -Body @{ xml = $loginXml } -TimeoutSec 30 -ErrorAction Stop
}

function Invoke-TeardownUserPhoneItem {
    param(
        [object]$Item,
        [object]$Config,
        [string]$EndpointFqdn,
        [hashtable]$ApiCredential,
        [string]$InitiatorUpn
    )

    $userInfo = Resolve-JabberUserInfo -Item $Item
    if (-not $userInfo.IsValid) {
        return @(Format-CucmStepResult -StepName 'TeardownUserPhones' -Success $false -Status 'ValidationFailed' -EventId 4099 -Severity 'Error' -Message $userInfo.Message -Target $userInfo.Target)
    }

    try {
        $pool = Resolve-DnPool -Config $Config -Item $Item
        $escapedUser = Protect-XmlValue -Value $userInfo.UserId
        $escapedCsf = Protect-XmlValue -Value $userInfo.CsfDeviceName

        $unassignXml = Build-AxlSoapEnvelope -OperationBody @"
<ns:updateUser>
  <userid>$escapedUser</userid>
  <associatedDevices />
</ns:updateUser>
"@
        $null = Invoke-CucmAxlRequest -EndpointFqdn $EndpointFqdn -ApiCredential $ApiCredential -SoapAction 'CUCM:DB ver=15.0 updateUser' -SoapBody $unassignXml

        $removePhoneXml = Build-AxlSoapEnvelope -OperationBody @"
<ns:removePhone>
  <name>$escapedCsf</name>
</ns:removePhone>
"@
        $null = Invoke-CucmAxlRequest -EndpointFqdn $EndpointFqdn -ApiCredential $ApiCredential -SoapAction 'CUCM:DB ver=15.0 removePhone' -SoapBody $removePhoneXml

        $dn = Get-ObjectField -InputObject $Item -Names @('DirectoryNumber', 'Extension', 'Dn')
        if (-not [string]::IsNullOrWhiteSpace($dn)) {
            $escapedDn = Protect-XmlValue -Value $dn
            $escapedPart = Protect-XmlValue -Value $pool.RoutePartition
            $removeLineXml = Build-AxlSoapEnvelope -OperationBody @"
<ns:removeLine>
  <pattern>$escapedDn</pattern>
  <routePartitionName>$escapedPart</routePartitionName>
</ns:removeLine>
"@
            $null = Invoke-CucmAxlRequest -EndpointFqdn $EndpointFqdn -ApiCredential $ApiCredential -SoapAction 'CUCM:DB ver=15.0 removeLine' -SoapBody $removeLineXml
        }

        return @(Format-CucmStepResult -StepName 'TeardownUserPhones' -Success $true -Status 'Removed' -EventId 4015 -Severity 'Info' -Message "Removed Jabber CSF '$($userInfo.CsfDeviceName)' and released DN '$dn' for '$($userInfo.UserId)'." -Target $userInfo.CsfDeviceName -AfterState @{
            CsfDeviceName    = $userInfo.CsfDeviceName
            ReleasedDn       = $dn
            UnassignedUserId = $userInfo.UserId
            InitiatorUpn     = $InitiatorUpn
        })
    }
    catch {
        $fault = ConvertTo-CucmFaultResult -ErrorRecord $_ -Operation 'teardown CUCM user device' -Target $userInfo.CsfDeviceName
        return @(Format-CucmStepResult -StepName 'TeardownUserPhones' -Success $false -Status 'Failed' -EventId 4099 -Severity 'Error' -Message $fault.Message -Target $userInfo.CsfDeviceName -Details @{
            raw_fault_xml = $fault.RedactedFaultXml
        } -TechnicalError $fault.RedactedFaultXml)
    }
}

function Find-NextFreeDirectoryNumber {
    param(
        [string]$EndpointFqdn,
        [hashtable]$ApiCredential,
        [int]$StartDn,
        [int]$EndDn,
        [hashtable]$ReservedDns
    )

    $sql = "SELECT dnorpattern FROM numplan WHERE dnorpattern BETWEEN '$StartDn' AND '$EndDn'"
    $sqlXml = Build-AxlSoapEnvelope -OperationBody @"
<ns:executeSQLQuery>
  <sql>$(Protect-XmlValue -Value $sql)</sql>
</ns:executeSQLQuery>
"@
    $response = Invoke-CucmAxlRequest -EndpointFqdn $EndpointFqdn -ApiCredential $ApiCredential -SoapAction 'CUCM:DB ver=15.0 executeSQLQuery' -SoapBody $sqlXml

    $inUse = @{}
    foreach ($pattern in (Get-UsedDnPatternList -Response $response)) {
        $inUse[$pattern] = $true
    }

    for ($dn = $StartDn; $dn -le $EndDn; $dn++) {
        $dnStr = [string]$dn
        if (-not $inUse.ContainsKey($dnStr) -and -not $ReservedDns.ContainsKey($dnStr)) {
            return $dnStr
        }
    }

    throw [System.InvalidOperationException]::new("No free directory numbers remain in CUCM DN pool $StartDn..$EndDn.")
}

function ConvertFrom-SafeXmlString {
    param([string]$XmlContent)

    if ([string]::IsNullOrWhiteSpace($XmlContent)) { return $null }

    $settings = [System.Xml.XmlReaderSettings]::new()
    $settings.DtdProcessing = [System.Xml.DtdProcessing]::Prohibit
    $settings.XmlResolver = $null
    $settings.MaxCharactersFromEntities = 1024
    $settings.MaxCharactersInDocument = 10485760

    $stringReader = [System.IO.StringReader]::new($XmlContent)
    try {
        $xmlReader = [System.Xml.XmlReader]::Create($stringReader, $settings)
        try {
            $doc = [System.Xml.XmlDocument]::new()
            $doc.XmlResolver = $null
            $doc.Load($xmlReader)
            return $doc
        }
        finally {
            $xmlReader.Dispose()
        }
    }
    finally {
        $stringReader.Dispose()
    }
}

function Get-UsedDnPatternList {
    param([object]$Response)

    $used = @()
    if ($null -eq $Response) { return $used }

    if ($Response -is [xml]) {
        $nodes = $Response.SelectNodes('//*[local-name()="dnorpattern"]')
        if ($null -ne $nodes) {
            foreach ($n in $nodes) {
                if (-not [string]::IsNullOrWhiteSpace($n.InnerText)) {
                    $used += $n.InnerText.Trim()
                }
            }
        }
        return $used
    }

    if ($Response -is [string] -and $Response -match '<') {
        $xmlDoc = ConvertFrom-SafeXmlString -XmlContent $Response
        if ($null -ne $xmlDoc) {
            return Get-UsedDnPatternList -Response $xmlDoc
        }
    }

    return $used
}

function Invoke-CucmAxlRequest {
    param(
        [string]$EndpointFqdn,
        [hashtable]$ApiCredential,
        [string]$SoapAction,
        [string]$SoapBody
    )

    $uri = "https://${EndpointFqdn}:8443/axl/"
    $rawAuth = "$($ApiCredential.Username):$($ApiCredential.Secret)"
    $encodedAuth = [Convert]::ToBase64String([System.Text.Encoding]::UTF8.GetBytes($rawAuth))
    $headers = @{
        Authorization = "Basic $encodedAuth"
        SOAPAction    = "`"$SoapAction`""
    }

    # Strict TLS certificate validation is ALWAYS enforced (never pass -SkipCertificateCheck)
    return Invoke-RestMethod `
        -Uri $uri `
        -Method Post `
        -Headers $headers `
        -ContentType 'text/xml; charset=utf-8' `
        -Body $SoapBody `
        -TimeoutSec 30 `
        -ErrorAction Stop
}

function Build-AxlSoapEnvelope {
    param([string]$OperationBody)

    return @"
<?xml version="1.0" encoding="utf-8"?>
<soapenv:Envelope xmlns:soapenv="http://schemas.xmlsoap.org/soap/envelope/" xmlns:ns="http://www.cisco.com/AXL/API/15.0">
  <soapenv:Header />
  <soapenv:Body>
    $OperationBody
  </soapenv:Body>
</soapenv:Envelope>
"@
}

function Get-CucmApiCredential {
    param([string]$SecretFilePath)

    if ([string]::IsNullOrWhiteSpace($SecretFilePath) -or -not (Test-Path -LiteralPath $SecretFilePath)) {
        throw [System.IO.FileNotFoundException]::new("Encrypted CUCM credential file '$SecretFilePath' was not found.")
    }

    $protectorType = 'Workbench.Core.Security.DpapiSecretProtector' -as [type]
    if ($null -eq $protectorType) {
        throw [System.InvalidOperationException]::new('Workbench.Core.Security.DpapiSecretProtector type is not loaded.')
    }

    $protector = $protectorType::new()
    $plaintext = $protector.UnprotectSecretFile($SecretFilePath)
    return ConvertFrom-SealedCredentialPayload -Payload $plaintext
}

function ConvertFrom-SealedCredentialPayload {
    param([string]$Payload)

    if ($Payload.TrimStart().StartsWith('{')) {
        $obj = $Payload | ConvertFrom-Json -ErrorAction Stop
        $user = Get-ObjectField -InputObject $obj -Names @('username', 'user')
        $sec = Get-ObjectField -InputObject $obj -Names @('secret', 'credential', 'token')
        return @{
            Username = if ([string]::IsNullOrWhiteSpace($user)) { 'svc-mcces-it-axl' } else { $user }
            Secret   = $sec
        }
    }

    $lines = $Payload -split "`r?`n", 2
    if ($lines.Count -ge 2) {
        return @{ Username = $lines[0].Trim(); Secret = $lines[1] }
    }

    return @{ Username = 'svc-mcces-it-axl'; Secret = $Payload }
}

function ConvertTo-CucmFaultResult {
    param(
        [System.Management.Automation.ErrorRecord]$ErrorRecord,
        [string]$Operation,
        [string]$Target
    )

    $rawFault = ''
    if ($null -ne $ErrorRecord.ErrorDetails -and -not [string]::IsNullOrWhiteSpace($ErrorRecord.ErrorDetails.Message)) {
        $rawFault = $ErrorRecord.ErrorDetails.Message
    }
    elseif ($null -ne $ErrorRecord.Exception) {
        $rawFault = $ErrorRecord.Exception.Message
    }

    $scrubbed = Protect-AuthorizationHeaderText -Text $rawFault
    $friendly = "CUCM 15.0 AXL operation '$Operation' failed for '$Target'."

    if ($scrubbed -match '<faultstring[^>]*>([^<]+)</faultstring>') {
        $friendly = "CUCM 15.0 SOAP Fault during $Operation for '$Target': $($Matches[1].Trim())"
    }
    elseif ($scrubbed -match '<axlmessage[^>]*>([^<]+)</axlmessage>') {
        $friendly = "CUCM 15.0 AXL error during $Operation for '$Target': $($Matches[1].Trim())"
    }

    return @{
        Message          = $friendly
        RedactedFaultXml = $scrubbed
    }
}

function Protect-AuthorizationHeaderText {
    param([string]$Text)

    if ([string]::IsNullOrEmpty($Text)) { return '' }
    $scrubbed = $Text -replace '(?i)Authorization\s*[:=]\s*Basic\s+[A-Za-z0-9+/=]+', 'Authorization: Basic [REDACTED]'
    $scrubbed = $scrubbed -replace '(?i)Basic\s+[A-Za-z0-9+/=]{8,}', 'Basic [REDACTED]'
    $scrubbed = $scrubbed -replace '(?is)<appCertificate>.*?</appCertificate>', '<appCertificate>[REDACTED]</appCertificate>'
    return $scrubbed
}

function Resolve-CucmEndpoint {
    param([object]$Context, [object]$Config)

    $endpoint = ''
    $secretPath = 'C:\ProgramData\MCCES-IT-TOOLS\Secrets\cucm-axl.dpapi'

    if ($null -ne $Config) {
        $envObj = Get-ObjectPropertyRaw -InputObject $Config -Names @('Environment', 'environment')
        $src = if ($null -ne $envObj) { $envObj } else { $Config }
        $endpoint = (Get-ObjectField -InputObject $src -Names @('CucmEndpointFqdn', 'cucmEndpointFqdn')).Trim()
        $pathCandidate = (Get-ObjectField -InputObject $src -Names @('CucmSecretFilePath', 'cucmSecretFilePath')).Trim()
        if (-not [string]::IsNullOrWhiteSpace($pathCandidate)) { $secretPath = $pathCandidate }
    }

    if ([string]::IsNullOrWhiteSpace($endpoint)) {
        $params = Get-ObjectPropertyRaw -InputObject $Context -Names @('Parameters')
        if ($null -ne $params) {
            $endpoint = (Get-ObjectField -InputObject $params -Names @('cucm_endpoint_fqdn', 'CucmEndpointFqdn')).Trim()
        }
    }

    if (-not (Test-SafeEndpointFqdn -Candidate $endpoint)) {
        return @{ IsValid = $false; Message = "CucmEndpointFqdn '$endpoint' is missing, an IP/loopback literal, or not a valid trusted FQDN." }
    }

    return @{ IsValid = $true; EndpointFqdn = $endpoint; SecretFilePath = $secretPath }
}

function Resolve-DnPool {
    param([object]$Config, [object]$Item)

    $startRaw = Get-ObjectPropertyRaw -InputObject $Item -Names @('DnPoolStart', 'dnPoolStart')
    $endRaw = Get-ObjectPropertyRaw -InputObject $Item -Names @('DnPoolEnd', 'dnPoolEnd')
    $partRaw = Get-ObjectField -InputObject $Item -Names @('RoutePartition', 'routePartition')

    if ($null -ne $startRaw -and $null -ne $endRaw) {
        return @{
            StartDn        = [int]$startRaw
            EndDn          = [int]$endRaw
            RoutePartition = if ([string]::IsNullOrWhiteSpace($partRaw)) { 'PT_INTERNAL' } else { $partRaw }
        }
    }

    $cucmObj = Get-ObjectPropertyRaw -InputObject $Config -Names @('Cucm', 'cucm', 'CucmSettings', 'cucmSettings')
    if ($null -ne $cucmObj) {
        $poolsRaw = Get-ObjectPropertyRaw -InputObject $cucmObj -Names @('DnPools', 'dnPools')
        if ($null -ne $poolsRaw) {
            $firstPool = @($poolsRaw) | Select-Object -First 1
            if ($null -ne $firstPool) {
                $s = [int](Get-ObjectPropertyRaw -InputObject $firstPool -Names @('StartDn', 'startDn'))
                $e = [int](Get-ObjectPropertyRaw -InputObject $firstPool -Names @('EndDn', 'endDn'))
                $p = Get-ObjectField -InputObject $firstPool -Names @('RoutePartition', 'routePartition')
                return @{
                    StartDn        = $s
                    EndDn          = $e
                    RoutePartition = if ([string]::IsNullOrWhiteSpace($p)) { 'PT_INTERNAL' } else { $p }
                }
            }
        }
    }

    return @{ StartDn = 5000; EndDn = 5499; RoutePartition = 'PT_INTERNAL' }
}

function Resolve-SwapRequest {
    param([object]$Item, [object]$Config)

    $cucmObj = Get-ObjectPropertyRaw -InputObject $Config -Names @('Cucm', 'cucm', 'CucmSettings', 'cucmSettings')
    $swapMode = Get-ObjectField -InputObject $Item -Names @('Mode', 'RoomSwapMode')
    if ([string]::IsNullOrWhiteSpace($swapMode) -and $null -ne $cucmObj) {
        $swapMode = Get-ObjectField -InputObject $cucmObj -Names @('RoomSwapMode', 'roomSwapMode')
    }
    if ([string]::IsNullOrWhiteSpace($swapMode)) { $swapMode = 'DirectAxlSwap' }

    if ($swapMode -notin @('DirectAxlSwap', 'ExtensionMobility')) {
        return @{ IsValid = $false; Message = "Unsupported roomSwapMode '$swapMode'." }
    }

    $partition = 'PT_INTERNAL'
    $pool = Resolve-DnPool -Config $Config -Item $Item
    if (-not [string]::IsNullOrWhiteSpace($pool.RoutePartition)) { $partition = $pool.RoutePartition }

    $isTwoRoom = [bool](Get-ObjectPropertyRaw -InputObject $Item -Names @('IsTwoRoomSwap'))
    $assignments = @()

    if ($isTwoRoom) {
        $macA = (Get-ObjectField -InputObject $Item -Names @('RoomAPhoneMac')).Trim().ToUpperInvariant()
        $macB = (Get-ObjectField -InputObject $Item -Names @('RoomBPhoneMac')).Trim().ToUpperInvariant()
        $userA = (Get-ObjectField -InputObject $Item -Names @('RoomAInstructorId', 'InstructorA')).Trim()
        $userB = (Get-ObjectField -InputObject $Item -Names @('RoomBInstructorId', 'InstructorB')).Trim()
        $extA = (Get-ObjectField -InputObject $Item -Names @('RoomAExtension')).Trim()
        $extB = (Get-ObjectField -InputObject $Item -Names @('RoomBExtension')).Trim()

        if ($macA -notmatch '^SEP[0-9A-F]{12}$' -or $macB -notmatch '^SEP[0-9A-F]{12}$') {
            return @{ IsValid = $false; Message = 'Two-room swap requires valid SEP<12-hex> phone MACs for Room A and Room B.' }
        }

        $assignments += @{ PhoneMac = $macA; UserId = $userB; DisplayName = $userB; Extension = $extB; RoutePartition = $partition }
        $assignments += @{ PhoneMac = $macB; UserId = $userA; DisplayName = $userA; Extension = $extA; RoutePartition = $partition }
        return @{ IsValid = $true; SwapMode = $swapMode; PrimaryTarget = "$macA<->$macB"; Assignments = $assignments }
    }

    $mac = (Get-ObjectField -InputObject $Item -Names @('DestinationPhoneMac', 'InstructorPhoneMac', 'PhoneMac')).Trim().ToUpperInvariant()
    if ($mac -notmatch '^SEP[0-9A-F]{12}$') {
        return @{ IsValid = $false; Message = "Invalid 8811 phone MAC '$mac': expected SEP followed by 12 hex digits." }
    }

    $userId = (Get-ObjectField -InputObject $Item -Names @('InstructorId', 'UserId', 'OwnerUserName')).Trim()
    $display = (Get-ObjectField -InputObject $Item -Names @('DisplayName', 'InstructorName')).Trim()
    if ([string]::IsNullOrWhiteSpace($display)) { $display = $userId }
    $ext = (Get-ObjectField -InputObject $Item -Names @('Extension', 'DirectoryNumber')).Trim()

    $assignments += @{ PhoneMac = $mac; UserId = $userId; DisplayName = $display; Extension = $ext; RoutePartition = $partition }
    return @{ IsValid = $true; SwapMode = $swapMode; PrimaryTarget = $mac; Assignments = $assignments }
}

function Resolve-JabberUserInfo {
    param([object]$Item)

    $sam = (Get-ObjectField -InputObject $Item -Names @('SamAccountName', 'UserId', 'Sam')).Trim()
    if ([string]::IsNullOrWhiteSpace($sam) -or $sam -notmatch '^[A-Za-z0-9._\-]{1,64}$') {
        return @{ IsValid = $false; Target = $sam; Message = "Invalid SamAccountName/UserId '$sam' for CUCM Jabber operation." }
    }

    $csfSuffix = ($sam -replace '[^A-Za-z0-9]', '').ToUpperInvariant()
    if ($csfSuffix.Length -gt 12) { $csfSuffix = $csfSuffix.Substring(0, 12) }
    $csfName = "CSF$csfSuffix"
    $display = (Get-ObjectField -InputObject $Item -Names @('DisplayName')).Trim()
    if ([string]::IsNullOrWhiteSpace($display)) { $display = $sam }

    return @{
        IsValid       = $true
        UserId        = $sam
        CsfDeviceName = $csfName
        DisplayName   = $display
    }
}

function Test-ShouldTriggerLdapSync {
    param([object]$Config, [object]$Item)

    $itemFlag = Get-ObjectPropertyRaw -InputObject $Item -Names @('TriggerLdapSync', 'DoLdapSync')
    if ($null -ne $itemFlag) { return [bool]$itemFlag }

    $cucmObj = Get-ObjectPropertyRaw -InputObject $Config -Names @('Cucm', 'cucm', 'CucmSettings', 'cucmSettings')
    if ($null -ne $cucmObj) {
        $cfgFlag = Get-ObjectPropertyRaw -InputObject $cucmObj -Names @('TriggerLdapSyncOnProvision', 'triggerLdapSyncOnProvision')
        if ($null -ne $cfgFlag) { return [bool]$cfgFlag }
    }

    return $false
}

function Resolve-LdapDirectoryName {
    param([object]$Config, [object]$Item)

    $name = Get-ObjectField -InputObject $Item -Names @('LdapDirectoryName')
    if (-not [string]::IsNullOrWhiteSpace($name)) { return $name.Trim() }

    $envObj = Get-ObjectPropertyRaw -InputObject $Config -Names @('Environment', 'environment')
    if ($null -ne $envObj) {
        $dom = Get-ObjectField -InputObject $envObj -Names @('DomainNetBios', 'DomainFqdn')
        if (-not [string]::IsNullOrWhiteSpace($dom)) { return $dom.Trim() }
    }

    return 'AD-Sync'
}

function Resolve-InitiatorUpn {
    param([object]$Context)

    $upn = (Get-ObjectField -InputObject $Context -Names @('InitiatorUpn', 'OperatorSam')).Trim()
    if ([string]::IsNullOrWhiteSpace($upn)) { return 'unknown@mil' }
    return $upn
}

function Test-SafeEndpointFqdn {
    param([string]$Candidate)

    if ([string]::IsNullOrWhiteSpace($Candidate)) { return $false }
    $trimmed = $Candidate.Trim()
    if ($trimmed.Length -gt 253) { return $false }
    if ($trimmed -match '[/\\:@?#\s]') { return $false }
    if ([System.Net.IPAddress]::TryParse($trimmed, [ref]$null)) { return $false }
    if ($trimmed -ieq 'localhost' -or $trimmed -like '*.localhost') { return $false }
    if ($trimmed -like '*.local' -and ($trimmed -split '\.').Count -lt 3) { return $false }
    return ($trimmed -match '^[A-Za-z0-9]([A-Za-z0-9\-]{0,61}[A-Za-z0-9])?(\.[A-Za-z0-9]([A-Za-z0-9\-]{0,61}[A-Za-z0-9])?)*\.[A-Za-z][A-Za-z0-9\-]{1,62}$')
}

function Protect-XmlValue {
    param([string]$Value)

    if ([string]::IsNullOrEmpty($Value)) { return '' }
    $escaped = $Value.Replace('&', '&amp;')
    $escaped = $escaped.Replace('<', '&lt;')
    $escaped = $escaped.Replace('>', '&gt;')
    $escaped = $escaped.Replace('"', '&quot;')
    $escaped = $escaped.Replace("'", '&apos;')
    return $escaped
}

function Resolve-RequestedAction {
    param([object]$Context, [string]$DefaultAction)
    $action = Get-ObjectField -InputObject $Context -Names @('ActionName')
    if (-not [string]::IsNullOrWhiteSpace($action)) { return $action.Trim() }
    return $DefaultAction
}

function Resolve-ItemAction {
    param([object]$Item, [string]$DefaultAction)
    $action = Get-ObjectField -InputObject $Item -Names @('Action', 'ActionName')
    if (-not [string]::IsNullOrWhiteSpace($action)) { return $action.Trim() }
    return $DefaultAction
}

function Get-ObjectPropertyRaw {
    param([object]$InputObject, [string[]]$Names)
    if ($null -eq $InputObject) { return $null }
    if ($InputObject -is [System.Collections.IDictionary]) {
        foreach ($name in $Names) {
            foreach ($key in $InputObject.Keys) {
                if ([string]::Equals([string]$key, $name, [System.StringComparison]::OrdinalIgnoreCase)) {
                    return $InputObject[$key]
                }
            }
        }
        return $null
    }
    foreach ($name in $Names) {
        $prop = $InputObject.PSObject.Properties[$name]
        if ($null -ne $prop) { return $prop.Value }
    }
    return $null
}

function Get-ObjectField {
    param([object]$InputObject, [string[]]$Names)
    $raw = Get-ObjectPropertyRaw -InputObject $InputObject -Names $Names
    if ($null -eq $raw) { return '' }
    return [string]$raw
}

function Format-CucmStepResult {
    param(
        [string]$StepName,
        [bool]$Success,
        [string]$Status,
        [int]$EventId,
        [string]$Severity,
        [string]$Message,
        [string]$Target = '',
        [hashtable]$Details = @{},
        [hashtable]$BeforeState = $null,
        [hashtable]$AfterState = $null,
        [string]$TechnicalError = $null
    )

    return @{
        PluginId       = 'Mod.CiscoCUCM'
        StepName       = $StepName
        Success        = $Success
        Status         = $Status
        EventId        = $EventId
        Severity       = $Severity
        Message        = $Message
        Target         = if ([string]::IsNullOrEmpty($Target)) { $null } else { $Target }
        Details        = $Details
        BeforeState    = $BeforeState
        AfterState     = $AfterState
        TechnicalError = $TechnicalError
    }
}

Export-ModuleMember -Function Get-PluginManifest, Test-PluginPreFlight, Invoke-PluginAction
