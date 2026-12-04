#Requires -Version 7.0

BeforeAll {
    $script:ModuleRoot = Resolve-Path (Join-Path $PSScriptRoot '..\..\plugins\Mod.CiscoCUCM')
    $script:ManifestPath = Join-Path $script:ModuleRoot 'Mod.CiscoCUCM.psd1'
    Import-Module -Name $script:ManifestPath -Force
}

Describe 'Mod.CiscoCUCM' {
    BeforeEach {
        $script:Context = [PSCustomObject]@{
            CorrelationId = [guid]::NewGuid()
            OperatorSam   = 'it.admin'
            InitiatorUpn  = 'it.admin@mil'
            RdpSessionId  = 44
            MachineName   = 'JUMPBOX-01'
            ActionName    = 'ProvisionJabber'
        }

        $script:Config = [PSCustomObject]@{
            Environment = [PSCustomObject]@{
                CucmEndpointFqdn   = 'cucm01.corp.example.mil'
                CucmSecretFilePath = 'C:\ProgramData\MCCES-IT-TOOLS\Secrets\cucm-axl.dpapi'
                DomainNetBios      = 'CORP'
            }
            Cucm = [PSCustomObject]@{
                RoomSwapMode               = 'DirectAxlSwap'
                TriggerLdapSyncOnProvision = $true
                DnPools                    = @(
                    [PSCustomObject]@{
                        PoolName       = 'Student-Pool'
                        StartDn        = 5000
                        EndDn          = 5005
                        RoutePartition = 'PT_INTERNAL'
                    }
                )
            }
        }
    }

    It 'passes Test-ModuleManifest and exposes 3-function contract' {
        $manifest = Test-ModuleManifest -Path $script:ManifestPath -ErrorAction Stop
        $manifest.ExportedFunctions.Keys | Should -Contain 'Get-PluginManifest'
        $manifest.ExportedFunctions.Keys | Should -Contain 'Test-PluginPreFlight'
        $manifest.ExportedFunctions.Keys | Should -Contain 'Invoke-PluginAction'

        $meta = Get-PluginManifest
        $meta.Id | Should -Be 'Mod.CiscoCUCM'
        $meta.SupportedActions | Should -Contain 'ProvisionJabber'
        $meta.SupportedActions | Should -Contain 'SwapInstructorRoom'
        $meta.SupportedActions | Should -Contain 'TeardownUserPhones'
    }

    It 'provisions Jabber CSF with CUCM 15.0 SOAP XML, free DN lookup, doLdapSync (4005), and End User groups (4001)' {
        Mock -ModuleName Mod.CiscoCUCM Get-CucmApiCredential {
            return @{ Username = 'svc-mcces-it-axl'; Secret = 'TestSecret!123' }
        }
        Mock -ModuleName Mod.CiscoCUCM Invoke-RestMethod {
            param($Uri, $Headers, $Body)
            $Uri | Should -Be 'https://cucm01.corp.example.mil:8443/axl/'
            $PSBoundParameters.ContainsKey('SkipCertificateCheck') | Should -BeFalse

            if ($Headers['SOAPAction'] -like '*executeSQLQuery*') {
                return ([xml]'<soapenv:Envelope xmlns:soapenv="http://schemas.xmlsoap.org/soap/envelope/"><soapenv:Body><ns:executeSQLQueryResponse xmlns:ns="http://www.cisco.com/AXL/API/15.0"><return><row><dnorpattern>5000</dnorpattern></row></return></ns:executeSQLQueryResponse></soapenv:Body></soapenv:Envelope>')
            }
            return ([xml]'<soapenv:Envelope xmlns:soapenv="http://schemas.xmlsoap.org/soap/envelope/"><soapenv:Body><ok/></soapenv:Body></soapenv:Envelope>')
        }

        $items = @([PSCustomObject]@{ SamAccountName = 'jane.doe'; DisplayName = 'Doe SSgt Jane' })
        $results = Invoke-PluginAction -Context $script:Context -Items $items -Config $script:Config

        $results.Count | Should -Be 2
        $results[0].EventId | Should -Be 4005
        $results[1].EventId | Should -Be 4001
        $results[1].Success | Should -BeTrue
        $results[1].Target | Should -Be 'CSFJANEDOE'
        $results[1].AfterState.DirectoryNumber | Should -Be '5001'

        Should -Invoke -ModuleName Mod.CiscoCUCM Invoke-RestMethod -Times 1 -Exactly -ParameterFilter {
            $Headers['SOAPAction'] -like '*addLine*' -and
            $Body -match 'http://www\.cisco\.com/AXL/API/15\.0' -and
            $Body -match '<pattern>5001</pattern>' -and
            $Body -match 'it\.admin@mil'
        }

        Should -Invoke -ModuleName Mod.CiscoCUCM Invoke-RestMethod -Times 1 -Exactly -ParameterFilter {
            $Headers['SOAPAction'] -like '*addPhone*' -and
            $Body -match '<name>CSFJANEDOE</name>' -and
            $Body -match '<product>Cisco Unified Client Services Framework</product>' -and
            $Body -match 'it\.admin@mil'
        }

        Should -Invoke -ModuleName Mod.CiscoCUCM Invoke-RestMethod -Times 1 -Exactly -ParameterFilter {
            $Headers['SOAPAction'] -like '*updateUser*' -and
            $Body -match 'Standard CCM End Users' -and
            $Body -match 'Standard CTI Enabled'
        }
    }

    It 'executes DirectAxlSwap updatePhone + applyPhone without reboot (Event 4010)' {
        Mock -ModuleName Mod.CiscoCUCM Get-CucmApiCredential {
            return @{ Username = 'svc-mcces-it-axl'; Secret = 'TestSecret!123' }
        }
        Mock -ModuleName Mod.CiscoCUCM Invoke-RestMethod {
            return ([xml]'<soapenv:Envelope xmlns:soapenv="http://schemas.xmlsoap.org/soap/envelope/"><soapenv:Body><ok/></soapenv:Body></soapenv:Envelope>')
        }

        $swapCtx = $script:Context | Select-Object *
        $swapCtx.ActionName = 'SwapInstructorRoom'
        $items = @(
            [PSCustomObject]@{
                DestinationPhoneMac = 'SEP001122334455'
                InstructorId        = 'INST-01'
                DisplayName         = 'Miller SSgt Alex'
                Extension           = '4101'
            }
        )

        $results = Invoke-PluginAction -Context $swapCtx -Items $items -Config $script:Config
        $results[0].Success | Should -BeTrue
        $results[0].EventId | Should -Be 4010

        Should -Invoke -ModuleName Mod.CiscoCUCM Invoke-RestMethod -Times 1 -Exactly -ParameterFilter {
            $Headers['SOAPAction'] -like '*updatePhone*' -and
            $Body -match '<name>SEP001122334455</name>' -and
            $Body -match '<ownerUserName>INST-01</ownerUserName>' -and
            $Body -match 'it\.admin@mil'
        }

        Should -Invoke -ModuleName Mod.CiscoCUCM Invoke-RestMethod -Times 1 -Exactly -ParameterFilter {
            $Headers['SOAPAction'] -like '*applyPhone*' -and
            $Body -match '<name>SEP001122334455</name>'
        }
    }

    It 'executes ExtensionMobility logout then login when configured' {
        Mock -ModuleName Mod.CiscoCUCM Get-CucmApiCredential {
            return @{ Username = 'svc-mcces-it-axl'; Secret = 'EmSecret!123' }
        }
        Mock -ModuleName Mod.CiscoCUCM Invoke-RestMethod { return '<response><success/></response>' }

        $emConfig = $script:Config | Select-Object *
        $emConfig.Cucm = [PSCustomObject]@{
            RoomSwapMode = 'ExtensionMobility'
            DnPools      = $script:Config.Cucm.DnPools
        }
        $swapCtx = $script:Context | Select-Object *
        $swapCtx.ActionName = 'SwapInstructorRoom'

        $items = @([PSCustomObject]@{ DestinationPhoneMac = 'SEP001122334466'; InstructorId = 'INST-02'; Extension = '4102' })
        $results = Invoke-PluginAction -Context $swapCtx -Items $items -Config $emConfig

        $results[0].Success | Should -BeTrue
        $results[0].EventId | Should -Be 4010

        Should -Invoke -ModuleName Mod.CiscoCUCM Invoke-RestMethod -Times 1 -Exactly -ParameterFilter {
            $Uri -eq 'https://cucm01.corp.example.mil:8443/emservice/EMServiceServlet' -and
            $Body['xml'] -match '<logout>' -and
            $Body['xml'] -match 'SEP001122334466'
        }

        Should -Invoke -ModuleName Mod.CiscoCUCM Invoke-RestMethod -Times 1 -Exactly -ParameterFilter {
            $Uri -eq 'https://cucm01.corp.example.mil:8443/emservice/EMServiceServlet' -and
            $Body['xml'] -match '<login>' -and
            $Body['xml'] -match '<userID>INST-02</userID>'
        }
    }

    It 'supports TeardownUserPhones (Event 4015) and scrubs Authorization tokens on SOAP Fault (Event 4099)' {
        Mock -ModuleName Mod.CiscoCUCM Get-CucmApiCredential {
            return @{ Username = 'svc-mcces-it-axl'; Secret = 'TopSecret!123' }
        }
        Mock -ModuleName Mod.CiscoCUCM Invoke-RestMethod { return '<ok/>' }

        $tdCtx = $script:Context | Select-Object *
        $tdCtx.ActionName = 'TeardownUserPhones'
        $tdResults = Invoke-PluginAction -Context $tdCtx -Items @([PSCustomObject]@{ SamAccountName = 'jane.doe'; DirectoryNumber = '5001' }) -Config $script:Config
        $tdResults[0].Success | Should -BeTrue
        $tdResults[0].EventId | Should -Be 4015

        Should -Invoke -ModuleName Mod.CiscoCUCM Invoke-RestMethod -Times 1 -Exactly -ParameterFilter {
            $Headers['SOAPAction'] -like '*removePhone*' -and $Body -match '<name>CSFJANEDOE</name>'
        }
        Should -Invoke -ModuleName Mod.CiscoCUCM Invoke-RestMethod -Times 1 -Exactly -ParameterFilter {
            $Headers['SOAPAction'] -like '*removeLine*' -and $Body -match '<pattern>5001</pattern>'
        }

        # Verify SOAP fault logging redacts Authorization headers and maps to Event 4099
        Mock -ModuleName Mod.CiscoCUCM Invoke-RestMethod {
            throw [System.InvalidOperationException]::new('Authorization: Basic c3ZjLWl0d29ya2JlbmNoLWF4bDpUb3BTZWNyZXQhMTIz <faultstring>Duplicate DN</faultstring>')
        }
        $faultResults = Invoke-PluginAction -Context $script:Context -Items @([PSCustomObject]@{ SamAccountName = 'jane.doe' }) -Config $script:Config
        $faultResults[0].Success | Should -BeFalse
        $faultResults[0].EventId | Should -Be 4099
        $faultResults[0].Message | Should -Match 'Duplicate DN'
        $faultResults[0].TechnicalError | Should -Not -Match 'c3ZjLWl0d29ya2JlbmNoLWF4bDpUb3BTZWNyZXQhMTIz'
        $faultResults[0].TechnicalError | Should -Match '\[REDACTED\]'
    }

    It 'blocks DTD/XXE payloads in XML parsing without entity expansion' {
        $xxePayload = '<?xml version="1.0"?><!DOCTYPE foo [<!ENTITY xxe "EXFILTRATED">]><return><row><dnorpattern>&xxe;</dnorpattern></row></return>'
        InModuleScope Mod.CiscoCUCM -Parameters @{ Payload = $xxePayload } {
            param($Payload)
            { ConvertFrom-SafeXmlString -XmlContent $Payload } | Should -Throw '*DTD*'
        }
    }

    It 'rejects loopback or IP-literal CUCM endpoints to block SSRF targets (Event 4099)' {
        foreach ($badHost in @('127.0.0.1', 'localhost', '169.254.169.254')) {
            $badConfig = $script:Config | Select-Object *
            $badConfig.Environment = [PSCustomObject]@{
                CucmEndpointFqdn = $badHost
                CucmSecretFilePath = 'C:\ProgramData\MCCES-IT-TOOLS\Secrets\cucm-axl.dpapi'
            }
            $res = Test-PluginPreFlight -Context $script:Context -Items @([PSCustomObject]@{ SamAccountName = 'jane.doe' }) -Config $badConfig
            $res[0].Success | Should -BeFalse
            $res[0].EventId | Should -Be 4099
        }
    }
}
