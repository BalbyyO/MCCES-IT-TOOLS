#Requires -Version 7.0

BeforeAll {
    $script:ModuleRoot = Resolve-Path (Join-Path $PSScriptRoot '..\..\plugins\Mod.ADComputers')
    $script:ManifestPath = Join-Path $script:ModuleRoot 'Mod.ADComputers.psd1'

    if (-not (Get-Command -Name 'Get-ADComputer' -ErrorAction SilentlyContinue)) {
        function global:Get-ADComputer { param($LDAPFilter, $Filter, $SearchBase, $SearchScope, $Server, $Properties) }
    }
    if (-not (Get-Command -Name 'Get-ADObject' -ErrorAction SilentlyContinue)) {
        function global:Get-ADObject { param($LDAPFilter, $Filter, $SearchBase, $SearchScope, $Server, $Properties) }
    }
    if (-not (Get-Command -Name 'Remove-ADObject' -ErrorAction SilentlyContinue)) {
        function global:Remove-ADObject { param($Identity, [switch]$Recursive, [bool]$Confirm, $Server) }
    }
    if (-not (Get-Command -Name 'New-ADComputer' -ErrorAction SilentlyContinue)) {
        function global:New-ADComputer { param($Name, $SamAccountName, $Path, $Description, $Enabled, $Server, [bool]$Confirm) }
    }

    Import-Module -Name $script:ManifestPath -Force
}

Describe 'Mod.ADComputers' {
    BeforeEach {
        $script:Context = [PSCustomObject]@{
            CorrelationId = [guid]::NewGuid()
            OperatorSam   = 'it.admin'
            InitiatorUpn  = 'it.admin@mil'
            RdpSessionId  = 11
            MachineName   = 'JUMPBOX-01'
            PinnedDcFqdn  = 'dc01.corp.example.mil'
            RoomCode      = 'LAB101'
            ClassId       = '2026-04'
            ActionName    = 'CreateComputer'
        }

        $script:Config = [PSCustomObject]@{
            NamingRules = [PSCustomObject]@{
                MaxComputerNameLength = 15
                WorkstationInfix      = '-WKS-'
                SerialSuffixLength    = 4
            }
            Rooms = @(
                [PSCustomObject]@{
                    RoomCode      = 'LAB101'
                    SectionPrefix = 'LAB101'
                    computerOu    = 'OU=Workstations,OU=Lab101,DC=corp,DC=example,DC=mil'
                }
            )
        }
    }

    It 'passes Test-ModuleManifest and exposes 3-function contract' {
        $manifest = Test-ModuleManifest -Path $script:ManifestPath -ErrorAction Stop
        $manifest.ExportedFunctions.Keys | Should -Contain 'Get-PluginManifest'
        $manifest.ExportedFunctions.Keys | Should -Contain 'Test-PluginPreFlight'
        $manifest.ExportedFunctions.Keys | Should -Contain 'Invoke-PluginAction'

        $meta = Get-PluginManifest
        $meta.Id | Should -Be 'Mod.ADComputers'
        $meta.SupportedActions | Should -Contain 'RebuildRoom'
    }

    It 'formats XXXX-WKS-BBBB from spreadsheet rows and raw serial paste lists' {
        Mock -ModuleName Mod.ADComputers Get-ADComputer { return $null }

        $items = @(
            'PF-001928-8F9A',
            [PSCustomObject]@{ Section = 'CYBERLAB01'; SerialNumber = '5CD1234XYZ' }
        )

        $results = Test-PluginPreFlight -Context $script:Context -Items $items -Config $script:Config
        $results.Count | Should -Be 2
        $results[0].Target | Should -Be 'LAB101-WKS-8F9A'
        $results[0].Target.Length | Should -BeLessOrEqual 15
        $results[0].Status | Should -Be 'Ready'

        $results[1].Target | Should -Be 'CYBERL-WKS-4XYZ'
        $results[1].Target.Length | Should -BeLessOrEqual 15
    }

    It 'detects existing computer and counts child BitLocker objects in PreFlight without querying recovery keys' {
        $script:RequestedProps = $null
        Mock -ModuleName Mod.ADComputers Get-ADComputer {
            param($Server)
            $Server | Should -Be 'dc01.corp.example.mil'
            return [PSCustomObject]@{
                Name              = 'LAB101-WKS-8F9A'
                SamAccountName    = 'LAB101-WKS-8F9A$'
                DistinguishedName = 'CN=LAB101-WKS-8F9A,OU=Workstations,OU=Lab101,DC=corp,DC=example,DC=mil'
            }
        }
        Mock -ModuleName Mod.ADComputers Get-ADObject {
            param($Properties, $Server)
            $Server | Should -Be 'dc01.corp.example.mil'
            $script:RequestedProps = $Properties
            return @(
                [PSCustomObject]@{
                    DistinguishedName    = 'CN=2026-01-01T00:00:00-00:00{11111111-2222-3333-4444-555555555555},CN=LAB101-WKS-8F9A,OU=Workstations,DC=corp,DC=example,DC=mil'
                    Name                 = '2026-01-01T00:00:00-00:00{11111111-2222-3333-4444-555555555555}'
                    'msFVE-RecoveryGuid' = [guid]'11111111-2222-3333-4444-555555555555'
                },
                [PSCustomObject]@{
                    DistinguishedName    = 'CN=2026-02-01T00:00:00-00:00{AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE},CN=LAB101-WKS-8F9A,OU=Workstations,DC=corp,DC=example,DC=mil'
                    Name                 = '2026-02-01T00:00:00-00:00{AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE}'
                    'msFVE-RecoveryGuid' = [guid]'AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE'
                }
            )
        }

        $results = Test-PluginPreFlight -Context $script:Context -Items @('PF-001928-8F9A') -Config $script:Config
        $res = $results[0]
        $res.Success | Should -BeTrue
        $res.Status | Should -Be 'ExistsWarning'
        $res.Severity | Should -Be 'Warning'
        $res.BeforeState.BitLockerChildCount | Should -Be 2
        $res.BeforeState.BitLockerRecoveryGuids | Should -Contain '11111111-2222-3333-4444-555555555555'
        $script:RequestedProps | Should -Not -Contain 'msFVE-RecoveryPassword'
    }

    It 'recursively purges existing computer with BitLocker subtrees (Event 2015, GUIDs only) then creates fresh computer (Event 2010)' {
        Mock -ModuleName Mod.ADComputers Get-ADComputer {
            return [PSCustomObject]@{
                Name              = 'LAB101-WKS-8F9A'
                SamAccountName    = 'LAB101-WKS-8F9A$'
                DistinguishedName = 'CN=LAB101-WKS-8F9A,OU=Workstations,OU=Lab101,DC=corp,DC=example,DC=mil'
            }
        }
        Mock -ModuleName Mod.ADComputers Get-ADObject {
            return @(
                [PSCustomObject]@{
                    DistinguishedName       = 'CN=BL1,CN=LAB101-WKS-8F9A,OU=Workstations,DC=corp,DC=example,DC=mil'
                    Name                    = '{11111111-2222-3333-4444-555555555555}'
                    'msFVE-RecoveryGuid'    = [guid]'11111111-2222-3333-4444-555555555555'
                    'msFVE-RecoveryPassword' = '999999-888888-777777-666666-555555-444444-333333-222222'
                }
            )
        }
        Mock -ModuleName Mod.ADComputers Remove-ADObject {}
        Mock -ModuleName Mod.ADComputers New-ADComputer {}

        $results = Invoke-PluginAction -Context $script:Context -Items @('PF-001928-8F9A') -Config $script:Config
        $results.Count | Should -Be 2

        $purgeResult = $results[0]
        $purgeResult.EventId | Should -Be 2015
        $purgeResult.Status | Should -Be 'Purged'
        $purgeResult.BeforeState.BitLockerRecoveryGuids | Should -Contain '11111111-2222-3333-4444-555555555555'
        ($purgeResult | ConvertTo-Json -Depth 5) | Should -Not -Match '999999-888888'

        Should -Invoke -ModuleName Mod.ADComputers Remove-ADObject -Times 1 -Exactly -ParameterFilter {
            $Recursive -eq $true -and
            $Confirm -eq $false -and
            $Server -eq 'dc01.corp.example.mil'
        }

        $createResult = $results[1]
        $createResult.EventId | Should -Be 2010
        $createResult.Status | Should -Be 'Created'
        Should -Invoke -ModuleName Mod.ADComputers New-ADComputer -Times 1 -Exactly -ParameterFilter {
            $Path -eq 'OU=Workstations,OU=Lab101,DC=corp,DC=example,DC=mil' -and
            $Server -eq 'dc01.corp.example.mil' -and
            $Description -match 'it\.admin@mil' -and
            $Description -match 'Room=LAB101'
        }
    }

    It 'supports RebuildRoom mode querying existing OU computers and rejects LDAP injection' {
        Mock -ModuleName Mod.ADComputers Get-ADComputer {
            param($Filter, $SearchBase, $Server)
            $Server | Should -Be 'dc01.corp.example.mil'
            if ($Filter -eq '*') {
                return @([PSCustomObject]@{ Name = 'LAB101-WKS-0001' })
            }
            return $null
        }

        $rebuildCtx = $script:Context | Select-Object *
        $rebuildCtx.ActionName = 'RebuildRoom'

        $preFlight = Test-PluginPreFlight -Context $rebuildCtx -Items @() -Config $script:Config
        $preFlight.Count | Should -Be 1
        $preFlight[0].Target | Should -Be 'LAB101-WKS-0001'

        $badItems = @([PSCustomObject]@{ ComputerName = 'BAD*(NAME)' })
        $badResults = Invoke-PluginAction -Context $script:Context -Items $badItems -Config $script:Config
        $badResults[0].Success | Should -BeFalse
        $badResults[0].Status | Should -Be 'ValidationFailed'
    }
}
