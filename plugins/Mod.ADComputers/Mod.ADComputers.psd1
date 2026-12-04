@{
    RootModule        = 'Mod.ADComputers.psm1'
    ModuleVersion     = '1.0.1'
    GUID              = 'b9f52e6d-4e0c-4b73-9d2f-3a5e0c8b2002'
    Author            = 'MCCES-IT-TOOLS'
    CompanyName       = 'MCCES-IT-TOOLS'
    Copyright         = '(c) MCCES-IT-TOOLS. All rights reserved.'
    Description       = 'Classroom workstation provisioning, Room OU rebuild, and BitLocker-aware recursive AD object purge plugin.'
    PowerShellVersion = '7.0'
    FunctionsToExport = @(
        'Get-PluginManifest',
        'Test-PluginPreFlight',
        'Invoke-PluginAction'
    )
    CmdletsToExport   = @()
    VariablesToExport = @()
    AliasesToExport   = @()
}
