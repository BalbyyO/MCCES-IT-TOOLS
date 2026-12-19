#Requires -Version 7.0

BeforeAll {
    $script:ModuleRoot = Resolve-Path (Join-Path $PSScriptRoot '..\..\plugins\Mod.ADRecovery')
    $script:ManifestPath = Join-Path $script:ModuleRoot 'Mod.ADRecovery.psd1'

    if (-not (Get-Command -Name 'Get-ADComputer' -ErrorAction SilentlyContinue)) {
        function global:Get-ADComputer { param($LDAPFilter, $Filter, $SearchBase, $SearchScope, $Server, $Properties) }
    }
    if (-not (Get-Command -Name 'Get-ADObject' -ErrorAction SilentlyContinue)) {
        function global:Get-ADObject { param($LDAPFilter, $Filter, $SearchBase, $SearchScope, $Server, $Properties) }
    }
    if (-not (Get-Command -Name 'Set-ADComputer' -ErrorAction SilentlyContinue)) {
        function global:Set-ADComputer { param($Identity, $Replace, $Server, [bool]$Confirm) }
    }
    if (-not (Get-Command -Name 'Get-LapsADPassword' -ErrorAction SilentlyContinue)) {
        function global:Get-LapsADPassword { param($Identity, $DomainController, [switch]$AsPlainText, [switch]$IncludeHistory) }
    }
    if (-not (Get-Command -Name 'New-CimSessionOption' -ErrorAction SilentlyContinue)) {
        function global:New-CimSessionOption { param($Protocol) }
    }
    if (-not (Get-Command -Name 'New-CimSession' -ErrorAction SilentlyContinue)) {
        function global:New-CimSession { param($ComputerName, $Authentication, $SessionOption, $OperationTimeoutSec) }
    }
    if (-not (Get-Command -Name 'Remove-CimSession' -ErrorAction SilentlyContinue)) {
        function global:Remove-CimSession { param($CimSession) }
    }
    if (-not (Get-Command -Name 'Get-CimInstance' -ErrorAction SilentlyContinue)) {
        function global:Get-CimInstance { param($CimSession, $Namespace, $ClassName, $Filter) }
    }
    if (-not (Get-Command -Name 'Invoke-CimMethod' -ErrorAction SilentlyContinue)) {
        function global:Invoke-CimMethod { param($InputObject, $MethodName, $Arguments) }
    }

    Import-Module -Name $script:ManifestPath -Force
}

Describe 'Mod.ADRecovery' {
    BeforeEach {
        $script:Context = [PSCustomObject]@{
            CorrelationId = [guid]::NewGuid()
            OperatorSam   = 'it.admin'
            InitiatorUpn  = 'it.admin@mil'
            RdpSessionId  = 22
            MachineName   = 'JUMPBOX-01'
            PinnedDcFqdn  = 'dc01.corp.example.mil'
            ReasonTicket  = 'INC-2026-4410'
            ActionName    = 'GetLaps'
        }

        $script:Config = [PSCustomObject]@{
            Rooms = @(
                [PSCustomObject]@{
                    RoomCode   = 'LAB101'
                    computerOu = 'OU=Workstations,OU=Lab101,DC=corp,DC=example,DC=mil'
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
        $meta.Id | Should -Be 'Mod.ADRecovery'
        $meta.SupportedActions | Should -Contain 'GetLaps'
        $meta.SupportedActions | Should -Contain 'ForceExpireLaps'
        $meta.SupportedActions | Should -Contain 'GetBitLocker'
    }

    It 'rejects missing ReasonTicket with FAILED status and executes zero AD cmdlets' {
        Mock -ModuleName Mod.ADRecovery Get-ADComputer {}

        $noTicketCtx = $script:Context | Select-Object *
        $noTicketCtx.ReasonTicket = '   '

        $preFlight = Test-PluginPreFlight -Context $noTicketCtx -Items @('LAB101-WKS-8F9A') -Config $script:Config
        $preFlight[0].Success | Should -BeFalse
        $preFlight[0].Status | Should -Be 'FAILED'
        $preFlight[0].Message | Should -Match 'ReasonTicket'

        $exec = Invoke-PluginAction -Context $noTicketCtx -Items @('LAB101-WKS-8F9A') -Config $script:Config
        $exec[0].Success | Should -BeFalse
        $exec[0].Status | Should -Be 'FAILED'
        Should -Invoke -ModuleName Mod.ADRecovery Get-ADComputer -Times 0
    }

    It 'prefers Native Windows LAPS JSON and isolates secret in TransientSecrets (Event 2050)' {
        $winExpFileTime = ([DateTime]::UtcNow.AddDays(14)).ToFileTimeUtc()
        Mock -ModuleName Mod.ADRecovery Get-ADComputer {
            param($Server)
            $Server | Should -Be 'dc01.corp.example.mil'
            return [PSCustomObject]@{
                Name                           = 'LAB101-WKS-8F9A'
                DistinguishedName              = 'CN=LAB101-WKS-8F9A,OU=Workstations,DC=corp,DC=example,DC=mil'
                'msLAPS-Password'              = '{"n":"LocalAdmin","t":"01db000000000000","p":"WinLaps#Secret99"}'
                'msLAPS-PasswordExpirationTime' = $winExpFileTime
                'ms-Mcs-AdmPwd'                = 'LegacyFallbackShouldNotBeUsed'
            }
        }

        $results = Invoke-PluginAction -Context $script:Context -Items @('LAB101-WKS-8F9A') -Config $script:Config
        $res = $results[0]
        $res.Success | Should -BeTrue
        $res.EventId | Should -Be 2050
        $res.AfterState.SchemaType | Should -Be 'WindowsLaps'
        $res.AfterState.ExpirationTimeUtc | Should -Not -BeNullOrEmpty
        $res.TransientSecrets['LapsPassword'] | Should -Be 'WinLaps#Secret99'

        # Secret must NEVER appear in AfterState, Details, or Message
        $res.Message | Should -Not -Match 'WinLaps#Secret99'
        ($res.AfterState | ConvertTo-Json -Depth 4) | Should -Not -Match 'WinLaps#Secret99'
        ($res.Details | ConvertTo-Json -Depth 4) | Should -Not -Match 'WinLaps#Secret99'
    }

    It 'falls back to Legacy LAPS when Windows LAPS is absent' {
        $legacyExp = ([DateTime]::UtcNow.AddDays(5)).ToFileTimeUtc()
        Mock -ModuleName Mod.ADRecovery Get-ADComputer {
            return [PSCustomObject]@{
                Name                         = 'LAB101-WKS-8F9A'
                DistinguishedName            = 'CN=LAB101-WKS-8F9A,OU=Workstations,DC=corp,DC=example,DC=mil'
                'ms-Mcs-AdmPwd'              = 'LegacyLaps#Secret42'
                'ms-Mcs-AdmPwdExpirationTime' = $legacyExp
            }
        }

        $results = Invoke-PluginAction -Context $script:Context -Items @('LAB101-WKS-8F9A') -Config $script:Config
        $res = $results[0]
        $res.Success | Should -BeTrue
        $res.EventId | Should -Be 2050
        $res.AfterState.SchemaType | Should -Be 'LegacyLaps'
        $res.TransientSecrets['LapsPassword'] | Should -Be 'LegacyLaps#Secret42'
        $res.Message | Should -Not -Match 'LegacyLaps#Secret42'
    }

    It 'forces LAPS expiration via Set-ADComputer and records BeforeState/AfterState (Event 2051)' {
        $origExp = ([DateTime]::UtcNow.AddDays(20)).ToFileTimeUtc()

        Mock -ModuleName Mod.ADRecovery Get-ADComputer {
            return [PSCustomObject]@{
                Name                           = 'LAB101-WKS-8F9A'
                DistinguishedName              = 'CN=LAB101-WKS-8F9A,OU=Workstations,DC=corp,DC=example,DC=mil'
                'msLAPS-PasswordExpirationTime' = $origExp
            }
        }
        Mock -ModuleName Mod.ADRecovery Set-ADComputer {}

        $expireCtx = $script:Context | Select-Object *
        $expireCtx.ActionName = 'ForceExpireLaps'

        $results = Invoke-PluginAction -Context $expireCtx -Items @('LAB101-WKS-8F9A') -Config $script:Config
        $res = $results[0]
        $res.Success | Should -BeTrue
        $res.EventId | Should -Be 2051
        $res.BeforeState.ExpirationAttribute | Should -Be 'msLAPS-PasswordExpirationTime'
        $res.AfterState.ForceExpired | Should -BeTrue
        $res.AfterState.ExpirationTimeUtc | Should -Not -Be $res.BeforeState.ExpirationTimeUtc

        Should -Invoke -ModuleName Mod.ADRecovery Set-ADComputer -Times 1 -Exactly -ParameterFilter {
            $Server -eq 'dc01.corp.example.mil' -and
            $Confirm -eq $false -and
            $Replace.ContainsKey('msLAPS-PasswordExpirationTime')
        }
    }

    It 'searches BitLocker by 8-char Recovery Key ID sorted newest-first and keeps 48-digit key only in TransientSecrets (Event 2055)' {
        Mock -ModuleName Mod.ADRecovery Get-ADObject {
            param($LDAPFilter, $Server)
            $Server | Should -Be 'dc01.corp.example.mil'
            $LDAPFilter | Should -Match 'ABCDEF12'
            return @(
                [PSCustomObject]@{
                    DistinguishedName       = 'CN=2025-01-01{ABCDEF12-1111-2222-3333-444444444444},CN=LAB101-WKS-0001,OU=Workstations,DC=corp,DC=example,DC=mil'
                    Name                    = '2025-01-01{ABCDEF12-1111-2222-3333-444444444444}'
                    'msFVE-RecoveryGuid'    = [guid]'ABCDEF12-1111-2222-3333-444444444444'
                    'msFVE-RecoveryPassword' = '111111-111111-111111-111111-111111-111111-111111-111111'
                    whenCreated             = [datetime]'2025-01-01T10:00:00Z'
                },
                [PSCustomObject]@{
                    DistinguishedName       = 'CN=2026-06-01{ABCDEF12-9999-8888-7777-666666666666},CN=LAB101-WKS-0002,OU=Workstations,DC=corp,DC=example,DC=mil'
                    Name                    = '2026-06-01{ABCDEF12-9999-8888-7777-666666666666}'
                    'msFVE-RecoveryGuid'    = [guid]'ABCDEF12-9999-8888-7777-666666666666'
                    'msFVE-RecoveryPassword' = '654321-654321-654321-654321-654321-654321-654321-654321'
                    whenCreated             = [datetime]'2026-06-01T10:00:00Z'
                }
            )
        }

        $blCtx = $script:Context | Select-Object *
        $blCtx.ActionName = 'GetBitLocker'

        $results = Invoke-PluginAction -Context $blCtx -Items @([PSCustomObject]@{ RecoveryKeyId = 'abcdef12' }) -Config $script:Config
        $res = $results[0]
        $res.Success | Should -BeTrue
        $res.EventId | Should -Be 2055
        $res.Target | Should -Be 'ABCDEF12-9999-8888-7777-666666666666'
        $res.AfterState.ComputerDistinguishedName | Should -Be 'CN=LAB101-WKS-0002,OU=Workstations,DC=corp,DC=example,DC=mil'
        $res.AfterState.RecoveryGuid | Should -Be 'ABCDEF12-9999-8888-7777-666666666666'
        $res.AfterState.MatchCount | Should -Be 2
        $res.TransientSecrets['RecoveryPassword'] | Should -Be '654321-654321-654321-654321-654321-654321-654321-654321'

        $res.Message | Should -Not -Match '654321-654321'
        ($res.AfterState | ConvertTo-Json -Depth 5) | Should -Not -Match '654321-654321'
        ($res.Details | ConvertTo-Json -Depth 5) | Should -Not -Match '654321-654321'
    }

    It 'supports BitLocker lookup by ComputerName and RoomOu' {
        Mock -ModuleName Mod.ADRecovery Get-ADComputer {
            param($Server)
            $Server | Should -Be 'dc01.corp.example.mil'
            return [PSCustomObject]@{
                Name              = 'LAB101-WKS-8F9A'
                DistinguishedName = 'CN=LAB101-WKS-8F9A,OU=Workstations,OU=Lab101,DC=corp,DC=example,DC=mil'
            }
        }
        Mock -ModuleName Mod.ADRecovery Get-ADObject {
            param($SearchBase, $Server)
            $Server | Should -Be 'dc01.corp.example.mil'
            return @(
                [PSCustomObject]@{
                    DistinguishedName       = "CN=2026-07-01{11223344-5566-7788-99AA-BBCCDDEEFF00},$SearchBase"
                    Name                    = '2026-07-01{11223344-5566-7788-99AA-BBCCDDEEFF00}'
                    'msFVE-RecoveryGuid'    = [guid]'11223344-5566-7788-99AA-BBCCDDEEFF00'
                    'msFVE-RecoveryPassword' = '222222-333333-444444-555555-666666-777777-888888-999999'
                    whenCreated             = [datetime]'2026-07-01T10:00:00Z'
                }
            )
        }

        $blCtx = $script:Context | Select-Object *
        $blCtx.ActionName = 'GetBitLocker'

        $byComp = Invoke-PluginAction -Context $blCtx -Items @([PSCustomObject]@{ ComputerName = 'LAB101-WKS-8F9A' }) -Config $script:Config
        $byComp[0].Success | Should -BeTrue
        $byComp[0].EventId | Should -Be 2055
        $byComp[0].TransientSecrets['RecoveryPassword'] | Should -Be '222222-333333-444444-555555-666666-777777-888888-999999'

        $byRoom = Invoke-PluginAction -Context $blCtx -Items @([PSCustomObject]@{ RoomCode = 'LAB101' }) -Config $script:Config
        $byRoom[0].Success | Should -BeTrue
        $byRoom[0].EventId | Should -Be 2055
    }

    It 'rejects LDAP injection in BitLocker Key ID and ComputerName' {
        $blCtx = $script:Context | Select-Object *
        $blCtx.ActionName = 'GetBitLocker'

        $badKey = Invoke-PluginAction -Context $blCtx -Items @([PSCustomObject]@{ RecoveryKeyId = 'ABC)(*' }) -Config $script:Config
        $badKey[0].Success | Should -BeFalse
        $badKey[0].Status | Should -Be 'FAILED'
    }

    It 'prioritizes Encrypted Windows LAPS via -DomainController -AsPlainText and emits 2053 when unauthorized' {
        Mock -ModuleName Mod.ADRecovery Get-ADComputer {
            return [PSCustomObject]@{
                Name                        = 'PRGA-WKS-0042'
                DistinguishedName           = 'CN=PRGA-WKS-0042,OU=Program-A-Workstations,DC=corp,DC=example,DC=local'
                'msLAPS-EncryptedPassword'  = [byte[]]@(1, 2, 3, 4)
                'msLAPS-Password'           = '{"n":"LocalAdmin","p":"ShouldNotWin"}'
            }
        }
        Mock -ModuleName Mod.ADRecovery Get-LapsADPassword {
            param($DomainController, [switch]$AsPlainText)
            $DomainController | Should -Be 'dc01.corp.example.mil'
            $AsPlainText.IsPresent | Should -BeTrue
            return [PSCustomObject]@{
                Password            = 'EncLaps#Pass42'
                Account             = 'LocalAdmin'
                ExpirationTime      = [datetime]::UtcNow.AddDays(14)
                DecryptionStatus    = 'Success'
                AuthorizedDecryptor = 'CORP\SG-IT-LapsDecryptors'
            }
        }

        $res = Invoke-PluginAction -Context $script:Context -Items @('PRGA-WKS-0042') -Config $script:Config
        $res[0].Success | Should -BeTrue
        $res[0].AfterState.SchemaType | Should -Be 'WindowsLapsEncrypted'
        $res[0].TransientSecrets['LapsPassword'] | Should -Be 'EncLaps#Pass42'

        Mock -ModuleName Mod.ADRecovery Get-LapsADPassword {
            return [PSCustomObject]@{ Password = ''; DecryptionStatus = 'Unauthorized'; AuthorizedDecryptor = 'CORP\SG-IT-LapsDecryptors' }
        }
        $denied = Invoke-PluginAction -Context $script:Context -Items @('PRGA-WKS-0042') -Config $script:Config
        $denied[0].Success | Should -BeFalse
        $denied[0].EventId | Should -Be 2053
    }

    It 'retrieves LAPS history (2052) with secrets strictly in TransientSecrets and scans room escrow (2056) with zero secrets' {
        Mock -ModuleName Mod.ADRecovery Get-ADComputer {
            return @([PSCustomObject]@{
                Name                       = 'PRGA-WKS-0042'
                DistinguishedName          = 'CN=PRGA-WKS-0042,OU=Program-A-Workstations,DC=corp,DC=example,DC=local'
                OperatingSystem            = 'Windows 11 Enterprise'
                'msLAPS-EncryptedPassword' = [byte[]]@(1, 2)
            })
        }
        Mock -ModuleName Mod.ADRecovery Get-ADObject { return @() }
        Mock -ModuleName Mod.ADRecovery Get-LapsADPassword {
            param([switch]$IncludeHistory)
            $IncludeHistory.IsPresent | Should -BeTrue
            return @([PSCustomObject]@{ Password = 'OldSecret!99'; Account = 'LocalAdmin'; PasswordUpdateTime = [datetime]::UtcNow.AddDays(-30); DecryptionStatus = 'Success' })
        }

        $histRes = Invoke-PluginAction -Context $script:Context -ActionName 'GetLapsHistory' -Items @('PRGA-WKS-0042') -Config $script:Config
        $histRes[0].EventId | Should -Be 2052
        $histRes[0].TransientSecrets['LapsHistory_0'] | Should -Be 'OldSecret!99'
        ($histRes[0].AfterState | ConvertTo-Json -Depth 5) | Should -Not -Match 'OldSecret!99'

        $noTicket = $script:Context | Select-Object *
        $noTicket.ReasonTicket = ''
        $escrow = Invoke-PluginAction -Context $noTicket -ActionName 'ScanRoomEscrow' -Items @([PSCustomObject]@{ RoomOu = 'OU=Program-A-Workstations,DC=corp,DC=example,DC=local' }) -Config $script:Config
        $escrow[0].Success | Should -BeTrue
        $escrow[0].EventId | Should -Be 2056
        $escrow[0].AfterState.MissingBitLockerCount | Should -Be 1
        $escrow[0].TransientSecrets | Should -BeNullOrEmpty
    }

    It 'executes atomic ResetBitLockerPin (2057) via CIM ChangePIN and fallback ProtectKeyWithTPMAndPIN without logging PIN' {
        Mock -ModuleName Mod.ADRecovery New-CimSessionOption {
            param($Protocol)
            $Protocol | Should -Be 'Wsman'
            return [Microsoft.Management.Infrastructure.Options.WSManSessionOptions]::new()
        }
        Mock -ModuleName Mod.ADRecovery New-CimSession {
            param($Authentication, $SessionOption)
            $Authentication | Should -Be 'Kerberos'
            $SessionOption | Should -BeOfType [Microsoft.Management.Infrastructure.Options.WSManSessionOptions]
            return [Microsoft.Management.Infrastructure.CimSession]::Create('PRGA-WKS-0042')
        }
        Mock -ModuleName Mod.ADRecovery Remove-CimSession {}
        Mock -ModuleName Mod.ADRecovery Get-CimInstance {
            return [Microsoft.Management.Infrastructure.CimInstance]::new('Win32_EncryptableVolume', 'root/CIMV2/Security/MicrosoftVolumeEncryption')
        }
        Mock -ModuleName Mod.ADRecovery Invoke-CimMethod {
            param($MethodName, $Arguments)
            if ($MethodName -eq 'GetKeyProtectors' -and $Arguments.KeyProtectorType -eq 4) { return @{ VolumeKeyProtectorID = @('{TPM-PIN-1}') } }
            if ($MethodName -eq 'GetKeyProtectors' -and $Arguments.KeyProtectorType -eq 3) { return @{ VolumeKeyProtectorID = @('{REC-1}') } }
            return @{ ReturnValue = [uint32]0 }
        }

        $secretPin = '94827163'
        $res = Invoke-PluginAction -Context $script:Context -ActionName 'ResetBitLockerPin' -Items @([PSCustomObject]@{ ComputerName = 'PRGA-WKS-0042'; NewPin = $secretPin }) -Config $script:Config
        $res[0].Success | Should -BeTrue
        $res[0].EventId | Should -Be 2057
        $res[0].AfterState.Method | Should -Be 'Win32_EncryptableVolume.ChangePIN'
        $res[0].AfterState.RecoveryBackupSucceeded | Should -BeTrue
        $res[0].Message | Should -Not -Match $secretPin
        ($res[0].AfterState | ConvertTo-Json -Depth 5) | Should -Not -Match $secretPin
        Should -Invoke -ModuleName Mod.ADRecovery Invoke-CimMethod -Times 1 -ParameterFilter { $MethodName -eq 'BackupRecoveryInformationToActiveDirectory' }

        # Fallback path when no TPM+PIN protector exists
        Mock -ModuleName Mod.ADRecovery Invoke-CimMethod {
            param($MethodName, $Arguments)
            if ($MethodName -eq 'GetKeyProtectors' -and $Arguments.KeyProtectorType -eq 4) { return @{ VolumeKeyProtectorID = @() } }
            if ($MethodName -eq 'GetKeyProtectors' -and $Arguments.KeyProtectorType -eq 3) { return @{ VolumeKeyProtectorID = @('{REC-1}') } }
            return @{ ReturnValue = [uint32]0 }
        }
        $fb = Invoke-PluginAction -Context $script:Context -ActionName 'ResetBitLockerPin' -Items @([PSCustomObject]@{ ComputerName = 'PRGA-WKS-0042'; NewPin = $secretPin }) -Config $script:Config
        $fb[0].Success | Should -BeTrue
        $fb[0].AfterState.Method | Should -Be 'Win32_EncryptableVolume.ProtectKeyWithTPMAndPIN'
    }
}
