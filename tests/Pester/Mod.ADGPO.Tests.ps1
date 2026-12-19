#Requires -Version 7.0

BeforeAll {
    $script:ModuleRoot = Resolve-Path (Join-Path $PSScriptRoot '..\..\plugins\Mod.ADGPO')
    $script:ManifestPath = Join-Path $script:ModuleRoot 'Mod.ADGPO.psd1'

    if (-not (Get-Command -Name 'Get-ADObject' -ErrorAction SilentlyContinue)) {
        function global:Get-ADObject { param($Identity, $LDAPFilter, $SearchBase, $SearchScope, $Server, $Properties) }
    }
    if (-not (Get-Command -Name 'Get-GPO' -ErrorAction SilentlyContinue)) {
        function global:Get-GPO { param([switch]$All, $Name, $Guid, $Server) }
    }
    if (-not (Get-Command -Name 'Get-GPOReport' -ErrorAction SilentlyContinue)) {
        function global:Get-GPOReport { param($Guid, $Name, $ReportType, $Server) }
    }

    Import-Module -Name $script:ManifestPath -Force
}

Describe 'Mod.ADGPO' {
    BeforeEach {
        $script:Context = [PSCustomObject]@{
            CorrelationId = [guid]::NewGuid()
            OperatorSam   = 'tier2.operator'
            InitiatorUpn  = 'tier2.operator@example.local'
            RdpSessionId  = 18
            MachineName   = 'JUMPBOX-01'
            PinnedDcFqdn  = 'dc01.corp.example.local'
            ActionName    = 'InspectObject'
        }
        InModuleScope Mod.ADGPO { $script:GpoXmlReportCache = @{} }
    }

    It 'passes Test-ModuleManifest, declares ReadOnly capability, and contains zero write cmdlets' {
        $manifest = Test-ModuleManifest -Path $script:ManifestPath -ErrorAction Stop
        $manifest.Version | Should -Be '2.0.1'
        $manifest.ExportedFunctions.Keys | Should -Contain 'Get-PluginManifest'
        $manifest.ExportedFunctions.Keys | Should -Contain 'Test-PluginPreFlight'
        $manifest.ExportedFunctions.Keys | Should -Contain 'Invoke-PluginAction'

        $meta = Get-PluginManifest
        $meta.Id | Should -Be 'Mod.ADGPO'
        $meta.Capabilities | Should -Contain 'ReadOnly'

        $source = Get-Content -Path (Join-Path $script:ModuleRoot 'Mod.ADGPO.psm1') -Raw
        $source | Should -Not -Match '\b(Set|New|Remove)-(GP|AD|GPO)'
    }

    It 'walks gPLink/gPOptions chain natively in GPMC precedence order and evaluates tokenGroups filtering' {
        $gpo1Guid = '11111111-1111-4111-8111-111111111111'
        $gpo2Guid = '22222222-2222-4222-8222-222222222222'
        $gpo3Guid = '33333333-3333-4333-8333-333333333333'
        $userSid = [System.Security.Principal.SecurityIdentifier]::new('S-1-5-21-1000-2000-3000-1101')
        $groupSid = [System.Security.Principal.SecurityIdentifier]::new('S-1-5-21-1000-2000-3000-5100')
        $groupBytes = [byte[]]::new($groupSid.BinaryLength)
        $groupSid.GetBinaryForm($groupBytes, 0)

        $childOu = 'OU=Cohort-01,OU=Program-A,DC=corp,DC=example,DC=local'
        $parentOu = 'OU=Program-A,DC=corp,DC=example,DC=local'
        $domDn = 'DC=corp,DC=example,DC=local'
        $userDn = "CN=Miller Alex,$childOu"

        Mock -ModuleName Mod.ADGPO Get-ADObject {
            param($Identity, $LDAPFilter, $Properties)
            if ($LDAPFilter) {
                return [PSCustomObject]@{
                    DistinguishedName = $userDn
                    ObjectClass       = 'user'
                    objectSid         = $userSid
                }
            }
            if ($Identity -eq $userDn -and ($Properties -contains 'tokenGroups')) {
                return [PSCustomObject]@{
                    tokenGroups = @($groupBytes)
                }
            }
            if ($Identity -eq $childOu) {
                return [PSCustomObject]@{
                    DistinguishedName = $childOu
                    gPLink            = "[LDAP://CN={$gpo1Guid},CN=Policies,CN=System,$domDn;0][LDAP://CN={$gpo2Guid},CN=Policies,CN=System,$domDn;1]"
                    gPOptions         = 1
                }
            }
            if ($Identity -eq $parentOu) {
                return [PSCustomObject]@{
                    DistinguishedName = $parentOu
                    gPLink            = "[LDAP://CN={$gpo3Guid},CN=Policies,CN=System,$domDn;2]"
                    gPOptions         = 0
                }
            }
            if ($Identity -eq $domDn) {
                return [PSCustomObject]@{ DistinguishedName = $domDn; gPLink = ''; gPOptions = 0 }
            }
            if ($Identity -match $gpo1Guid) { return [PSCustomObject]@{ displayName = 'Baseline-Workstation-Policy' } }
            if ($Identity -match $gpo2Guid) { return [PSCustomObject]@{ displayName = 'Disabled-Link-Policy' } }
            if ($Identity -match $gpo3Guid) { return [PSCustomObject]@{ displayName = 'Enforced-Security-Policy' } }
            return $null
        }

        Mock -ModuleName Mod.ADGPO Get-GPOReport {
            param($Guid)
            return "<GPO><Name>Mock</Name><Permissions><TrusteePermissions><Trustee><SID>S-1-5-11</SID></Trustee><Standard><GPOGroupedAccessEnum>Apply Group Policy</GPOGroupedAccessEnum></Standard></TrusteePermissions></Permissions></GPO>"
        }

        $res = Invoke-PluginAction -Context $script:Context -Items @([PSCustomObject]@{ Target = 'alex.miller'; ObjectKind = 'User' })
        $res[0].Success | Should -BeTrue
        $res[0].EventId | Should -Be 5001
        $links = @($res[0].AfterState.Links)
        $links.Count | Should -Be 3
        # Reversed order: gpo2 (disabled) first, gpo1 (applied) second, gpo3 (enforced) third
        $links[0].Status | Should -Be 'Link Disabled'
        $links[1].Status | Should -Be 'Applied'
        $links[2].Status | Should -Be 'Enforced'
    }

    It 'rejects DTD/XXE XML payloads in ConvertFrom-SafeXmlString' {
        InModuleScope Mod.ADGPO {
            $xxe = '<!DOCTYPE foo [<!ENTITY xxe SYSTEM "file:///C:/Windows/win.ini">]><GPO>&xxe;</GPO>'
            { ConvertFrom-SafeXmlString -XmlContent $xxe } | Should -Throw
        }
    }

    It 'performs per-GUID cached KeywordSearch and neutralizes CSV formula injection' {
        $gGuid = '44444444-4444-4444-8444-444444444444'
        Mock -ModuleName Mod.ADGPO Get-GPO {
            return @([PSCustomObject]@{ Id = [guid]$gGuid; DisplayName = 'BitLocker-Policy' })
        }
        Mock -ModuleName Mod.ADGPO Get-GPOReport {
            return '<GPO><LinksTo><SOMPath>corp.example.local/Operations</SOMPath></LinksTo><Setting>Windows LAPS &amp; BitLocker</Setting></GPO>'
        }

        $kwCtx = $script:Context | Select-Object *
        $kwCtx.ActionName = 'KeywordSearch'
        $r1 = Invoke-PluginAction -Context $kwCtx -Items @([PSCustomObject]@{ Keyword = 'BitLocker'; MaxGposToScan = 50 })
        $r2 = Invoke-PluginAction -Context $kwCtx -Items @([PSCustomObject]@{ Keyword = 'LAPS'; MaxGposToScan = 50 })

        $r1[0].Success | Should -BeTrue
        $r1[0].EventId | Should -Be 5002
        $r1[0].AfterState.MatchCount | Should -Be 1
        $r2[0].AfterState.MatchCount | Should -Be 1
        Should -Invoke -ModuleName Mod.ADGPO Get-GPOReport -Times 1

        $tmpCsv = Join-Path ([System.IO.Path]::GetTempPath()) "gpo-export-$([guid]::NewGuid().ToString('N')).csv"
        try {
            $expCtx = $script:Context | Select-Object *
            $expCtx.ActionName = 'ExportReport'
            $expRes = Invoke-PluginAction -Context $expCtx -Items @([PSCustomObject]@{
                OutputPath = $tmpCsv
                Format     = 'CSV'
                Rows       = @([PSCustomObject]@{ GpoName = '=CMD|calc'; LinkedAt = '+OU=Test'; Status = 'Applied'; Precedence = '1' })
            })
            $expRes[0].Success | Should -BeTrue
            $expRes[0].EventId | Should -Be 5004
            $content = Get-Content -Path $tmpCsv -Raw
            $content | Should -Match "'=CMD"
            $content | Should -Match "'\+OU=Test"
        }
        finally {
            if (Test-Path $tmpCsv) { Remove-Item -Path $tmpCsv -Force }
        }
    }

    It 'rejects path traversal on ExportReport' {
        $expCtx = $script:Context | Select-Object *
        $expCtx.ActionName = 'ExportReport'
        $res = Invoke-PluginAction -Context $expCtx -Items @([PSCustomObject]@{ OutputPath = 'C:\Temp\..\evil.csv'; Format = 'CSV'; Rows = @() })
        $res[0].Success | Should -BeFalse
        $res[0].Status | Should -Be 'ValidationFailed'
    }

    It 'rejects reserved Windows device names and UNC paths on ExportReport' {
        $expCtx = $script:Context | Select-Object *
        $expCtx.ActionName = 'ExportReport'

        $conRes = Invoke-PluginAction -Context $expCtx -Items @([PSCustomObject]@{ OutputPath = 'C:\Temp\CON.csv'; Format = 'CSV'; Rows = @() })
        $conRes[0].Success | Should -BeFalse
        $conRes[0].Status | Should -Be 'ValidationFailed'

        $uncRes = Invoke-PluginAction -Context $expCtx -Items @([PSCustomObject]@{ OutputPath = '\\evil.example.local\share\out.csv'; Format = 'CSV'; Rows = @() })
        $uncRes[0].Success | Should -BeFalse
        $uncRes[0].Status | Should -Be 'ValidationFailed'
    }
}
