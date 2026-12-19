#Requires -Version 7.0

BeforeAll {
    $script:ModuleRoot = Resolve-Path (Join-Path $PSScriptRoot '..\..\plugins\Mod.DNS')
    $script:ManifestPath = Join-Path $script:ModuleRoot 'Mod.DNS.psd1'

    if (-not (Get-Command -Name 'New-CimSessionOption' -ErrorAction SilentlyContinue)) {
        function global:New-CimSessionOption { param($Protocol) }
    }
    if (-not (Get-Command -Name 'New-CimSession' -ErrorAction SilentlyContinue)) {
        function global:New-CimSession { param($ComputerName, $Authentication, $SessionOption, $OperationTimeoutSec) }
    }
    if (-not (Get-Command -Name 'Remove-CimSession' -ErrorAction SilentlyContinue)) {
        function global:Remove-CimSession { param($CimSession) }
    }
    if (-not (Get-Command -Name 'Get-DnsServerZone' -ErrorAction SilentlyContinue)) {
        function global:Get-DnsServerZone { param($CimSession) }
    }
    if (-not (Get-Command -Name 'Get-DnsServerResourceRecord' -ErrorAction SilentlyContinue)) {
        function global:Get-DnsServerResourceRecord { param($ZoneName, $RRType, $CimSession) }
    }
    if (-not (Get-Command -Name 'Get-ADComputer' -ErrorAction SilentlyContinue)) {
        function global:Get-ADComputer { param($Filter, $Server, $Properties) }
    }

    Import-Module -Name $script:ManifestPath -Force
}

Describe 'Mod.DNS' {
    BeforeEach {
        $script:Context = [PSCustomObject]@{
            CorrelationId = [guid]::NewGuid()
            OperatorSam   = 'tier2.operator'
            InitiatorUpn  = 'tier2.operator@example.local'
            RdpSessionId  = 21
            MachineName   = 'JUMPBOX-01'
            PinnedDcFqdn  = 'dc01.corp.example.local'
            ActionName    = 'SearchRecords'
        }
        $script:Config = [PSCustomObject]@{
            Environment = [PSCustomObject]@{
                DnsServers = @('dns01.corp.example.local')
            }
        }
        Mock -ModuleName Mod.DNS New-CimSessionOption {
            param($Protocol)
            $Protocol | Should -Be 'Wsman'
            return [Microsoft.Management.Infrastructure.Options.WSManSessionOptions]::new()
        }
        Mock -ModuleName Mod.DNS New-CimSession {
            param($ComputerName, $Authentication, $SessionOption, $OperationTimeoutSec)
            $Authentication | Should -Be 'Kerberos'
            $SessionOption | Should -BeOfType [Microsoft.Management.Infrastructure.Options.WSManSessionOptions]
            $OperationTimeoutSec | Should -Be 15
            return [Microsoft.Management.Infrastructure.CimSession]::Create($ComputerName)
        }
        Mock -ModuleName Mod.DNS Remove-CimSession {}
    }

    It 'passes Test-ModuleManifest and declares strictly ReadOnly capability' {
        $manifest = Test-ModuleManifest -Path $script:ManifestPath -ErrorAction Stop
        $manifest.Version | Should -Be '2.0.1'
        $meta = Get-PluginManifest
        $meta.Id | Should -Be 'Mod.DNS'
        $meta.Capabilities | Should -Contain 'ReadOnly'
    }

    It 'rejects single-label .local and IP literals while accepting multi-label dns01.corp.example.local' {
        $badCtx = $script:Context | Select-Object *
        $badCfg = [PSCustomObject]@{ Environment = [PSCustomObject]@{ DnsServers = @('10.0.0.5') } }
        $rIp = Test-PluginPreFlight -Context $badCtx -Config $badCfg
        $rIp[0].Success | Should -BeFalse

        $badLocalCfg = [PSCustomObject]@{ Environment = [PSCustomObject]@{ DnsServers = @('printer.local') } }
        $rLocal = Test-PluginPreFlight -Context $badCtx -Config $badLocalCfg
        $rLocal[0].Success | Should -BeFalse

        $rGood = Test-PluginPreFlight -Context $script:Context -Config $script:Config
        $rGood[0].Success | Should -BeTrue
    }

    It 'executes SearchRecords (6001) and cleans up CimSession in finally' {
        Mock -ModuleName Mod.DNS Get-DnsServerZone {
            return @([PSCustomObject]@{ ZoneName = 'corp.example.local'; IsReverseLookupZone = $false })
        }
        Mock -ModuleName Mod.DNS Get-DnsServerResourceRecord {
            return @(
                [PSCustomObject]@{ HostName = 'prga-wks-0042'; RecordType = 'A'; RecordData = [PSCustomObject]@{ IPv4Address = '10.10.1.42' }; Timestamp = [datetime]::UtcNow.AddDays(-2) }
            )
        }

        $res = Invoke-PluginAction -Context $script:Context -Items @([PSCustomObject]@{ Query = 'prga'; RecordType = 'A' }) -Config $script:Config
        $res[0].Success | Should -BeTrue
        $res[0].EventId | Should -Be 6001
        $res[0].AfterState.TotalCount | Should -Be 1
        Should -Invoke -ModuleName Mod.DNS Remove-CimSession -Times 1
    }

    It 'detects PTR mismatch (6002), duplicate IPs (6003), stale records (6004), and AD orphans (6005)' {
        Mock -ModuleName Mod.DNS Get-DnsServerZone {
            return @(
                [PSCustomObject]@{ ZoneName = 'corp.example.local'; IsReverseLookupZone = $false },
                [PSCustomObject]@{ ZoneName = '1.10.10.in-addr.arpa'; IsReverseLookupZone = $true }
            )
        }
        Mock -ModuleName Mod.DNS Get-DnsServerResourceRecord {
            param($ZoneName, $RRType)
            if ($RRType -eq 'PTR') {
                return @(
                    [PSCustomObject]@{ HostName = '42'; RecordType = 'PTR'; RecordData = [PSCustomObject]@{ PtrDomainName = 'wrong-host.corp.example.local.' } }
                )
            }
            return @(
                [PSCustomObject]@{ HostName = 'prga-wks-0042'; RecordType = 'A'; RecordData = [PSCustomObject]@{ IPv4Address = '10.10.1.42' }; Timestamp = [datetime]::UtcNow.AddDays(-60) },
                [PSCustomObject]@{ HostName = 'prga-wks-dup'; RecordType = 'A'; RecordData = [PSCustomObject]@{ IPv4Address = '10.10.1.42' }; Timestamp = [datetime]::UtcNow }
            )
        }
        Mock -ModuleName Mod.DNS Get-ADComputer {
            return @([PSCustomObject]@{ Name = 'PRGA-WKS-0042'; Enabled = $true })
        }

        $ptrRes = Invoke-PluginAction -Context $script:Context -ActionName 'DetectPtrMismatch' -Items @([PSCustomObject]@{ ZoneName = 'corp.example.local' }) -Config $script:Config
        $ptrRes[0].EventId | Should -Be 6002
        $ptrRes[0].AfterState.MismatchCount | Should -Be 2

        $dupRes = Invoke-PluginAction -Context $script:Context -ActionName 'ScanDuplicateIps' -Items @([PSCustomObject]@{ ZoneName = 'corp.example.local' }) -Config $script:Config
        $dupRes[0].EventId | Should -Be 6003
        $dupRes[0].AfterState.DuplicateCount | Should -Be 1

        $staleRes = Invoke-PluginAction -Context $script:Context -ActionName 'FindStaleRecords' -Items @([PSCustomObject]@{ ZoneName = 'corp.example.local'; StaleDays = 30 }) -Config $script:Config
        $staleRes[0].EventId | Should -Be 6004
        $staleRes[0].AfterState.StaleCount | Should -Be 1

        $orphanRes = Invoke-PluginAction -Context $script:Context -ActionName 'CrossCheckAdOrphans' -Items @([PSCustomObject]@{ ZoneName = 'corp.example.local' }) -Config $script:Config
        $orphanRes[0].EventId | Should -Be 6005
        $orphanRes[0].AfterState.OrphanCount | Should -Be 1
    }

    It 'enforces Kerberos WSMan CIM auth and rejects disallowed query characters' {
        Mock -ModuleName Mod.DNS Get-DnsServerZone { return @() }
        $badRes = Invoke-PluginAction -Context $script:Context -Items @([PSCustomObject]@{ Query = 'bad$(whoami)'; RecordType = 'A' }) -Config $script:Config
        $badRes[0].Success | Should -BeFalse
        $badRes[0].Status | Should -Be 'ValidationFailed'
        $badRes[0].EventId | Should -Be 6099
        Should -Invoke -ModuleName Mod.DNS New-CimSession -Times 1 -ParameterFilter { $Authentication -eq 'Kerberos' }
    }
}
