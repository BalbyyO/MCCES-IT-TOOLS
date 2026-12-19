#Requires -Version 7.0
Set-StrictMode -Version Latest

function Get-PluginManifest {
    <#
    .SYNOPSIS
        Returns plugin metadata for Mod.ADComputers.
    .DESCRIPTION
        Declares supported computer provisioning and Room OU rebuild actions for MCCES-IT-TOOLS.
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param()

    return @{
        Id                = 'Mod.ADComputers'
        Name              = 'AD Computer Provisioning & Rebuild'
        Version           = '2.0.1'
        Description       = 'Creates and rebuilds classroom workstations (XXXX-WKS-BBBB) with read-only BitLocker child detection and audited recursive subtree purge.'
        Author            = 'MCCES-IT-TOOLS'
        Category          = 'Workstations'
        RequiresElevation = $false
        RequiredRoles     = @('ItAdmin', 'LeadAdmin')
        SupportedActions  = @('CreateComputer', 'RebuildComputer', 'RebuildRoom')
    }
}

function Test-PluginPreFlight {
    <#
    .SYNOPSIS
        Performs read-only pre-flight checks for workstation provisioning and rebuilds.
    .DESCRIPTION
        Validates XXXX-WKS-BBBB names and counts child msFVE-RecoveryInformation BitLocker objects on existing computers.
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

    $results = @()
    $dcValidation = Get-ValidatedPinnedDc -Context $Context
    if (-not $dcValidation.IsValid) {
        $results += Format-AdComputersStepResult -StepName 'PreFlight' -Success $false -Status 'Failed' -EventId 2050 -Severity 'Error' -Message $dcValidation.Message -Target $dcValidation.Value
        return , ([object[]]$results)
    }

    $dc = $dcValidation.Value
    $action = Resolve-RequestedAction -Context $Context -DefaultAction 'CreateComputer'
    $roomMapping = Resolve-RoomMapping -Config $Config -Context $Context -Items $Items
    if (-not $roomMapping.IsValid) {
        $results += Format-AdComputersStepResult -StepName 'PreFlight' -Success $false -Status 'ValidationFailed' -EventId 2050 -Severity 'Error' -Message $roomMapping.Message
        return , ([object[]]$results)
    }

    try {
        $targets = Resolve-ComputerTargetList -Items $Items -Action $action -RoomMapping $roomMapping -PinnedDc $dc
    }
    catch {
        $friendly = ConvertTo-FriendlyAdError -ErrorRecord $_ -Operation 'resolve computer targets' -Target $roomMapping.RoomCode
        $results += Format-AdComputersStepResult -StepName 'PreFlight' -Success $false -Status 'Failed' -EventId 2050 -Severity 'Error' -Message $friendly.Message -Target $roomMapping.RoomCode -TechnicalError $friendly.TechnicalError
        return , ([object[]]$results)
    }

    if ($targets.Count -eq 0) {
        $results += Format-AdComputersStepResult -StepName 'PreFlight' -Success $false -Status 'Failed' -EventId 2050 -Severity 'Warning' -Message 'No computer targets or serial numbers were resolved for pre-flight.'
        return , ([object[]]$results)
    }

    foreach ($target in $targets) {
        if (-not $target.IsValid) {
            $results += Format-AdComputersStepResult -StepName 'PreFlight' -Success $false -Status 'ValidationFailed' -EventId 2050 -Severity 'Error' -Message $target.Message -Target $target.RawInput
            continue
        }

        $compName = $target.ComputerName
        $compOu = $target.ComputerOu

        try {
            $existing = Find-ExistingComputer -ComputerName $compName -PinnedDc $dc
            if ($null -ne $existing) {
                $bitLockerObjects = Get-ChildBitLockerRecord -ComputerDn $existing.DistinguishedName -PinnedDc $dc
                $guids = @($bitLockerObjects | ForEach-Object { $_.RecoveryGuid })
                $childCount = $bitLockerObjects.Count

                $warnMsg = if ($childCount -gt 0) {
                    "WARNING: Computer '$compName' already exists with $childCount child msFVE-RecoveryInformation BitLocker object(s) that will be recursively purged."
                }
                else {
                    "WARNING: Computer '$compName' already exists in AD and will be recursively purged prior to recreation."
                }

                $results += Format-AdComputersStepResult -StepName 'PreFlight' -Success $true -Status 'ExistsWarning' -EventId 2000 -Severity 'Warning' -Message $warnMsg -Target $compName -BeforeState @{
                    Exists                 = $true
                    ComputerName           = $compName
                    DistinguishedName      = $existing.DistinguishedName
                    BitLockerChildCount    = $childCount
                    BitLockerRecoveryGuids = $guids
                } -AfterState @{
                    ComputerName       = $compName
                    OrganizationalUnit = $compOu
                    WillPurgeExisting  = $true
                } -Details @{
                    pinned_dc             = $dc
                    bitlocker_child_count = $childCount
                }
            }
            else {
                $results += Format-AdComputersStepResult -StepName 'PreFlight' -Success $true -Status 'Ready' -EventId 2000 -Severity 'Info' -Message "Pre-flight ready: '$compName' does not exist and will be created in '$compOu'." -Target $compName -BeforeState @{
                    Exists              = $false
                    BitLockerChildCount = 0
                } -AfterState @{
                    ComputerName       = $compName
                    OrganizationalUnit = $compOu
                    WillPurgeExisting  = $false
                } -Details @{
                    pinned_dc = $dc
                }
            }
        }
        catch {
            $friendly = ConvertTo-FriendlyAdError -ErrorRecord $_ -Operation 'pre-flight computer inspection' -Target $compName
            $results += Format-AdComputersStepResult -StepName 'PreFlight' -Success $false -Status 'Failed' -EventId 2050 -Severity 'Error' -Message $friendly.Message -Target $compName -TechnicalError $friendly.TechnicalError
        }
    }

    return , ([object[]]$results)
}

function Invoke-PluginAction {
    <#
    .SYNOPSIS
        Provisions or rebuilds AD computer objects with BitLocker-aware recursive purge.
    .DESCRIPTION
        Captures child BitLocker GUIDs before recursive purge (Event ID 2015) and creates fresh computer objects (Event ID 2010).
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

    $results = @()
    $dcValidation = Get-ValidatedPinnedDc -Context $Context
    if (-not $dcValidation.IsValid) {
        $results += Format-AdComputersStepResult -StepName 'InvokeAction' -Success $false -Status 'Failed' -EventId 2050 -Severity 'Error' -Message $dcValidation.Message -Target $dcValidation.Value
        return , ([object[]]$results)
    }

    $dc = $dcValidation.Value
    $action = if (-not [string]::IsNullOrWhiteSpace($ActionName)) {
        $ActionName.Trim()
    }
    else {
        Resolve-RequestedAction -Context $Context -DefaultAction 'CreateComputer'
    }

    if ($action -notin @('CreateComputer', 'RebuildComputer', 'RebuildRoom')) {
        $results += Format-AdComputersStepResult -StepName $action -Success $false -Status 'UnsupportedAction' -EventId 2050 -Severity 'Error' -Message "Unsupported Mod.ADComputers action '$action'."
        return , ([object[]]$results)
    }

    $roomMapping = Resolve-RoomMapping -Config $Config -Context $Context -Items $Items
    if (-not $roomMapping.IsValid) {
        $results += Format-AdComputersStepResult -StepName $action -Success $false -Status 'ValidationFailed' -EventId 2050 -Severity 'Error' -Message $roomMapping.Message
        return , ([object[]]$results)
    }

    try {
        $targets = Resolve-ComputerTargetList -Items $Items -Action $action -RoomMapping $roomMapping -PinnedDc $dc
    }
    catch {
        $friendly = ConvertTo-FriendlyAdError -ErrorRecord $_ -Operation 'resolve computer targets' -Target $roomMapping.RoomCode
        $results += Format-AdComputersStepResult -StepName $action -Success $false -Status 'Failed' -EventId 2050 -Severity 'Error' -Message $friendly.Message -Target $roomMapping.RoomCode -TechnicalError $friendly.TechnicalError
        return , ([object[]]$results)
    }

    if ($targets.Count -eq 0) {
        $results += Format-AdComputersStepResult -StepName $action -Success $false -Status 'Failed' -EventId 2050 -Severity 'Warning' -Message 'No computer targets were resolved for provisioning.'
        return , ([object[]]$results)
    }

    foreach ($target in $targets) {
        if (-not $target.IsValid) {
            $results += Format-AdComputersStepResult -StepName $action -Success $false -Status 'ValidationFailed' -EventId 2050 -Severity 'Error' -Message $target.Message -Target $target.RawInput
            continue
        }

        $compName = $target.ComputerName
        $compOu = $target.ComputerOu
        $purgeSucceeded = $true

        try {
            $existing = Find-ExistingComputer -ComputerName $compName -PinnedDc $dc
            if ($null -ne $existing) {
                $bitLockerObjects = Get-ChildBitLockerRecord -ComputerDn $existing.DistinguishedName -PinnedDc $dc
                $guids = @($bitLockerObjects | ForEach-Object { $_.RecoveryGuid })
                $childCount = $bitLockerObjects.Count

                $null = Remove-ADObject -Identity $existing.DistinguishedName -Recursive -Confirm:$false -Server $dc -ErrorAction Stop

                $results += Format-AdComputersStepResult -StepName 'PurgeComputer' -Success $true -Status 'Purged' -EventId 2015 -Severity 'Security' -Message "Recursively purged existing computer '$compName' and $childCount child BitLocker object(s) (GUIDs captured)." -Target $compName -BeforeState @{
                    DistinguishedName      = $existing.DistinguishedName
                    ComputerName           = $compName
                    BitLockerChildCount    = $childCount
                    BitLockerRecoveryGuids = $guids
                } -AfterState @{
                    Purged = $true
                } -Details @{
                    pinned_dc             = $dc
                    bitlocker_child_count = $childCount
                    recovery_guids        = $guids
                }
            }
        }
        catch {
            $purgeSucceeded = $false
            $friendly = ConvertTo-FriendlyAdError -ErrorRecord $_ -Operation 'purge existing computer subtree' -Target $compName
            $results += Format-AdComputersStepResult -StepName 'PurgeComputer' -Success $false -Status 'Failed' -EventId 2050 -Severity 'Error' -Message $friendly.Message -Target $compName -TechnicalError $friendly.TechnicalError
        }

        if (-not $purgeSucceeded) {
            continue
        }

        try {
            $description = Build-ComputerDescription -Context $Context -RoomCode $target.RoomCode
            $samComputer = "$compName`$"

            $null = New-ADComputer `
                -Name $compName `
                -SamAccountName $samComputer `
                -Path $compOu `
                -Description $description `
                -Enabled $true `
                -Server $dc `
                -Confirm:$false `
                -ErrorAction Stop

            $results += Format-AdComputersStepResult -StepName 'CreateComputer' -Success $true -Status 'Created' -EventId 2010 -Severity 'Info' -Message "Created AD computer '$compName' in '$compOu'." -Target $compName -AfterState @{
                ComputerName       = $compName
                SamAccountName     = $samComputer
                OrganizationalUnit = $compOu
                Description        = $description
                Enabled            = $true
            } -Details @{
                pinned_dc = $dc
                room_code = $target.RoomCode
            }
        }
        catch {
            $friendly = ConvertTo-FriendlyAdError -ErrorRecord $_ -Operation 'create computer object' -Target $compName
            $results += Format-AdComputersStepResult -StepName 'CreateComputer' -Success $false -Status 'Failed' -EventId 2050 -Severity 'Error' -Message $friendly.Message -Target $compName -TechnicalError $friendly.TechnicalError
        }
    }

    return , ([object[]]$results)
}

function Find-ExistingComputer {
    param(
        [string]$ComputerName,
        [string]$PinnedDc
    )

    $escapedSam = Protect-LdapFilterValue -Value "$ComputerName`$"
    $comp = Get-ADComputer -LDAPFilter "(sAMAccountName=$escapedSam)" -Server $PinnedDc -Properties 'DistinguishedName', 'Name', 'SamAccountName' -ErrorAction Stop
    if ($null -ne $comp) {
        return $comp
    }

    $escapedName = Protect-LdapFilterValue -Value $ComputerName
    return Get-ADComputer -LDAPFilter "(name=$escapedName)" -Server $PinnedDc -Properties 'DistinguishedName', 'Name', 'SamAccountName' -ErrorAction Stop
}

function Get-ChildBitLockerRecord {
    param(
        [string]$ComputerDn,
        [string]$PinnedDc
    )

    # Explicitly only request msFVE-RecoveryGuid and Name — never query or store msFVE-RecoveryPassword here
    $children = @(Get-ADObject -LDAPFilter '(objectClass=msFVE-RecoveryInformation)' -SearchBase $ComputerDn -SearchScope Subtree -Properties 'msFVE-RecoveryGuid', 'Name' -Server $PinnedDc -ErrorAction Stop)
    $list = @()
    foreach ($child in $children) {
        if ($null -eq $child) { continue }
        $guidStr = ConvertTo-GuidString -RawGuid (Get-ObjectPropertyRaw -InputObject $child -Names @('msFVE-RecoveryGuid')) -FallbackName (Get-ObjectField -InputObject $child -Names @('Name'))
        $list += @{
            DistinguishedName = Get-ObjectField -InputObject $child -Names @('DistinguishedName')
            Name              = Get-ObjectField -InputObject $child -Names @('Name')
            RecoveryGuid      = $guidStr
        }
    }

    return $list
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

function Resolve-ComputerTargetList {
    param(
        [object[]]$Items,
        [string]$Action,
        [hashtable]$RoomMapping,
        [string]$PinnedDc
    )

    $targets = @()
    $itemList = @($Items)

    $isRebuildRoom = ($Action -eq 'RebuildRoom')
    if (-not $isRebuildRoom -and $itemList.Count -gt 0) {
        $firstMode = Get-ObjectField -InputObject $itemList[0] -Names @('Mode', 'Action', 'ActionName')
        if ($firstMode -eq 'RebuildRoom') {
            $isRebuildRoom = $true
        }
    }

    if ($isRebuildRoom) {
        $existingInOu = @(Get-ADComputer -Filter * -SearchBase $RoomMapping.ComputerOu -SearchScope OneLevel -Server $PinnedDc -ErrorAction Stop)
        foreach ($comp in $existingInOu) {
            if ($null -eq $comp) { continue }
            $name = (Get-ObjectField -InputObject $comp -Names @('Name')).Trim().ToUpperInvariant()
            if (Test-SafeComputerName -Value $name) {
                $targets += @{
                    IsValid      = $true
                    ComputerName = $name
                    ComputerOu   = $RoomMapping.ComputerOu
                    RoomCode     = $RoomMapping.RoomCode
                    RawInput     = $name
                }
            }
            else {
                $targets += @{
                    IsValid  = $false
                    RawInput = $name
                    Message  = "Existing OU computer name '$name' failed strict naming allowlist."
                }
            }
        }
        return $targets
    }

    foreach ($item in $itemList) {
        if ($null -eq $item) { continue }

        # Raw serial paste list support (plain string items)
        if ($item -is [string]) {
            $serial = $item.Trim()
            if ([string]::IsNullOrWhiteSpace($serial)) { continue }

            $formatted = Format-WorkstationName -Section $RoomMapping.SectionPrefix -Serial $serial -Rules $RoomMapping.NamingRules
            if (-not $formatted.IsValid) {
                $targets += @{ IsValid = $false; RawInput = $serial; Message = $formatted.Message }
            }
            else {
                $targets += @{
                    IsValid      = $true
                    ComputerName = $formatted.ComputerName
                    ComputerOu   = $RoomMapping.ComputerOu
                    RoomCode     = $RoomMapping.RoomCode
                    RawInput     = $serial
                }
            }
            continue
        }

        $explicitName = (Get-ObjectField -InputObject $item -Names @('ComputerName', 'Name')).Trim().ToUpperInvariant()
        if (-not [string]::IsNullOrWhiteSpace($explicitName)) {
            if (-not (Test-SafeComputerName -Value $explicitName)) {
                $targets += @{ IsValid = $false; RawInput = $explicitName; Message = "ComputerName '$explicitName' failed strict allowlist validation." }
            }
            else {
                $targets += @{
                    IsValid      = $true
                    ComputerName = $explicitName
                    ComputerOu   = $RoomMapping.ComputerOu
                    RoomCode     = $RoomMapping.RoomCode
                    RawInput     = $explicitName
                }
            }
            continue
        }

        $section = (Get-ObjectField -InputObject $item -Names @('Section', 'SectionPrefix')).Trim()
        if ([string]::IsNullOrWhiteSpace($section)) {
            $section = $RoomMapping.SectionPrefix
        }
        $serial = (Get-ObjectField -InputObject $item -Names @('SerialNumber', 'Serial', 'ServiceTag')).Trim()

        $formatted = Format-WorkstationName -Section $section -Serial $serial -Rules $RoomMapping.NamingRules
        if (-not $formatted.IsValid) {
            $targets += @{ IsValid = $false; RawInput = $serial; Message = $formatted.Message }
        }
        else {
            $targets += @{
                IsValid      = $true
                ComputerName = $formatted.ComputerName
                ComputerOu   = $RoomMapping.ComputerOu
                RoomCode     = $RoomMapping.RoomCode
                RawInput     = $serial
            }
        }
    }

    return $targets
}

function Format-WorkstationName {
    param(
        [string]$Section,
        [string]$Serial,
        [hashtable]$Rules
    )

    if (-not (Test-SafeRawInput -Value $Section) -or -not (Test-SafeRawInput -Value $Serial)) {
        return @{ IsValid = $false; Message = "Section '$Section' or Serial '$Serial' contains disallowed characters." }
    }

    $cleanSection = ($Section -replace '[^A-Za-z0-9]', '').ToUpperInvariant()
    $cleanSerial = ($Serial -replace '[^A-Za-z0-9]', '').ToUpperInvariant()

    $maxLen = $Rules.MaxComputerNameLength
    $infix = $Rules.WorkstationInfix
    $suffixLen = $Rules.SerialSuffixLength

    if ([string]::IsNullOrEmpty($cleanSection)) {
        return @{ IsValid = $false; Message = "Section prefix '$Section' cannot be empty." }
    }

    if ($cleanSerial.Length -lt $suffixLen) {
        return @{ IsValid = $false; Message = "Serial number '$Serial' must have at least $suffixLen alphanumeric characters." }
    }

    $maxSectionLen = $maxLen - $infix.Length - $suffixLen
    if ($cleanSection.Length -gt $maxSectionLen) {
        $cleanSection = $cleanSection.Substring(0, $maxSectionLen)
    }

    $last4 = $cleanSerial.Substring($cleanSerial.Length - $suffixLen, $suffixLen)
    $computerName = "$cleanSection$infix$last4"

    if (-not (Test-SafeComputerName -Value $computerName)) {
        return @{ IsValid = $false; Message = "Computed computer name '$computerName' failed strict NetBIOS allowlist." }
    }

    return @{ IsValid = $true; ComputerName = $computerName }
}

function Resolve-RoomMapping {
    param(
        [object]$Config,
        [object]$Context,
        [object[]]$Items
    )

    $rules = @{
        MaxComputerNameLength = 15
        WorkstationInfix      = '-WKS-'
        SerialSuffixLength    = 4
    }

    if ($null -eq $Config) {
        return @{ IsValid = $false; Message = 'Operational configuration with room computerOu mapping is required.' }
    }

    $namingRules = Get-ObjectPropertyRaw -InputObject $Config -Names @('NamingRules', 'namingRules')
    if ($null -ne $namingRules) {
        $maxRaw = Get-ObjectPropertyRaw -InputObject $namingRules -Names @('MaxComputerNameLength', 'maxComputerNameLength')
        if ($null -ne $maxRaw -and [int]$maxRaw -gt 0) { $rules.MaxComputerNameLength = [int]$maxRaw }
        $infixRaw = Get-ObjectField -InputObject $namingRules -Names @('WorkstationInfix', 'workstationInfix')
        if (-not [string]::IsNullOrWhiteSpace($infixRaw)) { $rules.WorkstationInfix = $infixRaw.ToUpperInvariant() }
        $suffixRaw = Get-ObjectPropertyRaw -InputObject $namingRules -Names @('SerialSuffixLength', 'serialSuffixLength')
        if ($null -ne $suffixRaw -and [int]$suffixRaw -gt 0) { $rules.SerialSuffixLength = [int]$suffixRaw }
    }

    $roomCode = (Get-ObjectField -InputObject $Context -Names @('RoomCode')).Trim()
    if ([string]::IsNullOrWhiteSpace($roomCode) -and @($Items).Count -gt 0 -and $Items[0] -isnot [string]) {
        $roomCode = (Get-ObjectField -InputObject $Items[0] -Names @('RoomCode', 'Room')).Trim()
    }

    $roomObj = $null
    $roomsRaw = Get-ObjectPropertyRaw -InputObject $Config -Names @('Rooms', 'rooms')
    if ($null -ne $roomsRaw) {
        $roomList = @($roomsRaw)
        if (-not [string]::IsNullOrWhiteSpace($roomCode)) {
            $roomObj = $roomList | Where-Object {
                (Get-ObjectField -InputObject $_ -Names @('RoomCode', 'roomCode')) -eq $roomCode
            } | Select-Object -First 1
        }
        elseif ($roomList.Count -eq 1) {
            $roomObj = $roomList[0]
        }
    }
    else {
        $directOu = Get-ObjectField -InputObject $Config -Names @('computerOu', 'ComputerOu', 'TargetComputerOuDn', 'targetComputerOuDn')
        if (-not [string]::IsNullOrWhiteSpace($directOu)) {
            $roomObj = $Config
        }
    }

    if ($null -eq $roomObj) {
        return @{ IsValid = $false; Message = "Room mapping '$roomCode' was not found in configuration." }
    }

    $computerOu = (Get-ObjectField -InputObject $roomObj -Names @('computerOu', 'ComputerOu', 'TargetComputerOuDn', 'targetComputerOuDn')).Trim()
    if (-not (Test-SafeDistinguishedName -Value $computerOu)) {
        return @{ IsValid = $false; Message = "Invalid or missing computerOu Distinguished Name: '$computerOu'." }
    }

    $sectionPrefix = (Get-ObjectField -InputObject $roomObj -Names @('SectionPrefix', 'sectionPrefix')).Trim()
    $resolvedRoom = (Get-ObjectField -InputObject $roomObj -Names @('RoomCode', 'roomCode')).Trim()
    if ([string]::IsNullOrWhiteSpace($resolvedRoom)) { $resolvedRoom = $roomCode }
    if ([string]::IsNullOrWhiteSpace($sectionPrefix)) { $sectionPrefix = $resolvedRoom }

    return @{
        IsValid       = $true
        RoomCode      = $resolvedRoom
        SectionPrefix = $sectionPrefix
        ComputerOu    = $computerOu
        NamingRules   = $rules
    }
}

function Build-ComputerDescription {
    param(
        [object]$Context,
        [string]$RoomCode
    )

    $initiator = Get-ObjectField -InputObject $Context -Names @('InitiatorUpn', 'OperatorSam')
    if ([string]::IsNullOrWhiteSpace($initiator)) { $initiator = 'unknown' }
    $classId = Get-ObjectField -InputObject $Context -Names @('ClassId')
    $utcStamp = [DateTimeOffset]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ')

    $parts = @(
        "By=$initiator",
        "UTC=$utcStamp",
        "Room=$RoomCode"
    )
    if (-not [string]::IsNullOrWhiteSpace($classId)) { $parts += "Class=$classId" }
    return ($parts -join '; ')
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

function Test-SafeRawInput {
    param([string]$Value)
    if ([string]::IsNullOrWhiteSpace($Value)) { return $false }
    return ($Value -match '^[A-Za-z0-9._\- ]{1,64}$')
}

function Test-SafeComputerName {
    param([string]$Value)
    return (-not [string]::IsNullOrWhiteSpace($Value)) -and ($Value -match '^[A-Z0-9][A-Z0-9\-]{1,14}$')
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

function Format-AdComputersStepResult {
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
        PluginId       = 'Mod.ADComputers'
        StepName       = $StepName
        Success        = $Success
        Status         = $Status
        EventId        = $EventId
        Severity       = $Severity
        Message        = $Message
        Target         = if ([string]::IsNullOrEmpty($Target)) { $null } else { $Target }
        Details        = $Details
        BeforeState    = $BeforeState
        AfterState     = $AfterState
        TechnicalError = $TechnicalError
    }
}

Export-ModuleMember -Function Get-PluginManifest, Test-PluginPreFlight, Invoke-PluginAction
