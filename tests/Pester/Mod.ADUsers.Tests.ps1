#Requires -Version 7.0

BeforeAll {
    $script:ModuleRoot = Resolve-Path (Join-Path $PSScriptRoot '..\..\plugins\Mod.ADUsers')
    $script:ManifestPath = Join-Path $script:ModuleRoot 'Mod.ADUsers.psd1'

    # Provide global AD cmdlet stubs with realistic parameters when RSAT ActiveDirectory is not installed
    if (-not (Get-Command -Name 'Get-ADUser' -ErrorAction SilentlyContinue)) {
        function global:Get-ADUser { param($LDAPFilter, $Filter, $SearchBase, $SearchScope, $Server, $Properties) }
    }
    if (-not (Get-Command -Name 'Get-ADObject' -ErrorAction SilentlyContinue)) {
        function global:Get-ADObject { param($LDAPFilter, $Filter, $SearchBase, $SearchScope, $Server, $Properties) }
    }
    if (-not (Get-Command -Name 'New-ADUser' -ErrorAction SilentlyContinue)) {
        function global:New-ADUser { param($Name, $SamAccountName, $UserPrincipalName, $DisplayName, $GivenName, $Surname, $Path, $SmartcardLogonRequired, $Enabled, $Description, $Server, $AccountPassword, $Confirm) }
    }
    if (-not (Get-Command -Name 'Add-ADGroupMember' -ErrorAction SilentlyContinue)) {
        function global:Add-ADGroupMember { param($Identity, $Members, $Server, $Confirm) }
    }
    if (-not (Get-Command -Name 'Disable-ADAccount' -ErrorAction SilentlyContinue)) {
        function global:Disable-ADAccount { param($Identity, $Server, $Confirm) }
    }
    if (-not (Get-Command -Name 'Set-ADUser' -ErrorAction SilentlyContinue)) {
        function global:Set-ADUser { param($Identity, $Description, $Server, $Confirm) }
    }
    if (-not (Get-Command -Name 'Move-ADObject' -ErrorAction SilentlyContinue)) {
        function global:Move-ADObject { param($Identity, $TargetPath, $Server, [bool]$Confirm) }
    }

    Import-Module -Name $script:ManifestPath -Force
}

Describe 'Mod.ADUsers' {
    BeforeEach {
        $script:Context = [PSCustomObject]@{
            CorrelationId = [guid]::NewGuid()
            OperatorSam   = 'lead.admin'
            InitiatorUpn  = 'lead.admin@mil'
            RdpSessionId  = 42
            MachineName   = 'JUMPBOX-01'
            PinnedDcFqdn  = 'dc01.corp.example.mil'
            CourseCode    = 'CRSA'
            ClassId       = '2026-04'
            RoomCode      = 'LAB101'
            ActionName    = 'CreateUser'
        }

        $script:Config = [PSCustomObject]@{
            NamingRules = [PSCustomObject]@{
                UpnDomain               = 'mil'
                MaxSamAccountNameLength = 20
            }
            Courses = @(
                [PSCustomObject]@{
                    CourseCode            = 'CRSA'
                    studentUserOu         = 'OU=Students,OU=CourseA,DC=corp,DC=example,DC=mil'
                    studentSecurityGroups = @('SG-CourseA-Students', 'SG-Lab-Users')
                }
            )
        }
    }

    It 'passes Test-ModuleManifest and exports the 3-function contract' {
        $manifestInfo = Test-ModuleManifest -Path $script:ManifestPath -ErrorAction Stop
        $manifestInfo.Name | Should -Be 'Mod.ADUsers'
        $manifestInfo.ExportedFunctions.Keys | Should -Contain 'Get-PluginManifest'
        $manifestInfo.ExportedFunctions.Keys | Should -Contain 'Test-PluginPreFlight'
        $manifestInfo.ExportedFunctions.Keys | Should -Contain 'Invoke-PluginAction'

        $pluginMeta = Get-PluginManifest
        $pluginMeta.Id | Should -Be 'Mod.ADUsers'
        $pluginMeta.SupportedActions | Should -Contain 'CreateUser'
        $pluginMeta.SupportedActions | Should -Contain 'DisableUser'
    }

    It 'enforces Civilian 117272 vs Active/Reserve 117274 UPNs and Title Case DisplayName' {
        Mock -ModuleName Mod.ADUsers Get-ADUser { return $null }
        Mock -ModuleName Mod.ADUsers Get-ADObject { return $null }

        $items = @(
            [PSCustomObject]@{ Edipi = '1234567890'; FirstName = 'JANE'; LastName = 'DOE'; Rank = 'SSgt'; Component = 'Active' },
            [PSCustomObject]@{ Edipi = '2234567890'; FirstName = 'JOHN'; LastName = 'SMITH'; Rank = 'sgt'; Component = 'Reserve' },
            [PSCustomObject]@{ Edipi = '3234567890'; FirstName = 'MARY'; LastName = "O'CONNOR"; Rank = 'CIV'; Component = 'Civilian' }
        )

        $results = Test-PluginPreFlight -Context $script:Context -Items $items -Config $script:Config
        $results.Count | Should -Be 3
        $results[0].Success | Should -BeTrue
        $results[0].AfterState.UserPrincipalName | Should -Be '1234567890117274@mil'
        $results[0].AfterState.DisplayName | Should -Be 'Doe SSgt Jane'

        $results[1].AfterState.UserPrincipalName | Should -Be '2234567890117274@mil'
        $results[1].AfterState.DisplayName | Should -Be 'Smith Sgt John'

        $results[2].AfterState.UserPrincipalName | Should -Be '3234567890117272@mil'
        $results[2].AfterState.DisplayName | Should -Be "O'Connor CIV Mary"
    }

    It 'truncates SamAccountName to 20 chars, auto-increments on AD collision, and emits Event ID 2002 in PreFlight' {
        Mock -ModuleName Mod.ADUsers Get-ADUser {
            param($LDAPFilter, $Server)
            $Server | Should -Be 'dc01.corp.example.mil'
            if ($LDAPFilter -like '*christopher.anderson*' -or $LDAPFilter -like '*christopher.anderso1*') {
                return [PSCustomObject]@{ SamAccountName = 'taken' }
            }
            return $null
        }
        Mock -ModuleName Mod.ADUsers Get-ADObject { return $null }

        $items = @(
            [PSCustomObject]@{ Edipi = '1111111111'; FirstName = 'Christopher'; LastName = 'Anderson'; Rank = 'Cpl'; Component = 'Active' }
        )

        $results = Test-PluginPreFlight -Context $script:Context -Items $items -Config $script:Config
        $res = $results[0]
        $res.Success | Should -BeTrue
        $res.EventId | Should -Be 2002
        $res.Status | Should -Be 'SamCollisionIncremented'
        $res.Target | Should -Be 'christopher.anderso2'
        $res.Target.Length | Should -BeLessOrEqual 20
        $res.AfterState.SamCollisionIncremented | Should -BeTrue
    }

    It 'enforces SmartcardLogonRequired, pins DC, places user in OU, adds groups, and logs Event ID 2001 without password parameters' {
        Mock -ModuleName Mod.ADUsers Get-ADUser { return $null }
        Mock -ModuleName Mod.ADUsers Get-ADObject {
            param($LDAPFilter, $SearchBase, $Server)
            $Server | Should -Be 'dc01.corp.example.mil'
            if ($LDAPFilter -eq '(cn=Doe SSgt Jane)') {
                return [PSCustomObject]@{ Name = 'Doe SSgt Jane' }
            }
            return $null
        }
        Mock -ModuleName Mod.ADUsers New-ADUser {}
        Mock -ModuleName Mod.ADUsers Add-ADGroupMember {}

        $items = @(
            [PSCustomObject]@{ Edipi = '1234567890'; FirstName = 'Jane'; LastName = 'Doe'; Rank = 'SSgt'; Component = 'Active' }
        )

        $results = Invoke-PluginAction -Context $script:Context -Items $items -Config $script:Config
        $res = $results[0]
        $res.Success | Should -BeTrue
        $res.EventId | Should -Be 2001
        $res.Status | Should -Be 'Created'

        Should -Invoke -ModuleName Mod.ADUsers New-ADUser -Times 1 -Exactly -ParameterFilter {
            $SmartcardLogonRequired -eq $true -and
            $Server -eq 'dc01.corp.example.mil' -and
            $Path -eq 'OU=Students,OU=CourseA,DC=corp,DC=example,DC=mil' -and
            $Name -eq 'Doe SSgt Jane (7890)' -and
            (-not $PSBoundParameters.ContainsKey('AccountPassword')) -and
            $Description -match 'lead\.admin@mil' -and
            $Description -match 'Course=CRSA' -and
            $Description -match 'Class=2026-04' -and
            $Description -match 'Room=LAB101'
        }

        Should -Invoke -ModuleName Mod.ADUsers Add-ADGroupMember -Times 1 -Exactly -ParameterFilter {
            $Identity -eq 'SG-CourseA-Students' -and $Members -eq 'jane.doe' -and $Server -eq 'dc01.corp.example.mil'
        }
        Should -Invoke -ModuleName Mod.ADUsers Add-ADGroupMember -Times 1 -Exactly -ParameterFilter {
            $Identity -eq 'SG-Lab-Users' -and $Members -eq 'jane.doe' -and $Server -eq 'dc01.corp.example.mil'
        }
    }

    It 'supports DisableUser class teardown and translates AD exceptions cleanly' {
        Mock -ModuleName Mod.ADUsers Get-ADUser {
            return [PSCustomObject]@{
                SamAccountName    = 'jane.doe'
                DistinguishedName = 'CN=Doe SSgt Jane,OU=Students,DC=corp,DC=example,DC=mil'
                Enabled           = $true
            }
        }
        Mock -ModuleName Mod.ADUsers Disable-ADAccount {
            param($Server)
            $Server | Should -Be 'dc01.corp.example.mil'
        }
        Mock -ModuleName Mod.ADUsers Set-ADUser {
            param($Server)
            $Server | Should -Be 'dc01.corp.example.mil'
        }

        $teardownCtx = $script:Context | Select-Object *
        $teardownCtx.ActionName = 'DisableUser'

        $results = Invoke-PluginAction -Context $teardownCtx -Items @([PSCustomObject]@{ SamAccountName = 'jane.doe' }) -Config $script:Config
        $results[0].Success | Should -BeTrue
        $results[0].EventId | Should -Be 2003
        $results[0].Status | Should -Be 'Disabled'

        Mock -ModuleName Mod.ADUsers Disable-ADAccount { throw [System.UnauthorizedAccessException]::new('Access is denied by ACL') }
        $errResults = Invoke-PluginAction -Context $teardownCtx -Items @([PSCustomObject]@{ SamAccountName = 'jane.doe' }) -Config $script:Config
        $errResults[0].Success | Should -BeFalse
        $errResults[0].Message | Should -Match 'insufficient Active Directory permissions'
        $errResults[0].TechnicalError | Should -Match 'Access is denied by ACL'
    }

    It 'rejects LDAP injection attempts in names and EDIPI' {
        Mock -ModuleName Mod.ADUsers New-ADUser {}
        $malicious = @([PSCustomObject]@{ Edipi = '1234567890'; FirstName = 'Jane)(cn=*'; LastName = 'Doe'; Rank = 'Sgt'; Component = 'Active' })
        $results = Invoke-PluginAction -Context $script:Context -Items $malicious -Config $script:Config
        $results[0].Success | Should -BeFalse
        $results[0].Status | Should -Be 'ValidationFailed'
        Should -Invoke -ModuleName Mod.ADUsers New-ADUser -Times 0
    }

    It 'supports EnterpriseEmployeeId UPN mode, dynamic child-OU override, and OffboardingTargetOuDn move' {
        $entConfig = [PSCustomObject]@{
            NamingRules = [PSCustomObject]@{
                UpnFormatMode           = 'EnterpriseEmployeeId'
                UpnDomain               = 'corp.example.local'
                MaxSamAccountNameLength = 20
            }
            Courses = @(
                [PSCustomObject]@{
                    CourseCode            = 'PRGA'
                    TargetUserOuDn        = 'OU=Program-A,OU=Accounts,DC=corp,DC=example,DC=local'
                    OffboardingTargetOuDn = 'OU=PendingDeletion,OU=Admin,DC=corp,DC=example,DC=local'
                    DefaultSecurityGroups = @('SG-ProgramA-Trainees')
                }
            )
        }
        $entCtx = $script:Context | Select-Object *
        $entCtx.PinnedDcFqdn = 'dc01.corp.example.local'
        $entCtx.CourseCode = 'PRGA'
        $childOu = 'OU=Cohort-01,OU=Program-A,OU=Accounts,DC=corp,DC=example,DC=local'

        Mock -ModuleName Mod.ADUsers Get-ADUser { return $null }
        Mock -ModuleName Mod.ADUsers Get-ADObject { return $null }
        Mock -ModuleName Mod.ADUsers New-ADUser {}
        Mock -ModuleName Mod.ADUsers Add-ADGroupMember {}

        $pf = Test-PluginPreFlight -Context $entCtx -Items @([PSCustomObject]@{ EmployeeId = 'EMP1042'; FirstName = 'Alex'; LastName = 'Miller'; OrganizationalUnit = $childOu }) -Config $entConfig
        $pf[0].Success | Should -BeTrue
        $pf[0].AfterState.UserPrincipalName | Should -Be 'EMP1042@corp.example.local'
        $pf[0].AfterState.OrganizationalUnit | Should -Be $childOu

        Mock -ModuleName Mod.ADUsers Get-ADUser {
            return [PSCustomObject]@{ SamAccountName = 'alex.miller'; DistinguishedName = "CN=Miller Alex,$childOu"; Enabled = $true }
        }
        Mock -ModuleName Mod.ADUsers Disable-ADAccount {}
        Mock -ModuleName Mod.ADUsers Set-ADUser {}
        Mock -ModuleName Mod.ADUsers Move-ADObject {
            param($TargetPath)
            $TargetPath | Should -Be 'OU=PendingDeletion,OU=Admin,DC=corp,DC=example,DC=local'
        }
        $entCtx.ActionName = 'DisableUser'
        $off = Invoke-PluginAction -Context $entCtx -Items @([PSCustomObject]@{ SamAccountName = 'alex.miller' }) -Config $entConfig
        $off[0].Success | Should -BeTrue
        $off[0].AfterState.MovedToOu | Should -Be 'OU=PendingDeletion,OU=Admin,DC=corp,DC=example,DC=local'
        Should -Invoke -ModuleName Mod.ADUsers Move-ADObject -Times 1
    }
}
