#Requires -Version 7.0
Set-StrictMode -Version Latest

function Get-PluginManifest {
    <#
    .SYNOPSIS
        Returns plugin metadata for Mod.Exchange.
    .DESCRIPTION
        Declares supported Exchange SE 15.2 mailbox enable/disable actions via Kerberos implicit remoting.
    #>
    [CmdletBinding()]
    [OutputType([hashtable])]
    param()

    return @{
        Id                = 'Mod.Exchange'
        Name              = 'Exchange SE Mailbox Lifecycle'
        Version           = '2.0.1'
        Description       = 'Manages Exchange SE 15.2 mailboxes over Kerberos WinRM with strict TLS verification and DC pinning.'
        Author            = 'MCCES-IT-TOOLS'
        Category          = 'Messaging'
        RequiresElevation = $false
        RequiredRoles     = @('ItAdmin', 'LeadAdmin')
        SupportedActions  = @('EnableMailbox', 'DisableMailbox')
    }
}

function Test-PluginPreFlight {
    <#
    .SYNOPSIS
        Validates Exchange endpoint connectivity, TLS settings, and mailbox eligibility in read-only mode.
    .DESCRIPTION
        Establishes a Kerberos Exchange WinRM session, checks existing mailboxes against the pinned DC, and cleans up the session in finally.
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
        return , ([object[]]@(Format-ExchangeStepResult -StepName 'PreFlight' -Success $false -Status 'Failed' -EventId 3099 -Severity 'Error' -Message $dcValidation.Message -Target $dcValidation.Value))
    }

    $exchValidation = Resolve-ExchangeEndpoint -Context $Context -Config $Config
    if (-not $exchValidation.IsValid) {
        return , ([object[]]@(Format-ExchangeStepResult -StepName 'PreFlight' -Success $false -Status 'Failed' -EventId 3099 -Severity 'Error' -Message $exchValidation.Message))
    }

    $itemList = @($Items)
    if ($itemList.Count -eq 0) {
        return , ([object[]]@(Format-ExchangeStepResult -StepName 'PreFlight' -Success $false -Status 'Failed' -EventId 3099 -Severity 'Warning' -Message 'No mailbox items were supplied for Exchange pre-flight.'))
    }

    $dc = $dcValidation.Value
    $action = Resolve-RequestedAction -Context $Context -DefaultAction 'EnableMailbox'
    $session = $null

    try {
        $session = Connect-ExchangeRemoteSession -EndpointFqdn $exchValidation.EndpointFqdn -RequireValidTlsCert $exchValidation.RequireValidTlsCert

        foreach ($item in $itemList) {
            $itemAction = Resolve-ItemAction -Item $item -DefaultAction $action
            $identity = Resolve-UserIdentity -Item $item
            if (-not $identity.IsValid) {
                $results += Format-ExchangeStepResult -StepName 'PreFlight' -Success $false -Status 'ValidationFailed' -EventId 3099 -Severity 'Error' -Message $identity.Message -Target $identity.Target
                continue
            }

            try {
                $existing = Get-Mailbox -Identity $identity.Upn -DomainController $dc -ErrorAction SilentlyContinue
                if ($itemAction -eq 'DisableMailbox') {
                    if ($null -eq $existing) {
                        $results += Format-ExchangeStepResult -StepName 'PreFlight' -Success $true -Status 'AlreadyAbsent' -EventId 3000 -Severity 'Warning' -Message "No active mailbox found for '$($identity.Upn)'; teardown disable will be skipped." -Target $identity.Upn
                    }
                    else {
                        $results += Format-ExchangeStepResult -StepName 'PreFlight' -Success $true -Status 'Ready' -EventId 3000 -Severity 'Info' -Message "Mailbox for '$($identity.Upn)' located and ready for teardown disable." -Target $identity.Upn
                    }
                }
                else {
                    if ($null -ne $existing) {
                        $results += Format-ExchangeStepResult -StepName 'PreFlight' -Success $true -Status 'AlreadyExists' -EventId 3000 -Severity 'Warning' -Message "Mailbox already exists for '$($identity.Upn)'." -Target $identity.Upn
                    }
                    else {
                        $dg = Resolve-CourseDistributionGroup -Item $item -Context $Context -Config $Config
                        $results += Format-ExchangeStepResult -StepName 'PreFlight' -Success $true -Status 'Ready' -EventId 3000 -Severity 'Info' -Message "Pre-flight ready: Enable-Mailbox for '$($identity.Upn)' (alias '$($identity.SamAccountName)') via Kerberos on '$($exchValidation.EndpointFqdn)'." -Target $identity.Upn -AfterState @{
                            Identity          = $identity.Upn
                            Alias             = $identity.SamAccountName
                            DistributionGroup = $dg
                            PinnedDc          = $dc
                        }
                    }
                }
            }
            catch {
                $friendly = ConvertTo-FriendlyExchangeError -ErrorRecord $_ -Operation 'pre-flight mailbox query' -Target $identity.Upn
                $results += Format-ExchangeStepResult -StepName 'PreFlight' -Success $false -Status 'Failed' -EventId 3099 -Severity 'Error' -Message $friendly.Message -Target $identity.Upn -TechnicalError $friendly.TechnicalError
            }
        }
    }
    catch {
        $friendly = ConvertTo-FriendlyExchangeError -ErrorRecord $_ -Operation 'connect Exchange Kerberos WinRM' -Target $exchValidation.EndpointFqdn
        $results += Format-ExchangeStepResult -StepName 'PreFlight' -Success $false -Status 'Failed' -EventId 3099 -Severity 'Error' -Message $friendly.Message -Target $exchValidation.EndpointFqdn -TechnicalError $friendly.TechnicalError
    }
    finally {
        Disconnect-ExchangeRemoteSession -Session $session
    }

    return , ([object[]]$results)
}

function Invoke-PluginAction {
    <#
    .SYNOPSIS
        Executes Exchange SE mailbox provisioning (EnableMailbox) or teardown (DisableMailbox).
    .DESCRIPTION
        Connects over Kerberos WinRM with strict TLS validation, pins DomainController, enables/disables mailboxes without hardcoded databases, and cleans up remote sessions.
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
        return , ([object[]]@(Format-ExchangeStepResult -StepName 'InvokeAction' -Success $false -Status 'Failed' -EventId 3099 -Severity 'Error' -Message $dcValidation.Message -Target $dcValidation.Value))
    }

    $exchValidation = Resolve-ExchangeEndpoint -Context $Context -Config $Config
    if (-not $exchValidation.IsValid) {
        return , ([object[]]@(Format-ExchangeStepResult -StepName 'InvokeAction' -Success $false -Status 'Failed' -EventId 3099 -Severity 'Error' -Message $exchValidation.Message))
    }

    $dc = $dcValidation.Value
    $defaultAction = if (-not [string]::IsNullOrWhiteSpace($ActionName)) {
        $ActionName.Trim()
    }
    else {
        Resolve-RequestedAction -Context $Context -DefaultAction 'EnableMailbox'
    }

    $itemList = @($Items)
    if ($itemList.Count -eq 0) {
        return , ([object[]]@(Format-ExchangeStepResult -StepName $defaultAction -Success $false -Status 'Failed' -EventId 3099 -Severity 'Warning' -Message 'No mailbox items were supplied for execution.'))
    }

    $session = $null
    try {
        $session = Connect-ExchangeRemoteSession -EndpointFqdn $exchValidation.EndpointFqdn -RequireValidTlsCert $exchValidation.RequireValidTlsCert

        foreach ($item in $itemList) {
            $itemAction = Resolve-ItemAction -Item $item -DefaultAction $defaultAction
            $identity = Resolve-UserIdentity -Item $item
            if (-not $identity.IsValid) {
                $results += Format-ExchangeStepResult -StepName $itemAction -Success $false -Status 'ValidationFailed' -EventId 3099 -Severity 'Error' -Message $identity.Message -Target $identity.Target
                continue
            }

            if ($itemAction -eq 'EnableMailbox') {
                try {
                    # Auto-balanced database selection (explicitly omit -Database) + Exchange Email Address Policy
                    $null = Enable-Mailbox `
                        -Identity $identity.Upn `
                        -Alias $identity.SamAccountName `
                        -DomainController $dc `
                        -Confirm:$false `
                        -ErrorAction Stop

                    $dg = Resolve-CourseDistributionGroup -Item $item -Context $Context -Config $Config
                    if (-not [string]::IsNullOrWhiteSpace($dg)) {
                        $null = Add-DistributionGroupMember `
                            -Identity $dg `
                            -Member $identity.Upn `
                            -DomainController $dc `
                            -Confirm:$false `
                            -ErrorAction Stop
                    }

                    $results += Format-ExchangeStepResult -StepName 'EnableMailbox' -Success $true -Status 'Enabled' -EventId 3001 -Severity 'Info' -Message "Enabled Exchange SE mailbox for '$($identity.Upn)' (Alias: $($identity.SamAccountName)) using auto-balanced database selection." -Target $identity.Upn -AfterState @{
                        Identity          = $identity.Upn
                        Alias             = $identity.SamAccountName
                        DistributionGroup = $dg
                        DomainController  = $dc
                    } -Details @{
                        exchange_endpoint  = $exchValidation.EndpointFqdn
                        domain_controller  = $dc
                        distribution_group = $dg
                    }
                }
                catch {
                    $friendly = ConvertTo-FriendlyExchangeError -ErrorRecord $_ -Operation 'enable mailbox' -Target $identity.Upn
                    $results += Format-ExchangeStepResult -StepName 'EnableMailbox' -Success $false -Status 'Failed' -EventId 3099 -Severity 'Error' -Message $friendly.Message -Target $identity.Upn -TechnicalError $friendly.TechnicalError
                }
            }
            elseif ($itemAction -eq 'DisableMailbox') {
                try {
                    $null = Disable-Mailbox `
                        -Identity $identity.Upn `
                        -DomainController $dc `
                        -Confirm:$false `
                        -ErrorAction Stop

                    $results += Format-ExchangeStepResult -StepName 'DisableMailbox' -Success $true -Status 'Disabled' -EventId 3005 -Severity 'Info' -Message "Disabled Exchange SE mailbox for '$($identity.Upn)' during class teardown." -Target $identity.Upn -AfterState @{
                        Identity         = $identity.Upn
                        MailboxDisabled  = $true
                        DomainController = $dc
                    } -Details @{
                        exchange_endpoint = $exchValidation.EndpointFqdn
                        domain_controller = $dc
                    }
                }
                catch {
                    $friendly = ConvertTo-FriendlyExchangeError -ErrorRecord $_ -Operation 'disable mailbox' -Target $identity.Upn
                    $results += Format-ExchangeStepResult -StepName 'DisableMailbox' -Success $false -Status 'Failed' -EventId 3099 -Severity 'Error' -Message $friendly.Message -Target $identity.Upn -TechnicalError $friendly.TechnicalError
                }
            }
            else {
                $results += Format-ExchangeStepResult -StepName $itemAction -Success $false -Status 'UnsupportedAction' -EventId 3099 -Severity 'Error' -Message "Unsupported Mod.Exchange action '$itemAction'."
            }
        }
    }
    catch {
        $friendly = ConvertTo-FriendlyExchangeError -ErrorRecord $_ -Operation 'connect Exchange Kerberos WinRM' -Target $exchValidation.EndpointFqdn
        $results += Format-ExchangeStepResult -StepName $defaultAction -Success $false -Status 'Failed' -EventId 3099 -Severity 'Error' -Message $friendly.Message -Target $exchValidation.EndpointFqdn -TechnicalError $friendly.TechnicalError
    }
    finally {
        Disconnect-ExchangeRemoteSession -Session $session
    }

    return , ([object[]]$results)
}

function Connect-ExchangeRemoteSession {
    param(
        [string]$EndpointFqdn,
        [bool]$RequireValidTlsCert
    )

    $uri = "https://$EndpointFqdn/PowerShell/"
    $optParams = @{
        MaximumRedirection                = 0
        NoCompression                     = $true
        NoMachineProfile                  = $true
        MaximumReceivedObjectSize         = 10485760
        MaximumReceivedDataSizePerCommand = 52428800
        MaxConnectionRetryCount           = 1
        OpenTimeout                       = 30000
        OperationTimeout                  = 60000
        IdleTimeout                       = 120000
    }
    if ($RequireValidTlsCert) {
        $optParams['SkipCACheck'] = $false
        $optParams['SkipCNCheck'] = $false
        $optParams['SkipRevocationCheck'] = $false
    }
    $sessionOpt = New-PSSessionOption @optParams

    $session = New-PSSession `
        -ConfigurationName 'Microsoft.Exchange' `
        -ConnectionUri $uri `
        -Authentication 'Kerberos' `
        -SessionOption $sessionOpt `
        -ErrorAction Stop

    $null = Import-PSSession `
        -Session $session `
        -CommandName @('Get-Mailbox', 'Enable-Mailbox', 'Disable-Mailbox', 'Add-DistributionGroupMember') `
        -DisableNameChecking `
        -AllowClobber `
        -ErrorAction Stop

    return $session
}

function Disconnect-ExchangeRemoteSession {
    param([object]$Session)

    if ($null -ne $Session) {
        Remove-PSSession -Session $Session -ErrorAction SilentlyContinue
    }
}

function Resolve-ExchangeEndpoint {
    param(
        [object]$Context,
        [object]$Config
    )

    $endpoint = ''
    $requireValidTls = $true

    if ($null -ne $Config) {
        $envObj = Get-ObjectPropertyRaw -InputObject $Config -Names @('Environment', 'environment')
        if ($null -ne $envObj) {
            $endpoint = (Get-ObjectField -InputObject $envObj -Names @('ExchangeEndpointFqdn', 'exchangeEndpointFqdn')).Trim()
            $tlsRaw = Get-ObjectPropertyRaw -InputObject $envObj -Names @('RequireValidTlsCert', 'requireValidTlsCert')
            if ($null -ne $tlsRaw) { $requireValidTls = [bool]$tlsRaw }
        }
        else {
            $endpoint = (Get-ObjectField -InputObject $Config -Names @('ExchangeEndpointFqdn', 'exchangeEndpointFqdn')).Trim()
            $tlsRaw = Get-ObjectPropertyRaw -InputObject $Config -Names @('RequireValidTlsCert', 'requireValidTlsCert')
            if ($null -ne $tlsRaw) { $requireValidTls = [bool]$tlsRaw }
        }
    }

    if ([string]::IsNullOrWhiteSpace($endpoint)) {
        $params = Get-ObjectPropertyRaw -InputObject $Context -Names @('Parameters')
        if ($null -ne $params) {
            $endpoint = (Get-ObjectField -InputObject $params -Names @('exchange_endpoint_fqdn', 'ExchangeEndpointFqdn')).Trim()
        }
    }

    if (-not (Test-SafeEndpointFqdn -Candidate $endpoint)) {
        return @{
            IsValid = $false
            Message = "ExchangeEndpointFqdn '$endpoint' is missing, an IP/loopback literal, or not a valid trusted FQDN."
        }
    }

    return @{
        IsValid             = $true
        EndpointFqdn        = $endpoint
        RequireValidTlsCert = $requireValidTls
    }
}

function Resolve-CourseDistributionGroup {
    param(
        [object]$Item,
        [object]$Context,
        [object]$Config
    )

    $directDg = (Get-ObjectField -InputObject $Item -Names @('ExchangeDistributionGroup', 'exchangeDistributionGroup')).Trim()
    if (-not [string]::IsNullOrWhiteSpace($directDg)) {
        return $directDg
    }

    $courseCode = (Get-ObjectField -InputObject $Item -Names @('CourseCode', 'Course')).Trim()
    if ([string]::IsNullOrWhiteSpace($courseCode)) {
        $courseCode = (Get-ObjectField -InputObject $Context -Names @('CourseCode')).Trim()
    }

    if ($null -eq $Config) { return '' }

    $coursesRaw = Get-ObjectPropertyRaw -InputObject $Config -Names @('Courses', 'courses')
    if ($null -ne $coursesRaw -and -not [string]::IsNullOrWhiteSpace($courseCode)) {
        $courseObj = @($coursesRaw) | Where-Object {
            (Get-ObjectField -InputObject $_ -Names @('CourseCode', 'courseCode')) -eq $courseCode
        } | Select-Object -First 1
        if ($null -ne $courseObj) {
            return (Get-ObjectField -InputObject $courseObj -Names @('ExchangeDistributionGroup', 'exchangeDistributionGroup')).Trim()
        }
    }

    return (Get-ObjectField -InputObject $Config -Names @('ExchangeDistributionGroup', 'exchangeDistributionGroup')).Trim()
}

function Resolve-UserIdentity {
    param([object]$Item)

    $upn = (Get-ObjectField -InputObject $Item -Names @('UserPrincipalName', 'Upn', 'UPN', 'Identity')).Trim()
    $sam = (Get-ObjectField -InputObject $Item -Names @('SamAccountName', 'Alias', 'Sam')).Trim()

    if ([string]::IsNullOrWhiteSpace($upn) -or $upn -notmatch '^[A-Za-z0-9._\-]+@[A-Za-z0-9.\-]+$') {
        return @{
            IsValid = $false
            Target  = $upn
            Message = "Invalid or missing UserPrincipalName '$upn' for Exchange operation."
        }
    }

    if ([string]::IsNullOrWhiteSpace($sam)) {
        $sam = ($upn -split '@')[0]
    }

    if ($sam -notmatch '^[A-Za-z0-9._\-]{1,64}$') {
        return @{
            IsValid = $false
            Target  = $upn
            Message = "Invalid Exchange Alias/sAMAccountName '$sam'."
        }
    }

    return @{
        IsValid        = $true
        Upn            = $upn
        SamAccountName = $sam
    }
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
    $action = Get-ObjectField -InputObject $Item -Names @('Action', 'ActionName')
    if (-not [string]::IsNullOrWhiteSpace($action)) { return $action.Trim() }
    return $DefaultAction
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

function ConvertTo-FriendlyExchangeError {
    param([System.Management.Automation.ErrorRecord]$ErrorRecord, [string]$Operation, [string]$Target)
    $raw = if ($null -ne $ErrorRecord.Exception) { $ErrorRecord.Exception.Message } else { [string]$ErrorRecord }
    $friendly = if ($raw -match 'Kerberos|WinRM|Access is denied|401') {
        "Exchange Kerberos WinRM failure during $Operation for '$Target': verify Smartcard Kerberos ticket and Exchange RBAC permissions."
    }
    elseif ($raw -match 'couldn''t be found|ManagementObjectNotFound') {
        "Exchange target '$Target' was not found on the pinned Domain Controller during $Operation."
    }
    else {
        "Exchange operation '$Operation' failed for '$Target': $raw"
    }
    return @{ Message = $friendly; TechnicalError = $raw }
}

function Format-ExchangeStepResult {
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
        PluginId       = 'Mod.Exchange'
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
