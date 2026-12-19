#Requires -Version 7.0
Set-StrictMode -Version Latest

function Get-PluginManifest {
    <#
    .SYNOPSIS
        Returns plugin metadata for Mod.ADUsers.
    .DESCRIPTION
        Declares supported actions and role requirements for Smartcard-enforced AD user provisioning.
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param()

    return @{
        Id                = 'Mod.ADUsers'
        Name              = 'AD User Provisioning & Teardown'
        Version           = '2.0.1'
        Description       = 'Provisions Smartcard-required Active Directory accounts with dual UPN modes, dynamic child-OU override, collision-safe sAMAccountName/CN generation, and offboarding move support.'
        Author            = 'MCCES-IT-TOOLS'
        Category          = 'Identity'
        RequiresElevation = $false
        RequiredRoles     = @('ItAdmin', 'LeadAdmin')
        SupportedActions  = @('CreateUser', 'DisableUser')
    }
}

function Test-PluginPreFlight {
    <#
    .SYNOPSIS
        Performs read-only pre-flight validation for user provisioning or teardown.
    .DESCRIPTION
        Validates PinnedDcFqdn, roster fields, DoD UPNs, sAMAccountName collisions (Event ID 2002), and CN collisions without modifying AD.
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
        $results += Format-AdUsersStepResult -StepName 'PreFlight' -Success $false -Status 'Failed' -EventId 2050 -Severity 'Error' -Message $dcValidation.Message -Target $dcValidation.Value
        return , ([object[]]$results)
    }

    $dc = $dcValidation.Value
    $action = Resolve-RequestedAction -Context $Context -DefaultAction 'CreateUser'
    $itemList = @($Items)
    if ($itemList.Count -eq 0) {
        $results += Format-AdUsersStepResult -StepName 'PreFlight' -Success $false -Status 'Failed' -EventId 2050 -Severity 'Warning' -Message 'No user items were supplied for pre-flight validation.'
        return , ([object[]]$results)
    }

    $reservedSams = @{}
    $reservedCnsByOu = @{}

    foreach ($item in $itemList) {
        $itemAction = Resolve-ItemAction -Item $item -DefaultAction $action
        if ($itemAction -eq 'DisableUser') {
            $results += Invoke-DisableUserPreFlight -Item $item -PinnedDc $dc
            continue
        }

        $validation = Test-UserProvisionItem -Item $item -Context $Context -Config $Config
        if (-not $validation.IsValid) {
            $results += Format-AdUsersStepResult -StepName 'PreFlight' -Success $false -Status 'ValidationFailed' -EventId 2050 -Severity 'Error' -Message $validation.Message -Target $validation.Target
            continue
        }

        try {
            $plan = Resolve-UserProvisionPlan -Normalized $validation.Data -PinnedDc $dc -ReservedSams $reservedSams -ReservedCnsByOu $reservedCnsByOu
            $eventId = if ($plan.SamIncremented) { 2002 } else { 2000 }
            $status = if ($plan.SamIncremented) { 'SamCollisionIncremented' } else { 'Ready' }
            $severity = if ($plan.SamIncremented) { 'Warning' } else { 'Info' }
            $msg = if ($plan.SamIncremented) {
                "Pre-flight ready with sAMAccountName collision increment: '$($plan.BaseSamAccountName)' -> '$($plan.SamAccountName)' (UPN: $($plan.UserPrincipalName))."
            }
            else {
                "Pre-flight ready for '$($plan.DisplayName)' ($($plan.SamAccountName) / $($plan.UserPrincipalName))."
            }

            $results += Format-AdUsersStepResult -StepName 'PreFlight' -Success $true -Status $status -EventId $eventId -Severity $severity -Message $msg -Target $plan.SamAccountName -AfterState @{
                UserPrincipalName       = $plan.UserPrincipalName
                SamAccountName          = $plan.SamAccountName
                BaseSamAccountName      = $plan.BaseSamAccountName
                SamCollisionIncremented = $plan.SamIncremented
                CommonName              = $plan.CommonName
                CnCollisionResolved     = $plan.CnDisambiguated
                DisplayName             = $plan.DisplayName
                OrganizationalUnit      = $plan.StudentUserOu
                SecurityGroups          = @($plan.SecurityGroups)
                SmartcardLogonRequired  = $true
            } -Details @{
                pinned_dc       = $dc
                course_code     = $plan.CourseCode
                sam_incremented = $plan.SamIncremented
                cn_disambiguated = $plan.CnDisambiguated
            }
        }
        catch {
            $friendly = ConvertTo-FriendlyAdError -ErrorRecord $_ -Operation 'pre-flight user lookup' -Target $validation.Target
            $results += Format-AdUsersStepResult -StepName 'PreFlight' -Success $false -Status 'Failed' -EventId 2050 -Severity 'Error' -Message $friendly.Message -Target $validation.Target -TechnicalError $friendly.TechnicalError
        }
    }

    return , ([object[]]$results)
}

function Invoke-PluginAction {
    <#
    .SYNOPSIS
        Executes AD user provisioning (CreateUser) or class teardown (DisableUser).
    .DESCRIPTION
        Creates Smartcard-required accounts pinned to Context.PinnedDcFqdn or disables accounts during teardown.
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
        $results += Format-AdUsersStepResult -StepName 'InvokeAction' -Success $false -Status 'Failed' -EventId 2050 -Severity 'Error' -Message $dcValidation.Message -Target $dcValidation.Value
        return , ([object[]]$results)
    }

    $dc = $dcValidation.Value
    $defaultAction = if (-not [string]::IsNullOrWhiteSpace($ActionName)) {
        $ActionName
    }
    else {
        Resolve-RequestedAction -Context $Context -DefaultAction 'CreateUser'
    }

    $itemList = @($Items)
    if ($itemList.Count -eq 0) {
        $results += Format-AdUsersStepResult -StepName $defaultAction -Success $false -Status 'Failed' -EventId 2050 -Severity 'Warning' -Message 'No user items were supplied for execution.'
        return , ([object[]]$results)
    }

    $reservedSams = @{}
    $reservedCnsByOu = @{}

    foreach ($item in $itemList) {
        $itemAction = Resolve-ItemAction -Item $item -DefaultAction $defaultAction
        if ($itemAction -eq 'DisableUser') {
            $results += Invoke-DisableUserExecution -Item $item -Context $Context -Config $Config -PinnedDc $dc
            continue
        }

        if ($itemAction -ne 'CreateUser') {
            $results += Format-AdUsersStepResult -StepName $itemAction -Success $false -Status 'UnsupportedAction' -EventId 2050 -Severity 'Error' -Message "Unsupported Mod.ADUsers action '$itemAction'."
            continue
        }

        $validation = Test-UserProvisionItem -Item $item -Context $Context -Config $Config
        if (-not $validation.IsValid) {
            $results += Format-AdUsersStepResult -StepName 'CreateUser' -Success $false -Status 'ValidationFailed' -EventId 2050 -Severity 'Error' -Message $validation.Message -Target $validation.Target
            continue
        }

        try {
            $plan = Resolve-UserProvisionPlan -Normalized $validation.Data -PinnedDc $dc -ReservedSams $reservedSams -ReservedCnsByOu $reservedCnsByOu
            $description = Build-AuditDescription -Context $Context -CourseCode $plan.CourseCode -RoomCode $plan.RoomCode -ActionTag 'Provisioned'

            $newUserParams = @{
                Name                    = $plan.CommonName
                SamAccountName          = $plan.SamAccountName
                UserPrincipalName       = $plan.UserPrincipalName
                DisplayName             = $plan.DisplayName
                GivenName               = $plan.FirstName
                Surname                 = $plan.LastName
                Path                    = $plan.StudentUserOu
                SmartcardLogonRequired  = $true
                Enabled                 = $true
                Description             = $description
                Server                  = $dc
                Confirm                 = $false
                ErrorAction             = 'Stop'
            }

            $null = New-ADUser @newUserParams

            foreach ($group in $plan.SecurityGroups) {
                $null = Add-ADGroupMember -Identity $group -Members $plan.SamAccountName -Server $dc -Confirm:$false -ErrorAction Stop
            }

            $results += Format-AdUsersStepResult -StepName 'CreateUser' -Success $true -Status 'Created' -EventId 2001 -Severity 'Info' -Message "Created smartcard-required AD user '$($plan.SamAccountName)' ($($plan.UserPrincipalName)) in '$($plan.StudentUserOu)'." -Target $plan.SamAccountName -AfterState @{
                SamAccountName          = $plan.SamAccountName
                UserPrincipalName       = $plan.UserPrincipalName
                DisplayName             = $plan.DisplayName
                CommonName              = $plan.CommonName
                OrganizationalUnit      = $plan.StudentUserOu
                SecurityGroups          = @($plan.SecurityGroups)
                SmartcardLogonRequired  = $true
                Description             = $description
                SamCollisionIncremented = $plan.SamIncremented
            } -Details @{
                pinned_dc   = $dc
                course_code = $plan.CourseCode
                upn         = $plan.UserPrincipalName
            }
        }
        catch {
            $friendly = ConvertTo-FriendlyAdError -ErrorRecord $_ -Operation 'create user account' -Target $validation.Target
            $results += Format-AdUsersStepResult -StepName 'CreateUser' -Success $false -Status 'Failed' -EventId 2050 -Severity 'Error' -Message $friendly.Message -Target $validation.Target -TechnicalError $friendly.TechnicalError
        }
    }

    return , ([object[]]$results)
}

function Invoke-DisableUserPreFlight {
    param(
        [object]$Item,
        [string]$PinnedDc
    )

    $sam = Get-ObjectField -InputObject $Item -Names @('SamAccountName', 'Sam', 'Identity')
    if (-not (Test-SafeSamAccountName -Value $sam)) {
        return Format-AdUsersStepResult -StepName 'PreFlight' -Success $false -Status 'ValidationFailed' -EventId 2050 -Severity 'Error' -Message "Invalid sAMAccountName '$sam' for teardown." -Target $sam
    }

    try {
        $escapedSam = Protect-LdapFilterValue -Value $sam
        $user = Get-ADUser -LDAPFilter "(sAMAccountName=$escapedSam)" -Server $PinnedDc -Properties 'Enabled', 'DistinguishedName', 'UserPrincipalName' -ErrorAction Stop
        if ($null -eq $user) {
            return Format-AdUsersStepResult -StepName 'PreFlight' -Success $false -Status 'NotFound' -EventId 2050 -Severity 'Warning' -Message "User '$sam' was not found on DC '$PinnedDc'." -Target $sam
        }

        return Format-AdUsersStepResult -StepName 'PreFlight' -Success $true -Status 'Ready' -EventId 2000 -Severity 'Info' -Message "User '$sam' located and ready for teardown disable." -Target $sam -BeforeState @{
            SamAccountName    = $user.SamAccountName
            DistinguishedName = $user.DistinguishedName
            Enabled           = $user.Enabled
        }
    }
    catch {
        $friendly = ConvertTo-FriendlyAdError -ErrorRecord $_ -Operation 'disable-user pre-flight' -Target $sam
        return Format-AdUsersStepResult -StepName 'PreFlight' -Success $false -Status 'Failed' -EventId 2050 -Severity 'Error' -Message $friendly.Message -Target $sam -TechnicalError $friendly.TechnicalError
    }
}

function Invoke-DisableUserExecution {
    param(
        [object]$Item,
        [object]$Context,
        [object]$Config,
        [string]$PinnedDc
    )

    $sam = Get-ObjectField -InputObject $Item -Names @('SamAccountName', 'Sam', 'Identity')
    if (-not (Test-SafeSamAccountName -Value $sam)) {
        return Format-AdUsersStepResult -StepName 'DisableUser' -Success $false -Status 'ValidationFailed' -EventId 2050 -Severity 'Error' -Message "Invalid sAMAccountName '$sam' for teardown." -Target $sam
    }

    try {
        $escapedSam = Protect-LdapFilterValue -Value $sam
        $user = Get-ADUser -LDAPFilter "(sAMAccountName=$escapedSam)" -Server $PinnedDc -Properties 'Enabled', 'DistinguishedName', 'Description' -ErrorAction Stop
        if ($null -eq $user) {
            return Format-AdUsersStepResult -StepName 'DisableUser' -Success $false -Status 'NotFound' -EventId 2050 -Severity 'Error' -Message "Cannot disable '$sam': account does not exist on DC '$PinnedDc'." -Target $sam
        }

        $courseCode = Get-ObjectField -InputObject $Item -Names @('CourseCode', 'Course')
        if ([string]::IsNullOrWhiteSpace($courseCode)) {
            $courseCode = Get-ObjectField -InputObject $Context -Names @('CourseCode')
        }
        $roomCode = Get-ObjectField -InputObject $Context -Names @('RoomCode')
        $teardownDesc = Build-AuditDescription -Context $Context -CourseCode $courseCode -RoomCode $roomCode -ActionTag 'Disabled-Teardown'

        $null = Disable-ADAccount -Identity $user.DistinguishedName -Server $PinnedDc -Confirm:$false -ErrorAction Stop
        $null = Set-ADUser -Identity $user.DistinguishedName -Description $teardownDesc -Server $PinnedDc -Confirm:$false -ErrorAction Stop

        $offboardOu = (Get-ObjectField -InputObject $Item -Names @('OffboardingTargetOuDn', 'TargetOffboardingOu')).Trim()
        if ([string]::IsNullOrWhiteSpace($offboardOu) -and $null -ne $Config) {
            $courseLookup = Resolve-CourseMapping -Config $Config -CourseCode $courseCode
            if ($courseLookup.IsValid -and -not [string]::IsNullOrWhiteSpace($courseLookup.OffboardingTargetOuDn)) {
                $offboardOu = $courseLookup.OffboardingTargetOuDn
            }
        }

        $movedToOu = $null
        if (-not [string]::IsNullOrWhiteSpace($offboardOu)) {
            if (-not (Test-SafeDistinguishedName -Value $offboardOu)) {
                return Format-AdUsersStepResult -StepName 'DisableUser' -Success $false -Status 'ValidationFailed' -EventId 2050 -Severity 'Error' -Message "User '$sam' was disabled, but OffboardingTargetOuDn '$offboardOu' is invalid." -Target $sam
            }
            $null = Move-ADObject -Identity $user.DistinguishedName -TargetPath $offboardOu -Server $PinnedDc -Confirm:$false -ErrorAction Stop
            $movedToOu = $offboardOu
        }

        $msg = if ($movedToOu) {
            "Disabled AD user '$sam' and moved to '$movedToOu' during class teardown."
        }
        else {
            "Disabled AD user '$sam' during class teardown."
        }

        return Format-AdUsersStepResult -StepName 'DisableUser' -Success $true -Status 'Disabled' -EventId 2003 -Severity 'Info' -Message $msg -Target $sam -BeforeState @{
            SamAccountName    = $user.SamAccountName
            DistinguishedName = $user.DistinguishedName
            Enabled           = $user.Enabled
        } -AfterState @{
            SamAccountName    = $user.SamAccountName
            DistinguishedName = $user.DistinguishedName
            Enabled           = $false
            MovedToOu         = $movedToOu
            Description       = $teardownDesc
        }
    }
    catch {
        $friendly = ConvertTo-FriendlyAdError -ErrorRecord $_ -Operation 'disable user account' -Target $sam
        return Format-AdUsersStepResult -StepName 'DisableUser' -Success $false -Status 'Failed' -EventId 2050 -Severity 'Error' -Message $friendly.Message -Target $sam -TechnicalError $friendly.TechnicalError
    }
}

function Test-UserProvisionItem {
    param(
        [object]$Item,
        [object]$Context,
        [object]$Config
    )

    $edipi = (Get-ObjectField -InputObject $Item -Names @('Edipi', 'EDIPI', 'DodId', 'EmployeeId', 'EmployeeID', 'UserId')).Trim()
    $firstNameRaw = (Get-ObjectField -InputObject $Item -Names @('FirstName', 'First')).Trim()
    $lastNameRaw = (Get-ObjectField -InputObject $Item -Names @('LastName', 'Last')).Trim()
    $rankRaw = (Get-ObjectField -InputObject $Item -Names @('Rank', 'Grade')).Trim()
    $componentRaw = (Get-ObjectField -InputObject $Item -Names @('Component', 'Affiliation')).Trim()
    $courseCode = (Get-ObjectField -InputObject $Item -Names @('CourseCode', 'Course')).Trim()
    if ([string]::IsNullOrWhiteSpace($courseCode)) {
        $courseCode = (Get-ObjectField -InputObject $Context -Names @('CourseCode')).Trim()
    }

    $courseInfo = Resolve-CourseMapping -Config $Config -CourseCode $courseCode
    if (-not $courseInfo.IsValid) {
        return @{ IsValid = $false; Message = $courseInfo.Message; Target = $edipi }
    }

    $isEnterpriseMode = ($courseInfo.UpnFormatMode -ieq 'EnterpriseEmployeeId')
    if ($isEnterpriseMode) {
        if ([string]::IsNullOrWhiteSpace($edipi) -or $edipi -notmatch '^[A-Za-z0-9._\-]{3,32}$') {
            return @{ IsValid = $false; Message = "Invalid EmployeeId '$edipi': must be 3-32 alphanumeric characters (._- allowed)."; Target = $edipi }
        }
    }
    else {
        if ($edipi -notmatch '^\d{10}$') {
            return @{ IsValid = $false; Message = "Invalid EDIPI '$edipi': must be exactly 10 numeric digits."; Target = $edipi }
        }
    }

    if ([string]::IsNullOrWhiteSpace($firstNameRaw) -or $firstNameRaw -notmatch "^[A-Za-z][A-Za-z\s'\-]{0,63}$") {
        return @{ IsValid = $false; Message = "Invalid FirstName '$firstNameRaw': contains disallowed characters or is empty."; Target = $edipi }
    }

    if ([string]::IsNullOrWhiteSpace($lastNameRaw) -or $lastNameRaw -notmatch "^[A-Za-z][A-Za-z\s'\-]{0,63}$") {
        return @{ IsValid = $false; Message = "Invalid LastName '$lastNameRaw': contains disallowed characters or is empty."; Target = $edipi }
    }

    if (-not [string]::IsNullOrWhiteSpace($rankRaw) -and $rankRaw -notmatch '^[A-Za-z0-9][A-Za-z0-9.\s/\-]{0,19}$') {
        return @{ IsValid = $false; Message = "Invalid Rank '$rankRaw': contains disallowed characters."; Target = $edipi }
    }

    $affiliationCode = ''
    if (-not $isEnterpriseMode) {
        $affiliationCode = switch ($componentRaw.ToUpperInvariant()) {
            'ACTIVE'      { '117274' }
            'ACTIVE DUTY' { '117274' }
            'RESERVE'     { '117274' }
            'RESERVES'    { '117274' }
            'CIVILIAN'    { '117272' }
            'CIV'         { '117272' }
            default       { $null }
        }

        if ($null -eq $affiliationCode) {
            return @{ IsValid = $false; Message = "Invalid Component '$componentRaw': must be Active, Reserve, or Civilian."; Target = $edipi }
        }
    }

    $overrideOu = (Get-ObjectField -InputObject $Item -Names @('OrganizationalUnit', 'TargetOuDn', 'TargetUserOuDn')).Trim()
    $targetOu = $courseInfo.StudentUserOu
    if (-not [string]::IsNullOrWhiteSpace($overrideOu)) {
        if (-not (Test-SafeDistinguishedName -Value $overrideOu)) {
            return @{ IsValid = $false; Message = "Invalid OrganizationalUnit override Distinguished Name: '$overrideOu'."; Target = $edipi }
        }
        $targetOu = $overrideOu
    }

    $firstName = ConvertTo-TitleCase -Text $firstNameRaw
    $lastName = ConvertTo-TitleCase -Text $lastNameRaw
    $displayName = Format-DisplayName -LastName $lastName -Rank $rankRaw -FirstName $firstName
    $upnDomain = if (-not [string]::IsNullOrWhiteSpace($courseInfo.UpnDomain)) { $courseInfo.UpnDomain } else { 'mil' }
    $upn = if ($isEnterpriseMode) { "$edipi@$upnDomain" } else { "$edipi$affiliationCode@$upnDomain" }

    $roomCode = Get-ObjectField -InputObject $Item -Names @('RoomCode', 'Room')
    if ([string]::IsNullOrWhiteSpace($roomCode)) {
        $roomCode = Get-ObjectField -InputObject $Context -Names @('RoomCode')
    }

    return @{
        IsValid = $true
        Target  = $edipi
        Data    = @{
            Edipi             = $edipi
            FirstName         = $firstName
            LastName          = $lastName
            DisplayName       = $displayName
            UserPrincipalName = $upn
            CourseCode        = $courseInfo.CourseCode
            RoomCode          = $roomCode
            StudentUserOu     = $targetOu
            SecurityGroups    = @($courseInfo.SecurityGroups)
            MaxSamLength      = $courseInfo.MaxSamLength
        }
    }
}

function Resolve-UserProvisionPlan {
    param(
        [hashtable]$Normalized,
        [string]$PinnedDc,
        [hashtable]$ReservedSams,
        [hashtable]$ReservedCnsByOu
    )

    $firstClean = ($Normalized.FirstName -replace '[^A-Za-z0-9]', '').ToLowerInvariant()
    $lastClean = ($Normalized.LastName -replace '[^A-Za-z0-9]', '').ToLowerInvariant()
    $maxLen = if ($Normalized.MaxSamLength -gt 0) { $Normalized.MaxSamLength } else { 20 }

    $rawBase = if (-not [string]::IsNullOrEmpty($firstClean) -and -not [string]::IsNullOrEmpty($lastClean)) {
        "$firstClean.$lastClean"
    }
    else {
        "$firstClean$lastClean"
    }

    if ([string]::IsNullOrEmpty($rawBase)) {
        throw [System.ArgumentException]::new('Unable to construct sAMAccountName from empty sanitized name.')
    }

    $baseSam = if ($rawBase.Length -gt $maxLen) { $rawBase.Substring(0, $maxLen) } else { $rawBase }
    $baseSam = $baseSam.TrimEnd('.')

    $selectedSam = $baseSam
    $samIncremented = $false
    $suffixIndex = 0

    while ($true) {
        $takenInBatch = $ReservedSams.ContainsKey($selectedSam.ToLowerInvariant())
        $takenInAd = $false
        if (-not $takenInBatch) {
            $escapedSam = Protect-LdapFilterValue -Value $selectedSam
            $existing = Get-ADUser -LDAPFilter "(sAMAccountName=$escapedSam)" -Server $PinnedDc -ErrorAction Stop
            $takenInAd = ($null -ne $existing)
        }

        if (-not $takenInBatch -and -not $takenInAd) {
            break
        }

        $samIncremented = $true
        $suffixIndex++
        $suffixText = [string]$suffixIndex
        $prefixMax = $maxLen - $suffixText.Length
        if ($prefixMax -lt 1) {
            throw [System.InvalidOperationException]::new('Unable to generate collision-free sAMAccountName within max length.')
        }

        $prefix = if ($rawBase.Length -gt $prefixMax) { $rawBase.Substring(0, $prefixMax) } else { $rawBase }
        $prefix = $prefix.TrimEnd('.')
        $selectedSam = "$prefix$suffixText"
    }

    $ReservedSams[$selectedSam.ToLowerInvariant()] = $true

    $ouKey = $Normalized.StudentUserOu.ToUpperInvariant()
    if (-not $ReservedCnsByOu.ContainsKey($ouKey)) {
        $ReservedCnsByOu[$ouKey] = @{}
    }
    $ouCnMap = $ReservedCnsByOu[$ouKey]

    $baseCn = $Normalized.DisplayName
    $edipiLast4 = if ($Normalized.Edipi.Length -ge 4) { $Normalized.Edipi.Substring($Normalized.Edipi.Length - 4, 4) } else { $Normalized.Edipi }
    $cnCandidates = @(
        $baseCn,
        "$baseCn ($edipiLast4)",
        "$baseCn ($selectedSam)"
    )

    $selectedCn = $null
    $cnDisambiguated = $false
    foreach ($candidateCn in $cnCandidates) {
        if ($ouCnMap.ContainsKey($candidateCn.ToUpperInvariant())) {
            $cnDisambiguated = $true
            continue
        }

        $escapedCn = Protect-LdapFilterValue -Value $candidateCn
        $existingCn = Get-ADObject -LDAPFilter "(cn=$escapedCn)" -SearchBase $Normalized.StudentUserOu -SearchScope OneLevel -Server $PinnedDc -ErrorAction Stop
        if ($null -eq $existingCn) {
            $selectedCn = $candidateCn
            break
        }

        $cnDisambiguated = $true
    }

    if ($null -eq $selectedCn) {
        $counter = 1
        while ($true) {
            $candidateCn = "$baseCn ($selectedSam-$counter)"
            if (-not $ouCnMap.ContainsKey($candidateCn.ToUpperInvariant())) {
                $escapedCn = Protect-LdapFilterValue -Value $candidateCn
                $existingCn = Get-ADObject -LDAPFilter "(cn=$escapedCn)" -SearchBase $Normalized.StudentUserOu -SearchScope OneLevel -Server $PinnedDc -ErrorAction Stop
                if ($null -eq $existingCn) {
                    $selectedCn = $candidateCn
                    break
                }
            }
            $counter++
        }
    }

    $ouCnMap[$selectedCn.ToUpperInvariant()] = $true

    return @{
        Edipi             = $Normalized.Edipi
        FirstName         = $Normalized.FirstName
        LastName          = $Normalized.LastName
        DisplayName       = $Normalized.DisplayName
        UserPrincipalName = $Normalized.UserPrincipalName
        BaseSamAccountName = $baseSam
        SamAccountName    = $selectedSam
        SamIncremented    = $samIncremented
        CommonName        = $selectedCn
        CnDisambiguated   = $cnDisambiguated
        CourseCode        = $Normalized.CourseCode
        RoomCode          = $Normalized.RoomCode
        StudentUserOu     = $Normalized.StudentUserOu
        SecurityGroups    = @($Normalized.SecurityGroups)
    }
}

function Resolve-CourseMapping {
    param(
        [object]$Config,
        [string]$CourseCode
    )

    if ($null -eq $Config) {
        return @{ IsValid = $false; Message = 'Operational configuration with course OU mapping is required.' }
    }

    $upnDomain = 'mil'
    $upnFormatMode = 'DodAffiliationCode'
    $maxSamLength = 20
    $namingRules = Get-ObjectPropertyRaw -InputObject $Config -Names @('NamingRules', 'namingRules')
    if ($null -ne $namingRules) {
        $dom = Get-ObjectField -InputObject $namingRules -Names @('UpnDomain', 'upnDomain')
        if (-not [string]::IsNullOrWhiteSpace($dom)) { $upnDomain = $dom.Trim() }
        $mode = Get-ObjectField -InputObject $namingRules -Names @('UpnFormatMode', 'upnFormatMode')
        if (-not [string]::IsNullOrWhiteSpace($mode)) { $upnFormatMode = $mode.Trim() }
        $maxLenRaw = Get-ObjectPropertyRaw -InputObject $namingRules -Names @('MaxSamAccountNameLength', 'maxSamAccountNameLength')
        if ($null -ne $maxLenRaw -and [int]$maxLenRaw -gt 0) { $maxSamLength = [int]$maxLenRaw }
    }

    $courseObj = $null
    $coursesRaw = Get-ObjectPropertyRaw -InputObject $Config -Names @('Courses', 'courses')
    if ($null -ne $coursesRaw) {
        $courseList = @($coursesRaw)
        if (-not [string]::IsNullOrWhiteSpace($CourseCode)) {
            $courseObj = $courseList | Where-Object {
                (Get-ObjectField -InputObject $_ -Names @('CourseCode', 'courseCode')) -eq $CourseCode
            } | Select-Object -First 1
        }
        elseif ($courseList.Count -eq 1) {
            $courseObj = $courseList[0]
        }
    }
    else {
        $directOu = Get-ObjectField -InputObject $Config -Names @('studentUserOu', 'StudentUserOu', 'TargetUserOuDn', 'targetUserOuDn')
        if (-not [string]::IsNullOrWhiteSpace($directOu)) {
            $courseObj = $Config
        }
    }

    if ($null -eq $courseObj) {
        return @{ IsValid = $false; Message = "Course mapping '$CourseCode' was not found in configuration." }
    }

    $studentUserOu = (Get-ObjectField -InputObject $courseObj -Names @('studentUserOu', 'StudentUserOu', 'TargetUserOuDn', 'targetUserOuDn')).Trim()
    if (-not (Test-SafeDistinguishedName -Value $studentUserOu)) {
        return @{ IsValid = $false; Message = "Invalid or missing studentUserOu Distinguished Name: '$studentUserOu'." }
    }

    $groupsRaw = Get-ObjectPropertyRaw -InputObject $courseObj -Names @('studentSecurityGroups', 'StudentSecurityGroups', 'DefaultSecurityGroups', 'defaultSecurityGroups')
    $groups = @()
    if ($null -ne $groupsRaw) {
        foreach ($g in @($groupsRaw)) {
            $gs = [string]$g
            if (-not [string]::IsNullOrWhiteSpace($gs)) {
                if (-not (Test-SafeGroupIdentifier -Value $gs)) {
                    return @{ IsValid = $false; Message = "Disallowed characters in security group identifier '$gs'." }
                }
                $groups += $gs.Trim()
            }
        }
    }

    $resolvedCode = Get-ObjectField -InputObject $courseObj -Names @('CourseCode', 'courseCode')
    if ([string]::IsNullOrWhiteSpace($resolvedCode)) { $resolvedCode = $CourseCode }
    $offboardingOu = (Get-ObjectField -InputObject $courseObj -Names @('offboardingTargetOuDn', 'OffboardingTargetOuDn')).Trim()

    return @{
        IsValid               = $true
        CourseCode            = $resolvedCode
        StudentUserOu         = $studentUserOu
        OffboardingTargetOuDn = $offboardingOu
        SecurityGroups        = $groups
        UpnDomain             = $upnDomain
        UpnFormatMode         = $upnFormatMode
        MaxSamLength          = $maxSamLength
    }
}

function ConvertTo-TitleCase {
    param([string]$Text)

    if ([string]::IsNullOrWhiteSpace($Text)) {
        return ''
    }

    $trimmed = ($Text.Trim() -replace '\s+', ' ')
    $chars = $trimmed.ToCharArray()
    $outChars = @()
    $capitalizeNext = $true

    foreach ($ch in $chars) {
        if ($ch -eq ' ' -or $ch -eq '-' -or $ch -eq "'") {
            $outChars += $ch
            $capitalizeNext = $true
            continue
        }

        if ($capitalizeNext) {
            $outChars += ([string]$ch).ToUpperInvariant()
            $capitalizeNext = $false
        }
        else {
            $outChars += ([string]$ch).ToLowerInvariant()
        }
    }

    return ($outChars -join '')
}

function Format-DisplayName {
    param(
        [string]$LastName,
        [string]$Rank,
        [string]$FirstName
    )

    if ([string]::IsNullOrWhiteSpace($Rank)) {
        return "$LastName $FirstName"
    }

    $trimmedRank = $Rank.Trim()
    $formattedRank = if ($trimmedRank -cmatch '[A-Z]') { $trimmedRank } else { ConvertTo-TitleCase -Text $trimmedRank }
    return "$LastName $formattedRank $FirstName"
}

function Build-AuditDescription {
    param(
        [object]$Context,
        [string]$CourseCode,
        [string]$RoomCode,
        [string]$ActionTag
    )

    $initiator = Get-ObjectField -InputObject $Context -Names @('InitiatorUpn', 'OperatorSam')
    if ([string]::IsNullOrWhiteSpace($initiator)) { $initiator = 'unknown' }
    $classId = Get-ObjectField -InputObject $Context -Names @('ClassId')
    $utcStamp = [DateTimeOffset]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ')

    $parts = @(
        "Action=$ActionTag",
        "By=$initiator",
        "UTC=$utcStamp"
    )
    if (-not [string]::IsNullOrWhiteSpace($CourseCode)) { $parts += "Course=$CourseCode" }
    if (-not [string]::IsNullOrWhiteSpace($classId)) { $parts += "Class=$classId" }
    if (-not [string]::IsNullOrWhiteSpace($RoomCode)) { $parts += "Room=$RoomCode" }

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
        return @{
            IsValid = $false
            Value   = $dc
            Message = "Context.PinnedDcFqdn '$dc' is missing, an IP/loopback literal, or not a valid domain controller FQDN."
        }
    }

    return @{ IsValid = $true; Value = $dc }
}

function Resolve-RequestedAction {
    param(
        [object]$Context,
        [string]$DefaultAction
    )

    $action = Get-ObjectField -InputObject $Context -Names @('ActionName')
    if (-not [string]::IsNullOrWhiteSpace($action)) {
        return $action.Trim()
    }

    return $DefaultAction
}

function Resolve-ItemAction {
    param(
        [object]$Item,
        [string]$DefaultAction
    )

    $action = Get-ObjectField -InputObject $Item -Names @('Action', 'ActionName')
    if (-not [string]::IsNullOrWhiteSpace($action)) {
        return $action.Trim()
    }

    return $DefaultAction
}

function Protect-LdapFilterValue {
    param([string]$Value)

    if ([string]::IsNullOrEmpty($Value)) {
        return ''
    }

    $escaped = $Value.Replace('\', '\5c')
    $escaped = $escaped.Replace('*', '\2a')
    $escaped = $escaped.Replace('(', '\28')
    $escaped = $escaped.Replace(')', '\29')
    $escaped = $escaped.Replace("`0", '\00')
    return $escaped
}

function Test-SafeSamAccountName {
    param([string]$Value)
    return (-not [string]::IsNullOrWhiteSpace($Value)) -and ($Value -match '^[A-Za-z0-9._\-]{1,20}$')
}

function Test-SafeDistinguishedName {
    param([string]$Value)
    if ([string]::IsNullOrWhiteSpace($Value)) { return $false }
    if ($Value -match '[\*\(\)\x00;\|&]') { return $false }
    return ($Value -match '^(OU|CN|DC)=[^,=]+(,(OU|CN|DC)=[^,=]+)+$')
}

function Test-SafeGroupIdentifier {
    param([string]$Value)
    if ([string]::IsNullOrWhiteSpace($Value)) { return $false }
    if ($Value -match '[\*\(\)\x00;\|&]') { return $false }
    return ($Value -match '^[A-Za-z0-9][A-Za-z0-9 ._\-=,]{0,255}$')
}

function Get-ObjectPropertyRaw {
    param(
        [object]$InputObject,
        [string[]]$Names
    )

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
        if ($null -ne $prop) {
            return $prop.Value
        }
    }

    return $null
}

function Get-ObjectField {
    param(
        [object]$InputObject,
        [string[]]$Names
    )

    $raw = Get-ObjectPropertyRaw -InputObject $InputObject -Names $Names
    if ($null -eq $raw) { return '' }
    return [string]$raw
}

function ConvertTo-FriendlyAdError {
    param(
        [System.Management.Automation.ErrorRecord]$ErrorRecord,
        [string]$Operation,
        [string]$Target
    )

    $raw = if ($null -ne $ErrorRecord.Exception) { $ErrorRecord.Exception.Message } else { [string]$ErrorRecord }
    $friendly = if ($raw -match 'already exists|AccountExists|IdentityAlreadyExists') {
        "Unable to $Operation for '$Target': an Active Directory object with that identity already exists."
    }
    elseif ($raw -match 'Cannot find an object|IdentityNotFound|does not exist') {
        "Unable to $Operation for '$Target': the target Active Directory object or OU was not found."
    }
    elseif ($raw -match 'server is not operational|Unable to contact|ADServerDown') {
        "Unable to $Operation for '$Target': the pinned Domain Controller could not be reached."
    }
    elseif ($raw -match 'Access is denied|Unauthorized|insufficient access') {
        "Unable to $Operation for '$Target': insufficient Active Directory permissions for this operation."
    }
    else {
        "Active Directory operation '$Operation' failed for '$Target': $raw"
    }

    return @{
        Message        = $friendly
        TechnicalError = $raw
    }
}

function Format-AdUsersStepResult {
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
        PluginId       = 'Mod.ADUsers'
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
