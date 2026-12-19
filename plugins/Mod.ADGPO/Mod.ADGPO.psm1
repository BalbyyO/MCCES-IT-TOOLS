#Requires -Version 7.0
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Per-session in-memory cache for GPO XML reports (keyed by "$PinnedDc|$Guid")
$script:GpoXmlReportCache = @{}

function Get-PluginManifest {
    <#
    .SYNOPSIS
        Declares strictly Read-Only GPO Inspector capabilities for MCCES-IT-TOOLS.
    #>
    [CmdletBinding()]
    param()

    return @{
        Id                = 'Mod.ADGPO'
        Name              = 'AD GPO Inspector (Read-Only)'
        Version           = '2.0.1'
        Description       = 'Inspects linked/inherited GPO precedence, Security Filtering via tokenGroups, keyword search across GPO XML reports, simulated RSoP, and offline HTML/CSV exports.'
        Author            = 'MCCES-IT-TOOLS'
        Category          = 'ActiveDirectory'
        RequiresElevation = $false
        RequiredRoles     = @('GpoInspector')
        Capabilities      = @('ReadOnly')
        SupportedActions  = @('InspectObject', 'KeywordSearch', 'SimulatedRsop', 'ExportReport')
    }
}

function Test-PluginPreFlight {
    <#
    .SYNOPSIS
        Validates pinned DC and GPO inspector request parameters (read-only).
    #>
    [Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSReviewUnusedParameter', '', Justification = 'Required by MCCES-IT-TOOLS 3-function plugin contract.')]
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [object]$Context,

        [Parameter()]
        [object[]]$Items = @(),

        [Parameter()]
        [object]$Config
    )

    $dcVal = Get-ValidatedPinnedDc -Context $Context
    if (-not $dcVal.IsValid) {
        return , ([object[]]@(Format-GpoStepResult -StepName 'PreFlight' -Success $false -Status 'FAILED' -EventId 5099 -Severity 'Error' -Message $dcVal.Message -Target $dcVal.Value))
    }

    $action = Resolve-RequestedAction -Context $Context -DefaultAction 'InspectObject'
    return , ([object[]]@(Format-GpoStepResult -StepName 'PreFlight' -Success $true -Status 'Ready' -EventId 5001 -Severity 'Info' -Message "GPO Inspector (Read-Only) ready for '$action' against DC '$($dcVal.Value)'." -Target $dcVal.Value))
}

function Invoke-PluginAction {
    <#
    .SYNOPSIS
        Executes read-only GPO inspection, keyword search, simulated RSoP, or sanitized report export.
    #>
    [Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSReviewUnusedParameter', '', Justification = 'Required by MCCES-IT-TOOLS 3-function plugin contract.')]
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [object]$Context,

        [Parameter()]
        [object[]]$Items = @(),

        [Parameter()]
        [object]$Config
    )

    $dcVal = Get-ValidatedPinnedDc -Context $Context
    if (-not $dcVal.IsValid) {
        return , ([object[]]@(Format-GpoStepResult -StepName 'InvokeAction' -Success $false -Status 'FAILED' -EventId 5099 -Severity 'Error' -Message $dcVal.Message -Target $dcVal.Value))
    }

    $action = Resolve-RequestedAction -Context $Context -DefaultAction 'InspectObject'
    $itemList = if ($null -eq $Items -or $Items.Count -eq 0) { @([PSCustomObject]@{}) } else { @($Items) }
    $results = @()

    foreach ($item in $itemList) {
        switch ($action) {
            'InspectObject' {
                $results += Invoke-InspectObject -Item $item -PinnedDc $dcVal.Value
            }
            'KeywordSearch' {
                $results += Invoke-KeywordSearch -Item $item -PinnedDc $dcVal.Value
            }
            'SimulatedRsop' {
                $results += Invoke-SimulatedRsop -Item $item -PinnedDc $dcVal.Value
            }
            'ExportReport' {
                $results += Invoke-ExportReport -Item $item
            }
            default {
                $results += Format-GpoStepResult -StepName $action -Success $false -Status 'UnsupportedAction' -EventId 5099 -Severity 'Error' -Message "Unsupported Mod.ADGPO action '$action'."
            }
        }
    }

    return , ([object[]]$results)
}

function Invoke-InspectObject {
    param([object]$Item, [string]$PinnedDc)

    $target = (Get-ObjectField -InputObject $Item -Names @('Target', 'Identity', 'Name', 'DistinguishedName')).Trim()
    $objectKind = (Get-ObjectField -InputObject $Item -Names @('ObjectKind', 'Kind')).Trim()
    if ([string]::IsNullOrWhiteSpace($target)) {
        return Format-GpoStepResult -StepName 'InspectObject' -Success $false -Status 'ValidationFailed' -EventId 5099 -Severity 'Error' -Message 'Target user, computer, or OU is required.'
    }

    try {
        $resolved = Resolve-TargetAdObject -Target $target -ObjectKind $objectKind -PinnedDc $PinnedDc
        if ($null -eq $resolved) {
            return Format-GpoStepResult -StepName 'InspectObject' -Success $false -Status 'NotFound' -EventId 5099 -Severity 'Warning' -Message "AD object '$target' was not found on DC '$PinnedDc'." -Target $target
        }

        $chain = Get-AncestorDnChain -ObjectDn $resolved.DistinguishedName -IsOu ($resolved.ObjectClass -eq 'organizationalUnit')
        $principalSids = Get-PrincipalSidSet -ObjectInfo $resolved -PinnedDc $PinnedDc
        $links = Get-EffectiveGpoLinksFromChain -AncestorDns $chain -PinnedDc $PinnedDc -PrincipalSids $principalSids

        return Format-GpoStepResult -StepName 'InspectObject' -Success $true -Status 'Completed' -EventId 5001 -Severity 'Info' -Message "Evaluated $($links.Count) linked/inherited GPO(s) for '$target' ($($resolved.ObjectClass))." -Target $target -AfterState @{
            Target            = $target
            ObjectClass       = $resolved.ObjectClass
            DistinguishedName = $resolved.DistinguishedName
            GpoCount          = $links.Count
            Links             = @($links)
        } -Details @{
            pinned_dc = $PinnedDc
            gpo_count = $links.Count
            read_only = $true
        }
    }
    catch {
        return Format-GpoStepResult -StepName 'InspectObject' -Success $false -Status 'FAILED' -EventId 5099 -Severity 'Error' -Message "Failed to inspect GPOs for '$target': $($_.Exception.Message)" -Target $target -TechnicalError $_.Exception.Message
    }
}

function Invoke-KeywordSearch {
    param([object]$Item, [string]$PinnedDc)

    $keyword = (Get-ObjectField -InputObject $Item -Names @('Keyword', 'Query', 'SearchTerm')).Trim()
    if ([string]::IsNullOrWhiteSpace($keyword) -or $keyword.Length -lt 2) {
        return Format-GpoStepResult -StepName 'KeywordSearch' -Success $false -Status 'ValidationFailed' -EventId 5099 -Severity 'Error' -Message 'Enter a search keyword of at least 2 characters.'
    }

    $maxRaw = Get-ObjectPropertyRaw -InputObject $Item -Names @('MaxGposToScan')
    $maxScan = if ($null -ne $maxRaw -and [int]$maxRaw -gt 0) { [Math]::Min([int]$maxRaw, 500) } else { 150 }

    try {
        $allGpos = @(Get-GPO -All -Server $PinnedDc -ErrorAction Stop | Select-Object -First $maxScan)
        $foundMatches = @()

        foreach ($gpo in $allGpos) {
            $guidStr = [string]$gpo.Id
            $gpoName = [string]$gpo.DisplayName
            $xmlDoc = Get-CachedGpoXmlReport -Guid $guidStr -PinnedDc $PinnedDc
            if ($null -eq $xmlDoc) { continue }

            $rawText = $xmlDoc.OuterXml
            if ($rawText.IndexOf($keyword, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
                $links = @()
                $linkNodes = $xmlDoc.SelectNodes('//*[local-name()="LinksTo"]/*[local-name()="SOMPath"]')
                if ($null -ne $linkNodes) {
                    foreach ($ln in $linkNodes) {
                        if (-not [string]::IsNullOrWhiteSpace($ln.InnerText)) {
                            $links += $ln.InnerText.Trim()
                        }
                    }
                }

                $foundMatches += @{
                    GpoName    = $gpoName
                    GpoId      = $guidStr
                    Status     = 'Matched'
                    Links      = ($links -join '; ')
                    MatchField = $keyword
                }
            }
        }

        return Format-GpoStepResult -StepName 'KeywordSearch' -Success $true -Status 'Completed' -EventId 5002 -Severity 'Info' -Message "Scanned $($allGpos.Count) GPO(s); found $($foundMatches.Count) match(es) for '$keyword'." -Target $keyword -AfterState @{
            Keyword     = $keyword
            ScannedGpos = $allGpos.Count
            MatchCount  = $foundMatches.Count
            Matches     = @($foundMatches)
        } -Details @{
            pinned_dc    = $PinnedDc
            scanned_gpos = $allGpos.Count
            match_count  = $foundMatches.Count
        }
    }
    catch {
        return Format-GpoStepResult -StepName 'KeywordSearch' -Success $false -Status 'FAILED' -EventId 5099 -Severity 'Error' -Message "GPO keyword search failed for '$keyword': $($_.Exception.Message)" -Target $keyword -TechnicalError $_.Exception.Message
    }
}

function Invoke-SimulatedRsop {
    param([object]$Item, [string]$PinnedDc)

    $computerTarget = (Get-ObjectField -InputObject $Item -Names @('ComputerName', 'Computer')).Trim()
    $userTarget = (Get-ObjectField -InputObject $Item -Names @('UserName', 'User', 'SamAccountName')).Trim()
    if ([string]::IsNullOrWhiteSpace($computerTarget) -and [string]::IsNullOrWhiteSpace($userTarget)) {
        return Format-GpoStepResult -StepName 'SimulatedRsop' -Success $false -Status 'ValidationFailed' -EventId 5099 -Severity 'Error' -Message 'Provide a Computer and/or User target for simulated RSoP.'
    }

    try {
        $compLinks = @()
        $userLinks = @()
        if (-not [string]::IsNullOrWhiteSpace($computerTarget)) {
            $compRes = Invoke-InspectObject -Item @{ Target = $computerTarget; ObjectKind = 'Computer' } -PinnedDc $PinnedDc
            if ($compRes.Success -and $null -ne $compRes.AfterState) {
                $compLinks = @($compRes.AfterState.Links)
            }
        }
        if (-not [string]::IsNullOrWhiteSpace($userTarget)) {
            $userRes = Invoke-InspectObject -Item @{ Target = $userTarget; ObjectKind = 'User' } -PinnedDc $PinnedDc
            if ($userRes.Success -and $null -ne $userRes.AfterState) {
                $userLinks = @($userRes.AfterState.Links)
            }
        }

        return Format-GpoStepResult -StepName 'SimulatedRsop' -Success $true -Status 'Completed' -EventId 5003 -Severity 'Info' -Message "Simulated RSoP complete: $($compLinks.Count) computer GPO(s), $($userLinks.Count) user GPO(s)." -Target "$computerTarget | $userTarget" -AfterState @{
            ComputerName  = $computerTarget
            UserName      = $userTarget
            ComputerLinks = @($compLinks)
            UserLinks     = @($userLinks)
        }
    }
    catch {
        return Format-GpoStepResult -StepName 'SimulatedRsop' -Success $false -Status 'FAILED' -EventId 5099 -Severity 'Error' -Message "Simulated RSoP failed: $($_.Exception.Message)" -TechnicalError $_.Exception.Message
    }
}

function Invoke-ExportReport {
    param([object]$Item)

    $outputPath = (Get-ObjectField -InputObject $Item -Names @('OutputPath', 'Path')).Trim()
    $format = (Get-ObjectField -InputObject $Item -Names @('Format')).Trim().ToUpperInvariant()
    $rows = @(Get-ObjectPropertyRaw -InputObject $Item -Names @('Rows'))
    if ([string]::IsNullOrWhiteSpace($outputPath)) {
        return Format-GpoStepResult -StepName 'ExportReport' -Success $false -Status 'ValidationFailed' -EventId 5099 -Severity 'Error' -Message 'Export OutputPath is required.'
    }
    if ($outputPath -match '(^|[\\/])\.\.([\\/]|$)') {
        return Format-GpoStepResult -StepName 'ExportReport' -Success $false -Status 'ValidationFailed' -EventId 5099 -Severity 'Error' -Message 'Export OutputPath must not contain parent directory traversal (..).' -Target $outputPath
    }
    if ($outputPath.StartsWith('\\', [System.StringComparison]::Ordinal) -or $outputPath.StartsWith('//', [System.StringComparison]::Ordinal)) {
        return Format-GpoStepResult -StepName 'ExportReport' -Success $false -Status 'ValidationFailed' -EventId 5099 -Severity 'Error' -Message 'Export OutputPath must be a local path; UNC and Windows device paths are blocked.' -Target $outputPath
    }
    $firstColon = $outputPath.IndexOf(':')
    if ($firstColon -ge 0 -and (-not ($firstColon -eq 1 -and $outputPath[0] -match '^[A-Za-z]$') -or $outputPath.IndexOf(':', 2) -ge 0)) {
        return Format-GpoStepResult -StepName 'ExportReport' -Success $false -Status 'ValidationFailed' -EventId 5099 -Severity 'Error' -Message 'Export OutputPath must not contain NTFS Alternate Data Streams or invalid drive syntax.' -Target $outputPath
    }
    $fileNameOnly = [System.IO.Path]::GetFileNameWithoutExtension($outputPath)
    if ($fileNameOnly -match '^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$') {
        return Format-GpoStepResult -StepName 'ExportReport' -Success $false -Status 'ValidationFailed' -EventId 5099 -Severity 'Error' -Message "Export OutputPath uses reserved Windows device name '$fileNameOnly'." -Target $outputPath
    }
    $ext = [System.IO.Path]::GetExtension($outputPath)
    if ($ext -notin @('.html', '.csv')) {
        return Format-GpoStepResult -StepName 'ExportReport' -Success $false -Status 'ValidationFailed' -EventId 5099 -Severity 'Error' -Message "Export OutputPath extension '$ext' is not allowed. Use .html or .csv." -Target $outputPath
    }
    $resolvedOutputPath = [System.IO.Path]::GetFullPath($outputPath)
    $cursor = $resolvedOutputPath
    while (-not [string]::IsNullOrEmpty($cursor)) {
        if (Test-Path -LiteralPath $cursor) {
            $itemInfo = Get-Item -LiteralPath $cursor -Force -ErrorAction SilentlyContinue
            if ($null -ne $itemInfo -and ($itemInfo.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
                return Format-GpoStepResult -StepName 'ExportReport' -Success $false -Status 'ValidationFailed' -EventId 5099 -Severity 'Error' -Message "Export OutputPath resolves through a blocked reparse point at '$cursor'." -Target $outputPath
            }
        }
        $parentCursor = [System.IO.Path]::GetDirectoryName($cursor)
        if ([string]::IsNullOrEmpty($parentCursor) -or $parentCursor -eq $cursor) { break }
        $cursor = $parentCursor
    }

    try {
        if ($format -eq 'HTML') {
            $htmlRows = foreach ($r in $rows) {
                $gName = [System.Net.WebUtility]::HtmlEncode((Get-ObjectField -InputObject $r -Names @('GpoName')))
                $src = [System.Net.WebUtility]::HtmlEncode((Get-ObjectField -InputObject $r -Names @('LinkedAt')))
                $st = [System.Net.WebUtility]::HtmlEncode((Get-ObjectField -InputObject $r -Names @('Status')))
                "<tr><td>$gName</td><td>$src</td><td>$st</td></tr>"
            }
            $html = "<!DOCTYPE html><html><head><meta charset='utf-8'><title>MCCES-IT-TOOLS GPO Report</title></head><body><h1>GPO Inspector Report (Read-Only)</h1><table border='1' cellpadding='6'><thead><tr><th>GPO</th><th>Linked At</th><th>Status</th></tr></thead><tbody>$($htmlRows -join '')</tbody></table></body></html>"
            [System.IO.File]::WriteAllText($outputPath, $html, [System.Text.UTF8Encoding]::new($false))
        }
        else {
            $lines = @('GpoName,LinkedAt,Status,Precedence')
            foreach ($r in $rows) {
                $gName = Protect-CsvFormulaCell -Value (Get-ObjectField -InputObject $r -Names @('GpoName'))
                $src = Protect-CsvFormulaCell -Value (Get-ObjectField -InputObject $r -Names @('LinkedAt'))
                $st = Protect-CsvFormulaCell -Value (Get-ObjectField -InputObject $r -Names @('Status'))
                $ord = Protect-CsvFormulaCell -Value (Get-ObjectField -InputObject $r -Names @('Precedence'))
                $lines += "`"$gName`",`"$src`",`"$st`",`"$ord`""
            }
            [System.IO.File]::WriteAllText($outputPath, ($lines -join "`r`n"), [System.Text.UTF8Encoding]::new($false))
        }

        return Format-GpoStepResult -StepName 'ExportReport' -Success $true -Status 'Exported' -EventId 5004 -Severity 'Info' -Message "Exported GPO report ($format) to '$outputPath'." -Target $outputPath
    }
    catch {
        return Format-GpoStepResult -StepName 'ExportReport' -Success $false -Status 'FAILED' -EventId 5099 -Severity 'Error' -Message "Failed to export GPO report: $($_.Exception.Message)" -Target $outputPath -TechnicalError $_.Exception.Message
    }
}

function Resolve-TargetAdObject {
    param([string]$Target, [string]$ObjectKind, [string]$PinnedDc)

    if ($Target -match '^(OU|DC)=') {
        $ouObj = Get-ADObject -Identity $Target -Server $PinnedDc -Properties 'distinguishedName', 'objectClass', 'gPLink', 'gPOptions' -ErrorAction Stop
        if ($null -eq $ouObj) { return $null }
        return [PSCustomObject]@{
            DistinguishedName = [string]$ouObj.DistinguishedName
            ObjectClass       = [string]$ouObj.ObjectClass
            ObjectSid         = $null
        }
    }

    $escaped = Protect-LdapFilterValue -Value $Target
    $filter = switch ($ObjectKind.ToLowerInvariant()) {
        'computer' { "(&(objectClass=computer)(|(name=$escaped)(sAMAccountName=$escaped`$)))" }
        'user' { "(&(objectClass=user)(!(objectClass=computer))(sAMAccountName=$escaped))" }
        default { "(|(sAMAccountName=$escaped)(sAMAccountName=$escaped`$)(name=$escaped))" }
    }

    $found = Get-ADObject -LDAPFilter $filter -Server $PinnedDc -Properties 'distinguishedName', 'objectClass', 'objectSid' -ErrorAction Stop
    if ($null -eq $found) { return $null }
    $sidStr = if ($null -ne $found.objectSid) { [string]$found.objectSid.Value } else { $null }
    return [PSCustomObject]@{
        DistinguishedName = [string]$found.DistinguishedName
        ObjectClass       = [string]$found.ObjectClass
        ObjectSid         = $sidStr
    }
}

function Get-PrincipalSidSet {
    param([object]$ObjectInfo, [string]$PinnedDc)

    $sidSet = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    if ($null -eq $ObjectInfo -or $ObjectInfo.ObjectClass -eq 'organizationalUnit') {
        return $sidSet
    }

    if (-not [string]::IsNullOrWhiteSpace($ObjectInfo.ObjectSid)) {
        $null = $sidSet.Add($ObjectInfo.ObjectSid)
    }

    # tokenGroups is a constructed attribute — must be fetched with a Base-scoped Get-ADObject call
    try {
        $tgObj = Get-ADObject -Identity $ObjectInfo.DistinguishedName -Properties 'tokenGroups' -Server $PinnedDc -ErrorAction Stop
        $rawTokens = Get-ObjectPropertyRaw -InputObject $tgObj -Names @('tokenGroups')
        if ($null -ne $rawTokens) {
            foreach ($bytes in @($rawTokens)) {
                if ($bytes -is [byte[]] -and $bytes.Length -ge 8) {
                    $sid = [System.Security.Principal.SecurityIdentifier]::new($bytes, 0)
                    $null = $sidSet.Add($sid.Value)
                }
            }
        }
    }
    catch {
        if (Get-Command -Name 'Get-ADPrincipalGroupMembership' -ErrorAction SilentlyContinue) {
            try {
                foreach ($grp in @(Get-ADPrincipalGroupMembership -Identity $ObjectInfo.DistinguishedName -Server $PinnedDc -ErrorAction Stop)) {
                    if ($null -ne $grp.SID) { $null = $sidSet.Add([string]$grp.SID.Value) }
                }
            }
            catch {
                # Non-fatal fallback
                $null = $_
            }
        }
    }

    return $sidSet
}

function Get-EffectiveGpoLinksFromChain {
    param(
        [string[]]$AncestorDns,
        [string]$PinnedDc,
        [System.Collections.Generic.HashSet[string]]$PrincipalSids
    )

    $results = @()
    $inheritanceBlocked = $false
    $order = 0

    for ($i = 0; $i -lt $AncestorDns.Count; $i++) {
        $containerDn = $AncestorDns[$i]
        $container = Get-ADObject -Identity $containerDn -Properties 'gPLink', 'gPOptions', 'distinguishedName' -Server $PinnedDc -ErrorAction Stop
        if ($null -eq $container) { continue }

        $gpLinkRaw = Get-ObjectField -InputObject $container -Names @('gPLink')
        $gpOptions = Get-ObjectPropertyRaw -InputObject $container -Names @('gPOptions')
        $isBlockedHere = ($null -ne $gpOptions -and ([int]$gpOptions -band 1) -eq 1)

        if (-not [string]::IsNullOrWhiteSpace($gpLinkRaw)) {
            $parsedLinks = ConvertFrom-GpLinkString -GpLink $gpLinkRaw
            foreach ($lnk in $parsedLinks) {
                $order++
                $status = 'Applied'
                if ($lnk.Disabled) {
                    $status = 'Link Disabled'
                }
                elseif ($lnk.Enforced) {
                    $status = 'Enforced'
                }
                elseif ($inheritanceBlocked) {
                    $status = 'Blocked Inheritance'
                }

                $gpoInfo = Resolve-GpoInfo -GpoDn $lnk.GpoDn -PinnedDc $PinnedDc
                $wmiFilter = $null
                if ($gpoInfo.Guid) {
                    $xmlDoc = Get-CachedGpoXmlReport -Guid $gpoInfo.Guid -PinnedDc $PinnedDc
                    if ($null -ne $xmlDoc) {
                        $wmiNode = $xmlDoc.SelectSingleNode('//*[local-name()="FilterName"]')
                        if ($null -ne $wmiNode -and -not [string]::IsNullOrWhiteSpace($wmiNode.InnerText)) {
                            $wmiFilter = $wmiNode.InnerText.Trim()
                            if ($status -eq 'Applied' -or $status -eq 'Enforced') {
                                $status = 'WMI Filtered'
                            }
                        }

                        if (($status -eq 'Applied' -or $status -eq 'Enforced') -and $PrincipalSids.Count -gt 0) {
                            $secEval = Test-GpoSecurityFiltering -XmlDoc $xmlDoc -PrincipalSids $PrincipalSids
                            if (-not $secEval) {
                                $status = 'Security Filtered Out'
                            }
                        }
                    }
                }

                $results += @{
                    Precedence = $order
                    GpoName    = $gpoInfo.DisplayName
                    GpoId      = $gpoInfo.Guid
                    LinkedAt   = $containerDn
                    Enforced   = $lnk.Enforced
                    Disabled   = $lnk.Disabled
                    WmiFilter  = $wmiFilter
                    Status     = $status
                }
            }
        }

        if ($isBlockedHere) {
            $inheritanceBlocked = $true
        }
    }

    return $results
}

function ConvertFrom-GpLinkString {
    param([string]$GpLink)

    $links = @()
    if ([string]::IsNullOrWhiteSpace($GpLink)) { return $links }

    $linkMatches = [regex]::Matches($GpLink, '\[LDAP://([^;\]]+);(\d+)\]', [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
    foreach ($m in $linkMatches) {
        $flags = [int]$m.Groups[2].Value
        $links += [PSCustomObject]@{
            GpoDn    = $m.Groups[1].Value.Trim()
            Disabled = (($flags -band 1) -eq 1)
            Enforced = (($flags -band 2) -eq 2)
        }
    }
    # AD stores gPLink lowest-to-highest precedence; reverse so Link Order 1 matches GPMC highest precedence.
    if ($links.Count -gt 1) {
        [array]::Reverse($links)
    }
    return $links
}

function Get-AncestorDnChain {
    param([string]$ObjectDn, [bool]$IsOu)

    $chain = @()
    $parts = $ObjectDn -split '(?<!\\),'
    $startIdx = if ($IsOu) { 0 } else { 1 }
    for ($i = $startIdx; $i -lt $parts.Count; $i++) {
        $sub = ($parts[$i..($parts.Count - 1)] -join ',').Trim()
        if ($sub -match '^(OU|DC)=') {
            $chain += $sub
        }
        if ($sub -match '^DC=' -and ($parts[$i] -match '^DC=')) {
            break
        }
    }
    return $chain
}

function Resolve-GpoInfo {
    param([string]$GpoDn, [string]$PinnedDc)

    $guidMatch = [regex]::Match($GpoDn, '\{[0-9A-Fa-f\-]{36}\}')
    $guid = if ($guidMatch.Success) { $guidMatch.Value.Trim('{', '}') } else { $null }
    try {
        $obj = Get-ADObject -Identity $GpoDn -Properties 'displayName' -Server $PinnedDc -ErrorAction Stop
        $display = Get-ObjectField -InputObject $obj -Names @('displayName')
        if (-not [string]::IsNullOrWhiteSpace($display)) {
            return @{ DisplayName = $display; Guid = $guid }
        }
    }
    catch {
        # Fallback to GUID label if container read denied
        $null = $_
    }
    return @{ DisplayName = if ($guid) { "{$guid}" } else { $GpoDn }; Guid = $guid }
}

function Get-CachedGpoXmlReport {
    param([string]$Guid, [string]$PinnedDc)

    $key = "$PinnedDc|$Guid"
    if ($script:GpoXmlReportCache.ContainsKey($key)) {
        return $script:GpoXmlReportCache[$key]
    }

    if (-not (Get-Command -Name 'Get-GPOReport' -ErrorAction SilentlyContinue)) {
        return $null
    }

    $xmlText = Get-GPOReport -Guid $Guid -ReportType Xml -Server $PinnedDc -ErrorAction Stop
    $doc = ConvertFrom-SafeXmlString -XmlContent ([string]$xmlText)
    $script:GpoXmlReportCache[$key] = $doc
    return $doc
}

function Test-GpoSecurityFiltering {
    param(
        [xml]$XmlDoc,
        [System.Collections.Generic.HashSet[string]]$PrincipalSids
    )

    $authUsersSid = 'S-1-5-11'
    $trusteeNodes = $XmlDoc.SelectNodes('//*[local-name()="Permissions"]/*[local-name()="TrusteePermissions"]')
    if ($null -eq $trusteeNodes -or $trusteeNodes.Count -eq 0) {
        return $true
    }

    $hasApply = $false
    foreach ($tn in $trusteeNodes) {
        $permNode = $tn.SelectSingleNode('.//*[local-name()="Standard"]/*[local-name()="GPOGroupedAccessEnum"]')
        $sidNode = $tn.SelectSingleNode('.//*[local-name()="Trustee"]/*[local-name()="SID"]')
        if ($null -eq $permNode -or $null -eq $sidNode) { continue }

        $perm = $permNode.InnerText.Trim()
        $sid = $sidNode.InnerText.Trim()
        if ($perm -eq 'Apply Group Policy' -and ($sid -eq $authUsersSid -or $PrincipalSids.Contains($sid))) {
            $hasApply = $true
            break
        }
    }
    return $hasApply
}

function ConvertFrom-SafeXmlString {
    param([string]$XmlContent)

    if ([string]::IsNullOrWhiteSpace($XmlContent)) { return $null }

    $settings = [System.Xml.XmlReaderSettings]::new()
    $settings.DtdProcessing = [System.Xml.DtdProcessing]::Prohibit
    $settings.XmlResolver = $null
    $settings.MaxCharactersFromEntities = 1024
    $settings.MaxCharactersInDocument = 10485760

    $stringReader = [System.IO.StringReader]::new($XmlContent)
    try {
        $xmlReader = [System.Xml.XmlReader]::Create($stringReader, $settings)
        try {
            $doc = [System.Xml.XmlDocument]::new()
            $doc.XmlResolver = $null
            $doc.Load($xmlReader)
            return $doc
        }
        finally {
            $xmlReader.Dispose()
        }
    }
    finally {
        $stringReader.Dispose()
    }
}

function Protect-CsvFormulaCell {
    param([string]$Value)
    if ([string]::IsNullOrEmpty($Value)) { return '' }
    $clean = $Value.Replace('"', '""')
    if ($clean.Length -gt 0 -and $clean[0] -in @('=', '+', '-', '@')) {
        $clean = "'$clean"
    }
    return $clean
}

function Protect-LdapFilterValue {
    param([string]$Value)
    if ([string]::IsNullOrEmpty($Value)) { return '' }
    return $Value.Replace('\', '\5c').Replace('*', '\2a').Replace('(', '\28').Replace(')', '\29').Replace("`0", '\00')
}

function Test-SafeEndpointFqdn {
    param([string]$Candidate)
    if ([string]::IsNullOrWhiteSpace($Candidate)) { return $false }
    $trimmed = $Candidate.Trim()
    if ($trimmed.Length -gt 253 -or $trimmed -match '[/\\:@?#\s]') { return $false }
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
    $a = Get-ObjectField -InputObject $Context -Names @('ActionName')
    if ([string]::IsNullOrWhiteSpace($a)) { return $DefaultAction }
    return $a.Trim()
}

function Get-ObjectPropertyRaw {
    param([object]$InputObject, [string[]]$Names)
    if ($null -eq $InputObject) { return $null }
    if ($InputObject -is [System.Collections.IDictionary]) {
        foreach ($n in $Names) {
            foreach ($k in $InputObject.Keys) {
                if ([string]::Equals([string]$k, $n, [System.StringComparison]::OrdinalIgnoreCase)) { return $InputObject[$k] }
            }
        }
        return $null
    }
    foreach ($n in $Names) {
        $p = $InputObject.PSObject.Properties[$n]
        if ($null -ne $p) { return $p.Value }
    }
    return $null
}

function Get-ObjectField {
    param([object]$InputObject, [string[]]$Names)
    $v = Get-ObjectPropertyRaw -InputObject $InputObject -Names $Names
    if ($null -eq $v) { return '' }
    return [string]$v
}

function Format-GpoStepResult {
    param(
        [string]$StepName,
        [bool]$Success,
        [string]$Status,
        [int]$EventId,
        [string]$Severity = 'Info',
        [string]$Message,
        [string]$Target = '',
        [hashtable]$AfterState = @{},
        [hashtable]$Details = @{},
        [string]$TechnicalError = $null
    )
    return [PSCustomObject]@{
        PluginId         = 'Mod.ADGPO'
        StepName         = $StepName
        Success          = $Success
        Status           = $Status
        EventId          = $EventId
        Severity         = $Severity
        Message          = $Message
        Target           = $Target
        BeforeState      = $null
        AfterState       = $AfterState
        Details          = $Details
        TransientSecrets = $null
        TechnicalError   = $TechnicalError
    }
}

Export-ModuleMember -Function @(
    'Get-PluginManifest',
    'Test-PluginPreFlight',
    'Invoke-PluginAction'
)
