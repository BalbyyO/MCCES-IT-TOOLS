#Requires -Version 7.0

BeforeAll {
    $script:ModuleRoot = Resolve-Path (Join-Path $PSScriptRoot '..\..\plugins\Mod.DHCP')
    $script:ManifestPath = Join-Path $script:ModuleRoot 'Mod.DHCP.psd1'

    foreach ($cmd in @('New-CimSessionOption', 'New-CimSession', 'Remove-CimSession', 'Get-DhcpServerv4Scope', 'Get-DhcpServerv4ScopeStatistics', 'Get-DhcpServerv4OptionValue', 'Get-DhcpServerv4Lease', 'Add-DhcpServerv4Reservation', 'Remove-DhcpServerv4Reservation', 'Remove-DhcpServerv4Lease', 'Invoke-DhcpServerv4FailoverReplication')) {
        if (-not (Get-Command -Name $cmd -ErrorAction SilentlyContinue)) {
            Set-Item -Path "function:global:$cmd" -Value { param($ComputerName, $Authentication, $SessionOption, $Protocol, $OperationTimeoutSec, $CimSession, $ScopeId, $OptionId, $IPAddress, $ClientId, $Name, $Description, [switch]$BadLeases, [switch]$Force, [bool]$Confirm) }
        }
    }

    Import-Module -Name $script:ManifestPath -Force
}

Describe 'Mod.DHCP' {
    BeforeEach {
        $script:Context = [PSCustomObject]@{
            CorrelationId = [guid]::NewGuid()
            OperatorSam   = 'tier1.admin'
            InitiatorUpn  = 'tier1.admin@example.local'
            RdpSessionId  = 22
            MachineName   = 'JUMPBOX-01'
            PinnedDcFqdn  = 'dc01.corp.example.local'
            ActionName    = 'SearchLeases'
        }
        $script:Config = [PSCustomObject]@{
            Environment = [PSCustomObject]@{
                DhcpServers = @('dhcp01.corp.example.local')
            }
        }
        Mock -ModuleName Mod.DHCP New-CimSessionOption {
            param($Protocol)
            $Protocol | Should -Be 'Wsman'
            return [Microsoft.Management.Infrastructure.Options.WSManSessionOptions]::new()
        }
        Mock -ModuleName Mod.DHCP New-CimSession {
            param($ComputerName, $Authentication, $SessionOption, $OperationTimeoutSec)
            $Authentication | Should -Be 'Kerberos'
            $SessionOption | Should -BeOfType [Microsoft.Management.Infrastructure.Options.WSManSessionOptions]
            $OperationTimeoutSec | Should -Be 15
            return [Microsoft.Management.Infrastructure.CimSession]::Create($ComputerName)
        }
        Mock -ModuleName Mod.DHCP Remove-CimSession {}
    }

    It 'passes Test-ModuleManifest and exposes all read and write-gated actions' {
        $manifest = Test-ModuleManifest -Path $script:ManifestPath -ErrorAction Stop
        $manifest.Version | Should -Be '2.0.1'
        $meta = Get-PluginManifest
        $meta.Id | Should -Be 'Mod.DHCP'
        $meta.SupportedActions | Should -Contain 'GetScopeDashboard'
        $meta.SupportedActions | Should -Contain 'ConvertLeaseToReservation'
        $meta.SupportedActions | Should -Contain 'InvokeFailoverReplication'
    }

    It 'searches leases by SEP<MAC> (7001), inspects Scope Dashboard options 003/006/015/066/067/150 (7002), and finds BAD_ADDRESS (7003)' {
        Mock -ModuleName Mod.DHCP Get-DhcpServerv4Scope {
            return @([PSCustomObject]@{ ScopeId = '10.10.20.0'; Name = 'VLAN-LAB101'; State = 'Active'; SubnetMask = '255.255.255.0'; StartRange = '10.10.20.10'; EndRange = '10.10.20.250' })
        }
        Mock -ModuleName Mod.DHCP Get-DhcpServerv4ScopeStatistics {
            return [PSCustomObject]@{ InUse = 200; Free = 41; PercentageInUse = 83.0 }
        }
        Mock -ModuleName Mod.DHCP Get-DhcpServerv4OptionValue {
            param($OptionId)
            return [PSCustomObject]@{ Value = if ($OptionId -eq 150) { @('10.10.1.50') } else { @('opt-val') } }
        }
        Mock -ModuleName Mod.DHCP Get-DhcpServerv4Lease {
            param([switch]$BadLeases)
            if ($BadLeases) {
                return @([PSCustomObject]@{ IPAddress = '10.10.20.99'; ClientId = '00-00-00-00-00-00'; HostName = 'BAD_ADDRESS'; AddressState = 'Active'; Description = 'Conflict' })
            }
            return @([PSCustomObject]@{ IPAddress = '10.10.20.55'; ClientId = '00-11-22-33-44-55'; HostName = 'SEP001122334455'; AddressState = 'Active'; Description = 'Room LAB101 Phone' })
        }

        $leaseRes = Invoke-PluginAction -Context $script:Context -Items @([PSCustomObject]@{ Query = 'SEP001122334455' }) -Config $script:Config
        $leaseRes[0].EventId | Should -Be 7001
        $leaseRes[0].AfterState.MatchCount | Should -Be 1

        $dashRes = Invoke-PluginAction -Context $script:Context -ActionName 'GetScopeDashboard' -Config $script:Config
        $dashRes[0].EventId | Should -Be 7002
        $dashRes[0].AfterState.Scopes[0].Option150Tftp | Should -Be '10.10.1.50'
        $dashRes[0].AfterState.Scopes[0].PercentageInUse | Should -Be 83.0

        $badRes = Invoke-PluginAction -Context $script:Context -ActionName 'FindBadAddresses' -Config $script:Config
        $badRes[0].EventId | Should -Be 7003
        $badRes[0].AfterState.BadAddressCount | Should -Be 1
    }

    It 'executes gated writes (7010-7014) using CimSession and emits security Event IDs' {
        Mock -ModuleName Mod.DHCP Get-DhcpServerv4Lease { return [PSCustomObject]@{ IPAddress = '10.10.20.55'; AddressState = 'Active' } }
        Mock -ModuleName Mod.DHCP Add-DhcpServerv4Reservation {}
        Mock -ModuleName Mod.DHCP Remove-DhcpServerv4Reservation {}
        Mock -ModuleName Mod.DHCP Remove-DhcpServerv4Lease {}
        Mock -ModuleName Mod.DHCP Invoke-DhcpServerv4FailoverReplication {
            param($CimSession)
            $CimSession | Should -Not -BeNullOrEmpty
        }

        $conv = Invoke-PluginAction -Context $script:Context -ActionName 'ConvertLeaseToReservation' -Items @([PSCustomObject]@{ ScopeId = '10.10.20.0'; IpAddress = '10.10.20.55'; ClientId = '00:11:22:33:44:55'; Name = 'LAB101-PHONE' }) -Config $script:Config
        $conv[0].EventId | Should -Be 7010
        $conv[0].Success | Should -BeTrue

        $create = Invoke-PluginAction -Context $script:Context -ActionName 'CreateReservation' -Items @([PSCustomObject]@{ ScopeId = '10.10.20.0'; IpAddress = '10.10.20.56'; ClientId = '001122334466'; Name = 'LAB102-PHONE' }) -Config $script:Config
        $create[0].EventId | Should -Be 7011

        $rem = Invoke-PluginAction -Context $script:Context -ActionName 'RemoveReservation' -Items @([PSCustomObject]@{ IpAddress = '10.10.20.56' }) -Config $script:Config
        $rem[0].EventId | Should -Be 7012

        $clr = Invoke-PluginAction -Context $script:Context -ActionName 'ClearLease' -Items @([PSCustomObject]@{ IpAddress = '10.10.20.99' }) -Config $script:Config
        $clr[0].EventId | Should -Be 7013

        $rep = Invoke-PluginAction -Context $script:Context -ActionName 'InvokeFailoverReplication' -Items @([PSCustomObject]@{ ScopeId = '10.10.20.0' }) -Config $script:Config
        $rep[0].EventId | Should -Be 7014
        Should -Invoke -ModuleName Mod.DHCP Invoke-DhcpServerv4FailoverReplication -Times 1
    }
}
