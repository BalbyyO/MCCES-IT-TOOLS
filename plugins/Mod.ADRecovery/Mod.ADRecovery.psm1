#Requires -Version 7.0
Set-StrictMode -Version Latest

function Get-PluginManifest {
    <#
    .SYNOPSIS
        Returns plugin metadata for Mod.ADRecovery.
    .DESCRIPTION
        Declares LAPS lookup, LAPS force-expiration, and BitLocker recovery actions.
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param()

    return @{
        Id                = 'Mod.ADRecovery'
        Name              = 'AD Recovery & LAPS Operations'
        Version           = '2.0.1'
        Description       = 'Provides ticket-gated Encrypted/Legacy LAPS lookup & history, RBAC decryption diagnostics, multi-key BitLocker recovery, Room Escrow Health Scan, and gated Online PIN Reset with TransientSecrets isolation.'
        Author            = 'MCCES-IT-TOOLS'
        Category          = 'Recovery'
        RequiresElevation = $false
        RequiredRoles     = @('LapsDecrypt', 'BitLockerRecovery', 'BitLockerPinReset')
        Capabilities      = @('Read', 'WriteGated')
        SupportedActions  = @('GetLaps', 'GetLapsHistory', 'ForceExpireLaps', 'GetBitLocker', 'ScanRoomEscrow', 'GetHostMetadata', 'ResetBitLockerPin')
    }
}

function Test-PluginPreFlight {
    <#
    .SYNOPSIS
        Validates ReasonTicket, PinnedDcFqdn, and recovery lookup targets without returning secrets.
    .DESCRIPTION
        Enforces mandatory Context.ReasonTicket and verifies target computers or BitLocker search criteria in read-only mode.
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

    $action = Resolve-RequestedAction -Context $Context -DefaultAction 'GetLaps'
    $metadataOnlyActions = @('ScanRoomEscrow', 'GetHostMetadata')
    $ticketValidation = Test-ReasonTicket -Context $Context
    if (-not $ticketValidation.IsValid -and $metadataOnlyActions -notcontains $action) {
        return , ([object[]]@(Format-AdRecoveryStepResult -StepName 'PreFlight' -Success $false -Status 'FAILED' -EventId 2050 -Severity 'Security' -Message $ticketValidation.Message))
    }
    $effectiveTicket = if ($ticketValidation.IsValid) { $ticketValidation.Ticket } else { 'METADATA-ONLY' }

    $dcValidation = Get-ValidatedPinnedDc -Context $Context
    if (-not $dcValidation.IsValid) {
        return , ([object[]]@(Format-AdRecoveryStepResult -StepName 'PreFlight' -Success $false -Status 'FAILED' -EventId 2050 -Severity 'Error' -Message $dcValidation.Message -Target $dcValidation.Value))
    }

    $dc = $dcValidation.Value
    $itemList = @($Items)
    if ($itemList.Count -eq 0) {
        return , ([object[]]@(Format-AdRecoveryStepResult -StepName 'PreFlight' -Success $false -Status 'FAILED' -EventId 2050 -Severity 'Warning' -Message 'No recovery lookup items were supplied.'))
    }

    $results = @()
    foreach ($item in $itemList) {
        $itemAction = Resolve-ItemAction -Item $item -DefaultAction $action
        if ($itemAction -eq 'GetBitLocker') {
            $results += Test-BitLockerLookupPreFlight -Item $item -Config $Config -PinnedDc $dc -Ticket $effectiveTicket
            continue
        }
        if ($itemAction -eq 'ScanRoomEscrow') {
            $roomOu = (Get-ObjectField -InputObject $item -Names @('RoomOu', 'SearchBase', 'TargetComputerOuDn')).Trim()
            if (-not (Test-SafeDistinguishedName -Value $roomOu)) {
                $results += Format-AdRecoveryStepResult -StepName 'PreFlight' -Success $false -Status 'FAILED' -EventId 2056 -Severity 'Error' -Message "ScanRoomEscrow requires a valid RoomOu DN (got '$roomOu')." -Target $roomOu
            }
            else {
                $results += Format-AdRecoveryStepResult -StepName 'PreFlight' -Success $true -Status 'Ready' -EventId 2056 -Severity 'Info' -Message "Room Escrow Health Scan ready for '$roomOu'." -Target $roomOu
            }
            continue
        }
        if ($itemAction -eq 'ResetBitLockerPin') {
            $compNamePin = Resolve-TargetComputerName -Item $item
            if (-not (Test-SafeComputerName -Value $compNamePin)) {
                $results += Format-AdRecoveryStepResult -StepName 'PreFlight' -Success $false -Status 'FAILED' -EventId 2057 -Severity 'Error' -Message "Invalid computer name '$compNamePin' for Online PIN Reset." -Target $compNamePin
            }
            else {
                $results += Format-AdRecoveryStepResult -StepName 'PreFlight' -Success $true -Status 'Ready' -EventId 2057 -Severity 'Info' -Message "Online BitLocker PIN Reset pre-flight ready for '$compNamePin' (atomic Win32_EncryptableVolume.ChangePIN + AD recovery backup; PIN never logged)." -Target $compNamePin -AfterState @{
                    ComputerName = $compNamePin
                    Method       = 'Win32_EncryptableVolume.ChangePIN'
                    ReasonTicket = $effectiveTicket
                }
            }
            continue
        }

        $compName = Resolve-TargetComputerName -Item $item
        if (-not (Test-SafeComputerName -Value $compName)) {
            $results += Format-AdRecoveryStepResult -StepName 'PreFlight' -Success $false -Status 'FAILED' -EventId 2050 -Severity 'Error' -Message "Invalid computer name '$compName'." -Target $compName
            continue
        }

        try {
            $escapedName = Protect-LdapFilterValue -Value $compName
            $comp = Get-ADComputer -LDAPFilter "(name=$escapedName)" -Server $dc -Properties 'DistinguishedName', 'msLAPS-PasswordExpirationTime', 'ms-Mcs-AdmPwdExpirationTime' -ErrorAction Stop
            if ($null -eq $comp) {
                $results += Format-AdRecoveryStepResult -StepName 'PreFlight' -Success $false -Status 'NotFound' -EventId 2050 -Severity 'Warning' -Message "Computer '$compName' was not found on DC '$dc'." -Target $compName
                continue
            }

            $results += Format-AdRecoveryStepResult -StepName 'PreFlight' -Success $true -Status 'Ready' -EventId 2000 -Severity 'Info' -Message "Recovery pre-flight ready for '$compName' under ticket '$effectiveTicket'." -Target $compName -AfterState @{
                ComputerName      = $compName
                DistinguishedName = Get-ObjectField -InputObject $comp -Names @('DistinguishedName')
                ReasonTicket      = $effectiveTicket
                Action            = $itemAction
            }
        }
        catch {
            $friendly = ConvertTo-FriendlyAdError -ErrorRecord $_ -Operation 'recovery pre-flight lookup' -Target $compName
            $results += Format-AdRecoveryStepResult -StepName 'PreFlight' -Success $false -Status 'FAILED' -EventId 2050 -Severity 'Error' -Message $friendly.Message -Target $compName -TechnicalError $friendly.TechnicalError
        }
    }

    return , ([object[]]$results)
}

function Invoke-PluginAction {
    <#
    .SYNOPSIS
        Executes ticket-gated LAPS lookup, LAPS force-expiration, or BitLocker recovery lookup.
    .DESCRIPTION
        Returns recovery passwords strictly in TransientSecrets while auditing metadata and GUIDs.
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

    $defaultAction = if (-not [string]::IsNullOrWhiteSpace($ActionName)) {
        $ActionName.Trim()
    }
    else {
        Resolve-RequestedAction -Context $Context -DefaultAction 'GetLaps'
    }

    $metadataOnlyActions = @('ScanRoomEscrow', 'GetHostMetadata')
    $ticketValidation = Test-ReasonTicket -Context $Context
    if (-not $ticketValidation.IsValid -and $metadataOnlyActions -notcontains $defaultAction) {
        return , ([object[]]@(Format-AdRecoveryStepResult -StepName 'InvokeAction' -Success $false -Status 'FAILED' -EventId 2050 -Severity 'Security' -Message $ticketValidation.Message))
    }
    $effectiveTicket = if ($ticketValidation.IsValid) { $ticketValidation.Ticket } else { 'METADATA-ONLY' }

    $dcValidation = Get-ValidatedPinnedDc -Context $Context
    if (-not $dcValidation.IsValid) {
        return , ([object[]]@(Format-AdRecoveryStepResult -StepName 'InvokeAction' -Success $false -Status 'FAILED' -EventId 2050 -Severity 'Error' -Message $dcValidation.Message -Target $dcValidation.Value))
    }

    $dc = $dcValidation.Value

    $itemList = @($Items)
    if ($itemList.Count -eq 0) {
        return , ([object[]]@(Format-AdRecoveryStepResult -StepName $defaultAction -Success $false -Status 'FAILED' -EventId 2050 -Severity 'Warning' -Message 'No recovery targets were supplied.'))
    }

    $results = @()
    foreach ($item in $itemList) {
        $itemAction = Resolve-ItemAction -Item $item -DefaultAction $defaultAction
        switch ($itemAction) {
            'GetLaps' {
                $results += Invoke-GetLapsAction -Item $item -PinnedDc $dc -Ticket $effectiveTicket
            }
            'GetLapsHistory' {
                $results += Invoke-GetLapsHistoryAction -Item $item -PinnedDc $dc -Ticket $effectiveTicket
            }
            'ForceExpireLaps' {
                $results += Invoke-ForceExpireLapsAction -Item $item -PinnedDc $dc -Ticket $effectiveTicket
            }
            'GetBitLocker' {
                $results += Invoke-GetBitLockerAction -Item $item -Config $Config -PinnedDc $dc -Ticket $effectiveTicket
            }
            'ScanRoomEscrow' {
                $results += Invoke-ScanRoomEscrowAction -Item $item -Config $Config -PinnedDc $dc
            }
            'GetHostMetadata' {
                $results += Invoke-GetHostMetadataAction -Item $item -PinnedDc $dc
            }
            'ResetBitLockerPin' {
                $results += Invoke-ResetBitLockerPinAction -Item $item -Context $Context -PinnedDc $dc -Ticket $effectiveTicket
            }
            default {
                $results += Format-AdRecoveryStepResult -StepName $itemAction -Success $false -Status 'FAILED' -EventId 2050 -Severity 'Error' -Message "Unsupported Mod.ADRecovery action '$itemAction'."
            }
        }
    }

    return , ([object[]]$results)
}

function Invoke-GetLapsAction {
    param(
        [object]$Item,
        [string]$PinnedDc,
        [string]$Ticket
    )

    $compName = Resolve-TargetComputerName -Item $Item
    if (-not (Test-SafeComputerName -Value $compName)) {
        return Format-AdRecoveryStepResult -StepName 'GetLaps' -Success $false -Status 'FAILED' -EventId 2050 -Severity 'Error' -Message "Invalid computer name '$compName'." -Target $compName
    }

    try {
        $escapedName = Protect-LdapFilterValue -Value $compName
        $props = @(
            'DistinguishedName',
            'Name',
            'msLAPS-Password',
            'msLAPS-EncryptedPassword',
            'msLAPS-PasswordExpirationTime',
            'ms-Mcs-AdmPwd',
            'ms-Mcs-AdmPwdExpirationTime'
        )
        $comp = Get-ADComputer -LDAPFilter "(name=$escapedName)" -Server $PinnedDc -Properties $props -ErrorAction Stop
        if ($null -eq $comp) {
            return Format-AdRecoveryStepResult -StepName 'GetLaps' -Success $false -Status 'FAILED' -EventId 2050 -Severity 'Error' -Message "Computer '$compName' was not found on DC '$PinnedDc'." -Target $compName
        }

        $compDn = Get-ObjectField -InputObject $comp -Names @('DistinguishedName')
        $winLapsRaw = Get-ObjectPropertyRaw -InputObject $comp -Names @('msLAPS-Password')
        $winEncLapsRaw = Get-ObjectPropertyRaw -InputObject $comp -Names @('msLAPS-EncryptedPassword')
        $winExpRaw = Get-ObjectPropertyRaw -InputObject $comp -Names @('msLAPS-PasswordExpirationTime')
        $legacySecretRaw = Get-ObjectPropertyRaw -InputObject $comp -Names @('ms-Mcs-AdmPwd')
        $legacyExpRaw = Get-ObjectPropertyRaw -InputObject $comp -Names @('ms-Mcs-AdmPwdExpirationTime')

        $secretValue = $null
        $accountName = $null
        $schemaType = $null
        $decryptionStatus = 'NotApplicable'
        $authorizedDecryptor = ''
        $expirationUtc = Convert-FileTimeToUtcIso -RawValue $winExpRaw

        # Priority 1: Encrypted Windows LAPS (uses -DomainController and -AsPlainText)
        if ($null -ne $winEncLapsRaw -and (Get-Command -Name 'Get-LapsADPassword' -ErrorAction SilentlyContinue)) {
            $schemaType = 'WindowsLapsEncrypted'
            try {
                $lapsResult = Get-LapsADPassword -Identity $compDn -DomainController $PinnedDc -AsPlainText -ErrorAction Stop
                if ($null -ne $lapsResult) {
                    $decStatusRaw = Get-ObjectField -InputObject $lapsResult -Names @('DecryptionStatus')
                    $decryptionStatus = if (-not [string]::IsNullOrWhiteSpace($decStatusRaw)) { $decStatusRaw } else { 'Success' }
                    $authorizedDecryptor = Get-ObjectField -InputObject $lapsResult -Names @('AuthorizedDecryptor')
                    $secretValue = Get-ObjectField -InputObject $lapsResult -Names @('Password')
                    $accountName = Get-ObjectField -InputObject $lapsResult -Names @('Account')
                    $expProp = Get-ObjectPropertyRaw -InputObject $lapsResult -Names @('ExpirationTime')
                    if ($expProp -is [datetime]) {
                        $expirationUtc = $expProp.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
                    }
                    if ([string]::IsNullOrEmpty($secretValue) -and $decryptionStatus -notmatch '^(Success|NotEncrypted)$') {
                        return Format-AdRecoveryStepResult -StepName 'GetLaps' -Success $false -Status 'DecryptDenied' -EventId 2053 -Severity 'Security' -Message "Encrypted Windows LAPS password for '$compName' could not be decrypted (Status: $decryptionStatus; AuthorizedDecryptor: $authorizedDecryptor). Verify membership in your LAPS Decryptor RBAC group." -Target $compName -AfterState @{
                            ComputerName        = $compName
                            SchemaType          = $schemaType
                            DecryptionStatus    = $decryptionStatus
                            AuthorizedDecryptor = $authorizedDecryptor
                            ReasonTicket        = $Ticket
                        } -Details @{
                            pinned_dc            = $PinnedDc
                            schema_type          = $schemaType
                            decryption_status    = $decryptionStatus
                            authorized_decryptor = $authorizedDecryptor
                            reason_ticket        = $Ticket
                        }
                    }
                }
            }
            catch {
                $errMsg = if ($null -ne $_.Exception) { $_.Exception.Message } else { [string]$_ }
                return Format-AdRecoveryStepResult -StepName 'GetLaps' -Success $false -Status 'DecryptDenied' -EventId 2053 -Severity 'Security' -Message "Encrypted Windows LAPS decryption failed for '$compName'. Check AD LAPS decryption permissions: $errMsg" -Target $compName -Details @{
                    pinned_dc     = $PinnedDc
                    schema_type   = $schemaType
                    reason_ticket = $Ticket
                } -TechnicalError $errMsg
            }
        }
        # Priority 2: Cleartext Windows LAPS (msLAPS-Password)
        elseif ($null -ne $winLapsRaw -and -not [string]::IsNullOrWhiteSpace([string]$winLapsRaw)) {
            $schemaType = 'WindowsLaps'
            $decryptionStatus = 'Cleartext'
            $parsed = ConvertFrom-WindowsLapsJson -RawJson ([string]$winLapsRaw)
            $secretValue = $parsed.Secret
            $accountName = $parsed.AccountName
            if (-not [string]::IsNullOrWhiteSpace($parsed.UpdateTimestampUtc) -and [string]::IsNullOrWhiteSpace($expirationUtc)) {
                $expirationUtc = $parsed.UpdateTimestampUtc
            }
        }
        # Priority 3: Legacy LAPS (ms-Mcs-AdmPwd)
        elseif ($null -ne $legacySecretRaw -and -not [string]::IsNullOrWhiteSpace([string]$legacySecretRaw)) {
            $schemaType = 'LegacyLaps'
            $decryptionStatus = 'LegacyCleartext'
            $secretValue = [string]$legacySecretRaw
            $expirationUtc = Convert-FileTimeToUtcIso -RawValue $legacyExpRaw
        }

        if ([string]::IsNullOrEmpty($secretValue)) {
            return Format-AdRecoveryStepResult -StepName 'GetLaps' -Success $false -Status 'FAILED' -EventId 2050 -Severity 'Warning' -Message "No Windows LAPS or Legacy LAPS credential is stored for '$compName'." -Target $compName
        }

        $secrets = @{ LapsPassword = $secretValue }
        if (-not [string]::IsNullOrWhiteSpace($accountName)) {
            $secrets['LapsAccount'] = $accountName
        }

        return Format-AdRecoveryStepResult -StepName 'GetLaps' -Success $true -Status 'Completed' -EventId 2050 -Severity 'Security' -Message "Retrieved $schemaType credential metadata for '$compName' (Ticket: $Ticket)." -Target $compName -AfterState @{
            ComputerName        = $compName
            DistinguishedName   = $compDn
            SchemaType          = $schemaType
            AccountName         = $accountName
            DecryptionStatus    = $decryptionStatus
            AuthorizedDecryptor = $authorizedDecryptor
            ExpirationTimeUtc   = $expirationUtc
            ReasonTicket        = $Ticket
        } -Details @{
            pinned_dc         = $PinnedDc
            schema_type       = $schemaType
            decryption_status = $decryptionStatus
            reason_ticket     = $Ticket
        } -TransientSecrets $secrets
    }
    catch {
        $friendly = ConvertTo-FriendlyAdError -ErrorRecord $_ -Operation 'retrieve LAPS credential' -Target $compName
        return Format-AdRecoveryStepResult -StepName 'GetLaps' -Success $false -Status 'FAILED' -EventId 2050 -Severity 'Error' -Message $friendly.Message -Target $compName -TechnicalError $friendly.TechnicalError
    }
}

function Invoke-GetLapsHistoryAction {
    param(
        [object]$Item,
        [string]$PinnedDc,
        [string]$Ticket
    )

    $compName = Resolve-TargetComputerName -Item $Item
    if (-not (Test-SafeComputerName -Value $compName)) {
        return Format-AdRecoveryStepResult -StepName 'GetLapsHistory' -Success $false -Status 'FAILED' -EventId 2052 -Severity 'Error' -Message "Invalid computer name '$compName'." -Target $compName
    }

    if (-not (Get-Command -Name 'Get-LapsADPassword' -ErrorAction SilentlyContinue)) {
        return Format-AdRecoveryStepResult -StepName 'GetLapsHistory' -Success $false -Status 'Unavailable' -EventId 2052 -Severity 'Warning' -Message "Get-LapsADPassword cmdlet is not available on this host; Windows LAPS history requires the Windows LAPS PowerShell module." -Target $compName
    }

    try {
        $escapedName = Protect-LdapFilterValue -Value $compName
        $comp = Get-ADComputer -LDAPFilter "(name=$escapedName)" -Server $PinnedDc -Properties 'DistinguishedName' -ErrorAction Stop
        if ($null -eq $comp) {
            return Format-AdRecoveryStepResult -StepName 'GetLapsHistory' -Success $false -Status 'NotFound' -EventId 2052 -Severity 'Warning' -Message "Computer '$compName' was not found on DC '$PinnedDc'." -Target $compName
        }

        $compDn = Get-ObjectField -InputObject $comp -Names @('DistinguishedName')
        $historyEntries = @(Get-LapsADPassword -Identity $compDn -DomainController $PinnedDc -IncludeHistory -AsPlainText -ErrorAction Stop)
        $metadata = @()
        $secrets = @{}
        $idx = 0
        foreach ($entry in $historyEntries) {
            if ($null -eq $entry) { continue }
            $pwdVal = Get-ObjectField -InputObject $entry -Names @('Password')
            $acct = Get-ObjectField -InputObject $entry -Names @('Account')
            $updRaw = Get-ObjectPropertyRaw -InputObject $entry -Names @('PasswordUpdateTime', 'UpdateTime')
            $updIso = if ($updRaw -is [datetime]) { $updRaw.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ') } else { [string]$updRaw }
            $decStatus = Get-ObjectField -InputObject $entry -Names @('DecryptionStatus')
            $metadata += @{
                Index            = $idx
                AccountName      = $acct
                UpdateTimeUtc    = $updIso
                DecryptionStatus = $decStatus
                HasPassword      = (-not [string]::IsNullOrEmpty($pwdVal))
            }
            if (-not [string]::IsNullOrEmpty($pwdVal)) {
                $secrets["LapsHistory_$idx"] = $pwdVal
            }
            $idx++
        }

        return Format-AdRecoveryStepResult -StepName 'GetLapsHistory' -Success $true -Status 'Completed' -EventId 2052 -Severity 'Security' -Message "Retrieved $($metadata.Count) Windows LAPS history entry/entries for '$compName' (Ticket: $Ticket)." -Target $compName -AfterState @{
            ComputerName = $compName
            EntryCount   = $metadata.Count
            Entries      = $metadata
            ReasonTicket = $Ticket
        } -Details @{
            pinned_dc     = $PinnedDc
            entry_count   = $metadata.Count
            reason_ticket = $Ticket
        } -TransientSecrets $secrets
    }
    catch {
        $friendly = ConvertTo-FriendlyAdError -ErrorRecord $_ -Operation 'retrieve Windows LAPS history' -Target $compName
        return Format-AdRecoveryStepResult -StepName 'GetLapsHistory' -Success $false -Status 'DecryptDenied' -EventId 2053 -Severity 'Security' -Message $friendly.Message -Target $compName -TechnicalError $friendly.TechnicalError
    }
}

function Invoke-ScanRoomEscrowAction {
    param(
        [object]$Item,
        [object]$Config,
        [string]$PinnedDc
    )

    $roomOu = (Get-ObjectField -InputObject $Item -Names @('RoomOu', 'SearchBase', 'TargetComputerOuDn')).Trim()
    if (-not (Test-SafeDistinguishedName -Value $roomOu)) {
        return Format-AdRecoveryStepResult -StepName 'ScanRoomEscrow' -Success $false -Status 'ValidationFailed' -EventId 2056 -Severity 'Error' -Message "A valid RoomOu DN is required for ScanRoomEscrow (got '$roomOu')." -Target $roomOu
    }

    try {
        $computers = @(Get-ADComputer -Filter * -SearchBase $roomOu -SearchScope Subtree -Server $PinnedDc -Properties 'Name', 'DistinguishedName', 'OperatingSystem', 'Enabled', 'msLAPS-EncryptedPassword', 'msLAPS-Password', 'msLAPS-PasswordExpirationTime', 'ms-Mcs-AdmPwd', 'ms-Mcs-AdmPwdExpirationTime' -ErrorAction Stop)
        $rows = @()
        $missingBitLocker = 0
        $missingLaps = 0
        foreach ($comp in $computers) {
            $cName = Get-ObjectField -InputObject $comp -Names @('Name')
            $cDn = Get-ObjectField -InputObject $comp -Names @('DistinguishedName')
            $blCount = 0
            try {
                $blObjs = @(Get-ADObject -LDAPFilter '(objectClass=msFVE-RecoveryInformation)' -SearchBase $cDn -SearchScope OneLevel -Server $PinnedDc -ErrorAction Stop)
                $blCount = $blObjs.Count
            }
            catch {
                $blCount = 0
            }

            $hasEncLaps = $null -ne (Get-ObjectPropertyRaw -InputObject $comp -Names @('msLAPS-EncryptedPassword'))
            $hasClearLaps = $null -ne (Get-ObjectPropertyRaw -InputObject $comp -Names @('msLAPS-Password'))
            $hasLegacyLaps = $null -ne (Get-ObjectPropertyRaw -InputObject $comp -Names @('ms-Mcs-AdmPwd'))
            $lapsType = if ($hasEncLaps) { 'WindowsLapsEncrypted' } elseif ($hasClearLaps) { 'WindowsLaps' } elseif ($hasLegacyLaps) { 'LegacyLaps' } else { 'Missing' }

            if ($blCount -eq 0) { $missingBitLocker++ }
            if ($lapsType -eq 'Missing') { $missingLaps++ }

            $rows += @{
                ComputerName      = $cName
                DistinguishedName = $cDn
                OperatingSystem   = Get-ObjectField -InputObject $comp -Names @('OperatingSystem')
                BitLockerKeyCount = $blCount
                LapsSchemaType    = $lapsType
                EscrowStatus      = if ($blCount -eq 0 -or $lapsType -eq 'Missing') { 'MISSING ESCROW' } else { 'SYNCED' }
            }
        }

        $extSourceEnabled = $false
        $extSourceName = 'None'
        if ($null -ne $Config) {
            $envObj = Get-ObjectPropertyRaw -InputObject $Config -Names @('Environment', 'environment')
            $emObj = if ($null -ne $envObj) { Get-ObjectPropertyRaw -InputObject $envObj -Names @('EndpointManagerBitLockerSource', 'endpointManagerBitLockerSource') } else { $null }
            if ($null -ne $emObj) {
                $extSourceEnabled = (Get-ObjectPropertyRaw -InputObject $emObj -Names @('Enabled', 'enabled')) -eq $true
                $extSourceName = Get-ObjectField -InputObject $emObj -Names @('ProviderName', 'providerName')
            }
        }

        return Format-AdRecoveryStepResult -StepName 'ScanRoomEscrow' -Success $true -Status 'Completed' -EventId 2056 -Severity $(if ($missingBitLocker -gt 0 -or $missingLaps -gt 0) { 'Warning' } else { 'Info' }) -Message "Escrow health scan for '$roomOu': $($computers.Count) host(s), $missingBitLocker missing BitLocker, $missingLaps missing LAPS." -Target $roomOu -AfterState @{
            RoomOu                      = $roomOu
            HostCount                   = $computers.Count
            MissingBitLockerCount       = $missingBitLocker
            MissingLapsCount            = $missingLaps
            EndpointManagerSource       = $extSourceName
            EndpointManagerSourceActive = $extSourceEnabled
            Hosts                       = $rows
        } -Details @{
            pinned_dc               = $PinnedDc
            host_count              = $computers.Count
            missing_bitlocker_count = $missingBitLocker
            missing_laps_count      = $missingLaps
        }
    }
    catch {
        $friendly = ConvertTo-FriendlyAdError -ErrorRecord $_ -Operation 'room escrow health scan' -Target $roomOu
        return Format-AdRecoveryStepResult -StepName 'ScanRoomEscrow' -Success $false -Status 'FAILED' -EventId 2056 -Severity 'Error' -Message $friendly.Message -Target $roomOu -TechnicalError $friendly.TechnicalError
    }
}

function Invoke-GetHostMetadataAction {
    param([object]$Item, [string]$PinnedDc)

    $compName = Resolve-TargetComputerName -Item $Item
    if (-not (Test-SafeComputerName -Value $compName)) {
        return Format-AdRecoveryStepResult -StepName 'GetHostMetadata' -Success $false -Status 'ValidationFailed' -EventId 2050 -Severity 'Error' -Message "Invalid computer name '$compName'." -Target $compName
    }

    try {
        $escapedName = Protect-LdapFilterValue -Value $compName
        $comp = Get-ADComputer -LDAPFilter "(name=$escapedName)" -Server $PinnedDc -Properties 'Name', 'DistinguishedName', 'OperatingSystem', 'Enabled', 'LastLogonDate', 'msLAPS-EncryptedPassword', 'msLAPS-Password', 'msLAPS-PasswordExpirationTime', 'ms-Mcs-AdmPwd', 'ms-Mcs-AdmPwdExpirationTime' -ErrorAction Stop
        if ($null -eq $comp) {
            return Format-AdRecoveryStepResult -StepName 'GetHostMetadata' -Success $false -Status 'NotFound' -EventId 2050 -Severity 'Warning' -Message "Computer '$compName' was not found on DC '$PinnedDc'." -Target $compName
        }

        $compDn = Get-ObjectField -InputObject $comp -Names @('DistinguishedName')
        $blObjs = @(Get-ADObject -LDAPFilter '(objectClass=msFVE-RecoveryInformation)' -SearchBase $compDn -SearchScope OneLevel -Server $PinnedDc -ErrorAction Stop)
        $hasEncLaps = $null -ne (Get-ObjectPropertyRaw -InputObject $comp -Names @('msLAPS-EncryptedPassword'))
        $hasClearLaps = $null -ne (Get-ObjectPropertyRaw -InputObject $comp -Names @('msLAPS-Password'))
        $hasLegacyLaps = $null -ne (Get-ObjectPropertyRaw -InputObject $comp -Names @('ms-Mcs-AdmPwd'))
        $lapsType = if ($hasEncLaps) { 'WindowsLapsEncrypted' } elseif ($hasClearLaps) { 'WindowsLaps' } elseif ($hasLegacyLaps) { 'LegacyLaps' } else { 'Missing' }
        $lastLogonRaw = Get-ObjectPropertyRaw -InputObject $comp -Names @('LastLogonDate')
        $lastLogonIso = if ($lastLogonRaw -is [datetime]) { $lastLogonRaw.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ') } else { [string]$lastLogonRaw }

        return Format-AdRecoveryStepResult -StepName 'GetHostMetadata' -Success $true -Status 'Completed' -EventId 2056 -Severity 'Info' -Message "Loaded metadata for '$compName' (LAPS: $lapsType; BitLocker Keys: $($blObjs.Count))." -Target $compName -AfterState @{
            ComputerName      = $compName
            DistinguishedName = $compDn
            OperatingSystem   = Get-ObjectField -InputObject $comp -Names @('OperatingSystem')
            Enabled           = (Get-ObjectPropertyRaw -InputObject $comp -Names @('Enabled')) -ne $false
            LastLogonUtc      = $lastLogonIso
            LapsSchemaType    = $lapsType
            BitLockerKeyCount = $blObjs.Count
        }
    }
    catch {
        $friendly = ConvertTo-FriendlyAdError -ErrorRecord $_ -Operation 'get host metadata' -Target $compName
        return Format-AdRecoveryStepResult -StepName 'GetHostMetadata' -Success $false -Status 'FAILED' -EventId 2050 -Severity 'Error' -Message $friendly.Message -Target $compName -TechnicalError $friendly.TechnicalError
    }
}

function Invoke-ResetBitLockerPinAction {
    param(
        [object]$Item,
        [object]$Context,
        [string]$PinnedDc,
        [string]$Ticket
    )

    $compName = Resolve-TargetComputerName -Item $Item
    if (-not (Test-SafeComputerName -Value $compName)) {
        return Format-AdRecoveryStepResult -StepName 'ResetBitLockerPin' -Success $false -Status 'FAILED' -EventId 2057 -Severity 'Error' -Message "Invalid computer name '$compName'." -Target $compName
    }

    $newPin = Get-ObjectField -InputObject $Item -Names @('NewPin', 'TemporaryPin', 'Pin')
    if ([string]::IsNullOrWhiteSpace($newPin) -or $newPin.Length -lt 6 -or $newPin.Length -gt 20) {
        return Format-AdRecoveryStepResult -StepName 'ResetBitLockerPin' -Success $false -Status 'ValidationFailed' -EventId 2057 -Severity 'Error' -Message "Temporary BitLocker PIN must be between 6 and 20 characters." -Target $compName
    }

    $mountPoint = (Get-ObjectField -InputObject $Item -Names @('MountPoint')).Trim()
    if ([string]::IsNullOrWhiteSpace($mountPoint)) { $mountPoint = 'C:' }
    if ($mountPoint -notmatch '^[A-Za-z]:$') {
        return Format-AdRecoveryStepResult -StepName 'ResetBitLockerPin' -Success $false -Status 'ValidationFailed' -EventId 2057 -Severity 'Error' -Message "Invalid volume mount point '$mountPoint'." -Target $compName
    }

    $domainSuffix = ''
    $dotIdx = $PinnedDc.IndexOf('.')
    if ($dotIdx -ge 0) { $domainSuffix = $PinnedDc.Substring($dotIdx) }
    $targetFqdn = if ($compName.Contains('.')) { $compName } else { "$compName$domainSuffix" }

    $cimSession = $null
    $pinMethod = 'Win32_EncryptableVolume.ChangePIN'
    $recoveryBackupSucceeded = $false
    try {
        $cimOption = New-CimSessionOption -Protocol Wsman
        $cimSession = New-CimSession -ComputerName $targetFqdn -Authentication Kerberos -SessionOption $cimOption -OperationTimeoutSec 15 -ErrorAction Stop
        $vol = Get-CimInstance -CimSession $cimSession -Namespace 'root\CIMV2\Security\MicrosoftVolumeEncryption' -ClassName 'Win32_EncryptableVolume' -Filter "DriveLetter = '$mountPoint'" -ErrorAction Stop | Select-Object -First 1
        if ($null -eq $vol) {
            return Format-AdRecoveryStepResult -StepName 'ResetBitLockerPin' -Success $false -Status 'FAILED' -EventId 2057 -Severity 'Error' -Message "BitLocker volume '$mountPoint' was not found on '$compName'." -Target $compName
        }

        # Check existing TPM+PIN protector (KeyProtectorType 4)
        $existingProtectors = Invoke-CimMethod -InputObject $vol -MethodName 'GetKeyProtectors' -Arguments @{ KeyProtectorType = [uint32]4 } -ErrorAction Stop
        $protectorIds = @()
        if ($null -ne $existingProtectors) {
            $idsRaw = Get-ObjectPropertyRaw -InputObject $existingProtectors -Names @('VolumeKeyProtectorID')
            if ($null -ne $idsRaw) { $protectorIds = @($idsRaw) }
        }

        if ($protectorIds.Count -gt 0) {
            # Atomic in-place PIN change (zero window without a PIN protector)
            $changeResult = Invoke-CimMethod -InputObject $vol -MethodName 'ChangePIN' -Arguments @{
                VolumeKeyProtectorID = [string]$protectorIds[0]
                NewPIN               = $newPin
            } -ErrorAction Stop
            $retVal = Get-ObjectPropertyRaw -InputObject $changeResult -Names @('ReturnValue')
            if ($null -ne $retVal -and [uint32]$retVal -ne 0) {
                return Format-AdRecoveryStepResult -StepName 'ResetBitLockerPin' -Success $false -Status 'FAILED' -EventId 2057 -Severity 'Error' -Message "Win32_EncryptableVolume.ChangePIN returned error code $retVal on '$compName'." -Target $compName
            }
        }
        else {
            # Fallback: no TPM+PIN protector exists yet — add one remotely via CIM
            $pinMethod = 'Win32_EncryptableVolume.ProtectKeyWithTPMAndPIN'
            $addResult = Invoke-CimMethod -InputObject $vol -MethodName 'ProtectKeyWithTPMAndPIN' -Arguments @{
                FriendlyName              = 'TPMAndPIN'
                PlatformValidationProfile = $null
                PIN                       = $newPin
            } -ErrorAction Stop
            $addRetVal = Get-ObjectPropertyRaw -InputObject $addResult -Names @('ReturnValue')
            if ($null -ne $addRetVal -and [uint32]$addRetVal -ne 0) {
                return Format-AdRecoveryStepResult -StepName 'ResetBitLockerPin' -Success $false -Status 'FAILED' -EventId 2057 -Severity 'Error' -Message "Win32_EncryptableVolume.ProtectKeyWithTPMAndPIN returned error code $addRetVal on '$compName'." -Target $compName
            }
        }

        # Ensure Recovery Password protector is backed up to AD remotely via CIM
        try {
            $recProtectors = Invoke-CimMethod -InputObject $vol -MethodName 'GetKeyProtectors' -Arguments @{ KeyProtectorType = [uint32]3 } -ErrorAction Stop
            $recIds = Get-ObjectPropertyRaw -InputObject $recProtectors -Names @('VolumeKeyProtectorID')
            if ($null -ne $recIds) {
                foreach ($rid in @($recIds)) {
                    $backupRes = Invoke-CimMethod -InputObject $vol -MethodName 'BackupRecoveryInformationToActiveDirectory' -Arguments @{
                        VolumeKeyProtectorID = [string]$rid
                    } -ErrorAction Stop
                    $backupRet = Get-ObjectPropertyRaw -InputObject $backupRes -Names @('ReturnValue')
                    if ($null -ne $backupRet -and [uint32]$backupRet -eq 0) {
                        $recoveryBackupSucceeded = $true
                    }
                }
            }
        }
        catch {
            $recoveryBackupSucceeded = $false
        }

        # Clear local plaintext variable ASAP
        $newPin = $null
        $initiator = Get-ObjectField -InputObject $Context -Names @('InitiatorUpn', 'OperatorSam')

        return Format-AdRecoveryStepResult -StepName 'ResetBitLockerPin' -Success $true -Status 'Completed' -EventId 2057 -Severity 'Security' -Message "Online BitLocker PIN reset completed on '$compName' via $pinMethod (AD Recovery Backup: $recoveryBackupSucceeded; Ticket: $Ticket; By: $initiator). PIN value was NOT logged." -Target $compName -AfterState @{
            ComputerName            = $compName
            MountPoint              = $mountPoint
            Method                  = $pinMethod
            RecoveryBackupSucceeded = $recoveryBackupSucceeded
            ReasonTicket            = $Ticket
        } -Details @{
            pinned_dc                 = $PinnedDc
            reason_ticket             = $Ticket
            method                    = $pinMethod
            recovery_backup_succeeded = $recoveryBackupSucceeded
        }
    }
    catch {
        $newPin = $null
        $friendly = ConvertTo-FriendlyAdError -ErrorRecord $_ -Operation 'online BitLocker PIN reset' -Target $compName
        return Format-AdRecoveryStepResult -StepName 'ResetBitLockerPin' -Success $false -Status 'FAILED' -EventId 2057 -Severity 'Error' -Message $friendly.Message -Target $compName -TechnicalError $friendly.TechnicalError
    }
    finally {
        $newPin = $null
        if ($null -ne $cimSession) {
            Remove-CimSession -CimSession $cimSession -ErrorAction SilentlyContinue
        }
    }
}

function Invoke-ForceExpireLapsAction {
    param(
        [object]$Item,
        [string]$PinnedDc,
        [string]$Ticket
    )

    $compName = Resolve-TargetComputerName -Item $Item
    if (-not (Test-SafeComputerName -Value $compName)) {
        return Format-AdRecoveryStepResult -StepName 'ForceExpireLaps' -Success $false -Status 'FAILED' -EventId 2050 -Severity 'Error' -Message "Invalid computer name '$compName'." -Target $compName
    }

    try {
        $escapedName = Protect-LdapFilterValue -Value $compName
        $props = @(
            'DistinguishedName',
            'msLAPS-Password',
            'msLAPS-EncryptedPassword',
            'msLAPS-PasswordExpirationTime',
            'ms-Mcs-AdmPwd',
            'ms-Mcs-AdmPwdExpirationTime'
        )
        $comp = Get-ADComputer -LDAPFilter "(name=$escapedName)" -Server $PinnedDc -Properties $props -ErrorAction Stop
        if ($null -eq $comp) {
            return Format-AdRecoveryStepResult -StepName 'ForceExpireLaps' -Success $false -Status 'FAILED' -EventId 2050 -Severity 'Error' -Message "Computer '$compName' was not found on DC '$PinnedDc'." -Target $compName
        }

        $compDn = Get-ObjectField -InputObject $comp -Names @('DistinguishedName')
        $winExpRaw = Get-ObjectPropertyRaw -InputObject $comp -Names @('msLAPS-PasswordExpirationTime')
        $winSecretRaw = Get-ObjectPropertyRaw -InputObject $comp -Names @('msLAPS-Password', 'msLAPS-EncryptedPassword')
        $legacyExpRaw = Get-ObjectPropertyRaw -InputObject $comp -Names @('ms-Mcs-AdmPwdExpirationTime')
        $legacySecretRaw = Get-ObjectPropertyRaw -InputObject $comp -Names @('ms-Mcs-AdmPwd')

        $useWindowsLaps = ($null -ne $winExpRaw) -or ($null -ne $winSecretRaw) -or (($null -eq $legacyExpRaw) -and ($null -eq $legacySecretRaw))
        $targetAttr = if ($useWindowsLaps) { 'msLAPS-PasswordExpirationTime' } else { 'ms-Mcs-AdmPwdExpirationTime' }
        $schemaType = if ($useWindowsLaps) { 'WindowsLaps' } else { 'LegacyLaps' }
        $beforeExpRaw = if ($useWindowsLaps) { $winExpRaw } else { $legacyExpRaw }
        $beforeExpUtc = Convert-FileTimeToUtcIso -RawValue $beforeExpRaw

        $newExpDt = [DateTime]::UtcNow.AddMinutes(-5)
        $newFileTime = $newExpDt.ToFileTimeUtc()
        $afterExpUtc = $newExpDt.ToString('yyyy-MM-ddTHH:mm:ssZ')

        $null = Set-ADComputer -Identity $compDn -Replace @{ $targetAttr = $newFileTime } -Server $PinnedDc -Confirm:$false -ErrorAction Stop

        return Format-AdRecoveryStepResult -StepName 'ForceExpireLaps' -Success $true -Status 'Completed' -EventId 2051 -Severity 'Security' -Message "Forced immediate $schemaType expiration for '$compName' (Ticket: $Ticket)." -Target $compName -BeforeState @{
            ComputerName        = $compName
            DistinguishedName   = $compDn
            SchemaType          = $schemaType
            ExpirationAttribute = $targetAttr
            ExpirationTimeUtc   = $beforeExpUtc
        } -AfterState @{
            ComputerName        = $compName
            DistinguishedName   = $compDn
            SchemaType          = $schemaType
            ExpirationAttribute = $targetAttr
            ExpirationTimeUtc   = $afterExpUtc
            ForceExpired        = $true
            ReasonTicket        = $Ticket
        } -Details @{
            pinned_dc     = $PinnedDc
            schema_type   = $schemaType
            reason_ticket = $Ticket
        }
    }
    catch {
        $friendly = ConvertTo-FriendlyAdError -ErrorRecord $_ -Operation 'force-expire LAPS password' -Target $compName
        return Format-AdRecoveryStepResult -StepName 'ForceExpireLaps' -Success $false -Status 'FAILED' -EventId 2050 -Severity 'Error' -Message $friendly.Message -Target $compName -TechnicalError $friendly.TechnicalError
    }
}

function Test-BitLockerLookupPreFlight {
    param(
        [object]$Item,
        [object]$Config,
        [string]$PinnedDc,
        [string]$Ticket
    )

    $criteria = Resolve-BitLockerCriterion -Item $Item -Config $Config
    if (-not $criteria.IsValid) {
        return Format-AdRecoveryStepResult -StepName 'PreFlight' -Success $false -Status 'FAILED' -EventId 2050 -Severity 'Error' -Message $criteria.Message
    }

    if ($criteria.Mode -eq 'ComputerName') {
        try {
            $escapedComp = Protect-LdapFilterValue -Value $criteria.ComputerName
            $comp = Get-ADComputer -LDAPFilter "(name=$escapedComp)" -Server $PinnedDc -Properties 'DistinguishedName' -ErrorAction Stop
            if ($null -eq $comp) {
                return Format-AdRecoveryStepResult -StepName 'PreFlight' -Success $false -Status 'NotFound' -EventId 2050 -Severity 'Warning' -Message "Computer '$($criteria.ComputerName)' was not found on DC '$PinnedDc'." -Target $criteria.ComputerName
            }
        }
        catch {
            $friendly = ConvertTo-FriendlyAdError -ErrorRecord $_ -Operation 'BitLocker pre-flight lookup' -Target $criteria.ComputerName
            return Format-AdRecoveryStepResult -StepName 'PreFlight' -Success $false -Status 'FAILED' -EventId 2050 -Severity 'Error' -Message $friendly.Message -Target $criteria.ComputerName -TechnicalError $friendly.TechnicalError
        }
    }

    return Format-AdRecoveryStepResult -StepName 'PreFlight' -Success $true -Status 'Ready' -EventId 2000 -Severity 'Info' -Message "BitLocker recovery lookup pre-flight ready ($($criteria.Mode): '$($criteria.Label)') under ticket '$Ticket'." -Target $criteria.Label -AfterState @{
        LookupMode   = $criteria.Mode
        LookupTarget = $criteria.Label
        ReasonTicket = $Ticket
    }
}

function Invoke-GetBitLockerAction {
    param(
        [object]$Item,
        [object]$Config,
        [string]$PinnedDc,
        [string]$Ticket
    )

    $criteria = Resolve-BitLockerCriterion -Item $Item -Config $Config
    if (-not $criteria.IsValid) {
        return Format-AdRecoveryStepResult -StepName 'GetBitLocker' -Success $false -Status 'FAILED' -EventId 2050 -Severity 'Error' -Message $criteria.Message
    }

    try {
        $props = @('DistinguishedName', 'Name', 'msFVE-RecoveryGuid', 'msFVE-RecoveryPassword', 'whenCreated')
        $rawRecords = @()

        if ($criteria.Mode -eq 'ComputerName') {
            $escapedComp = Protect-LdapFilterValue -Value $criteria.ComputerName
            $comp = Get-ADComputer -LDAPFilter "(name=$escapedComp)" -Server $PinnedDc -Properties 'DistinguishedName' -ErrorAction Stop
            if ($null -eq $comp) {
                return Format-AdRecoveryStepResult -StepName 'GetBitLocker' -Success $false -Status 'FAILED' -EventId 2050 -Severity 'Warning' -Message "Computer '$($criteria.ComputerName)' was not found on DC '$PinnedDc'." -Target $criteria.ComputerName
            }

            $compDn = Get-ObjectField -InputObject $comp -Names @('DistinguishedName')
            $rawRecords = @(Get-ADObject -LDAPFilter '(objectClass=msFVE-RecoveryInformation)' -SearchBase $compDn -SearchScope Subtree -Properties $props -Server $PinnedDc -ErrorAction Stop)
        }
        elseif ($criteria.Mode -eq 'RoomOu') {
            $rawRecords = @(Get-ADObject -LDAPFilter '(objectClass=msFVE-RecoveryInformation)' -SearchBase $criteria.SearchBase -SearchScope Subtree -Properties $props -Server $PinnedDc -ErrorAction Stop)
        }
        else {
            $searchBase = if (-not [string]::IsNullOrWhiteSpace($criteria.SearchBase)) { $criteria.SearchBase } else { $null }
            $escapedPrefix = Protect-LdapFilterValue -Value $criteria.KeyId8
            $filter = "(&(objectClass=msFVE-RecoveryInformation)(name=*$escapedPrefix*))"
            $searchParams = @{
                LDAPFilter  = $filter
                SearchScope = 'Subtree'
                Properties  = $props
                Server      = $PinnedDc
                ErrorAction = 'Stop'
            }
            if ($null -ne $searchBase) {
                $searchParams['SearchBase'] = $searchBase
            }
            $rawRecords = @(Get-ADObject @searchParams)
        }

        $parsedRecords = @()
        foreach ($rec in $rawRecords) {
            if ($null -eq $rec) { continue }
            $recDn = Get-ObjectField -InputObject $rec -Names @('DistinguishedName')
            $recName = Get-ObjectField -InputObject $rec -Names @('Name')
            $recGuid = ConvertTo-GuidString -RawGuid (Get-ObjectPropertyRaw -InputObject $rec -Names @('msFVE-RecoveryGuid')) -FallbackName $recName
            $recSecret = Get-ObjectField -InputObject $rec -Names @('msFVE-RecoveryPassword')
            $whenCreatedRaw = Get-ObjectPropertyRaw -InputObject $rec -Names @('whenCreated')
            $dtOut = [datetime]::MinValue
            $whenCreatedSort = if ($whenCreatedRaw -is [datetime]) {
                $whenCreatedRaw.ToUniversalTime()
            }
            elseif ($null -ne $whenCreatedRaw -and [datetime]::TryParse([string]$whenCreatedRaw, [ref]$dtOut)) {
                $dtOut.ToUniversalTime()
            }
            else {
                [datetime]::MinValue
            }

            if ($criteria.Mode -eq 'RecoveryKeyId') {
                $cleanGuid = $recGuid.Replace('-', '')
                if (-not $cleanGuid.StartsWith($criteria.KeyId8, [System.StringComparison]::OrdinalIgnoreCase)) {
                    continue
                }
            }

            $computerDn = Get-ParentComputerDn -RecoveryObjectDn $recDn
            $parsedRecords += [PSCustomObject]@{
                ComputerDn        = $computerDn
                RecoveryObjectDn  = $recDn
                RecoveryGuid      = $recGuid
                RecoverySecret    = $recSecret
                WhenCreatedSort   = $whenCreatedSort
                WhenCreatedIso    = if ($whenCreatedSort -gt [datetime]::MinValue) { $whenCreatedSort.ToString('yyyy-MM-ddTHH:mm:ssZ') } else { '' }
                ObjectName        = $recName
            }
        }

        $sorted = @($parsedRecords | Sort-Object -Property @{ Expression = 'WhenCreatedSort'; Descending = $true }, @{ Expression = 'ObjectName'; Descending = $true })
        if ($sorted.Count -eq 0) {
            return Format-AdRecoveryStepResult -StepName 'GetBitLocker' -Success $false -Status 'FAILED' -EventId 2050 -Severity 'Warning' -Message "No BitLocker recovery keys matched $($criteria.Mode) '$($criteria.Label)'." -Target $criteria.Label
        }

        $newest = $sorted[0]
        $metadataList = @()
        $secrets = @{}
        $idx = 0
        foreach ($entry in $sorted) {
            $metadataList += @{
                ComputerDn     = $entry.ComputerDn
                RecoveryGuid   = $entry.RecoveryGuid
                RecoveryKeyId8 = ($entry.RecoveryGuid.Replace('-', '').Substring(0, [Math]::Min(8, $entry.RecoveryGuid.Replace('-', '').Length))).ToUpperInvariant()
                WhenCreated    = $entry.WhenCreatedIso
            }

            if ($idx -eq 0) {
                $secrets['RecoveryPassword'] = $entry.RecoverySecret
                $secrets['RecoveryGuid'] = $entry.RecoveryGuid
            }
            $secrets["RecoveryPassword_$($entry.RecoveryGuid)"] = $entry.RecoverySecret
            $idx++
        }

        return Format-AdRecoveryStepResult -StepName 'GetBitLocker' -Success $true -Status 'Completed' -EventId 2055 -Severity 'Security' -Message "Located $($sorted.Count) BitLocker recovery record(s) for Computer DN '$($newest.ComputerDn)' with Recovery GUID '$($newest.RecoveryGuid)' (Ticket: $Ticket)." -Target $newest.RecoveryGuid -AfterState @{
            ComputerDistinguishedName = $newest.ComputerDn
            RecoveryGuid              = $newest.RecoveryGuid
            MatchCount                = $sorted.Count
            Records                   = $metadataList
            ReasonTicket              = $Ticket
        } -Details @{
            pinned_dc     = $PinnedDc
            lookup_mode   = $criteria.Mode
            reason_ticket = $Ticket
            recovery_guid = $newest.RecoveryGuid
            computer_dn   = $newest.ComputerDn
        } -TransientSecrets $secrets
    }
    catch {
        $friendly = ConvertTo-FriendlyAdError -ErrorRecord $_ -Operation 'retrieve BitLocker recovery key' -Target $criteria.Label
        return Format-AdRecoveryStepResult -StepName 'GetBitLocker' -Success $false -Status 'FAILED' -EventId 2050 -Severity 'Error' -Message $friendly.Message -Target $criteria.Label -TechnicalError $friendly.TechnicalError
    }
}

function Resolve-BitLockerCriterion {
    param(
        [object]$Item,
        [object]$Config
    )

    $keyId = (Get-ObjectField -InputObject $Item -Names @('RecoveryKeyId', 'KeyId')).Trim().ToUpperInvariant()
    if (-not [string]::IsNullOrWhiteSpace($keyId)) {
        if ($keyId -notmatch '^[0-9A-F]{8}$') {
            return @{ IsValid = $false; Message = "Invalid RecoveryKeyId '$keyId': must be exactly 8 hexadecimal characters." }
        }

        $optionalBase = (Get-ObjectField -InputObject $Item -Names @('SearchBase', 'RoomOu')).Trim()
        if (-not [string]::IsNullOrWhiteSpace($optionalBase) -and -not (Test-SafeDistinguishedName -Value $optionalBase)) {
            return @{ IsValid = $false; Message = "Invalid SearchBase Distinguished Name '$optionalBase'." }
        }

        return @{
            IsValid    = $true
            Mode       = 'RecoveryKeyId'
            KeyId8     = $keyId
            SearchBase = $optionalBase
            Label      = $keyId
        }
    }

    $roomOu = (Get-ObjectField -InputObject $Item -Names @('RoomOu', 'SearchBase', 'TargetComputerOuDn')).Trim()
    if ([string]::IsNullOrWhiteSpace($roomOu)) {
        $roomCode = (Get-ObjectField -InputObject $Item -Names @('RoomCode', 'Room')).Trim()
        if (-not [string]::IsNullOrWhiteSpace($roomCode) -and $null -ne $Config) {
            $roomsRaw = Get-ObjectPropertyRaw -InputObject $Config -Names @('Rooms', 'rooms')
            if ($null -ne $roomsRaw) {
                $roomObj = @($roomsRaw) | Where-Object {
                    (Get-ObjectField -InputObject $_ -Names @('RoomCode', 'roomCode')) -eq $roomCode
                } | Select-Object -First 1
                if ($null -ne $roomObj) {
                    $roomOu = (Get-ObjectField -InputObject $roomObj -Names @('computerOu', 'ComputerOu', 'TargetComputerOuDn', 'targetComputerOuDn')).Trim()
                }
            }
        }
    }

    if (-not [string]::IsNullOrWhiteSpace($roomOu)) {
        if (-not (Test-SafeDistinguishedName -Value $roomOu)) {
            return @{ IsValid = $false; Message = "Invalid RoomOu Distinguished Name '$roomOu'." }
        }

        return @{
            IsValid    = $true
            Mode       = 'RoomOu'
            SearchBase = $roomOu
            Label      = $roomOu
        }
    }

    $compName = Resolve-TargetComputerName -Item $Item
    if (-not (Test-SafeComputerName -Value $compName)) {
        return @{ IsValid = $false; Message = "BitLocker lookup requires a valid ComputerName, RoomOu, or 8-character RecoveryKeyId (got '$compName')." }
    }

    return @{
        IsValid      = $true
        Mode         = 'ComputerName'
        ComputerName = $compName
        Label        = $compName
    }
}

function ConvertFrom-WindowsLapsJson {
    param([string]$RawJson)

    try {
        $parsed = $RawJson | ConvertFrom-Json -ErrorAction Stop
        $secret = Get-ObjectField -InputObject $parsed -Names @('p')
        $acct = Get-ObjectField -InputObject $parsed -Names @('n')
        $hexTs = Get-ObjectField -InputObject $parsed -Names @('t')
        $iso = ''
        if (-not [string]::IsNullOrWhiteSpace($hexTs)) {
            $fileTime = [Convert]::ToInt64($hexTs, 16)
            $iso = [DateTime]::FromFileTimeUtc($fileTime).ToString('yyyy-MM-ddTHH:mm:ssZ')
        }
        return @{
            Secret             = $secret
            AccountName        = $acct
            UpdateTimestampUtc = $iso
        }
    }
    catch {
        return @{
            Secret             = $RawJson
            AccountName        = ''
            UpdateTimestampUtc = ''
        }
    }
}

function Convert-FileTimeToUtcIso {
    param([object]$RawValue)

    if ($null -eq $RawValue) { return '' }
    if ($RawValue -is [datetime]) {
        return $RawValue.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    }

    $str = [string]$RawValue
    if ([string]::IsNullOrWhiteSpace($str)) { return '' }

    $parsedLong = [long]0
    if ([long]::TryParse($str, [ref]$parsedLong) -and $parsedLong -gt 0) {
        return [DateTime]::FromFileTimeUtc($parsedLong).ToString('yyyy-MM-ddTHH:mm:ssZ')
    }

    return $str
}

function Get-ParentComputerDn {
    param([string]$RecoveryObjectDn)

    if ([string]::IsNullOrWhiteSpace($RecoveryObjectDn)) { return '' }
    $idx = $RecoveryObjectDn.IndexOf(',CN=', [System.StringComparison]::OrdinalIgnoreCase)
    if ($idx -ge 0) {
        return $RecoveryObjectDn.Substring($idx + 1)
    }
    return $RecoveryObjectDn
}

function ConvertTo-GuidString {
    param(
        [object]$RawGuid,
        [string]$FallbackName
    )

    if ($RawGuid -is [guid]) {
        return $RawGuid.ToString('D').ToUpperInvariant()
    }

    if ($RawGuid -is [byte[]] -and $RawGuid.Length -eq 16) {
        return ([guid]::new($RawGuid)).ToString('D').ToUpperInvariant()
    }

    if ($null -ne $RawGuid) {
        $text = ([string]$RawGuid).Trim('{} ')
        if ($text -match '^[0-9A-Fa-f]{8}(-[0-9A-Fa-f]{4}){3}-[0-9A-Fa-f]{12}$') {
            return $text.ToUpperInvariant()
        }
    }

    if (-not [string]::IsNullOrWhiteSpace($FallbackName) -and $FallbackName -match '\{?([0-9A-Fa-f]{8}(?:-[0-9A-Fa-f]{4}){3}-[0-9A-Fa-f]{12})\}?') {
        return $Matches[1].ToUpperInvariant()
    }

    return $FallbackName
}

function Test-ReasonTicket {
    param([object]$Context)

    $ticket = (Get-ObjectField -InputObject $Context -Names @('ReasonTicket', 'TicketReference')).Trim()
    if ([string]::IsNullOrWhiteSpace($ticket)) {
        return @{
            IsValid = $false
            Ticket  = ''
            Message = 'FAILED: Context.ReasonTicket is mandatory for Mod.ADRecovery operations.'
        }
    }

    if ($ticket -notmatch '^[A-Za-z0-9._\-:#/ ]{3,64}$') {
        return @{
            IsValid = $false
            Ticket  = $ticket
            Message = "FAILED: Context.ReasonTicket '$ticket' contains disallowed characters or invalid length."
        }
    }

    return @{
        IsValid = $true
        Ticket  = $ticket
    }
}

function Resolve-TargetComputerName {
    param([object]$Item)
    if ($Item -is [string]) { return $Item.Trim().ToUpperInvariant() }
    return (Get-ObjectField -InputObject $Item -Names @('ComputerName', 'Name', 'Target')).Trim().ToUpperInvariant()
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

function Get-ValidatedPinnedDc {
    param([object]$Context)
    $dc = (Get-ObjectField -InputObject $Context -Names @('PinnedDcFqdn')).Trim()
    if (-not (Test-SafeEndpointFqdn -Candidate $dc)) {
        return @{ IsValid = $false; Value = $dc; Message = "Context.PinnedDcFqdn '$dc' is missing, an IP/loopback literal, or invalid." }
    }
    return @{ IsValid = $true; Value = $dc }
}

function Resolve-RequestedAction {
    param([object]$Context, [string]$DefaultAction)
    $action = Get-ObjectField -InputObject $Context -Names @('ActionName')
    if (-not [string]::IsNullOrWhiteSpace($action)) { return $action.Trim() }
    return $DefaultAction
}

function Resolve-ItemAction {
    param([object]$Item, [string]$DefaultAction)
    if ($Item -is [string]) { return $DefaultAction }
    $action = Get-ObjectField -InputObject $Item -Names @('Action', 'ActionName')
    if (-not [string]::IsNullOrWhiteSpace($action)) { return $action.Trim() }
    return $DefaultAction
}

function Protect-LdapFilterValue {
    param([string]$Value)
    if ([string]::IsNullOrEmpty($Value)) { return '' }
    $escaped = $Value.Replace('\', '\5c')
    $escaped = $escaped.Replace('*', '\2a')
    $escaped = $escaped.Replace('(', '\28')
    $escaped = $escaped.Replace(')', '\29')
    $escaped = $escaped.Replace("`0", '\00')
    return $escaped
}

function Test-SafeComputerName {
    param([string]$Value)
    return (-not [string]::IsNullOrWhiteSpace($Value)) -and ($Value -match '^[A-Za-z0-9][A-Za-z0-9\-]{1,14}$')
}

function Test-SafeDistinguishedName {
    param([string]$Value)
    if ([string]::IsNullOrWhiteSpace($Value)) { return $false }
    if ($Value -match '[\*\(\)\x00;\|&]') { return $false }
    return ($Value -match '^(OU|CN|DC)=[^,=]+(,(OU|CN|DC)=[^,=]+)+$')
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

function ConvertTo-FriendlyAdError {
    param([System.Management.Automation.ErrorRecord]$ErrorRecord, [string]$Operation, [string]$Target)
    $raw = if ($null -ne $ErrorRecord.Exception) { $ErrorRecord.Exception.Message } else { [string]$ErrorRecord }
    $friendly = "Active Directory operation '$Operation' failed for '$Target': $raw"
    return @{ Message = $friendly; TechnicalError = $raw }
}

function Format-AdRecoveryStepResult {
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
        [hashtable]$TransientSecrets = $null,
        [string]$TechnicalError = $null
    )

    return @{
        PluginId         = 'Mod.ADRecovery'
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
        TransientSecrets = $TransientSecrets
        TechnicalError   = $TechnicalError
    }
}

Export-ModuleMember -Function Get-PluginManifest, Test-PluginPreFlight, Invoke-PluginAction
