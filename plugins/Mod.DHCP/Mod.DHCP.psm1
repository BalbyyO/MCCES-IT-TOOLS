#Requires -Version 7.0
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-PluginManifest {
    <#
    .SYNOPSIS
        Declares DHCP diagnostics and dry-run-gated reservation/lease management actions.
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param()

    return @{
        Id                = 'Mod.DHCP'
        Name              = 'DHCP Diagnostics & Lease Manager'
        Version           = '2.0.1'
        Description       = 'Searches DHCP leases, inspects scope utilization & options (003/006/015/066/067/150), finds BAD_ADDRESS conflicts, and runs RBAC/dry-run-gated reservation and failover operations.'
        Author            = 'MCCES-IT-TOOLS'
        Category          = 'NetworkDiagnostics'
        RequiresElevation = $false
        RequiredRoles     = @('DhcpRead', 'DhcpWrite')
        Capabilities      = @('Read', 'WriteGated')
        SupportedActions  = @(
            'SearchLeases',
            'GetScopeDashboard',
            'FindBadAddresses',
            'ConvertLeaseToReservation',
            'CreateReservation',
            'RemoveReservation',
            'ClearLease',
            'InvokeFailoverReplication'
        )
    }
}

function Test-PluginPreFlight {
    <#
    .SYNOPSIS
        Performs read-only validation of DHCP server FQDN, scope/IP/MAC syntax, and proposed changes.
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

    $serverVal = Resolve-DhcpServerFqdn -Context $Context -Items $Items -Config $Config
    if (-not $serverVal.IsValid) {
        return , ([object[]]@(Format-DhcpStepResult -StepName 'PreFlight' -Success $false -Status 'FAILED' -EventId 7099 -Severity 'Error' -Message $serverVal.Message -Target $serverVal.Value))
    }

    $action = Resolve-RequestedAction -Context $Context -DefaultAction 'SearchLeases'
    $writeActions = @('ConvertLeaseToReservation', 'CreateReservation', 'RemoveReservation', 'ClearLease', 'InvokeFailoverReplication')
    $isWrite = $writeActions -contains $action

    if ($isWrite -and $null -ne $Items -and $Items.Count -gt 0) {
        $results = @()
        foreach ($item in $Items) {
            $check = Test-DhcpWriteItem -Action $action -Item $item
            if (-not $check.IsValid) {
                $results += Format-DhcpStepResult -StepName 'PreFlight' -Success $false -Status 'ValidationFailed' -EventId 7099 -Severity 'Error' -Message $check.Message -Target $check.Target
            }
            else {
                $results += Format-DhcpStepResult -StepName 'PreFlight' -Success $true -Status 'Ready' -EventId 7001 -Severity 'Info' -Message "Pre-flight ready for DHCP action '$action' on '$($serverVal.Value)' (Target: $($check.Target))." -Target $check.Target -AfterState $check.Preview
            }
        }
        return , ([object[]]$results)
    }

    return , ([object[]]@(Format-DhcpStepResult -StepName 'PreFlight' -Success $true -Status 'Ready' -EventId 7001 -Severity 'Info' -Message "DHCP Diagnostics ready for '$action' on server '$($serverVal.Value)'." -Target $serverVal.Value))
}

function Invoke-PluginAction {
    <#
    .SYNOPSIS
        Executes read-only DHCP queries or dry-run-gated reservation/lease/failover operations.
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

    $serverVal = Resolve-DhcpServerFqdn -Context $Context -Items $Items -Config $Config
    if (-not $serverVal.IsValid) {
        return , ([object[]]@(Format-DhcpStepResult -StepName 'InvokeAction' -Success $false -Status 'FAILED' -EventId 7099 -Severity 'Error' -Message $serverVal.Message -Target $serverVal.Value))
    }

    $action = if (-not [string]::IsNullOrWhiteSpace($ActionName)) {
        $ActionName.Trim()
    }
    else {
        Resolve-RequestedAction -Context $Context -DefaultAction 'SearchLeases'
    }

    $itemList = if ($null -eq $Items -or @($Items).Count -eq 0) { @([PSCustomObject]@{}) } else { @($Items) }
    $results = @()
    $cimSession = $null

    try {
        $cimSession = Connect-DhcpCimSession -ComputerName $serverVal.Value
        foreach ($item in $itemList) {
            switch ($action) {
                'SearchLeases' {
                    $results += Invoke-SearchLease -Item $item -DhcpServer $serverVal.Value -CimSession $cimSession
                }
                'GetScopeDashboard' {
                    $results += Invoke-GetScopeDashboard -Item $item -DhcpServer $serverVal.Value -CimSession $cimSession
                }
                'FindBadAddresses' {
                    $results += Invoke-FindBadAddress -Item $item -DhcpServer $serverVal.Value -CimSession $cimSession
                }
                'ConvertLeaseToReservation' {
                    $results += Invoke-ConvertLeaseToReservation -Item $item -Context $Context -DhcpServer $serverVal.Value -CimSession $cimSession
                }
                'CreateReservation' {
                    $results += Invoke-CreateReservation -Item $item -Context $Context -DhcpServer $serverVal.Value -CimSession $cimSession
                }
                'RemoveReservation' {
                    $results += Invoke-RemoveReservation -Item $item -Context $Context -DhcpServer $serverVal.Value -CimSession $cimSession
                }
                'ClearLease' {
                    $results += Invoke-ClearLease -Item $item -Context $Context -DhcpServer $serverVal.Value -CimSession $cimSession
                }
                'InvokeFailoverReplication' {
                    $results += Invoke-FailoverReplication -Item $item -Context $Context -DhcpServer $serverVal.Value -CimSession $cimSession
                }
                default {
                    $results += Format-DhcpStepResult -StepName $action -Success $false -Status 'UnsupportedAction' -EventId 7099 -Severity 'Error' -Message "Unsupported Mod.DHCP action '$action'."
                }
            }
        }
    }
    catch {
        $friendly = ConvertTo-FriendlyDhcpError -ErrorRecord $_ -Operation $action -Target $serverVal.Value
        $results += Format-DhcpStepResult -StepName $action -Success $false -Status 'FAILED' -EventId 7099 -Severity 'Error' -Message $friendly.Message -Target $serverVal.Value -TechnicalError $friendly.TechnicalError
    }
    finally {
        if ($null -ne $cimSession) {
            Remove-CimSession -CimSession $cimSession -ErrorAction SilentlyContinue
        }
    }

    return , ([object[]]$results)
}

function Invoke-SearchLease {
    param([object]$Item, [string]$DhcpServer, [object]$CimSession)

    $scopeId = (Get-ObjectField -InputObject $Item -Names @('ScopeId')).Trim()
    $query = (Get-ObjectField -InputObject $Item -Names @('Query', 'SearchText', 'HostName', 'MacAddress', 'IpAddress')).Trim()
    if ($query -notmatch '^[A-Za-z0-9._\-\*:%]{0,128}$') {
        return Format-DhcpStepResult -StepName 'SearchLeases' -Success $false -Status 'ValidationFailed' -EventId 7099 -Severity 'Error' -Message "DHCP search query contains disallowed characters (allowed: letters, digits, . _ - * : %; max 128)." -Target $query
    }
    $normalizedQueryMac = $query.Replace(':', '').Replace('-', '').Replace('.', '').ToUpperInvariant()

    $scopes = @(if (-not [string]::IsNullOrWhiteSpace($scopeId)) {
        if (-not (Test-SafeIpv4 -Value $scopeId)) {
            return Format-DhcpStepResult -StepName 'SearchLeases' -Success $false -Status 'ValidationFailed' -EventId 7099 -Severity 'Error' -Message "Invalid ScopeId '$scopeId'." -Target $scopeId
        }
        @($scopeId)
    }
    else {
        @(Get-DhcpServerv4Scope -CimSession $CimSession -ErrorAction Stop | ForEach-Object { [string](Get-ObjectField -InputObject $_ -Names @('ScopeId')) })
    })

    $matchedLeases = @()
    foreach ($sc in $scopes) {
        $leases = @(Get-DhcpServerv4Lease -ScopeId $sc -CimSession $CimSession -ErrorAction Stop)
        foreach ($lease in $leases) {
            $dto = ConvertTo-DhcpLeaseDto -Lease $lease -ScopeId $sc
            if (-not [string]::IsNullOrWhiteSpace($query)) {
                $leaseMacClean = $dto.ClientId.Replace('-', '').Replace(':', '').ToUpperInvariant()
                $hit = ($dto.IpAddress -like "*$query*") -or
                       ($dto.HostName -like "*$query*") -or
                       ($normalizedQueryMac.Length -ge 4 -and $leaseMacClean -like "*$normalizedQueryMac*") -or
                       ($dto.Description -like "*$query*")
                if (-not $hit) { continue }
            }
            $matchedLeases += $dto
        }
    }

    $matchedLeases = @($matchedLeases)
    return Format-DhcpStepResult -StepName 'SearchLeases' -Success $true -Status 'Completed' -EventId 7001 -Severity 'Info' -Message "Found $($matchedLeases.Count) DHCP lease(s) across $($scopes.Count) scope(s) on '$DhcpServer'." -Target $DhcpServer -AfterState @{
        DhcpServer = $DhcpServer
        ScopeCount = $scopes.Count
        MatchCount = $matchedLeases.Count
        Leases     = @($matchedLeases | Select-Object -First 500)
    } -Details @{
        dhcp_server = $DhcpServer
        match_count = $matchedLeases.Count
    }
}

function Invoke-GetScopeDashboard {
    param([object]$Item, [string]$DhcpServer, [object]$CimSession)

    $filterScope = (Get-ObjectField -InputObject $Item -Names @('ScopeId')).Trim()
    $scopes = @(Get-DhcpServerv4Scope -CimSession $CimSession -ErrorAction Stop)
    if (-not [string]::IsNullOrWhiteSpace($filterScope)) {
        $scopes = @($scopes | Where-Object { (Get-ObjectField -InputObject $_ -Names @('ScopeId')) -eq $filterScope })
    }

    $optionIdsOfInterest = @(3, 6, 15, 66, 67, 150)
    $scopeDtos = @()
    foreach ($sc in $scopes) {
        $scId = Get-ObjectField -InputObject $sc -Names @('ScopeId')
        $stats = $null
        try {
            $stats = Get-DhcpServerv4ScopeStatistics -ScopeId $scId -CimSession $CimSession -ErrorAction Stop
        }
        catch {
            $stats = $null
        }

        $optionsMap = @{}
        foreach ($optId in $optionIdsOfInterest) {
            try {
                $opt = Get-DhcpServerv4OptionValue -ScopeId $scId -OptionId $optId -CimSession $CimSession -ErrorAction Stop
                if ($null -ne $opt) {
                    $vals = Get-ObjectPropertyRaw -InputObject $opt -Names @('Value')
                    $optionsMap["$optId"] = (@($vals) -join ', ')
                }
            }
            catch {
                # Option may not be configured on this scope
                $null = $_
            }
        }

        $inUseRaw = if ($null -ne $stats) { Get-ObjectPropertyRaw -InputObject $stats -Names @('InUse') } else { 0 }
        $freeRaw = if ($null -ne $stats) { Get-ObjectPropertyRaw -InputObject $stats -Names @('Free') } else { 0 }
        $pctRaw = if ($null -ne $stats) { Get-ObjectPropertyRaw -InputObject $stats -Names @('PercentageInUse') } else { 0 }

        $scopeDtos += @{
            ScopeId         = $scId
            Name            = Get-ObjectField -InputObject $sc -Names @('Name')
            State           = Get-ObjectField -InputObject $sc -Names @('State')
            SubnetMask      = Get-ObjectField -InputObject $sc -Names @('SubnetMask')
            StartRange      = Get-ObjectField -InputObject $sc -Names @('StartRange')
            EndRange        = Get-ObjectField -InputObject $sc -Names @('EndRange')
            InUse           = if ($null -ne $inUseRaw) { [int]$inUseRaw } else { 0 }
            Free            = if ($null -ne $freeRaw) { [int]$freeRaw } else { 0 }
            PercentageInUse = if ($null -ne $pctRaw) { [Math]::Round([double]$pctRaw, 1) } else { 0.0 }
            Option003Router = if ($optionsMap.ContainsKey('3')) { $optionsMap['3'] } else { '' }
            Option006Dns    = if ($optionsMap.ContainsKey('6')) { $optionsMap['6'] } else { '' }
            Option015Domain = if ($optionsMap.ContainsKey('15')) { $optionsMap['15'] } else { '' }
            Option066Boot   = if ($optionsMap.ContainsKey('66')) { $optionsMap['66'] } else { '' }
            Option067File   = if ($optionsMap.ContainsKey('67')) { $optionsMap['67'] } else { '' }
            Option150Tftp   = if ($optionsMap.ContainsKey('150')) { $optionsMap['150'] } else { '' }
            Options         = $optionsMap
        }
    }

    return Format-DhcpStepResult -StepName 'GetScopeDashboard' -Success $true -Status 'Completed' -EventId 7002 -Severity 'Info' -Message "Loaded $($scopeDtos.Count) DHCP scope(s) and key options (003/006/015/066/067/150) from '$DhcpServer'." -Target $DhcpServer -AfterState @{
        DhcpServer = $DhcpServer
        ScopeCount = $scopeDtos.Count
        Scopes     = $scopeDtos
    } -Details @{
        dhcp_server = $DhcpServer
        scope_count = $scopeDtos.Count
    }
}

function Invoke-FindBadAddress {
    param([object]$Item, [string]$DhcpServer, [object]$CimSession)

    $filterScope = (Get-ObjectField -InputObject $Item -Names @('ScopeId')).Trim()
    $scopes = @(if (-not [string]::IsNullOrWhiteSpace($filterScope)) {
        @($filterScope)
    }
    else {
        @(Get-DhcpServerv4Scope -CimSession $CimSession -ErrorAction Stop | ForEach-Object { [string](Get-ObjectField -InputObject $_ -Names @('ScopeId')) })
    })

    $bad = @()
    foreach ($sc in $scopes) {
        $leases = @(Get-DhcpServerv4Lease -ScopeId $sc -BadLeases -CimSession $CimSession -ErrorAction Stop)
        foreach ($lease in $leases) {
            $bad += ConvertTo-DhcpLeaseDto -Lease $lease -ScopeId $sc
        }
    }

    return Format-DhcpStepResult -StepName 'FindBadAddresses' -Success $true -Status 'Completed' -EventId 7003 -Severity $(if ($bad.Count -gt 0) { 'Warning' } else { 'Info' }) -Message "BAD_ADDRESS scan on '$DhcpServer' found $($bad.Count) conflicted lease(s)." -Target $DhcpServer -AfterState @{
        DhcpServer      = $DhcpServer
        BadAddressCount = $bad.Count
        BadAddresses    = $bad
    } -Details @{
        dhcp_server       = $DhcpServer
        bad_address_count = $bad.Count
    }
}

function Invoke-ConvertLeaseToReservation {
    param([object]$Item, [object]$Context, [string]$DhcpServer, [object]$CimSession)

    $check = Test-DhcpWriteItem -Action 'ConvertLeaseToReservation' -Item $Item
    if (-not $check.IsValid) {
        return Format-DhcpStepResult -StepName 'ConvertLeaseToReservation' -Success $false -Status 'ValidationFailed' -EventId 7099 -Severity 'Error' -Message $check.Message -Target $check.Target
    }

    $ip = $check.Preview.IpAddress
    $scopeId = $check.Preview.ScopeId
    $existing = Get-DhcpServerv4Lease -IPAddress $ip -CimSession $CimSession -ErrorAction Stop
    $null = Add-DhcpServerv4Reservation -ScopeId $scopeId -IPAddress $ip -ClientId $check.Preview.ClientId -Name $check.Preview.Name -Description (Build-DhcpAuditDescription -Context $Context -Note $check.Preview.Description) -CimSession $CimSession -Confirm:$false -ErrorAction Stop

    return Format-DhcpStepResult -StepName 'ConvertLeaseToReservation' -Success $true -Status 'Completed' -EventId 7010 -Severity 'Security' -Message "Converted lease '$ip' ($($check.Preview.ClientId)) to reservation in scope '$scopeId'." -Target $ip -BeforeState @{
        IpAddress    = $ip
        AddressState = if ($null -ne $existing) { Get-ObjectField -InputObject $existing -Names @('AddressState') } else { 'Active' }
    } -AfterState $check.Preview -Details @{
        dhcp_server = $DhcpServer
        scope_id    = $scopeId
        ip_address  = $ip
        client_id   = $check.Preview.ClientId
    }
}

function Invoke-CreateReservation {
    param([object]$Item, [object]$Context, [string]$DhcpServer, [object]$CimSession)

    $check = Test-DhcpWriteItem -Action 'CreateReservation' -Item $Item
    if (-not $check.IsValid) {
        return Format-DhcpStepResult -StepName 'CreateReservation' -Success $false -Status 'ValidationFailed' -EventId 7099 -Severity 'Error' -Message $check.Message -Target $check.Target
    }

    $desc = Build-DhcpAuditDescription -Context $Context -Note $check.Preview.Description
    $null = Add-DhcpServerv4Reservation -ScopeId $check.Preview.ScopeId -IPAddress $check.Preview.IpAddress -ClientId $check.Preview.ClientId -Name $check.Preview.Name -Description $desc -CimSession $CimSession -Confirm:$false -ErrorAction Stop

    return Format-DhcpStepResult -StepName 'CreateReservation' -Success $true -Status 'Completed' -EventId 7011 -Severity 'Security' -Message "Created DHCP reservation '$($check.Preview.IpAddress)' for '$($check.Preview.Name)' ($($check.Preview.ClientId))." -Target $check.Preview.IpAddress -AfterState $check.Preview -Details @{
        dhcp_server = $DhcpServer
        scope_id    = $check.Preview.ScopeId
        ip_address  = $check.Preview.IpAddress
        client_id   = $check.Preview.ClientId
    }
}

function Invoke-RemoveReservation {
    param([object]$Item, [object]$Context, [string]$DhcpServer, [object]$CimSession)

    $check = Test-DhcpWriteItem -Action 'RemoveReservation' -Item $Item
    if (-not $check.IsValid) {
        return Format-DhcpStepResult -StepName 'RemoveReservation' -Success $false -Status 'ValidationFailed' -EventId 7099 -Severity 'Error' -Message $check.Message -Target $check.Target
    }

    $ip = $check.Preview.IpAddress
    $null = Remove-DhcpServerv4Reservation -IPAddress $ip -CimSession $CimSession -Confirm:$false -ErrorAction Stop

    return Format-DhcpStepResult -StepName 'RemoveReservation' -Success $true -Status 'Completed' -EventId 7012 -Severity 'Security' -Message "Removed DHCP reservation for '$ip' (By: $(Get-ObjectField -InputObject $Context -Names @('InitiatorUpn')))." -Target $ip -BeforeState @{
        IpAddress = $ip
        ScopeId   = $check.Preview.ScopeId
    } -AfterState @{
        Removed = $true
    } -Details @{
        dhcp_server = $DhcpServer
        ip_address  = $ip
    }
}

function Invoke-ClearLease {
    param([object]$Item, [object]$Context, [string]$DhcpServer, [object]$CimSession)

    $check = Test-DhcpWriteItem -Action 'ClearLease' -Item $Item
    if (-not $check.IsValid) {
        return Format-DhcpStepResult -StepName 'ClearLease' -Success $false -Status 'ValidationFailed' -EventId 7099 -Severity 'Error' -Message $check.Message -Target $check.Target
    }

    $ip = $check.Preview.IpAddress
    $null = Remove-DhcpServerv4Lease -IPAddress $ip -CimSession $CimSession -Confirm:$false -ErrorAction Stop

    return Format-DhcpStepResult -StepName 'ClearLease' -Success $true -Status 'Completed' -EventId 7013 -Severity 'Security' -Message "Cleared DHCP lease for '$ip' (By: $(Get-ObjectField -InputObject $Context -Names @('InitiatorUpn')))." -Target $ip -BeforeState @{
        IpAddress = $ip
        ScopeId   = $check.Preview.ScopeId
    } -AfterState @{
        Cleared = $true
    } -Details @{
        dhcp_server = $DhcpServer
        ip_address  = $ip
    }
}

function Invoke-FailoverReplication {
    param([object]$Item, [object]$Context, [string]$DhcpServer, [object]$CimSession)

    $scopeId = (Get-ObjectField -InputObject $Item -Names @('ScopeId')).Trim()
    $params = @{
        CimSession  = $CimSession
        Force       = $true
        Confirm     = $false
        ErrorAction = 'Stop'
    }
    if (-not [string]::IsNullOrWhiteSpace($scopeId)) {
        if (-not (Test-SafeIpv4 -Value $scopeId)) {
            return Format-DhcpStepResult -StepName 'InvokeFailoverReplication' -Success $false -Status 'ValidationFailed' -EventId 7099 -Severity 'Error' -Message "Invalid ScopeId '$scopeId'." -Target $scopeId
        }
        $params['ScopeId'] = $scopeId
    }
    $null = Invoke-DhcpServerv4FailoverReplication @params

    return Format-DhcpStepResult -StepName 'InvokeFailoverReplication' -Success $true -Status 'Completed' -EventId 7014 -Severity 'Security' -Message "Triggered DHCP failover replication on '$DhcpServer' (By: $(Get-ObjectField -InputObject $Context -Names @('InitiatorUpn')))." -Target $DhcpServer -AfterState @{
        DhcpServer = $DhcpServer
        ScopeId    = $scopeId
        Replicated = $true
    } -Details @{
        dhcp_server = $DhcpServer
        scope_id    = $scopeId
    }
}

function Test-DhcpWriteItem {
    param([string]$Action, [object]$Item)

    $ip = (Get-ObjectField -InputObject $Item -Names @('IpAddress', 'IPAddress')).Trim()
    $scopeId = (Get-ObjectField -InputObject $Item -Names @('ScopeId')).Trim()
    $rawMac = (Get-ObjectField -InputObject $Item -Names @('ClientId', 'MacAddress')).Trim()
    $name = (Get-ObjectField -InputObject $Item -Names @('Name', 'HostName')).Trim()
    $desc = (Get-ObjectField -InputObject $Item -Names @('Description')).Trim()

    if ($Action -eq 'InvokeFailoverReplication') {
        if (-not [string]::IsNullOrWhiteSpace($scopeId) -and -not (Test-SafeIpv4 -Value $scopeId)) {
            return @{ IsValid = $false; Target = $scopeId; Message = "Invalid ScopeId '$scopeId'." }
        }
        return @{ IsValid = $true; Target = if ($scopeId) { $scopeId } else { 'AllFailoverScopes' }; Preview = @{ ScopeId = $scopeId } }
    }

    if (-not (Test-SafeIpv4 -Value $ip)) {
        return @{ IsValid = $false; Target = $ip; Message = "A valid IPv4 address is required for '$Action' (got '$ip')." }
    }

    if ($Action -in @('ConvertLeaseToReservation', 'CreateReservation')) {
        if (-not (Test-SafeIpv4 -Value $scopeId)) {
            return @{ IsValid = $false; Target = $scopeId; Message = "A valid ScopeId is required for '$Action' (got '$scopeId')." }
        }
        $normMac = ConvertTo-NormalizedDhcpClientId -RawMac $rawMac
        if ([string]::IsNullOrWhiteSpace($normMac)) {
            return @{ IsValid = $false; Target = $rawMac; Message = "A valid 12-hex-digit MAC/ClientId is required for '$Action' (got '$rawMac')." }
        }
        if ([string]::IsNullOrWhiteSpace($name)) {
            $name = "RES-$($ip.Replace('.', '-'))"
        }
        return @{
            IsValid = $true
            Target  = $ip
            Preview = @{
                ScopeId     = $scopeId
                IpAddress   = $ip
                ClientId    = $normMac
                Name        = $name
                Description = $desc
            }
        }
    }

    return @{
        IsValid = $true
        Target  = $ip
        Preview = @{
            ScopeId   = $scopeId
            IpAddress = $ip
        }
    }
}

function ConvertTo-DhcpLeaseDto {
    param([object]$Lease, [string]$ScopeId)
    $expRaw = Get-ObjectPropertyRaw -InputObject $Lease -Names @('LeaseExpiryTime')
    $expIso = if ($expRaw -is [datetime]) { $expRaw.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ') } else { [string]$expRaw }
    return @{
        ScopeId         = $ScopeId
        IpAddress       = Get-ObjectField -InputObject $Lease -Names @('IPAddress')
        ClientId        = Get-ObjectField -InputObject $Lease -Names @('ClientId')
        HostName        = Get-ObjectField -InputObject $Lease -Names @('HostName')
        AddressState    = Get-ObjectField -InputObject $Lease -Names @('AddressState')
        LeaseExpiryTime = $expIso
        Description     = Get-ObjectField -InputObject $Lease -Names @('Description')
    }
}

function ConvertTo-NormalizedDhcpClientId {
    param([string]$RawMac)
    if ([string]::IsNullOrWhiteSpace($RawMac)) { return '' }
    $hex = ($RawMac -replace '[^0-9A-Fa-f]', '').ToUpperInvariant()
    if ($hex.Length -ne 12) { return '' }
    return ($hex -replace '(..)(?!$)', '$1-').TrimEnd('-')
}

function Build-DhcpAuditDescription {
    param([object]$Context, [string]$Note)
    $initiator = Get-ObjectField -InputObject $Context -Names @('InitiatorUpn', 'OperatorSam')
    $stamp = [DateTimeOffset]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ')
    $base = if ([string]::IsNullOrWhiteSpace($Note)) { "Managed by MCCES-IT-TOOLS" } else { $Note }
    return "$base [By=$initiator; UTC=$stamp]"
}

function Test-SafeIpv4 {
    param([string]$Value)
    if ([string]::IsNullOrWhiteSpace($Value)) { return $false }
    $ipObj = $null
    if (-not [System.Net.IPAddress]::TryParse($Value, [ref]$ipObj)) { return $false }
    return ($ipObj.AddressFamily -eq [System.Net.Sockets.AddressFamily]::InterNetwork)
}

function Connect-DhcpCimSession {
    param([string]$ComputerName)
    $sessionOption = New-CimSessionOption -Protocol Wsman
    return New-CimSession -ComputerName $ComputerName -Authentication Kerberos -SessionOption $sessionOption -OperationTimeoutSec 15 -ErrorAction Stop
}

function Resolve-DhcpServerFqdn {
    param([object]$Context, [object[]]$Items, [object]$Config)

    $candidate = ''
    if ($null -ne $Items -and @($Items).Count -gt 0) {
        $candidate = (Get-ObjectField -InputObject (@($Items)[0]) -Names @('DhcpServer', 'ServerFqdn', 'Server')).Trim()
    }
    if ([string]::IsNullOrWhiteSpace($candidate) -and $null -ne $Config) {
        $envObj = Get-ObjectPropertyRaw -InputObject $Config -Names @('Environment', 'environment')
        if ($null -ne $envObj) {
            $list = Get-ObjectPropertyRaw -InputObject $envObj -Names @('DhcpServers', 'dhcpServers')
            if ($null -ne $list) {
                $first = @($list) | Select-Object -First 1
                if ($null -ne $first) { $candidate = ([string]$first).Trim() }
            }
        }
    }
    if ([string]::IsNullOrWhiteSpace($candidate)) {
        $candidate = (Get-ObjectField -InputObject $Context -Names @('PinnedDcFqdn')).Trim()
    }

    if (-not (Test-SafeEndpointFqdn -Candidate $candidate)) {
        return @{ IsValid = $false; Value = $candidate; Message = "DHCP server FQDN '$candidate' is missing, an IP/loopback literal, or invalid." }
    }

    return @{ IsValid = $true; Value = $candidate }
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

function Resolve-RequestedAction {
    param([object]$Context, [string]$DefaultAction)
    $action = Get-ObjectField -InputObject $Context -Names @('ActionName')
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

function ConvertTo-FriendlyDhcpError {
    param([System.Management.Automation.ErrorRecord]$ErrorRecord, [string]$Operation, [string]$Target)
    $raw = if ($null -ne $ErrorRecord.Exception) { $ErrorRecord.Exception.Message } else { [string]$ErrorRecord }
    return @{
        Message        = "DHCP operation '$Operation' failed on '$Target': $raw"
        TechnicalError = $raw
    }
}

function Format-DhcpStepResult {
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
        PluginId         = 'Mod.DHCP'
        StepName         = $StepName
        Success          = $Success
        Status           = $Status
        EventId          = $EventId
        Severity         = $Severity
        Message          = $Message
        Target           = if ([string]::IsNullOrEmpty($Target)) { $null } else { $Target }
        Details          = $Details
        BeforeState      = $BeforeState
        AfterState       = $AfterState
        TransientSecrets = $null
        TechnicalError   = $TechnicalError
    }
}

Export-ModuleMember -Function Get-PluginManifest, Test-PluginPreFlight, Invoke-PluginAction
