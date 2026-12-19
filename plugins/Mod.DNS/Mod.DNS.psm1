#Requires -Version 7.0
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-PluginManifest {
    <#
    .SYNOPSIS
        Declares strictly Read-Only DNS Explorer & Hygiene Scanner capabilities for MCCES-IT-TOOLS.
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param()

    return @{
        Id                = 'Mod.DNS'
        Name              = 'DNS Explorer & Hygiene Scanner (Read-Only)'
        Version           = '2.0.1'
        Description       = 'Searches DNS records (A/AAAA/PTR/CNAME/SRV/TXT), detects PTR mismatches, duplicate IPs, stale timestamps, and AD computer orphans over Kerberos WSMan.'
        Author            = 'MCCES-IT-TOOLS'
        Category          = 'NetworkDiagnostics'
        RequiresElevation = $false
        RequiredRoles     = @('DnsExplorer')
        Capabilities      = @('ReadOnly')
        SupportedActions  = @(
            'SearchRecords',
            'DetectPtrMismatch',
            'ScanDuplicateIps',
            'FindStaleRecords',
            'CrossCheckAdOrphans'
        )
    }
}

function Test-PluginPreFlight {
    <#
    .SYNOPSIS
        Validates DNS server endpoint FQDN and query parameters (strictly read-only).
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

    $serverVal = Resolve-DnsServerFqdn -Context $Context -Items $Items -Config $Config
    if (-not $serverVal.IsValid) {
        return , ([object[]]@(Format-DnsStepResult -StepName 'PreFlight' -Success $false -Status 'FAILED' -EventId 6099 -Severity 'Error' -Message $serverVal.Message -Target $serverVal.Value))
    }

    $action = Resolve-RequestedAction -Context $Context -DefaultAction 'SearchRecords'
    return , ([object[]]@(Format-DnsStepResult -StepName 'PreFlight' -Success $true -Status 'Ready' -EventId 6001 -Severity 'Info' -Message "DNS Explorer (Read-Only) ready for '$action' against server '$($serverVal.Value)'." -Target $serverVal.Value))
}

function Invoke-PluginAction {
    <#
    .SYNOPSIS
        Executes read-only DNS exploration and hygiene scan actions.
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

    $serverVal = Resolve-DnsServerFqdn -Context $Context -Items $Items -Config $Config
    if (-not $serverVal.IsValid) {
        return , ([object[]]@(Format-DnsStepResult -StepName 'InvokeAction' -Success $false -Status 'FAILED' -EventId 6099 -Severity 'Error' -Message $serverVal.Message -Target $serverVal.Value))
    }

    $action = if (-not [string]::IsNullOrWhiteSpace($ActionName)) {
        $ActionName.Trim()
    }
    else {
        Resolve-RequestedAction -Context $Context -DefaultAction 'SearchRecords'
    }

    $itemList = if ($null -eq $Items -or @($Items).Count -eq 0) { @([PSCustomObject]@{}) } else { @($Items) }
    $results = @()

    $cimSession = $null
    try {
        $cimSession = Connect-DnsCimSession -ComputerName $serverVal.Value
        foreach ($item in $itemList) {
            switch ($action) {
                'SearchRecords' {
                    $results += Invoke-SearchRecord -Item $item -DnsServer $serverVal.Value -CimSession $cimSession
                }
                'DetectPtrMismatch' {
                    $results += Invoke-DetectPtrMismatch -Item $item -DnsServer $serverVal.Value -CimSession $cimSession
                }
                'ScanDuplicateIps' {
                    $results += Invoke-ScanDuplicateIp -Item $item -DnsServer $serverVal.Value -CimSession $cimSession
                }
                'FindStaleRecords' {
                    $results += Invoke-FindStaleRecord -Item $item -DnsServer $serverVal.Value -CimSession $cimSession
                }
                'CrossCheckAdOrphans' {
                    $results += Invoke-CrossCheckAdOrphan -Item $item -Context $Context -DnsServer $serverVal.Value -CimSession $cimSession
                }
                default {
                    $results += Format-DnsStepResult -StepName $action -Success $false -Status 'UnsupportedAction' -EventId 6099 -Severity 'Error' -Message "Unsupported Mod.DNS action '$action'. Mod.DNS is strictly Read-Only."
                }
            }
        }
    }
    catch {
        $friendly = ConvertTo-FriendlyDnsError -ErrorRecord $_ -Operation $action -Target $serverVal.Value
        $results += Format-DnsStepResult -StepName $action -Success $false -Status 'FAILED' -EventId 6099 -Severity 'Error' -Message $friendly.Message -Target $serverVal.Value -TechnicalError $friendly.TechnicalError
    }
    finally {
        if ($null -ne $cimSession) {
            Remove-CimSession -CimSession $cimSession -ErrorAction SilentlyContinue
        }
    }

    return , ([object[]]$results)
}

function Invoke-SearchRecord {
    param([object]$Item, [string]$DnsServer, [object]$CimSession)

    $zoneName = (Get-ObjectField -InputObject $Item -Names @('ZoneName', 'Zone')).Trim()
    $query = (Get-ObjectField -InputObject $Item -Names @('Query', 'HostName', 'SearchText')).Trim()
    $rrType = (Get-ObjectField -InputObject $Item -Names @('RecordType', 'RRType')).Trim().ToUpperInvariant()
    if ([string]::IsNullOrWhiteSpace($rrType)) { $rrType = 'ALL' }

    $allowedTypes = @('ALL', 'A', 'AAAA', 'PTR', 'CNAME', 'SRV', 'TXT', 'MX', 'NS')
    if ($allowedTypes -notcontains $rrType) {
        return Format-DnsStepResult -StepName 'SearchRecords' -Success $false -Status 'ValidationFailed' -EventId 6099 -Severity 'Error' -Message "Unsupported DNS record type '$rrType'." -Target $rrType
    }

    if ($query -notmatch '^[A-Za-z0-9._\-\*:%]{0,128}$') {
        return Format-DnsStepResult -StepName 'SearchRecords' -Success $false -Status 'ValidationFailed' -EventId 6099 -Severity 'Error' -Message "DNS search query contains disallowed characters (allowed: letters, digits, . _ - * : %; max 128)." -Target $query
    }

    if (-not [string]::IsNullOrWhiteSpace($zoneName) -and -not (Test-SafeZoneName -ZoneName $zoneName)) {
        return Format-DnsStepResult -StepName 'SearchRecords' -Success $false -Status 'ValidationFailed' -EventId 6099 -Severity 'Error' -Message "Invalid DNS zone name '$zoneName'." -Target $zoneName
    }

    $zones = @(if (-not [string]::IsNullOrWhiteSpace($zoneName)) {
        @($zoneName)
    }
    else {
        @(Get-DnsServerZone -CimSession $CimSession -ErrorAction Stop | Where-Object {
            $zName = Get-ObjectField -InputObject $_ -Names @('ZoneName')
            $zName -and -not $zName.StartsWith('TrustAnchors', [System.StringComparison]::OrdinalIgnoreCase)
        } | ForEach-Object { Get-ObjectField -InputObject $_ -Names @('ZoneName') })
    })

    $records = @()
    foreach ($z in $zones) {
        $params = @{
            ZoneName    = $z
            CimSession  = $CimSession
            ErrorAction = 'Stop'
        }
        if ($rrType -ne 'ALL') {
            $params['RRType'] = $rrType
        }
        $zoneRecords = @(Get-DnsServerResourceRecord @params)
        foreach ($rr in $zoneRecords) {
            $dto = ConvertTo-DnsRecordDto -Record $rr -ZoneName $z
            if ($null -eq $dto) { continue }
            if (-not [string]::IsNullOrWhiteSpace($query)) {
                $matched = ($dto.HostName -like "*$query*") -or ($dto.RecordData -like "*$query*") -or ($dto.ZoneName -like "*$query*")
                if (-not $matched) { continue }
            }
            $records += $dto
        }
    }

    $capped = @($records | Select-Object -First 500)
    return Format-DnsStepResult -StepName 'SearchRecords' -Success $true -Status 'Completed' -EventId 6001 -Severity 'Info' -Message "Found $($records.Count) DNS record(s) across $($zones.Count) zone(s) on '$DnsServer'." -Target $DnsServer -AfterState @{
        DnsServer   = $DnsServer
        TotalCount  = $records.Count
        Returned    = $capped.Count
        Zones       = @($zones)
        Records     = $capped
    } -Details @{
        dns_server  = $DnsServer
        zone_count  = $zones.Count
        match_count = $records.Count
        rr_type     = $rrType
    }
}

function Invoke-DetectPtrMismatch {
    param([object]$Item, [string]$DnsServer, [object]$CimSession)

    $zoneName = (Get-ObjectField -InputObject $Item -Names @('ZoneName', 'Zone')).Trim()
    if ([string]::IsNullOrWhiteSpace($zoneName) -or -not (Test-SafeZoneName -ZoneName $zoneName)) {
        return Format-DnsStepResult -StepName 'DetectPtrMismatch' -Success $false -Status 'ValidationFailed' -EventId 6099 -Severity 'Error' -Message "A valid forward ZoneName is required for PTR mismatch detection (got '$zoneName')." -Target $zoneName
    }

    $aRecords = @(Get-DnsServerResourceRecord -ZoneName $zoneName -RRType 'A' -CimSession $CimSession -ErrorAction Stop)
    $allZones = @(Get-DnsServerZone -CimSession $CimSession -ErrorAction Stop)
    $reverseZones = @($allZones | Where-Object {
        $isRev = Get-ObjectPropertyRaw -InputObject $_ -Names @('IsReverseLookupZone')
        ($isRev -eq $true) -or ((Get-ObjectField -InputObject $_ -Names @('ZoneName')) -like '*.in-addr.arpa')
    })

    $ptrByIp = @{}
    foreach ($rz in $reverseZones) {
        $rzName = Get-ObjectField -InputObject $rz -Names @('ZoneName')
        $ptrs = @(Get-DnsServerResourceRecord -ZoneName $rzName -RRType 'PTR' -CimSession $CimSession -ErrorAction Stop)
        foreach ($ptr in $ptrs) {
            $ip = Resolve-Ipv4FromPtr -HostName (Get-ObjectField -InputObject $ptr -Names @('HostName')) -ReverseZoneName $rzName
            $ptrHost = Get-ObjectField -InputObject (Get-ObjectPropertyRaw -InputObject $ptr -Names @('RecordData')) -Names @('PtrDomainName')
            if (-not [string]::IsNullOrWhiteSpace($ip) -and -not [string]::IsNullOrWhiteSpace($ptrHost)) {
                $cleanPtr = $ptrHost.TrimEnd('.')
                if (-not $ptrByIp.ContainsKey($ip)) {
                    $ptrByIp[$ip] = @()
                }
                $ptrByIp[$ip] = @($ptrByIp[$ip]) + $cleanPtr
            }
        }
    }

    $mismatches = @()
    foreach ($rec in $aRecords) {
        $dto = ConvertTo-DnsRecordDto -Record $rec -ZoneName $zoneName
        if ($null -eq $dto -or $dto.HostName -eq '@' -or [string]::IsNullOrWhiteSpace($dto.RecordData)) { continue }
        $expectedFqdn = "$($dto.HostName).$zoneName".TrimEnd('.')
        $ptrTargets = @(if ($ptrByIp.ContainsKey($dto.RecordData)) { @($ptrByIp[$dto.RecordData]) } else { @() })

        if ($ptrTargets.Count -eq 0) {
            $mismatches += @{
                HostName     = $dto.HostName
                ExpectedFqdn = $expectedFqdn
                IpAddress    = $dto.RecordData
                PtrTargets   = @()
                Issue        = 'MissingPtr'
            }
        }
        elseif (-not ($ptrTargets | Where-Object { $_ -ieq $expectedFqdn })) {
            $mismatches += @{
                HostName     = $dto.HostName
                ExpectedFqdn = $expectedFqdn
                IpAddress    = $dto.RecordData
                PtrTargets   = $ptrTargets
                Issue        = 'PtrMismatch'
            }
        }
    }

    return Format-DnsStepResult -StepName 'DetectPtrMismatch' -Success $true -Status 'Completed' -EventId 6002 -Severity $(if ($mismatches.Count -gt 0) { 'Warning' } else { 'Info' }) -Message "PTR check for '$zoneName' found $($mismatches.Count) mismatch/missing PTR record(s)." -Target $zoneName -AfterState @{
        DnsServer     = $DnsServer
        ZoneName      = $zoneName
        CheckedCount  = $aRecords.Count
        MismatchCount = $mismatches.Count
        Mismatches    = $mismatches
    } -Details @{
        dns_server     = $DnsServer
        zone_name      = $zoneName
        mismatch_count = $mismatches.Count
    }
}

function Invoke-ScanDuplicateIp {
    param([object]$Item, [string]$DnsServer, [object]$CimSession)

    $zoneName = (Get-ObjectField -InputObject $Item -Names @('ZoneName', 'Zone')).Trim()
    if ([string]::IsNullOrWhiteSpace($zoneName) -or -not (Test-SafeZoneName -ZoneName $zoneName)) {
        return Format-DnsStepResult -StepName 'ScanDuplicateIps' -Success $false -Status 'ValidationFailed' -EventId 6099 -Severity 'Error' -Message "A valid ZoneName is required for duplicate IP scanning (got '$zoneName')." -Target $zoneName
    }

    $aRecords = @(Get-DnsServerResourceRecord -ZoneName $zoneName -RRType 'A' -CimSession $CimSession -ErrorAction Stop)
    $byIp = @{}
    foreach ($rec in $aRecords) {
        $dto = ConvertTo-DnsRecordDto -Record $rec -ZoneName $zoneName
        if ($null -eq $dto -or $dto.HostName -eq '@' -or [string]::IsNullOrWhiteSpace($dto.RecordData)) { continue }
        if (-not $byIp.ContainsKey($dto.RecordData)) {
            $byIp[$dto.RecordData] = @()
        }
        $byIp[$dto.RecordData] += $dto.HostName
    }

    $duplicates = @()
    foreach ($ip in ($byIp.Keys | Sort-Object)) {
        $hosts = @($byIp[$ip] | Sort-Object -Unique)
        if ($hosts.Count -gt 1) {
            $duplicates += @{
                IpAddress = $ip
                HostNames = $hosts
                Count     = $hosts.Count
            }
        }
    }

    return Format-DnsStepResult -StepName 'ScanDuplicateIps' -Success $true -Status 'Completed' -EventId 6003 -Severity $(if ($duplicates.Count -gt 0) { 'Warning' } else { 'Info' }) -Message "Duplicate IP scan for '$zoneName' found $($duplicates.Count) shared IP address(es)." -Target $zoneName -AfterState @{
        DnsServer      = $DnsServer
        ZoneName       = $zoneName
        DuplicateCount = $duplicates.Count
        Duplicates     = $duplicates
    } -Details @{
        dns_server      = $DnsServer
        zone_name       = $zoneName
        duplicate_count = $duplicates.Count
    }
}

function Invoke-FindStaleRecord {
    param([object]$Item, [string]$DnsServer, [object]$CimSession)

    $zoneName = (Get-ObjectField -InputObject $Item -Names @('ZoneName', 'Zone')).Trim()
    if ([string]::IsNullOrWhiteSpace($zoneName) -or -not (Test-SafeZoneName -ZoneName $zoneName)) {
        return Format-DnsStepResult -StepName 'FindStaleRecords' -Success $false -Status 'ValidationFailed' -EventId 6099 -Severity 'Error' -Message "A valid ZoneName is required for stale record scanning (got '$zoneName')." -Target $zoneName
    }

    $staleDaysRaw = Get-ObjectPropertyRaw -InputObject $Item -Names @('StaleDays', 'DaysThreshold')
    $staleDays = if ($null -ne $staleDaysRaw -and [int]$staleDaysRaw -gt 0) { [int]$staleDaysRaw } else { 30 }
    $cutoff = [DateTime]::UtcNow.AddDays(-$staleDays)

    $aRecords = @(Get-DnsServerResourceRecord -ZoneName $zoneName -RRType 'A' -CimSession $CimSession -ErrorAction Stop)
    $stale = @()
    foreach ($rec in $aRecords) {
        $dto = ConvertTo-DnsRecordDto -Record $rec -ZoneName $zoneName
        if ($null -eq $dto -or $dto.IsStatic -or [string]::IsNullOrWhiteSpace($dto.TimestampUtc)) { continue }
        $parsedTs = [DateTime]::MinValue
        if ([DateTime]::TryParse($dto.TimestampUtc, [ref]$parsedTs)) {
            $utcTs = $parsedTs.ToUniversalTime()
            if ($utcTs -lt $cutoff) {
                $stale += @{
                    HostName     = $dto.HostName
                    IpAddress    = $dto.RecordData
                    TimestampUtc = $dto.TimestampUtc
                    AgeDays      = [int][Math]::Floor(([DateTime]::UtcNow - $utcTs).TotalDays)
                }
            }
        }
    }

    return Format-DnsStepResult -StepName 'FindStaleRecords' -Success $true -Status 'Completed' -EventId 6004 -Severity $(if ($stale.Count -gt 0) { 'Warning' } else { 'Info' }) -Message "Stale DNS scan for '$zoneName' (>$staleDays days) found $($stale.Count) dynamic record(s)." -Target $zoneName -AfterState @{
        DnsServer  = $DnsServer
        ZoneName   = $zoneName
        StaleDays  = $staleDays
        StaleCount = $stale.Count
        Records    = $stale
    } -Details @{
        dns_server  = $DnsServer
        zone_name   = $zoneName
        stale_days  = $staleDays
        stale_count = $stale.Count
    }
}

function Invoke-CrossCheckAdOrphan {
    param([object]$Item, [object]$Context, [string]$DnsServer, [object]$CimSession)

    $zoneName = (Get-ObjectField -InputObject $Item -Names @('ZoneName', 'Zone')).Trim()
    if ([string]::IsNullOrWhiteSpace($zoneName) -or -not (Test-SafeZoneName -ZoneName $zoneName)) {
        return Format-DnsStepResult -StepName 'CrossCheckAdOrphans' -Success $false -Status 'ValidationFailed' -EventId 6099 -Severity 'Error' -Message "A valid ZoneName is required for AD orphan cross-check (got '$zoneName')." -Target $zoneName
    }

    $pinnedDc = (Get-ObjectField -InputObject $Context -Names @('PinnedDcFqdn')).Trim()
    if (-not (Test-SafeEndpointFqdn -Candidate $pinnedDc)) {
        return Format-DnsStepResult -StepName 'CrossCheckAdOrphans' -Success $false -Status 'ValidationFailed' -EventId 6099 -Severity 'Error' -Message "Context.PinnedDcFqdn '$pinnedDc' is required for AD orphan cross-check." -Target $pinnedDc
    }

    $aRecords = @(Get-DnsServerResourceRecord -ZoneName $zoneName -RRType 'A' -CimSession $CimSession -ErrorAction Stop)
    $adComputers = @(Get-ADComputer -Filter * -Server $pinnedDc -Properties 'Name', 'DNSHostName', 'Enabled' -ErrorAction Stop)
    $adNames = @{}
    foreach ($comp in $adComputers) {
        $n = (Get-ObjectField -InputObject $comp -Names @('Name')).ToUpperInvariant()
        if ($n) { $adNames[$n] = (Get-ObjectPropertyRaw -InputObject $comp -Names @('Enabled')) -ne $false }
    }

    $orphans = @()
    foreach ($rec in $aRecords) {
        $dto = ConvertTo-DnsRecordDto -Record $rec -ZoneName $zoneName
        if ($null -eq $dto -or $dto.HostName -eq '@' -or $dto.HostName -eq 'DomainDnsZones' -or $dto.HostName -eq 'ForestDnsZones') { continue }
        $shortName = ($dto.HostName -split '\.')[0].ToUpperInvariant()
        if (-not $adNames.ContainsKey($shortName)) {
            $orphans += @{
                HostName     = $dto.HostName
                IpAddress    = $dto.RecordData
                TimestampUtc = $dto.TimestampUtc
                Reason       = 'NoAdComputerObject'
            }
        }
        elseif ($adNames[$shortName] -eq $false) {
            $orphans += @{
                HostName     = $dto.HostName
                IpAddress    = $dto.RecordData
                TimestampUtc = $dto.TimestampUtc
                Reason       = 'AdComputerDisabled'
            }
        }
    }

    return Format-DnsStepResult -StepName 'CrossCheckAdOrphans' -Success $true -Status 'Completed' -EventId 6005 -Severity $(if ($orphans.Count -gt 0) { 'Warning' } else { 'Info' }) -Message "AD orphan cross-check for '$zoneName' found $($orphans.Count) orphaned/disabled record(s)." -Target $zoneName -AfterState @{
        DnsServer   = $DnsServer
        PinnedDc    = $pinnedDc
        ZoneName    = $zoneName
        OrphanCount = $orphans.Count
        Orphans     = $orphans
    } -Details @{
        dns_server   = $DnsServer
        zone_name    = $zoneName
        orphan_count = $orphans.Count
    }
}

function ConvertTo-DnsRecordDto {
    param([object]$Record, [string]$ZoneName)
    if ($null -eq $Record) { return $null }

    $hostName = Get-ObjectField -InputObject $Record -Names @('HostName')
    $recordType = Get-ObjectField -InputObject $Record -Names @('RecordType')
    $recDataObj = Get-ObjectPropertyRaw -InputObject $Record -Names @('RecordData')
    $dataText = ''
    if ($null -ne $recDataObj) {
        switch ($recordType.ToUpperInvariant()) {
            'A'     { $dataText = Get-ObjectField -InputObject $recDataObj -Names @('IPv4Address') }
            'AAAA'  { $dataText = Get-ObjectField -InputObject $recDataObj -Names @('IPv6Address') }
            'PTR'   { $dataText = Get-ObjectField -InputObject $recDataObj -Names @('PtrDomainName') }
            'CNAME' { $dataText = Get-ObjectField -InputObject $recDataObj -Names @('HostNameAlias') }
            'TXT'   { $dataText = (Get-ObjectPropertyRaw -InputObject $recDataObj -Names @('DescriptiveText')) -join '; ' }
            'SRV'   { $dataText = Get-ObjectField -InputObject $recDataObj -Names @('DomainName') }
            'MX'    { $dataText = Get-ObjectField -InputObject $recDataObj -Names @('MailExchange') }
            'NS'    { $dataText = Get-ObjectField -InputObject $recDataObj -Names @('NameServer') }
            default { $dataText = [string]$recDataObj }
        }
    }

    $tsRaw = Get-ObjectPropertyRaw -InputObject $Record -Names @('Timestamp')
    $tsIso = ''
    $isStatic = $true
    if ($tsRaw -is [datetime]) {
        $isStatic = $false
        $tsIso = $tsRaw.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    }
    elseif ($null -ne $tsRaw -and -not [string]::IsNullOrWhiteSpace([string]$tsRaw)) {
        $dtOut = [DateTime]::MinValue
        if ([DateTime]::TryParse([string]$tsRaw, [ref]$dtOut)) {
            $isStatic = $false
            $tsIso = $dtOut.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
        }
    }

    $ttlObj = Get-ObjectPropertyRaw -InputObject $Record -Names @('TimeToLive')
    $ttlStr = if ($null -ne $ttlObj) { [string]$ttlObj } else { '' }

    return @{
        ZoneName     = $ZoneName
        HostName     = $hostName
        RecordType   = $recordType
        RecordData   = $dataText
        IsStatic     = $isStatic
        TimestampUtc = $tsIso
        TimeToLive   = $ttlStr
    }
}

function Resolve-Ipv4FromPtr {
    param([string]$HostName, [string]$ReverseZoneName)
    if ([string]::IsNullOrWhiteSpace($HostName) -or [string]::IsNullOrWhiteSpace($ReverseZoneName)) { return '' }
    if ($ReverseZoneName -notmatch '^(.+)\.in-addr\.arpa\.?$') { return '' }
    $zoneOctets = @($Matches[1].Split('.'))
    $hostOctets = @($HostName.TrimEnd('.').Split('.'))
    $allOctets = @($hostOctets + $zoneOctets)
    if ($allOctets.Count -ne 4) { return '' }
    [array]::Reverse($allOctets)
    return ($allOctets -join '.')
}

function Connect-DnsCimSession {
    param([string]$ComputerName)
    $sessionOption = New-CimSessionOption -Protocol Wsman
    return New-CimSession -ComputerName $ComputerName -Authentication Kerberos -SessionOption $sessionOption -OperationTimeoutSec 15 -ErrorAction Stop
}

function Resolve-DnsServerFqdn {
    param([object]$Context, [object[]]$Items, [object]$Config)

    $candidate = ''
    if ($null -ne $Items -and @($Items).Count -gt 0) {
        $candidate = (Get-ObjectField -InputObject (@($Items)[0]) -Names @('DnsServer', 'ServerFqdn', 'Server')).Trim()
    }
    if ([string]::IsNullOrWhiteSpace($candidate) -and $null -ne $Config) {
        $envObj = Get-ObjectPropertyRaw -InputObject $Config -Names @('Environment', 'environment')
        if ($null -ne $envObj) {
            $list = Get-ObjectPropertyRaw -InputObject $envObj -Names @('DnsServers', 'dnsServers')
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
        return @{ IsValid = $false; Value = $candidate; Message = "DNS server FQDN '$candidate' is missing, an IP/loopback literal, or invalid." }
    }

    return @{ IsValid = $true; Value = $candidate }
}

function Test-SafeZoneName {
    param([string]$ZoneName)
    if ([string]::IsNullOrWhiteSpace($ZoneName)) { return $false }
    if ($ZoneName -match '[\*\(\)\x00;\|&\s/\\]') { return $false }
    return ($ZoneName -match '^[A-Za-z0-9_.\-]{1,253}$')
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

function ConvertTo-FriendlyDnsError {
    param([System.Management.Automation.ErrorRecord]$ErrorRecord, [string]$Operation, [string]$Target)
    $raw = if ($null -ne $ErrorRecord.Exception) { $ErrorRecord.Exception.Message } else { [string]$ErrorRecord }
    return @{
        Message        = "DNS read-only operation '$Operation' failed on '$Target': $raw"
        TechnicalError = $raw
    }
}

function Format-DnsStepResult {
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
        PluginId         = 'Mod.DNS'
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
