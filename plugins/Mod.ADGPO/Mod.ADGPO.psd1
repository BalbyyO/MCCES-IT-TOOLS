@{
    RootModule        = 'Mod.ADGPO.psm1'
    ModuleVersion     = '2.0.1'
    GUID              = 'd5a72e19-6c3b-4a8e-9f02-4b5e8d1a5001'
    Author            = 'MCCES-IT-TOOLS'
    CompanyName       = 'MCCES-IT-TOOLS'
    Copyright         = '(c) MCCES-IT-TOOLS. All rights reserved.'
    Description       = 'Strictly Read-Only Group Policy Inspector for MCCES-IT-TOOLS (native AD gPLink chain + XXE-safe per-GUID XML analysis).'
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
