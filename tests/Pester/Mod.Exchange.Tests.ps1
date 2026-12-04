#Requires -Version 7.0

BeforeAll {
    $script:ModuleRoot = Resolve-Path (Join-Path $PSScriptRoot '..\..\plugins\Mod.Exchange')
    $script:ManifestPath = Join-Path $script:ModuleRoot 'Mod.Exchange.psd1'

    foreach ($fn in @('Get-Mailbox', 'Enable-Mailbox', 'Disable-Mailbox', 'Add-DistributionGroupMember')) {
        if (-not (Get-Command -Name $fn -ErrorAction SilentlyContinue)) {
            Set-Item -Path "Function:global:$fn" -Value {
                param($Identity, $Alias, $DomainController, $Member, [bool]$Confirm)
            }
        }
    }

    Import-Module -Name $script:ManifestPath -Force
}

Describe 'Mod.Exchange' {
    BeforeEach {
        $script:Context = [PSCustomObject]@{
            CorrelationId = [guid]::NewGuid()
            OperatorSam   = 'it.admin'
            InitiatorUpn  = 'it.admin@mil'
            RdpSessionId  = 31
            MachineName   = 'JUMPBOX-01'
            PinnedDcFqdn  = 'dc01.corp.example.mil'
            CourseCode    = 'CRSA'
            ActionName    = 'EnableMailbox'
        }

        $script:Config = [PSCustomObject]@{
            Environment = [PSCustomObject]@{
                ExchangeEndpointFqdn = 'exch01.corp.example.mil'
                RequireValidTlsCert  = $true
            }
            Courses = @(
                [PSCustomObject]@{
                    CourseCode                = 'CRSA'
                    ExchangeDistributionGroup = 'DL-CourseA-Students'
                }
            )
        }

        $script:FakeSession = [System.Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([System.Management.Automation.Runspaces.PSSession])
    }

    It 'passes Test-ModuleManifest and exports the 3-function contract' {
        $manifest = Test-ModuleManifest -Path $script:ManifestPath -ErrorAction Stop
        $manifest.ExportedFunctions.Keys | Should -Contain 'Get-PluginManifest'
        $manifest.ExportedFunctions.Keys | Should -Contain 'Test-PluginPreFlight'
        $manifest.ExportedFunctions.Keys | Should -Contain 'Invoke-PluginAction'

        $meta = Get-PluginManifest
        $meta.Id | Should -Be 'Mod.Exchange'
        $meta.SupportedActions | Should -Contain 'EnableMailbox'
        $meta.SupportedActions | Should -Contain 'DisableMailbox'
    }

    It 'connects via Kerberos with strict TLS, pins DC, omits -Database, and adds distribution group (Event 3001)' {
        Mock -ModuleName Mod.Exchange New-PSSession { return $script:FakeSession }
        Mock -ModuleName Mod.Exchange Import-PSSession {}
        Mock -ModuleName Mod.Exchange Remove-PSSession {}
        Mock -ModuleName Mod.Exchange Enable-Mailbox {}
        Mock -ModuleName Mod.Exchange Add-DistributionGroupMember {}

        $items = @([PSCustomObject]@{ UserPrincipalName = '1234567890117274@mil'; SamAccountName = 'jane.doe' })
        $results = Invoke-PluginAction -Context $script:Context -Items $items -Config $script:Config

        $results[0].Success | Should -BeTrue
        $results[0].EventId | Should -Be 3001
        $results[0].Status | Should -Be 'Enabled'

        Should -Invoke -ModuleName Mod.Exchange New-PSSession -Times 1 -Exactly -ParameterFilter {
            $ConfigurationName -eq 'Microsoft.Exchange' -and
            $ConnectionUri -eq 'https://exch01.corp.example.mil/PowerShell/' -and
            $Authentication -eq 'Kerberos' -and
            (-not $SessionOption.SkipCACheck) -and
            (-not $SessionOption.SkipCNCheck) -and
            (-not $SessionOption.SkipRevocationCheck)
        }

        Should -Invoke -ModuleName Mod.Exchange Enable-Mailbox -Times 1 -Exactly -ParameterFilter {
            $Identity -eq '1234567890117274@mil' -and
            $Alias -eq 'jane.doe' -and
            $DomainController -eq 'dc01.corp.example.mil' -and
            (-not $PSBoundParameters.ContainsKey('Database'))
        }

        Should -Invoke -ModuleName Mod.Exchange Add-DistributionGroupMember -Times 1 -Exactly -ParameterFilter {
            $Identity -eq 'DL-CourseA-Students' -and
            $Member -eq '1234567890117274@mil' -and
            $DomainController -eq 'dc01.corp.example.mil'
        }

        Should -Invoke -ModuleName Mod.Exchange Remove-PSSession -Times 1 -Exactly
    }

    It 'supports DisableMailbox for Class Teardown (Event 3005)' {
        Mock -ModuleName Mod.Exchange New-PSSession { return $script:FakeSession }
        Mock -ModuleName Mod.Exchange Import-PSSession {}
        Mock -ModuleName Mod.Exchange Remove-PSSession {}
        Mock -ModuleName Mod.Exchange Disable-Mailbox {}

        $teardownCtx = $script:Context | Select-Object *
        $teardownCtx.ActionName = 'DisableMailbox'

        $items = @([PSCustomObject]@{ UserPrincipalName = '1234567890117274@mil' })
        $results = Invoke-PluginAction -Context $teardownCtx -Items $items -Config $script:Config

        $results[0].Success | Should -BeTrue
        $results[0].EventId | Should -Be 3005
        $results[0].Status | Should -Be 'Disabled'

        Should -Invoke -ModuleName Mod.Exchange Disable-Mailbox -Times 1 -Exactly -ParameterFilter {
            $Identity -eq '1234567890117274@mil' -and
            $DomainController -eq 'dc01.corp.example.mil' -and
            $Confirm -eq $false
        }
    }

    It 'cleans up PSSession in finally and maps errors to Event ID 3099' {
        Mock -ModuleName Mod.Exchange New-PSSession { return $script:FakeSession }
        Mock -ModuleName Mod.Exchange Import-PSSession {}
        Mock -ModuleName Mod.Exchange Remove-PSSession {}
        Mock -ModuleName Mod.Exchange Enable-Mailbox { throw [System.InvalidOperationException]::new('Exchange server error XYZ') }

        $items = @([PSCustomObject]@{ UserPrincipalName = '1234567890117274@mil'; SamAccountName = 'jane.doe' })
        $results = Invoke-PluginAction -Context $script:Context -Items $items -Config $script:Config

        $results[0].Success | Should -BeFalse
        $results[0].EventId | Should -Be 3099
        $results[0].TechnicalError | Should -Match 'Exchange server error XYZ'
        Should -Invoke -ModuleName Mod.Exchange Remove-PSSession -Times 1 -Exactly
    }

    It 'rejects loopback, metadata IP literals, and non-trusted Exchange endpoints (Event 3099)' {
        foreach ($badHost in @('169.254.169.254', 'localhost', '127.0.0.1')) {
            $badConfig = $script:Config | Select-Object *
            $badConfig.Environment = [PSCustomObject]@{
                ExchangeEndpointFqdn = $badHost
                RequireValidTlsCert  = $true
            }
            $res = Test-PluginPreFlight -Context $script:Context -Items @([PSCustomObject]@{ UserPrincipalName = '1234567890117274@mil'; SamAccountName = 'jane.doe' }) -Config $badConfig
            $res[0].Success | Should -BeFalse
            $res[0].EventId | Should -Be 3099
        }
    }
}
